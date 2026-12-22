using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace LucadoBooster.Mac
{
    public sealed class CleanSpot
    {
        public string Name = "", Desc = "";
        public string[] Paths = Array.Empty<string>();
        public bool OnByDefault = true;
        public long Size;
        public int Files;
    }

    /// <summary>Junk that's safe to clear on a Mac: app caches, logs, crash reports, old Xcode builds.</summary>
    public static class Cleaner
    {
        private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        private static string H(string p) => Path.Combine(Home, p);

        public static List<CleanSpot> Spots() =>
        [
            new() { Name = "App caches", Desc = "Files apps keep to load faster. They build back up as needed.", Paths = [H("Library/Caches")] },
            new() { Name = "Logs", Desc = "Old app logs.", Paths = [H("Library/Logs")] },
            new() { Name = "Crash reporter files", Desc = "Leftovers from apps that crashed (crash reports themselves are in Logs).", Paths = [H("Library/Application Support/CrashReporter")] },
            new() { Name = "Steam shader and web caches", Desc = "Steam rebuilds these when a game needs them.", Paths = [H("Library/Application Support/Steam/appcache/httpcache"), H("Library/Application Support/Steam/config/htmlcache"), H("Library/Application Support/Steam/steamapps/shadercache")] },
            new() { Name = "Xcode leftovers", Desc = "Old build files and simulator caches, if you use Xcode.", Paths = [H("Library/Developer/Xcode/DerivedData"), H("Library/Developer/CoreSimulator/Caches")] },
            new() { Name = "Old downloads (installers)", Desc = ".dmg and .pkg installers in Downloads older than 30 days.", Paths = [H("Downloads")], OnByDefault = false },
        ];

        private static bool IsOldInstaller(FileInfo f) =>
            (f.Extension.Equals(".dmg", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".pkg", StringComparison.OrdinalIgnoreCase)) && f.LastWriteTime < DateTime.Now.AddDays(-30);

        private static IEnumerable<FileInfo> Files(CleanSpot s, string root)
        {
            if (!Directory.Exists(root)) yield break;
            bool downloads = root.EndsWith("Downloads", StringComparison.Ordinal);
            var opts = new EnumerationOptions { RecurseSubdirectories = !downloads, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            IEnumerable<FileInfo> all;
            try { all = new DirectoryInfo(root).EnumerateFiles("*", opts); } catch { yield break; }
            foreach (var f in all) if (!downloads || IsOldInstaller(f)) yield return f;
        }

        public static Task ScanAsync(IEnumerable<CleanSpot> spots) => Task.Run(() =>
        {
            foreach (var s in spots)
            {
                long size = 0; int n = 0;
                foreach (string root in s.Paths) foreach (var f in Files(s, root)) { try { size += f.Length; n++; } catch { } }
                s.Size = size; s.Files = n;
            }
        });

        /// <summary>The biggest files in your home folder, for the "what's eating my disk" question. Only looks; never deletes. Library and hidden folders are left out.</summary>
        public static Task<List<(string path, long size)>> BiggestAsync(int top = 15) => Task.Run(() =>
        {
            var big = new PriorityQueue<string, long>();
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden };
            foreach (string name in new[] { "Downloads", "Movies", "Documents", "Desktop", "Music", "Games", "Applications" })
            {
                string dir = H(name);
                if (!Directory.Exists(dir)) continue;
                try
                {
                    foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", opts))
                        try { if (f.Length > 100L << 20) { big.Enqueue(f.FullName, f.Length); if (big.Count > top) big.Dequeue(); } } catch { }
                }
                catch { }
            }
            var list = new List<(string, long)>();
            while (big.TryDequeue(out string p, out long l)) list.Add((p, l));
            list.Reverse();
            return list;
        });

        /// <summary>Deletes what it can; files in use or protected are skipped. Returns bytes freed.</summary>
        public static Task<long> CleanAsync(IEnumerable<CleanSpot> spots) => Task.Run(() =>
        {
            long freed = 0;
            foreach (var s in spots)
            {
                foreach (string root in s.Paths)
                {
                    foreach (var f in Files(s, root).ToList()) { try { long l = f.Length; f.Delete(); freed += l; } catch { } }
                    // empty folders left behind inside caches (never the top folder itself)
                    if (!root.EndsWith("Downloads", StringComparison.Ordinal) && Directory.Exists(root))
                        try
                        {
                            foreach (string d in Directory.EnumerateDirectories(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).OrderByDescending(x => x.Length))
                                try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
                        }
                        catch { }
                }
            }
            return freed;
        });

        public static Task EmptyTrashAsync() => Sh.OsaAsync("tell application \"Finder\" to empty trash");

        public static string Size(long b) => b switch
        {
            >= 1L << 30 => $"{b / (double)(1L << 30):0.0} GB",
            >= 1L << 20 => $"{b / (double)(1L << 20):0} MB",
            >= 1L << 10 => $"{b / 1024.0:0} KB",
            _ => $"{b} B"
        };
    }
}
