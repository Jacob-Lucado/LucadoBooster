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
        /// <summary>How the launcher itself starts it. Many games refuse to run from their exe alone.</summary>
        public string Launch { get; set; } = "";
        /// <summary>The cover its launcher already keeps on this PC.</summary>
        public string Cover { get; set; } = "";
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
            try { all.AddRange(Xbox()); } catch { }
            try { all.AddRange(Riot()); } catch { }
            try { all.AddRange(Ubisoft()); } catch { }
            try { all.AddRange(Installed()); } catch { }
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
                    yield return new Game { Name = name, Folder = folder, Exe = BestExe(folder), Source = "Steam", Launch = Regex.IsMatch(Field(text, "appid"), "^\\d+$") ? "steam://rungameid/" + Field(text, "appid") : "", Cover = SteamCover(root, Field(text, "appid")) };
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
                        g = new Game { Name = name, Folder = folder, Exe = string.IsNullOrEmpty(exe) ? BestExe(folder) : Path.Combine(folder, exe), Source = "Epic", Launch = r.TryGetProperty("AppName", out var a) && Regex.IsMatch(a.GetString() ?? "", "^[\\w.-]+$") ? $"com.epicgames.launcher://apps/{a.GetString()}?action=launch&silent=true" : "" };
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

        /// <summary>Xbox app / Game Pass games install to an XboxGames folder on any drive, one folder per game with the exe under Content.</summary>
        private static IEnumerable<Game> Xbox()
        {
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                string root = Path.Combine(d.RootDirectory.FullName, "XboxGames");
                if (!Directory.Exists(root)) continue;
                foreach (string g in Directory.GetDirectories(root))
                {
                    string content = Path.Combine(g, "Content");
                    string folder = Directory.Exists(content) ? content : g;
                    yield return new Game { Name = Path.GetFileName(g), Folder = folder, Exe = BestExe(folder), Source = "Xbox" };
                }
            }
        }

        /// <summary>Riot's launcher keeps a settings file per installed game (League, VALORANT, Legends of Runeterra).</summary>
        private static IEnumerable<Game> Riot()
        {
            string meta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games", "Metadata");
            if (!Directory.Exists(meta)) yield break;
            foreach (string f in Directory.EnumerateFiles(meta, "*.product_settings.yaml", SearchOption.AllDirectories))
            {
                string text; try { text = File.ReadAllText(f); } catch { continue; }
                string folder = Regex.Match(text, "product_install_full_path:\\s*\"?([^\"\\r\\n]+)").Groups[1].Value.Trim().Replace('/', '\\');
                if (string.IsNullOrEmpty(folder) || f.Contains("riot_client", StringComparison.OrdinalIgnoreCase)) continue;
                string name = Path.GetFileName(folder.TrimEnd('\\'));
                yield return new Game { Name = name, Folder = folder, Exe = BestExe(folder), Source = "Riot" };
            }
        }

        private static IEnumerable<Game> Ubisoft()
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
            if (key == null) yield break;
            foreach (string id in key.GetSubKeyNames())
            {
                using var k = key.OpenSubKey(id);
                string folder = (k?.GetValue("InstallDir") as string)?.Replace('/', '\\');
                if (!string.IsNullOrEmpty(folder)) yield return new Game { Name = Path.GetFileName(folder.TrimEnd('\\')), Folder = folder, Exe = BestExe(folder), Source = "Ubisoft" };
            }
        }

        /// <summary>Battle.net, EA, Rockstar and friends register their games with Windows like any program; this reads those entries.</summary>
        private static IEnumerable<Game> Installed()
        {
            var publishers = new (string match, string source)[] { ("Blizzard", "Battle.net"), ("Electronic Arts", "EA"), ("Rockstar Games", "Rockstar"), ("Bethesda", "Bethesda"), ("Activision", "Battle.net"), ("Riot Games", "Riot"), ("miHoYo", "HoYoverse"), ("COGNOSPHERE", "HoYoverse") };
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                foreach (string path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    using var root = hive.OpenSubKey(path);
                    if (root == null) continue;
                    foreach (string id in root.GetSubKeyNames())
                    {
                        Game g = null;
                        try
                        {
                            using var k = root.OpenSubKey(id);
                            string pub = k?.GetValue("Publisher") as string ?? "", name = k?.GetValue("DisplayName") as string ?? "", folder = (k?.GetValue("InstallLocation") as string ?? "").Trim('"');
                            var hit = publishers.FirstOrDefault(x => pub.Contains(x.match, StringComparison.OrdinalIgnoreCase));
                            if (hit.match != null && name.Length > 0 && Directory.Exists(folder) && !Regex.IsMatch(name, "launcher|\\bEA app\\b|battle\\.net$|social club|redistributable|anti-?cheat|uninstall", RegexOptions.IgnoreCase))
                                g = new Game { Name = name, Folder = folder, Exe = BestExe(folder), Source = hit.source };
                        }
                        catch { }
                        if (g != null) yield return g;
                    }
                }
        }

        private static string SteamCover(string root, string id)
        {
            try
            {
                if (id.Length == 0) return "";
                string cache = Path.Combine(root, "appcache", "librarycache"), flat = Path.Combine(cache, id + "_library_600x900.jpg"), dir = Path.Combine(cache, id);
                if (File.Exists(flat)) return flat;
                // newer Steam keeps a folder per game, sometimes with one more folder inside
                return Directory.Exists(dir) ? new[] { "library_600x900.jpg", "library_capsule.jpg" }.SelectMany(n => Directory.EnumerateFiles(dir, n, SearchOption.AllDirectories)).FirstOrDefault() ?? "" : "";
            }
            catch { return ""; }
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
