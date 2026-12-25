using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace LucadoBooster.Core
{
    /// <summary>What this PC is made of. Read once at start (and again on "Re-read the machine"), never changed.</summary>
    public static class Hw
    {
        public static string Cpu = "Unknown CPU", Gpu = "No display adapter reported", GpuDriver = "", GpuVendor = "", Memory = "", Display = "", SystemDisk = "", Windows = "", Board = "";
        public static int Logical = Environment.ProcessorCount, Physical, PCores, ECores, RefreshNow, RefreshMax, Width, Height;
        public static long RamBytes;
        public static ulong PMask, EMask;
        public static bool Hybrid, IsLaptop, HasBattery;
        public static int MemorySticks, MemorySpeed;

        public static void Read()
        {
            try { Cpu = (Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string ?? Cpu).Trim(); } catch { }
            try { Cores(); } catch { Physical = Logical; }
            try { Graphics(); } catch { }
            try { Ram(); } catch { }
            try { Screen(); } catch { }
            try
            {
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
                SystemDisk = $"{Size(d.AvailableFreeSpace)} free of {Size(d.TotalSize)}";
            }
            catch { }
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                string name = k?.GetValue("ProductName") as string ?? "Windows", build = k?.GetValue("CurrentBuildNumber") as string ?? "", ubr = k?.GetValue("UBR")?.ToString() ?? "";
                if (int.TryParse(build, out int b) && b >= 22000) name = name.Replace("Windows 10", "Windows 11"); // Windows 11 still calls itself 10 here
                Windows = $"{name} {k?.GetValue("DisplayVersion")} ({build}.{ubr})".Replace("  ", " ");
            }
            catch { }
            try { HasBattery = SystemInformation.PowerStatus; IsLaptop = HasBattery; } catch { }
        }

        public static string Size(long bytes) => bytes >= 1L << 40 ? $"{bytes / (double)(1L << 40):0.0} TB" : bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0} GB" : $"{bytes / (double)(1L << 20):0} MB";

        // ---- cores: physical count and, on hybrid chips, which ones are performance cores ----
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetLogicalProcessorInformationEx(int relation, IntPtr buffer, ref uint length);
        private static void Cores()
        {
            uint len = 0;
            GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref len);
            IntPtr buf = Marshal.AllocHGlobal((int)len);
            try
            {
                if (!GetLogicalProcessorInformationEx(0, buf, ref len)) return;
                var cores = new List<(byte cls, ulong mask)>();
                for (long off = 0; off < len;)
                {
                    IntPtr p = buf + (int)off;
                    int size = Marshal.ReadInt32(p, 4);
                    byte cls = Marshal.ReadByte(p, 9);
                    ulong mask = (ulong)Marshal.ReadInt64(p, 32);
                    cores.Add((cls, mask));
                    off += size;
                }
                Physical = cores.Count;
                byte top = cores.Max(c => c.cls), low = cores.Min(c => c.cls);
                Hybrid = top != low;
                foreach (var c in cores) { if (c.cls == top) { PMask |= c.mask; PCores++; } else { EMask |= c.mask; ECores++; } }
                if (!Hybrid) { ECores = 0; EMask = 0; }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private static void Graphics()
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls == null) return;
            var found = new List<(string name, string ver, long mem)>();
            foreach (string sub in cls.GetSubKeyNames().Where(n => n.Length == 4))
            {
                try
                {
                    using var k = cls.OpenSubKey(sub);
                    string name = k?.GetValue("DriverDesc") as string;
                    if (string.IsNullOrEmpty(name) || name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase) || name.Contains("Virtual", StringComparison.OrdinalIgnoreCase)) continue;
                    long mem = k.GetValue("HardwareInformation.qwMemorySize") is long l ? l : k.GetValue("HardwareInformation.MemorySize") is int i ? (uint)i : 0;
                    found.Add((name, k.GetValue("DriverVersion") as string ?? "", mem));
                }
                catch { }
            }
            if (found.Count == 0) return;
            var best = found.OrderByDescending(f => f.mem).First(); // the card with the most memory is the one games use
            Gpu = best.name; GpuDriver = best.ver;
            GpuVendor = best.name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? "NVIDIA" : best.name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || best.name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? "AMD" : best.name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel" : "";
            if (best.mem > 0) Gpu += $" ({Size(best.mem)})";
        }

        private static void Ram()
        {
            var m = new MemoryStatus(); GlobalMemoryStatusEx(m); RamBytes = (long)m.ullTotalPhys;
            string type = ""; MemorySticks = MemorySpeed = 0; // counted again each time
            try
            {
                using var q = new ManagementObjectSearcher("SELECT SMBIOSMemoryType, ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory");
                foreach (ManagementObject o in q.Get())
                {
                    MemorySticks++;
                    int t = Convert.ToInt32(o["SMBIOSMemoryType"] ?? 0);
                    type = t switch { 20 => "DDR", 21 => "DDR2", 24 => "DDR3", 26 => "DDR4", 27 => "LPDDR", 28 => "LPDDR2", 29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5", _ => type };
                    MemorySpeed = Math.Max(MemorySpeed, Convert.ToInt32(o["ConfiguredClockSpeed"] ?? o["Speed"] ?? 0));
                }
            }
            catch { }
            Memory = $"{RamBytes / (double)(1L << 30):0.0} GB {type}".Trim() + (MemorySpeed > 0 ? $" {MemorySpeed} MT/s" : "") + (MemorySticks >= 2 ? " dual channel" : MemorySticks == 1 ? " single stick" : "");
        }

        // ---- the main screen: resolution, the refresh rate it runs at, and the best one it could run at ----
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
            public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplaySettings(string device, int mode, ref DevMode dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettings(ref DevMode dm, int flags);
        public static void Screen()
        {
            var cur = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
            if (!EnumDisplaySettings(null, -1, ref cur)) return;
            Width = cur.dmPelsWidth; Height = cur.dmPelsHeight; RefreshNow = cur.dmDisplayFrequency; RefreshMax = RefreshNow;
            var dm = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
            for (int i = 0; EnumDisplaySettings(null, i, ref dm); i++)
                if (dm.dmPelsWidth == Width && dm.dmPelsHeight == Height) RefreshMax = Math.Max(RefreshMax, dm.dmDisplayFrequency);
            Display = $"{Width}×{Height} at {RefreshNow} Hz" + (RefreshMax > RefreshNow ? $" (can do {RefreshMax} Hz)" : "");
        }

        /// <summary>Switches the main screen to its fastest refresh rate at the current resolution. Returns true if Windows took it.</summary>
        public static bool SetMaxRefresh()
        {
            var dm = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
            if (!EnumDisplaySettings(null, -1, ref dm) || RefreshMax <= dm.dmDisplayFrequency) return false;
            dm.dmDisplayFrequency = RefreshMax; dm.dmFields = 0x400000; // DM_DISPLAYFREQUENCY
            bool ok = ChangeDisplaySettings(ref dm, 1 /* CDS_UPDATEREGISTRY */) == 0;
            Screen();
            return ok;
        }

        [StructLayout(LayoutKind.Sequential)]
        public class MemoryStatus
        {
            public uint dwLength = (uint)Marshal.SizeOf<MemoryStatus>(); public uint dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus m);
    }

    internal static class SystemInformation
    {
        [StructLayout(LayoutKind.Sequential)] private struct Sps { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, Reserved; public int Life, Full; }
        [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out Sps s);
        public static bool PowerStatus => GetSystemPowerStatus(out var s) && s.BatteryFlag != 128 && s.BatteryFlag != 255;
        public static bool OnBattery => GetSystemPowerStatus(out var s) && s.ACLineStatus == 0;
        public static int BatteryPercent => GetSystemPowerStatus(out var s) ? s.BatteryLifePercent : 255;
    }

    /// <summary>
    /// Live numbers, sampled every second: CPU load, the real clock speed, RAM, GPU load, disk activity and how many
    /// processes are running. Keeps the last few minutes for the charts.
    /// </summary>
    public static class Live
    {
        public const int Keep = 180;
        public static readonly Queue<double> CpuHist = new(), ClockHist = new(), GpuHist = new(), RamHist = new();
        public static double Cpu, Gpu, Ram, Disk, ClockMhz, MaxMhz, RamUsedGb, RamTotalGb, Procs;
        private static long _idle, _kernel, _user;
        private static PerformanceCounter _perf, _disk;
        private static PerformanceCounterCategory _gpuCat;
        private static DateTime _gpuNext;
        private static readonly List<PerformanceCounter> GpuCounters = new();

        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [StructLayout(LayoutKind.Sequential)] private struct Ppi { public uint Number, MaxMhz, CurrentMhz, MhzLimit, MaxIdleState, CurrentIdleState; }
        [DllImport("powrprof.dll")] private static extern uint CallNtPowerInformation(int level, IntPtr inBuf, uint inLen, [Out] Ppi[] outBuf, uint outLen);

        public static void Start()
        {
            try { _perf = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total"); _perf.NextValue(); } catch { _perf = null; }
            try { _disk = new PerformanceCounter("PhysicalDisk", "% Idle Time", "_Total"); _disk.NextValue(); } catch { _disk = null; }
            try { _gpuCat = new PerformanceCounterCategory("GPU Engine"); } catch { _gpuCat = null; }
            try
            {
                var p = new Ppi[Environment.ProcessorCount];
                if (CallNtPowerInformation(11, IntPtr.Zero, 0, p, (uint)(Marshal.SizeOf<Ppi>() * p.Length)) == 0) MaxMhz = p[0].MaxMhz;
            }
            catch { }
        }

        public static void Sample()
        {
            if (GetSystemTimes(out long i, out long k, out long u))
            {
                long di = i - _idle, dt = (k - _kernel) + (u - _user);
                if (_kernel != 0 && dt > 0) Cpu = Math.Clamp(100.0 * (dt - di) / dt, 0, 100);
                _idle = i; _kernel = k; _user = u;
            }
            var m = new Hw.MemoryStatus(); Hw.GlobalMemoryStatusEx(m);
            Ram = m.dwMemoryLoad; RamTotalGb = m.ullTotalPhys / 1073741824.0; RamUsedGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
            // "% Processor Performance" is the real clock as a share of the rated one, so turbo shows up (the plain API often reports base clock forever)
            try { ClockMhz = _perf != null && MaxMhz > 0 ? MaxMhz * _perf.NextValue() / 100.0 : MaxMhz; } catch { ClockMhz = MaxMhz; }
            try { Disk = _disk != null ? Math.Clamp(100 - _disk.NextValue(), 0, 100) : 0; } catch { Disk = 0; }
            try { Gpu = GpuLoad(); } catch { Gpu = 0; }
            Core.Gpu.Sample();
            try { Procs = Process.GetProcesses().Length; } catch { }
            Push(CpuHist, Cpu); Push(ClockHist, ClockMhz); Push(GpuHist, Gpu); Push(RamHist, Ram);
        }

        private static double GpuLoad()
        {
            if (_gpuCat == null) return 0;
            if (DateTime.Now > _gpuNext) // GPU engines come and go with apps, so the list is refreshed every half minute
            {
                foreach (var c in GpuCounters) c.Dispose();
                GpuCounters.Clear();
                foreach (string n in _gpuCat.GetInstanceNames().Where(n => n.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase)))
                    try { var c = new PerformanceCounter("GPU Engine", "Utilization Percentage", n); c.NextValue(); GpuCounters.Add(c); } catch { }
                _gpuNext = DateTime.Now.AddSeconds(30);
            }
            double sum = 0;
            foreach (var c in GpuCounters) try { sum += c.NextValue(); } catch { }
            return Math.Clamp(sum, 0, 100);
        }

        private static void Push(Queue<double> q, double v) { q.Enqueue(v); while (q.Count > Keep) q.Dequeue(); }
    }
}
