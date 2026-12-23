using System;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace LucadoBooster.Core
{
    /// <summary>What's running and how it runs, in a small file on this PC. Streamify reads it for %game%, %fps% and the rest. It never leaves the PC.</summary>
    public static class NowFile
    {
        private static readonly string FilePath = Path.Combine(Store.Dir, "now.json"); private static Timer _timer; private static int _busy;
        public static void Start()
        {
            Autopilot.Changed += () => ThreadPool.QueueUserWorkItem(_ => Write());
            _timer = new Timer(_ => Write(), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5));
        }

        private static void Write()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                var g = Autopilot.Current; var f = Frames.Now(); string program = ""; try { program = g == null ? "" : Autopilot.CurrentProcess?.ProcessName ?? ""; } catch { }
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(new
                {
                    at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), game = g?.Name ?? "", program, since = g == null ? 0 : new DateTimeOffset(Autopilot.CurrentSince).ToUnixTimeMilliseconds(),
                    fps = g == null ? 0 : (int)Math.Round(f.fps), low = g == null ? 0 : (int)Math.Round(f.low), temp = Gpu.Has ? (int)Math.Round((double)Gpu.Temp) : 0,
                    cpu = Regex.Replace(Hw.Cpu ?? "", @"\s*\d+-Core Processor|\(R\)|\(TM\)| CPU @.*$", ""), gpu = Regex.Replace(Hw.Gpu ?? "", @"\(R\)|\(TM\)", ""), ram = (int)Math.Round(Hw.RamBytes / 1073741824.0)
                }));
                File.Move(tmp, FilePath, true);
            }
            catch { } // the next one is five seconds away
            finally { _busy = 0; }
        }
    }
}
