using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LucadoBooster.Core
{
    public sealed class Game
    {
        public string Name { get; set; } = "";
        public string Folder { get; set; } = "";
        public string Exe { get; set; } = "";
        public string Source { get; set; } = "";
    }

    /// <summary>
    /// Finds installed games by reading the launchers' own files: Steam's library folders and app manifests,
    /// Epic's manifests and GOG's registry entries. Nothing is guessed from the whole disk.
    /// </summary>
    public static class Games
    {
        private static readonly string[] NotTheGame = { "unins", "crash", "setup", "redist", "vcredist", "dxsetup", "dotnet", "report", "helper", "prereq", "install", "easyanticheat", "battleye", "updater", "cefprocess", "webhelper" };

        public static List<Game> Scan()
        {
            var all = new List<Game>();
            try { all.AddRange(Steam()); } catch { }
            try { all.AddRange(Epic()); } catch { }
            try { all.AddRange(Gog()); } catch { }
            foreach (string exe in Store.State.Extra)
                if (File.Exists(exe)) all.Add(new Game { Name = Path.GetFileNameWithoutExtension(exe), Exe = exe, Folder = Path.GetDirectoryName(exe), Source = "Added by you" });
            return all.Where(g => Directory.Exists(g.Folder)).GroupBy(g => g.Folder.TrimEnd('\\'), StringComparer.OrdinalIgnoreCase).Select(x => x.First())
                      .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static IEnumerable<Game> Steam()
        {
            string root = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (string.IsNullOrEmpty(root)) yield break;
            root = root.Replace('/', '\\');
            var libs = new List<string> { root };
            string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    libs.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
            foreach (string lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string apps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(apps)) continue;
                foreach (string acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                {
                    string text = File.ReadAllText(acf);
                    string name = Field(text, "name"), dir = Field(text, "installdir");
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(dir)) continue;
                    if (Regex.IsMatch(name, "Steamworks|Redistributable|Proton|Steam Linux Runtime|SteamVR", RegexOptions.IgnoreCase)) continue;
                    string folder = Path.Combine(apps, "common", dir);
                    yield return new Game { Name = name, Folder = folder, Exe = BestExe(folder), Source = "Steam" };
                }
            }
        }

        private static IEnumerable<Game> Epic()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (!Directory.Exists(dir)) yield break;
            foreach (string item in Directory.EnumerateFiles(dir, "*.item"))
            {
                Game g = null;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(item));
                    var r = doc.RootElement;
                    string name = r.TryGetProperty("DisplayName", out var n) ? n.GetString() : null;
                    string folder = r.TryGetProperty("InstallLocation", out var l) ? l.GetString() : null;
                    string exe = r.TryGetProperty("LaunchExecutable", out var e) ? e.GetString() : null;
                    if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(folder))
                        g = new Game { Name = name, Folder = folder, Exe = string.IsNullOrEmpty(exe) ? BestExe(folder) : Path.Combine(folder, exe), Source = "Epic" };
                }
                catch { }
                if (g != null) yield return g;
            }
        }

        private static IEnumerable<Game> Gog()
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
            if (key == null) yield break;
            foreach (string id in key.GetSubKeyNames())
            {
                using var k = key.OpenSubKey(id);
                string name = k?.GetValue("gameName") as string, folder = k?.GetValue("path") as string, exe = k?.GetValue("exe") as string;
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(folder))
                    yield return new Game { Name = name, Folder = folder, Exe = string.IsNullOrEmpty(exe) ? BestExe(folder) : exe, Source = "GOG" };
            }
        }

        private static string Field(string acf, string key)
            => Regex.Match(acf, "\"" + key + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase).Groups[1].Value;

        /// <summary>The biggest exe near the top of the folder that isn't an installer or a crash reporter. Usually the game.</summary>
        private static string BestExe(string folder)
        {
            try
            {
                return Directory.EnumerateFiles(folder, "*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
                    .Where(f => !NotTheGame.Any(x => Path.GetFileName(f).Contains(x, StringComparison.OrdinalIgnoreCase)))
                    .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault() ?? "";
            }
            catch { return ""; }
        }

        /// <summary>The game a running exe belongs to: anything started from inside a game's folder counts.</summary>
        public static Game Owner(IEnumerable<Game> games, string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return null;
            return games.FirstOrDefault(g => exePath.StartsWith(g.Folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)
                && !NotTheGame.Any(x => Path.GetFileName(exePath).Contains(x, StringComparison.OrdinalIgnoreCase)));
        }
    }
}
