using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace LucadoBooster.Core
{
    /// <summary>A song that played during a session, and the frame rate while it did.</summary>
    public sealed class SongNote
    {
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        /// <summary>Seconds it was on while the game ran.</summary>
        public int Seconds { get; set; }
        public double Fps { get; set; }
    }

    /// <summary>
    /// What Streamify is playing, read from a small file it keeps on this PC. The overlay can show it, and every session
    /// keeps its songs. Nothing here goes online unless a session is posted.
    /// </summary>
    public static class Soundtrack
    {
        private static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Streamify", "now.json");
        private static readonly object Gate = new();
        private static readonly List<Entry> Songs = new();
        private static DateTime _read; private static (string title, string artist) _now;
        private sealed class Entry { public string Title, Artist; public double Seconds, FpsSum; public int FpsN; }

        /// <summary>The song that's on, or two empty words.</summary>
        public static (string title, string artist) Now()
        {
            lock (Gate)
            {
                if (DateTime.UtcNow - _read < TimeSpan.FromSeconds(2)) return _now;
                _read = DateTime.UtcNow;
                try
                {
                    if (!File.Exists(FilePath)) return _now = ("", "");
                    using var d = JsonDocument.Parse(File.ReadAllText(FilePath)); var r = d.RootElement;
                    long age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - r.GetProperty("at").GetInt64();
                    string S(string k) => r.TryGetProperty(k, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString().Trim() : "";
                    bool on = r.TryGetProperty("playing", out var p) && p.ValueKind == JsonValueKind.True;
                    return _now = on && age is > -60_000 and < 30_000 ? (S("title"), S("artist")) : ("", "");
                }
                catch { return _now; } // being written this very moment
            }
        }

        public static void Begin() { lock (Gate) Songs.Clear(); }

        /// <summary>Called every so often while a game runs.</summary>
        public static void Tick(double seconds, double fps)
        {
            var (title, artist) = Now(); if (title.Length == 0) return;
            lock (Gate)
            {
                var e = Songs.FirstOrDefault(x => x.Title == title && x.Artist == artist);
                if (e == null) { if (Songs.Count >= 200) return; Songs.Add(e = new Entry { Title = title, Artist = artist }); }
                e.Seconds += seconds; if (fps > 0) { e.FpsSum += fps; e.FpsN++; }
            }
        }

        /// <summary>The session's songs in the order they came on. One that was skipped right away isn't counted.</summary>
        public static List<SongNote> End()
        {
            lock (Gate)
            {
                var o = Songs.Where(x => x.Seconds >= 25).Take(60).Select(x => new SongNote { Title = x.Title, Artist = x.Artist, Seconds = (int)x.Seconds, Fps = x.FpsN >= 5 ? Math.Round(x.FpsSum / x.FpsN) : 0 }).ToList();
                Songs.Clear(); return o;
            }
        }

        /// <summary>The song the game ran best during, when there are enough of them to say so.</summary>
        public static SongNote Smoothest(List<SongNote> songs) { var s = songs.Where(x => x.Fps > 0 && x.Seconds >= 60).ToList(); return s.Count < 3 ? null : s.OrderByDescending(x => x.Fps).First(); }
        public static string Name(SongNote s) => s.Artist.Length > 0 ? $"{s.Title} by {s.Artist}" : s.Title;
    }
}
