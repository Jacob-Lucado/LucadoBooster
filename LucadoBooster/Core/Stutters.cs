using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace LucadoBooster.Core
{
    /// <summary>One hitch in a game and what was going on at that moment.</summary>
    public sealed class StutterNote
    {
        public int At { get; set; }              // seconds into the session
        public int Ms { get; set; }              // how long the picture stood still
        public string Who { get; set; } = "";    // the program that got busy, empty when none did
        public string Why { get; set; } = "";    // cpu, disk, loading, memory, game
    }

    /// <summary>
    /// Twice a second it notes what every program is doing. When a frame takes far longer than the ones around it, it looks up
    /// what got busy right then. That's a strong hint and not proof, so the wording everywhere is "was busy".
    /// </summary>
    public static class Stutters
    {
        public struct Use { public string Name; public double Cores; public double Mb; }
        public sealed class Slice { public DateTime From, To; public bool InFront; public double Ram, GameReadMb; public List<Use> Busy = new(); }

        private sealed class Row { public string Name; public long Cpu, Io, Read; }

        private static Timer _timer;
        private static readonly object Gate = new();
        private static readonly LinkedList<Slice> _slices = new();
        private static readonly List<(DateTime at, double ms)> _waiting = new();
        private static readonly Dictionary<string, double> _usual = new();   // each program's normal CPU use this session, in cores
        private static Dictionary<int, Row> _prev;
        private static DateTime _prevAt, _began;
        private static int _pid;
        public static List<StutterNote> Found { get; private set; } = new();

        [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int need);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);

        public static void Start(int pid)
        {
            Stop();
            lock (Gate) { _pid = pid; _slices.Clear(); _waiting.Clear(); _usual.Clear(); _prev = null; _began = DateTime.Now; Found = new(); }
            Frames.Hitch += OnHitch;
            _timer = new Timer(_ => Tick(), null, 0, 500);
        }

        public static void Stop()
        {
            Frames.Hitch -= OnHitch;
            _timer?.Dispose(); _timer = null;
        }

        private static void OnHitch(DateTime at, double ms) { lock (Gate) if (_waiting.Count < 200) _waiting.Add((at, ms)); }

        private static bool _busy;
        private static void Tick()
        {
            if (_busy) return; _busy = true;
            try
            {
                var now = DateTime.Now; var rows = Read(); if (rows == null) return;
                GetWindowThreadProcessId(GetForegroundWindow(), out int front);
                lock (Gate)
                {
                    if (_prev != null)
                    {
                        var s = Compare(_prev, rows, _prevAt, now, _pid); s.InFront = front == _pid; s.Ram = Live.Ram;
                        _slices.AddLast(s); while (_slices.Count > 40) _slices.RemoveFirst();
                    }
                    _prev = rows; _prevAt = now;
                    // Windows hands frame timings over a second or so late, so each hitch waits a little for the notes around it
                    foreach (var h in _waiting.Where(h => now - h.at > TimeSpan.FromSeconds(2.5)).ToList()) { _waiting.Remove(h); Note(h.at, h.ms); }
                    if (_slices.Count > 6) Learn(_usual, _slices.ElementAt(_slices.Count - 7));
                }
            }
            catch { }
            finally { _busy = false; }
        }

        private static void Note(DateTime at, double ms)
        {
            var around = _slices.Where(s => s.To >= at.AddMilliseconds(-ms - 300) && s.From <= at.AddMilliseconds(200)).ToList();
            // no notes, still loading in, or the player was in another window
            if (around.Count == 0 || at - _began < TimeSpan.FromSeconds(20) || around.Any(s => !s.InFront)) return;
            var (who, why) = Judge(around, _usual);
            int sec = (int)(at - _began).TotalSeconds;
            // a string of bad frames within two seconds is one stutter to the person playing
            var last = Found.Count > 0 ? Found[^1] : null;
            if (last != null && sec - last.At <= 2) { if (ms > last.Ms) { last.Ms = (int)ms; if (who.Length > 0) { last.Who = who; last.Why = why; } } return; }
            if (Found.Count < 300) Found.Add(new StutterNote { At = sec, Ms = (int)ms, Who = who, Why = why });
        }

        /// <summary>Who got busy during these half seconds, compared with what's normal for them.</summary>
        public static (string who, string why) Judge(List<Slice> around, Dictionary<string, double> usual)
        {
            string cpuWho = "", ioWho = ""; double cpuRise = 0, ioMost = 0;
            foreach (var s in around)
                foreach (var u in s.Busy)
                {
                    double rise = u.Cores - usual.GetValueOrDefault(u.Name);
                    if (u.Cores >= 0.6 && rise >= 0.4 && rise > cpuRise) { cpuRise = rise; cpuWho = u.Name; }
                    if (u.Mb >= 40 && u.Mb > ioMost) { ioMost = u.Mb; ioWho = u.Name; }
                }
            if (cpuWho.Length > 0) return (cpuWho, "cpu");
            if (ioWho.Length > 0) return (ioWho, "disk");
            if (around.Max(s => s.GameReadMb) >= 25) return ("", "loading");
            if (around.Max(s => s.Ram) >= 92) return ("", "memory");
            return ("", "game");
        }

        /// <summary>Slowly follows what each program normally uses.</summary>
        public static void Learn(Dictionary<string, double> usual, Slice s)
        {
            foreach (var n in usual.Keys.ToList()) if (!s.Busy.Any(u => u.Name == n)) usual[n] *= 0.97;
            foreach (var u in s.Busy) usual[u.Name] = usual.TryGetValue(u.Name, out double was) ? was * 0.97 + u.Cores * 0.03 : u.Cores * 0.3;
        }

        private static Slice Compare(Dictionary<int, Row> a, Dictionary<int, Row> b, DateTime from, DateTime to, int game)
        {
            var s = new Slice { From = from, To = to }; double ticks = Math.Max(1, (to - from).Ticks);
            var by = new Dictionary<string, Use>();
            foreach (var (pid, r) in b)
            {
                if (!a.TryGetValue(pid, out var was) || was.Name != r.Name) continue;
                double cores = (r.Cpu - was.Cpu) / ticks, mb = (r.Io - was.Io) / 1048576.0;
                if (pid == game) { s.GameReadMb = (r.Read - was.Read) / 1048576.0; continue; }
                if (pid == 0 || r.Name is "dwm" or "audiodg" or "csrss" || cores < 0.05 && mb < 5) continue;
                // a browser is twenty processes, but one program to the person using it
                by.TryGetValue(r.Name, out var u); by[r.Name] = new Use { Name = r.Name, Cores = u.Cores + cores, Mb = u.Mb + mb };
            }
            s.Busy = by.Values.ToList(); return s;
        }

        /// <summary>Asks Windows once for every program's CPU time and drive use. Much lighter than opening each one.</summary>
        private static int _size = 1 << 20;
        private static Dictionary<int, Row> Read()
        {
            for (int tries = 0; tries < 4; tries++)
            {
                IntPtr buf = Marshal.AllocHGlobal(_size);
                try
                {
                    int code = NtQuerySystemInformation(5, buf, _size, out int need);
                    if (code == unchecked((int)0xC0000004)) { _size = Math.Max(need, _size) + (256 << 10); continue; }
                    if (code != 0) return null;
                    var all = new Dictionary<int, Row>();
                    for (IntPtr p = buf; ;)
                    {
                        int len = (ushort)Marshal.ReadInt16(p, 56), pid = (int)Marshal.ReadInt64(p, 80); IntPtr text = Marshal.ReadIntPtr(p, 64);
                        string name = len > 0 && text != IntPtr.Zero ? Marshal.PtrToStringUni(text, len / 2) : pid == 0 ? "Idle" : "";
                        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
                        long read = Marshal.ReadInt64(p, 232), write = Marshal.ReadInt64(p, 240);
                        all[pid] = new Row { Name = name, Cpu = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48), Read = read, Io = read + write };
                        int next = Marshal.ReadInt32(p, 0); if (next == 0) break; p += next;
                    }
                    return all;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            return null;
        }

        // ---------- how it reads ----------
        private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
        {
            ["chrome"] = "Chrome", ["msedge"] = "Edge", ["msedgewebview2"] = "An app built on Edge", ["firefox"] = "Firefox", ["opera"] = "Opera", ["brave"] = "Brave", ["MsMpEng"] = "Windows Defender", ["SearchIndexer"] = "Windows Search", ["SearchHost"] = "Windows Search",
            ["TiWorker"] = "Windows Update", ["TrustedInstaller"] = "Windows Update", ["MoUsoCoreWorker"] = "Windows Update", ["wuauclt"] = "Windows Update", ["System"] = "Windows itself", ["svchost"] = "A Windows service", ["Registry"] = "Windows itself", ["Memory Compression"] = "Windows' memory compression",
            ["steam"] = "Steam", ["steamwebhelper"] = "Steam", ["steamservice"] = "Steam", ["EpicGamesLauncher"] = "Epic Games", ["EpicWebHelper"] = "Epic Games", ["obs64"] = "OBS", ["explorer"] = "File Explorer", ["CompatTelRunner"] = "Windows telemetry", ["LucadoBooster"] = "Lucado Booster"
        };
        public static string Pretty(string name) => Names.TryGetValue(name, out var n) ? n : name;
        public static string Text(StutterNote n) => n.Why switch
        {
            "cpu" => $"{Pretty(n.Who)} was busy", "disk" => $"{Pretty(n.Who)} was reading or writing a lot", "loading" => "the game was loading from the drive",
            "memory" => "memory was nearly full", _ => "nothing else was busy, so it was the game itself"
        };
        /// <summary>What to do about the usual suspects.</summary>
        public static string Advice(string who) => Pretty(who) switch
        {
            "Windows Defender" => "Defender was scanning. Adding your games folder to its exclusions stops it from checking game files while you play, but then it won't catch anything bad in there either.",
            "Windows Update" => "Windows was installing updates. Let it finish before you play, or set active hours in Windows Update.",
            "Windows Search" => "Windows was indexing files. Turn on “Pause Windows services” on the Autopilot page and it waits until you're done.",
            "Steam" or "Epic Games" => "The launcher was busy, usually downloading an update. Turn off downloads while playing in its settings.",
            "Windows itself" or "A Windows service" or "Windows' memory compression" => "This one belongs to Windows. If it keeps happening, check for driver updates and make sure memory isn't full.",
            "OBS" => "Recording or streaming costs a little. Using your graphics card's encoder (NVENC, AMF or QuickSync) takes the load off the CPU.",
            "Lucado Booster" => "That's this app. Please report it on the Help page, it should never get in the way.",
            _ => ""
        };
    }
}
