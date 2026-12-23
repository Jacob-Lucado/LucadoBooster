using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace LucadoBooster.Core
{
    /// <summary>
    /// The quiet helpers that run all the time, once a second:
    ///  - ProBalance: while a game runs, a background program that hogs the CPU is moved down a notch until it calms down.
    ///  - Focus boost: the window you're using gets a little extra priority while it's in front.
    ///  - Rules: priorities and cores you pinned to a program, applied every time it starts.
    ///  - Idle power: drops to a power-saving plan when you've been away, and back the moment you return.
    /// Everything it changes is put back, and anti-cheat, system and protected programs are never touched.
    /// </summary>
    public static class Balancer
    {
        public static event Action<string> Event;
        public static int Demoted => _demoted.Count;
        public static readonly List<string> Log = new();
        private static Timer _timer;
        private static readonly Dictionary<int, (ProcessPriorityClass before, string name, DateTime since)> _demoted = new();
        private static readonly Dictionary<int, (TimeSpan cpu, DateTime at)> _last = new();
        private static readonly Dictionary<int, int> _hot = new();
        private static readonly HashSet<int> _ruled = new();
        private static (int pid, ProcessPriorityClass before) _focus = (0, ProcessPriorityClass.Normal);
        private static string _idlePlanBefore;
        private static int _tick;

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint cbSize, dwTime; }
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput li);

        public static void Start() => _timer = new Timer(_ => Tick(), null, 3000, 1000);
        public static void Stop()
        {
            _timer?.Dispose(); UnFocus(); ReleaseAll();
            // quitting while you're away mustn't leave the PC on power saver
            if (!string.IsNullOrEmpty(_idlePlanBefore)) { Native.PowerCfg("/setactive " + _idlePlanBefore); _idlePlanBefore = null; }
        }

        public static void Say(string s) { lock (Log) { Log.Add($"{DateTime.Now:h:mm:ss tt}  {s}"); if (Log.Count > 200) Log.RemoveAt(0); } Event?.Invoke(s); }

        private static void Tick()
        {
            try
            {
                _tick++;
                var s = Store.State;
                if (s.FocusBoost) Focus(); else UnFocus();
                if (_tick % 5 == 0 && s.Rules.Count > 0) Rules();
                if (s.ProBalance && Autopilot.Current != null && !Autopilot.Plain) Balance(); else if (_demoted.Count > 0) ReleaseAll();
                if (_tick % 10 == 0) Idle();
                if (s.HoldTimerAlways) Native.HoldFastTimer(true);
            }
            catch { }
        }

        // ---- focus boost ----
        private static void Focus()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out int pid);
            if (pid == _focus.pid || pid <= 4) return;
            UnFocus();
            try
            {
                using var p = Process.GetProcessById(pid);
                if (Booster.Protected.Contains(p.ProcessName) || p.PriorityClass != ProcessPriorityClass.Normal || Autopilot.CurrentProcess?.Id == pid) return;
                p.PriorityClass = ProcessPriorityClass.AboveNormal;
                _focus = (pid, ProcessPriorityClass.Normal);
            }
            catch { }
        }
        private static void UnFocus()
        {
            if (_focus.pid == 0) return;
            try { using var p = Process.GetProcessById(_focus.pid); if (p.PriorityClass == ProcessPriorityClass.AboveNormal) p.PriorityClass = _focus.before; } catch { }
            _focus = (0, ProcessPriorityClass.Normal);
        }

        // ---- ProBalance ----
        private static void Balance()
        {
            int gamePid = Autopilot.CurrentProcess?.Id ?? -1, cores = Environment.ProcessorCount;
            var now = DateTime.Now;
            var seen = new HashSet<int>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    seen.Add(p.Id);
                    if (p.Id <= 4 || p.Id == gamePid || p.Id == Environment.ProcessId || Booster.Protected.Contains(p.ProcessName)) continue;
                    var cpu = p.TotalProcessorTime;
                    if (_last.TryGetValue(p.Id, out var prev))
                    {
                        double share = (cpu - prev.cpu).TotalMilliseconds / Math.Max(1, (now - prev.at).TotalMilliseconds) / cores * 100;
                        if (_demoted.TryGetValue(p.Id, out var d))
                        {
                            if (share < 3 && now - d.since > TimeSpan.FromSeconds(10)) { p.PriorityClass = d.before; _demoted.Remove(p.Id); Say($"{d.name} calmed down, back to {Pretty(d.before)}"); }
                        }
                        else if (share > 12 && p.PriorityClass is ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal)
                        {
                            _hot[p.Id] = _hot.GetValueOrDefault(p.Id) + 1;
                            if (_hot[p.Id] >= 3) // three seconds in a row, so a short spike doesn't count
                            {
                                var before = p.PriorityClass;
                                p.PriorityClass = ProcessPriorityClass.BelowNormal;
                                _demoted[p.Id] = (before, p.ProcessName, now);
                                Say($"{p.ProcessName} was taking {share:0}% of the CPU during your game, moved to below normal");
                            }
                        }
                        else _hot.Remove(p.Id);
                    }
                    _last[p.Id] = (cpu, now);
                }
                catch { }
                finally { p.Dispose(); }
            }
            foreach (int gone in _last.Keys.Where(k => !seen.Contains(k)).ToList()) { _last.Remove(gone); _hot.Remove(gone); _demoted.Remove(gone); }
        }

        public static void ReleaseAll()
        {
            foreach (var (pid, d) in _demoted.ToList())
                try { using var p = Process.GetProcessById(pid); p.PriorityClass = d.before; } catch { }
            if (_demoted.Count > 0) Say($"Game closed, {_demoted.Count} background program(s) back to normal");
            _demoted.Clear(); _hot.Clear();
        }

        // ---- rules ----
        public static ProcessPriorityClass ParsePriority(string s) => s switch { "Idle" => ProcessPriorityClass.Idle, "BelowNormal" => ProcessPriorityClass.BelowNormal, "AboveNormal" => ProcessPriorityClass.AboveNormal, "High" => ProcessPriorityClass.High, _ => ProcessPriorityClass.Normal };
        public static string Pretty(ProcessPriorityClass c) => c switch { ProcessPriorityClass.Idle => "low", ProcessPriorityClass.BelowNormal => "below normal", ProcessPriorityClass.AboveNormal => "above normal", ProcessPriorityClass.High => "high", ProcessPriorityClass.RealTime => "realtime", _ => "normal" };

        public static void ApplyRule(Process p, ProcessRule r)
        {
            var want = ParsePriority(r.Priority);
            if (p.PriorityClass != want) p.PriorityClass = want;
            if (Hw.Hybrid)
            {
                ulong mask = r.Cores == "Performance" ? Hw.PMask : r.Cores == "Efficiency" ? Hw.EMask : 0;
                if (mask != 0) p.ProcessorAffinity = (IntPtr)(long)mask;
            }
        }

        private static void Rules()
        {
            foreach (var r in Store.State.Rules.ToList())
                foreach (var p in Process.GetProcessesByName(r.Name))
                {
                    try { if (_ruled.Add(p.Id)) { ApplyRule(p, r); Say($"Rule applied to {r.Name}: {r.Priority}{(r.Cores == "All" ? "" : ", " + r.Cores.ToLower() + " cores")}"); } } catch { }
                    finally { p.Dispose(); }
                }
        }

        // ---- idle power ----
        private static void Idle()
        {
            var li = new LastInput { cbSize = (uint)Marshal.SizeOf<LastInput>() };
            if (!GetLastInputInfo(ref li)) return;
            double idleMin = unchecked((uint)Environment.TickCount - li.dwTime) / 60000.0;
            const string Saver = "a1841308-3541-4fab-bc81-f71556f20b4a";
            if (Store.State.IdlePowerSaver && Autopilot.Current == null && idleMin >= Store.State.IdleMinutes && _idlePlanBefore == null)
            {
                _idlePlanBefore = System.Text.RegularExpressions.Regex.Match(Native.PowerCfg("/getactivescheme"), "[0-9a-fA-F-]{36}").Value;
                Native.PowerCfg("/setactive " + Saver);
                Say($"Away for {Store.State.IdleMinutes} minutes, switched to power saver");
            }
            else if (_idlePlanBefore != null && (idleMin < 0.2 || Autopilot.Current != null))
            {
                if (_idlePlanBefore.Length > 0) Native.PowerCfg("/setactive " + _idlePlanBefore);
                _idlePlanBefore = null;
                Say("Welcome back, power plan restored");
            }
        }
    }

    public static class Memory
    {
        /// <summary>Asks every program that isn't the game or a protected one to hand back memory it isn't using right now.</summary>
        public static long TrimAll()
        {
            var before = new Hw.MemoryStatus(); Hw.GlobalMemoryStatusEx(before);
            foreach (var p in Process.GetProcesses())
            {
                try { if (p.Id > 4 && p.Id != Autopilot.CurrentProcess?.Id && !Booster.Protected.Contains(p.ProcessName)) Native.Trim(p); } catch { }
                finally { p.Dispose(); }
            }
            Thread.Sleep(300);
            var after = new Hw.MemoryStatus(); Hw.GlobalMemoryStatusEx(after);
            return (long)after.ullAvailPhys - (long)before.ullAvailPhys;
        }
    }

    public static class Elevation
    {
        public static void Restart()
        {
            try
            {
                Process.Start(new ProcessStartInfo(Environment.ProcessPath, $"--wait {Environment.ProcessId}") { UseShellExecute = true, Verb = "runas" });
                System.Windows.Application.Current.Dispatcher.BeginInvoke(() => ((App)System.Windows.Application.Current).Quit());
            }
            catch { /* the person said no to the Windows prompt */ }
        }

        /// <summary>A sign-in task that starts the booster with admin rights, so the autopilot can use every tweak without a prompt each time.</summary>
        public static string SetLogonTask(bool on)
        {
            string args = on
                ? $"/Create /F /TN \"Lucado Booster\" /SC ONLOGON /RL HIGHEST /TR \"\\\"{Environment.ProcessPath}\\\" --tray\""
                : "/Delete /F /TN \"Lucado Booster\"";
            try
            {
                using var p = Process.Start(new ProcessStartInfo("schtasks", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true });
                string err = p.StandardError.ReadToEnd(); p.WaitForExit(8000);
                return p.ExitCode == 0 ? null : err.Trim();
            }
            catch (Exception e) { return e.Message; }
        }

        public static bool HasLogonTask()
        {
            try { using var p = Process.Start(new ProcessStartInfo("schtasks", "/Query /TN \"Lucado Booster\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }); p.WaitForExit(5000); return p.ExitCode == 0; } catch { return false; }
        }
    }
}
