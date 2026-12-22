using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace LucadoBooster.Mac
{
    public sealed class Snapshot
    {
        public double Cpu;               // 0..100
        public long MemUsed, MemTotal;   // bytes
        public int MemFreePct = -1;      // macOS's own "memory free" figure
        public long DiskFree, DiskTotal;
        public int Battery = -1; public bool Charging;
        public List<(int pid, string name, double cpu, long mem)> Top = new();
    }

    public sealed class AppInfo { public string Name = ""; public bool Pick; }

    /// <summary>Reads the Mac: CPU, memory, disk, battery, busy processes, open apps.</summary>
    public static class MacSystem
    {
        [DllImport("/usr/lib/libSystem.dylib")] private static extern uint mach_host_self();
        [DllImport("/usr/lib/libSystem.dylib")] private static extern int host_statistics(uint host, int flavor, int[] info, ref uint count);

        private static readonly uint Host = OperatingSystem.IsMacOS() ? mach_host_self() : 0; // asked for once; every call would hold another reference
        private static long[] _lastTicks;

        /// <summary>CPU use since the last call, from the kernel's tick counters (like Activity Monitor).</summary>
        public static double CpuPercent()
        {
            try
            {
                var info = new int[4]; uint count = 4;
                if (host_statistics(Host, 3 /* HOST_CPU_LOAD_INFO */, info, ref count) != 0) return 0;
                long[] t = info.Select(i => (long)(uint)i).ToArray(); // user, system, idle, nice
                double pct = 0;
                if (_lastTicks != null)
                {
                    long busy = (t[0] - _lastTicks[0]) + (t[1] - _lastTicks[1]) + (t[3] - _lastTicks[3]);
                    long all = busy + (t[2] - _lastTicks[2]);
                    pct = all > 0 ? busy * 100.0 / all : 0;
                }
                _lastTicks = t;
                return Math.Clamp(pct, 0, 100);
            }
            catch { return 0; }
        }

        private static long _memTotal;
        public static async Task<Snapshot> ReadAsync()
        {
            var s = new Snapshot { Cpu = CpuPercent() };

            if (_memTotal == 0) long.TryParse(await Sh.RunAsync("/usr/sbin/sysctl", "-n", "hw.memsize"), out _memTotal);
            s.MemTotal = _memTotal;
            string vm = await Sh.RunAsync("/usr/bin/vm_stat");
            long page = Regex.Match(vm, @"page size of (\d+)") is { Success: true } pm ? long.Parse(pm.Groups[1].Value) : 16384;
            long Pages(string label) => Regex.Match(vm, label + @":\s+(\d+)") is { Success: true } m ? long.Parse(m.Groups[1].Value) : 0;
            // what Activity Monitor calls "Memory Used": app memory + wired + compressed
            long app = Pages("Anonymous pages") - Pages("Pages purgeable");
            if (app <= 0) app = Pages("Pages active");
            s.MemUsed = Math.Min(s.MemTotal, (app + Pages("Pages wired down") + Pages("Pages occupied by compressor")) * page);
            string mp = await Sh.RunAsync("/usr/bin/memory_pressure", "-Q");
            if (Regex.Match(mp, @"free percentage:\s*(\d+)%") is { Success: true } fm) s.MemFreePct = int.Parse(fm.Groups[1].Value);

            try { var d = new DriveInfo("/System/Volumes/Data"); if (!d.IsReady) d = new DriveInfo("/"); s.DiskFree = d.AvailableFreeSpace; s.DiskTotal = d.TotalSize; } catch { }

            string batt = await Sh.RunAsync("/usr/bin/pmset", "-g", "batt");
            if (Regex.Match(batt, @"(\d+)%;\s*(\w+)") is { Success: true } bm) { s.Battery = int.Parse(bm.Groups[1].Value); s.Charging = bm.Groups[2].Value is "charging" or "charged" || batt.Contains("AC Power"); }

            // busiest processes: pid, %cpu, memory (KB), name
            string ps = await Sh.RunAsync("/bin/ps", "-Aceo", "pid=,pcpu=,rss=,comm=", "-r");
            foreach (string line in ps.Split('\n').Take(8))
            {
                var m = Regex.Match(line.Trim(), @"^(\d+)\s+([\d.,]+)\s+(\d+)\s+(.+)$");
                if (!m.Success) continue;
                s.Top.Add((int.Parse(m.Groups[1].Value), m.Groups[4].Value, Num(m.Groups[2].Value), long.Parse(m.Groups[3].Value) * 1024));
            }
            return s;
        }

        public static async Task<(string chip, string model, string os, int cores, string gpu)> InfoAsync()
        {
            string chip = await Sh.RunAsync("/usr/sbin/sysctl", "-n", "machdep.cpu.brand_string");
            string model = await Sh.RunAsync("/usr/sbin/sysctl", "-n", "hw.model");
            string os = await Sh.RunAsync("/usr/bin/sw_vers", "-productVersion");
            int.TryParse(await Sh.RunAsync("/usr/sbin/sysctl", "-n", "hw.logicalcpu"), out int cores);
            string disp = await Sh.RunAsync("/usr/sbin/system_profiler", "SPDisplaysDataType");
            string gpu = Regex.Match(disp, @"Chipset Model:\s*(.+)") is { Success: true } g ? g.Groups[1].Value.Trim() : "";
            return (chip, model, "macOS " + os, cores, gpu);
        }

        public sealed record OpenApp(string Name, string Id);

        /// <summary>Apps with a window or Dock icon, with their ids (needs a one-time OK to let Lucado Booster ask System Events).</summary>
        public static async Task<List<OpenApp>> OpenAppsAsync()
        {
            string r = await Sh.RunAsync("/usr/bin/osascript",
                "-e", "set acc to \"\"", "-e", "tell application \"System Events\"",
                "-e", "repeat with p in (every application process whose background only is false)",
                "-e", "try", "-e", "set acc to acc & (displayed name of p) & tab & (bundle identifier of p) & linefeed", "-e", "end try",
                "-e", "end repeat", "-e", "end tell", "-e", "return acc");
            var skip = new HashSet<string> { "com.apple.finder", "com.lucado.booster", "com.lucado.streamify", "com.apple.dock", "com.apple.systemuiserver", "com.apple.loginwindow" };
            return r.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('\t')).Where(x => x.Length == 2 && x[1].Contains('.') && !skip.Contains(x[1].Trim()))
                .Select(x => new OpenApp(x[0].Trim(), x[1].Trim())).DistinctBy(x => x.Id).OrderBy(x => x.Name).ToList();
        }

        /// <summary>Asks an app to quit the normal way. By id, because the name of its process isn't always the name of the app.</summary>
        public static Task QuitAppAsync(string id) => Regex.IsMatch(id, @"^[\w.-]+$") ? Sh.OsaAsync($"tell application id \"{id}\" to quit") : Task.CompletedTask;

        public sealed record SteamGame(string Id, string Name, long Size);

        /// <summary>Steam games installed on this Mac, from the small files Steam keeps next to them (extra library folders included).</summary>
        public static List<SteamGame> SteamGames()
        {
            var games = new List<SteamGame>();
            try
            {
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Steam", "steamapps");
                var libs = new HashSet<string> { root };
                string vdf = Path.Combine(root, "libraryfolders.vdf");
                if (File.Exists(vdf)) foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")) libs.Add(Path.Combine(m.Groups[1].Value, "steamapps"));
                foreach (string lib in libs.Where(Directory.Exists))
                    foreach (string f in Directory.EnumerateFiles(lib, "appmanifest_*.acf"))
                    {
                        string t = File.ReadAllText(f);
                        string get(string k) => Regex.Match(t, "\"" + k + "\"\\s+\"([^\"]*)\"").Groups[1].Value;
                        if (get("name").Length > 0 && !get("name").Contains("Steamworks") && Regex.IsMatch(get("appid"), "^\\d+$")) { long.TryParse(get("SizeOnDisk"), out long size); games.Add(new SteamGame(get("appid"), get("name"), size)); }
                    }
            }
            catch { /* no Steam here */ }
            return games.DistinctBy(g => g.Id).OrderBy(g => g.Name).ToList();
        }

        private static double Num(string s) => double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
    }

    public static class Sh
    {
        public static async Task<string> RunAsync(string file, params string[] args)
        {
            try
            {
                var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                foreach (string a in args) psi.ArgumentList.Add(a);
                using var p = Process.Start(psi);
                if (p == null) return "";
                var read = p.StandardOutput.ReadToEndAsync();
                _ = p.StandardError.ReadToEndAsync();
                if (await Task.WhenAny(read, Task.Delay(20000)) != read) { try { p.Kill(); } catch { } return ""; }
                await p.WaitForExitAsync();
                return (await read).Trim();
            }
            catch { return ""; }
        }

        public static Task<string> OsaAsync(string script) => RunAsync("/usr/bin/osascript", "-e", script);

        /// <summary>Runs a shell command as admin. macOS shows its own password box; returns false if cancelled.</summary>
        public static async Task<bool> AdminAsync(string command)
        {
            string esc = command.Replace("\\", "\\\\").Replace("\"", "\\\"");
            var psi = new ProcessStartInfo("/usr/bin/osascript") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            psi.ArgumentList.Add("-e"); psi.ArgumentList.Add($"do shell script \"{esc}\" with administrator privileges");
            try
            {
                using var p = Process.Start(psi);
                if (p == null) return false;
                _ = p.StandardOutput.ReadToEndAsync(); _ = p.StandardError.ReadToEndAsync();
                await p.WaitForExitAsync();
                return p.ExitCode == 0;
            }
            catch { return false; }
        }

        public static void Open(string url)
        {
            try { Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { url }, UseShellExecute = false }); } catch { }
        }
    }
}
