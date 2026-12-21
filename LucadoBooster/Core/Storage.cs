using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace LucadoBooster.Core
{
    /// <summary>Reads a drive and reports where the space went. Only reads; anything removed goes through the Recycle Bin.</summary>
    public static class Storage
    {
        public sealed class Scan
        {
            public string Root = "";
            public List<(string path, long bytes)> Folders = new(), Files = new();
            public List<(string ext, long bytes, int count)> Types = new();
            public long Total; public int Count;
        }

        private static IEnumerable<string> Walk(string dir, CancellationToken ct)
        {
            var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Offline };
            try { return Directory.EnumerateFiles(dir, "*", opts).TakeWhile(_ => !ct.IsCancellationRequested); } catch { return Array.Empty<string>(); }
        }

        public static Scan Drive(string root, Action<string> progress, CancellationToken ct)
        {
            var s = new Scan { Root = root };
            var folders = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var types = new Dictionary<string, (long, int)>(StringComparer.OrdinalIgnoreCase);
            var top = new SortedSet<(long, string)>();
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); } catch { dirs = Array.Empty<string>(); }
            foreach (string d in dirs)
            {
                if (ct.IsCancellationRequested) break;
                progress?.Invoke($"Reading {d}…");
                // one level below the top too, so "Users" breaks down into the folders that matter
                foreach (string f in Walk(d, ct))
                {
                    long len; try { len = new FileInfo(f).Length; } catch { continue; }
                    s.Total += len; s.Count++;
                    string rel = f.Substring(root.Length).TrimStart('\\'); string[] parts = rel.Split('\\');
                    string key = parts.Length > 2 ? Path.Combine(root, parts[0], parts[1]) : Path.Combine(root, parts[0]);
                    folders[key] = folders.GetValueOrDefault(key) + len;
                    string ext = Path.GetExtension(f).ToLowerInvariant(); if (ext.Length == 0) ext = "(none)";
                    var t = types.GetValueOrDefault(ext); types[ext] = (t.Item1 + len, t.Item2 + 1);
                    if (len > 50 << 20) { top.Add((len, f)); if (top.Count > 30) top.Remove(top.Min); }
                    if (s.Count % 20000 == 0) progress?.Invoke($"{s.Count:N0} files, {Hw.Size(s.Total)} so far…");
                }
            }
            s.Folders = folders.OrderByDescending(x => x.Value).Take(30).Select(x => (x.Key, x.Value)).ToList();
            s.Files = top.Reverse().Select(x => (x.Item2, x.Item1)).ToList();
            s.Types = types.OrderByDescending(x => x.Value.Item1).Take(15).Select(x => (x.Key, x.Value.Item1, x.Value.Item2)).ToList();
            return s;
        }

        /// <summary>Files over 50 MB that exist more than once, byte for byte, in your own folders.</summary>
        public static List<List<(string path, long bytes)>> Duplicates(Action<string> progress, CancellationToken ct)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var bySize = new Dictionary<long, List<string>>();
            foreach (string f in Walk(home, ct))
            {
                if (f.Contains("\\AppData\\", StringComparison.OrdinalIgnoreCase)) continue;
                long len; try { len = new FileInfo(f).Length; } catch { continue; }
                if (len < 50 << 20) continue;
                if (!bySize.TryGetValue(len, out var l)) bySize[len] = l = new List<string>();
                l.Add(f);
            }
            var groups = new List<List<(string, long)>>();
            foreach (var (len, files) in bySize.Where(x => x.Value.Count > 1))
            {
                if (ct.IsCancellationRequested) break;
                var byHash = new Dictionary<string, List<string>>();
                foreach (string f in files)
                {
                    progress?.Invoke($"Comparing {Path.GetFileName(f)}…");
                    try { using var s = File.OpenRead(f); string h = Convert.ToHexString(SHA256.HashData(s)); if (!byHash.TryGetValue(h, out var g)) byHash[h] = g = new List<string>(); g.Add(f); } catch { }
                }
                foreach (var g in byHash.Values.Where(g => g.Count > 1)) groups.Add(g.Select(p => (p, len)).ToList());
            }
            return groups.OrderByDescending(g => g[0].Item2 * (g.Count - 1)).ToList();
        }

        /// <summary>Big files in your own folders nobody has changed in over a year: old installers, videos, archives.</summary>
        public static List<(string path, long bytes, DateTime touched)> Stale(Action<string> progress, CancellationToken ct)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var list = new List<(string, long, DateTime)>(); var cutoff = DateTime.Now.AddYears(-1);
            foreach (string f in Walk(home, ct))
            {
                if (f.Contains("\\AppData\\", StringComparison.OrdinalIgnoreCase)) continue;
                try { var fi = new FileInfo(f); if (fi.Length >= 100 << 20) { var t = new[] { fi.LastWriteTime, fi.LastAccessTime }.Max(); if (t < cutoff) list.Add((f, fi.Length, t)); } } catch { }
            }
            return list.OrderByDescending(x => x.Item2).Take(100).ToList();
        }

        public static void Recycle(string path) => Cleaner.RecycleOne(path);
    }
}
