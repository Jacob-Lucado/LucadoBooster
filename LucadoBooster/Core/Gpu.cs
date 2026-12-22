using System;
using System.Runtime.InteropServices;

namespace LucadoBooster.Core
{
    /// <summary>Temperature, power, fan, clock and video memory for NVIDIA cards, read from the library that comes with NVIDIA's own driver.</summary>
    public static class Gpu
    {
        [StructLayout(LayoutKind.Sequential)] private struct Mem { public ulong total, free, used; }
        [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr h);
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetTemperature(IntPtr h, int sensor, out uint c);
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetPowerUsage(IntPtr h, out uint mw);
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetFanSpeed(IntPtr h, out uint pct);
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetClockInfo(IntPtr h, int kind, out uint mhz);
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetMemoryInfo(IntPtr h, out Mem m);

        private static IntPtr _h;
        private static int _state; // 0 not tried, 1 ready, -1 no NVIDIA card or driver
        /// <summary>False on AMD and Intel cards: Windows has no built-in way to read their temperature.</summary>
        public static bool Has { get { if (_state == 0) Open(); return _state == 1; } }
        public static double Temp, Watts, Fan, Clock, VramUsedGb, VramTotalGb;

        private static void Open()
        {
            try { _state = nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out _h) == 0 ? 1 : -1; } catch { _state = -1; }
        }

        public static void Sample()
        {
            if (!Has) return;
            try
            {
                if (nvmlDeviceGetTemperature(_h, 0, out uint c) == 0) Temp = c;
                if (nvmlDeviceGetPowerUsage(_h, out uint mw) == 0) Watts = mw / 1000.0;
                if (nvmlDeviceGetFanSpeed(_h, out uint f) == 0) Fan = f;
                if (nvmlDeviceGetClockInfo(_h, 0, out uint mhz) == 0) Clock = mhz;
                if (nvmlDeviceGetMemoryInfo(_h, out var m) == 0) { VramUsedGb = m.used / 1073741824.0; VramTotalGb = m.total / 1073741824.0; }
            }
            catch { _state = -1; }
        }
    }
}
