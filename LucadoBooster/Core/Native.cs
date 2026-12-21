using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace LucadoBooster.Core
{
    /// <summary>The few Windows calls the booster needs. All of them are documented, user-mode and undoable.</summary>
    public static class Native
    {
        [DllImport("ntdll.dll")] private static extern int NtSetTimerResolution(uint desired, bool set, out uint current);
        [DllImport("ntdll.dll")] private static extern int NtQueryTimerResolution(out uint min, out uint max, out uint current);
        [DllImport("psapi.dll")] private static extern bool EmptyWorkingSet(IntPtr process);

        public static bool IsAdmin
        {
            get { try { using var id = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; } }
        }

        /// <summary>Asks Windows for a 0.5 ms timer while a game runs. Windows drops it again by itself when this app lets go or exits.</summary>
        public static bool HoldFastTimer(bool on)
        {
            try { return NtSetTimerResolution(5000, on, out _) == 0; } catch { return false; }
        }

        public static double CurrentTimerMs()
        {
            try { NtQueryTimerResolution(out _, out _, out uint cur); return cur / 10000.0; } catch { return 0; }
        }

        /// <summary>Asks a process to give back memory it isn't using (it pages back in if it needs it).</summary>
        public static void Trim(Process p)
        {
            try { EmptyWorkingSet(p.Handle); } catch { /* protected or gone */ }
        }

        /// <summary>Runs powercfg and returns what it printed.</summary>
        public static string PowerCfg(string args)
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo("powercfg", args) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true });
                string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000); return o;
            }
            catch { return ""; }
        }
    }
}
