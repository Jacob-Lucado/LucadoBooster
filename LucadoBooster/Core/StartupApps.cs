using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LucadoBooster.Core
{
    public sealed class StartupItem { public string Name = "", Command = "", Where = "", Publisher = ""; public bool Enabled = true; public bool NeedsAdmin => Where is "HKLM" or "CommonFolder"; }

    /// <summary>
    /// Programs that start with Windows. Switching one off moves its entry somewhere safe (the Run value is saved in the
    /// booster's own data, a shortcut is renamed), so switching it back on restores it exactly. Nothing is uninstalled.
    /// </summary>
    public static class StartupApps
    {
        private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private static string UserFolder => Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        private static string CommonFolder => Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);

        public static List<StartupItem> List()
        {
            var l = new List<StartupItem>();
            void FromKey(RegistryKey hive, string where)
            {
                try { using var k = hive.OpenSubKey(Run); foreach (string n in k?.GetValueNames() ?? Array.Empty<string>()) if (n.Length > 0) l.Add(new StartupItem { Name = n, Command = k.GetValue(n)?.ToString() ?? "", Where = where }); } catch { }
            }
            FromKey(Registry.CurrentUser, "HKCU"); FromKey(Registry.LocalMachine, "HKLM");
            foreach (var (dir, where) in new[] { (UserFolder, "Folder"), (CommonFolder, "CommonFolder") })
                try
                {
                    foreach (string f in Directory.GetFiles(dir).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                        l.Add(new StartupItem { Name = Path.GetFileNameWithoutExtension(f.Replace(".lucado-off", "")), Command = f, Where = where, Enabled = !f.EndsWith(".lucado-off") });
                }
                catch { }
            foreach (var off in Store.State.StartupOff) l.Add(new StartupItem { Name = off.Name, Command = off.Command, Where = off.Where, Enabled = false });
            return l.Where(i => !i.Name.Equals("LucadoBooster", StringComparison.OrdinalIgnoreCase)).OrderBy(i => !i.Enabled).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string Set(StartupItem i, bool on)
        {
            if (i.NeedsAdmin && !Native.IsAdmin) return "This one starts for every user on the PC, so changing it needs administrator rights.";
            try
            {
                if (i.Where is "Folder" or "CommonFolder")
                {
                    string target = on ? i.Command.Replace(".lucado-off", "") : i.Command + ".lucado-off";
                    if (!on && i.Command.EndsWith(".lucado-off")) return null;
                    File.Move(i.Command, target);
                    return null;
                }
                var hive = i.Where == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;
                if (on)
                {
                    var saved = Store.State.StartupOff.FirstOrDefault(s => s.Name == i.Name && s.Where == i.Where);
                    using var k = hive.CreateSubKey(Run, true); k.SetValue(i.Name, saved?.Command ?? i.Command);
                    if (saved != null) Store.State.StartupOff.Remove(saved);
                }
                else
                {
                    Store.State.StartupOff.Add(new StartupEntry { Name = i.Name, Where = i.Where, Command = i.Command });
                    Store.Save(); // saved before the value goes, so it can always come back
                    using var k = hive.OpenSubKey(Run, true); k?.DeleteValue(i.Name, false);
                }
                Store.Save();
                return null;
            }
            catch (Exception e) { return e.Message; }
        }
    }
}
