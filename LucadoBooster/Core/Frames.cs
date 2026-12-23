using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace LucadoBooster.Core
{
    /// <summary>
    /// Counts a game's frames the way PresentMon does: Windows itself announces every frame a DirectX game shows, and this
    /// listens to those announcements. Nothing is injected into the game, so anti-cheat has nothing to object to.
    /// Windows only lets administrators listen, and Vulkan or OpenGL games may not announce their frames.
    /// </summary>
    public static class Frames
    {
        private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
        private const string Name = "LucadoBoosterFrames";
        private static TraceEventSession _session;
        private static readonly object Gate = new();
        private static readonly Queue<(double at, double ms)> _recent = new();   // the last few seconds
        private static readonly int[] _histogram = new int[4000];                 // whole session, a quarter of a millisecond per box
        /// <summary>A frame that took far longer than the ones around it: when, and how many milliseconds.</summary>
        public static event Action<DateTime, double> Hitch;
        private static double _last = -1, _sum, _usual;
        private static long _count;
        private static readonly Dictionary<int, int> _seen = new();

        /// <summary>The game being counted. 0 means nothing is.</summary>
        public static volatile int Pid;
        public static string Problem { get; private set; } = "";
        public static bool Listening => _session != null;

        public static void Watch(int pid)
        {
            lock (Gate) { Pid = pid; _recent.Clear(); Array.Clear(_histogram); _last = -1; _sum = 0; _count = 0; _usual = 0; }
            if (pid != 0) Open();
        }

        private static void Open()
        {
            if (_session != null) return;
            if (!Native.IsAdmin) { Problem = "Frame rates need administrator rights."; return; }
            try
            {
                Problem = "";
                var s = new TraceEventSession(Name) { StopOnDispose = true, BufferSizeMB = 16 };
                s.EnableProvider(Dxgi, TraceEventLevel.Informational);
                s.EnableProvider(D3D9, TraceEventLevel.Informational);
                s.Source.AllEvents += OnEvent;
                _session = s;
                new Thread(() => { try { s.Source.Process(); } catch { } }) { IsBackground = true, Name = "Frames" }.Start();
            }
            catch (Exception e) { Problem = "Windows wouldn't share frame timings: " + e.Message; try { _session?.Dispose(); } catch { } _session = null; }
        }

        public static void Close()
        {
            Pid = 0;
            var s = _session; _session = null;
            try { s?.Dispose(); } catch { }
        }

        private static void OnEvent(TraceEvent e)
        {
            int id = (int)e.ID;
            // 42 and 55 are "a frame is being shown" for DirectX 10 to 12, 1 is the same for DirectX 9
            if (!(e.ProviderGuid == Dxgi && id is 42 or 55 || e.ProviderGuid == D3D9 && id == 1)) return;
            double hitch = 0;
            lock (Gate)
            {
                _seen[e.ProcessID] = _seen.GetValueOrDefault(e.ProcessID) + 1;
                if (e.ProcessID != Pid) return;
                double at = e.TimeStampRelativeMSec;
                if (_last >= 0)
                {
                    double ms = at - _last;
                    if (ms < 0.2) return;                 // the same frame announced twice
                    if (ms < 1000)                        // a longer gap is a loading screen or alt-tab, not a slow frame
                    {
                        _recent.Enqueue((at, ms));
                        _histogram[Math.Min(_histogram.Length - 1, (int)(ms * 4))]++; _sum += ms; _count++;
                        // three times the normal frame, and long enough to notice. Slow frames count a little less towards what's normal.
                        if (_count > 120 && ms > 50 && ms > _usual * 3) hitch = ms;
                        _usual = _usual == 0 ? ms : _usual * 0.98 + Math.Min(ms, _usual * 3) * 0.02;
                    }
                    while (_recent.Count > 0 && at - _recent.Peek().at > 5000) _recent.Dequeue();
                }
                _last = at;
            }
            if (hitch > 0) try { Hitch?.Invoke(e.TimeStamp, hitch); } catch { }
        }

        /// <summary>Right now: frames per second over the last second, the slowest 1% of the last five, and the newest frame time.</summary>
        public static (double fps, double low, double ms) Now()
        {
            lock (Gate)
            {
                if (_recent.Count < 5) return (0, 0, 0);
                double end = _recent.Last().at;
                var sec = _recent.Where(f => end - f.at < 1000).ToList();
                double fps = sec.Count == 0 ? 0 : 1000 / sec.Average(f => f.ms);
                var worst = _recent.Select(f => f.ms).OrderByDescending(x => x).Take(Math.Max(1, _recent.Count / 100)).Average();
                return (fps, 1000 / worst, sec.Count == 0 ? 0 : sec[^1].ms);
            }
        }

        /// <summary>The newest frame times, for the little graph on the overlay.</summary>
        public static List<double> Times(int n) { lock (Gate) return _recent.Skip(Math.Max(0, _recent.Count - n)).Select(f => f.ms).ToList(); }

        /// <summary>The whole session: average, and what the slowest 1% and 0.1% of frames come to.</summary>
        public static (double avg, double low1, double low01, long frames) Session()
        {
            lock (Gate)
            {
                if (_count < 200) return (0, 0, 0, _count);
                double Slowest(double share)
                {
                    long want = Math.Max(1, (long)(_count * share)), got = 0; double ms = 0;
                    for (int i = _histogram.Length - 1; i >= 0 && got < want; i--) { long n = Math.Min(_histogram[i], want - got); ms += n * (i + 0.5) / 4; got += n; }
                    return 1000 / (ms / got);
                }
                return (1000 / (_sum / _count), Slowest(0.01), Slowest(0.001), _count);
            }
        }

        /// <summary>For support: which programs announced frames, and how many.</summary>
        public static Dictionary<int, int> Seen() { lock (Gate) return new Dictionary<int, int>(_seen); }
    }
}
