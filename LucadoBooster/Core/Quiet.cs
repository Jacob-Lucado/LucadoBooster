using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace LucadoBooster.Core
{
    /// <summary>Windows services that can sit out a gaming session. They're started again when the game closes, or on the next start after a crash.</summary>
    public static class Services
    {
        public static readonly (string id, string name, string why, bool start)[] All =
        {
            ("WSearch", "Windows Search indexing", "Reads through your files in the background so search is quick. Search still works while it's off, just slower.", true),
            ("SysMain", "SysMain (app preloading)", "Guesses what you'll open next and loads it into memory. That can mean disk and memory use mid-game.", true),
            ("DiagTrack", "Usage data uploads", "Sends diagnostic data to Microsoft.", true),
            ("DoSvc", "Delivery Optimization", "Shares Windows updates with other PCs, which can use your upload while you play.", true),
            ("MapsBroker", "Offline maps", "Keeps downloaded maps up to date.", true),
            ("WerSvc", "Error reporting", "Collects reports when a program crashes.", true),
            ("wuauserv", "Windows Update", "Stops downloads and installs from starting during a game. Updates carry on afterwards.", false),
            ("Spooler", "Printing", "Leave it on if you print while you play.", false),
            ("PhoneSvc", "Phone service", "Used by apps that make phone calls.", false),
        };

        private static string Sc(string args)
        {
            try { using var p = Process.Start(new ProcessStartInfo("sc.exe", args) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true }); string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(4000); return o; } catch { return ""; }
        }
        // the number is the same in every language: 4 is running
        public static bool Running(string id) => System.Text.RegularExpressions.Regex.IsMatch(Sc("query " + id), @":\s*4\s");

        /// <summary>Stops the chosen services that are running, and writes each one down first so it can always be started again.</summary>
        public static int Pause()
        {
            if (!Native.IsAdmin || !Store.State.PauseServices) return 0;
            int n = 0;
            foreach (string id in Store.State.PausedServices.Where(x => All.Any(a => a.id == x)).ToList())
            {
                if (!Running(id)) continue;
                Store.State.Journal.Add(new Change { Kind = "service", Target = id, Before = "running", After = "stopped", Label = $"{All.First(a => a.id == id).name} paused while playing" });
                Store.Save();
                Sc("stop " + id); n++;
            }
            return n;
        }

        public static void Start(string id) => Sc("start " + id);

        public static void Resume()
        {
            foreach (var c in Store.State.Journal.Where(c => c.Kind == "service" && !c.Reverted).ToList()) { Start(c.Target); c.Reverted = true; }
        }
    }

    /// <summary>Programs you picked to close before a game and open again after. They're asked to close, never forced, so nothing unsaved is lost.</summary>
    public static class Closer
    {
        private static readonly List<string> _reopen = new();

        public static int Close()
        {
            int n = 0; _reopen.Clear();
            foreach (string name in Store.State.CloseList.ToList())
            {
                if (Booster.Protected.Contains(name)) continue;
                bool noted = false;
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        string exe = Native.ProcessPath(p.Id);
                        if (p.MainWindowHandle == IntPtr.Zero || !p.CloseMainWindow()) continue;
                        n++; if (!noted && exe.Length > 0) { _reopen.Add(exe); noted = true; }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            return n;
        }

        public static void Reopen()
        {
            var list = _reopen.ToList(); _reopen.Clear();
            if (!Store.State.ReopenAfter) return;
            foreach (string exe in list)
            {
                if (Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(exe)).Length > 0) continue;
                // through Explorer, so a program doesn't come back with the booster's administrator rights
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exe}\"") { UseShellExecute = false }); } catch { }
            }
        }
    }

    /// <summary>
    /// Standby memory is a cache of files Windows thinks you'll want again. It's normally given up the moment a game asks, but some games
    /// stutter while that happens, so it can be cleared ahead of time when free memory runs low.
    /// </summary>
    public static class Standby
    {
        [DllImport("ntdll.dll")] private static extern int NtSetSystemInformation(int cls, ref int info, int len);
        [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int cls, [Out] UIntPtr[] info, int len, out int got);
        [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr t);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool LookupPrivilegeValue(string sys, string name, out long luid);
        [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct Priv { public int count; public long luid; public int attr; }
        [DllImport("advapi32.dll", SetLastError = true)] private static extern bool AdjustTokenPrivileges(IntPtr t, bool all, ref Priv p, int len, IntPtr prev, IntPtr ret);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        private static bool _allowed;

        private static bool Allow()
        {
            if (_allowed) return true;
            if (!Native.IsAdmin || !OpenProcessToken(Process.GetCurrentProcess().Handle, 0x28, out var t)) return false;
            try { if (!LookupPrivilegeValue(null, "SeProfileSingleProcessPrivilege", out long id)) return false; var p = new Priv { count = 1, luid = id, attr = 2 }; return _allowed = AdjustTokenPrivileges(t, false, ref p, 0, IntPtr.Zero, IntPtr.Zero) && Marshal.GetLastWin32Error() == 0; }
            finally { CloseHandle(t); }
        }

        /// <summary>Truly free memory and the standby cache, in MB. Null when Windows won't say (it needs administrator rights).</summary>
        public static (double free, double standby)? Read()
        {
            if (!Allow()) return null;
            var v = new UIntPtr[22];
            if (NtQuerySystemInformation(80, v, v.Length * UIntPtr.Size, out _) != 0) return null;
            double mb = Environment.SystemPageSize / 1048576.0;
            return (((double)v[0] + (double)v[1]) * mb, v.Skip(5).Take(8).Sum(x => (double)x) * mb);
        }

        /// <summary>Empties the standby cache. Returns how many MB that freed, or -1 when Windows said no.</summary>
        public static double Clear()
        {
            var before = Read(); if (before == null) return -1;
            int cmd = 4; if (NtSetSystemInformation(80, ref cmd, 4) != 0) return -1;
            var after = Read(); return after == null ? 0 : Math.Max(0, before.Value.standby - after.Value.standby);
        }

        private static DateTime _next = DateTime.MinValue;
        /// <summary>Called while a game runs. Clears the cache when free memory is under the limit and there's enough cache to be worth it.</summary>
        public static double Watch()
        {
            if (!Store.State.AutoStandby || DateTime.Now < _next) return 0;
            _next = DateTime.Now.AddSeconds(5);
            var m = Read();
            if (m == null || m.Value.free > Store.State.StandbyBelowMb || m.Value.standby < 1024) return 0;
            _next = DateTime.Now.AddMinutes(1);
            return Math.Max(0, Clear());
        }
    }

    /// <summary>One small ping a second to a server you choose, for the Network page and the overlay. Only runs while something is showing it.</summary>
    public static class LivePing
    {
        public static readonly Queue<double> Hist = new();   // milliseconds, 0 when nothing came back
        public static double Now, Loss, Jitter;
        private static DateTime _wanted = DateTime.MinValue;
        private static int _running;
        private static string _host = "";

        /// <summary>Call this whenever the number is on screen; it keeps going for five more seconds after the last call.</summary>
        public static void Want()
        {
            _wanted = DateTime.Now;
            if (Interlocked.Exchange(ref _running, 1) == 0) _ = Loop();
        }

        private static async Task Loop()
        {
            try
            {
                using var ping = new Ping();
                while (DateTime.Now - _wanted < TimeSpan.FromSeconds(5))
                {
                    string host = Store.State.PingHost;
                    if (host != _host) { _host = host; lock (Hist) Hist.Clear(); }
                    double ms = 0;
                    try { var r = await ping.SendPingAsync(host, 1000); if (r.Status == IPStatus.Success) ms = Math.Max(1, r.RoundtripTime); } catch { }
                    lock (Hist)
                    {
                        Hist.Enqueue(ms); while (Hist.Count > 180) Hist.Dequeue();
                        var good = Hist.Where(x => x > 0).ToList();
                        Now = ms; Loss = 100.0 * (Hist.Count - good.Count) / Hist.Count;
                        Jitter = good.Count < 2 ? 0 : good.Zip(good.Skip(1), (a, b) => Math.Abs(a - b)).Average();
                    }
                    await Task.Delay(1000);
                }
            }
            finally { Interlocked.Exchange(ref _running, 0); }
        }
    }
}
