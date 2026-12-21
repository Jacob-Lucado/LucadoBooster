using Microsoft.Win32;
using System;

namespace LucadoBooster.Core
{
    /// <summary>Starts Lucado Booster when you sign in to Windows (tucked in the tray), so the autopilot is always on.</summary>
    public static class WinStartup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "LucadoBooster";

        public static void Apply(bool on)
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(RunKey);
                if (on) k?.SetValue(Name, $"\"{Environment.ProcessPath}\" --tray");
                else k?.DeleteValue(Name, false);
            }
            catch { }
        }
    }
}
