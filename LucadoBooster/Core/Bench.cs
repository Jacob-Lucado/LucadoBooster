using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LucadoBooster.Core
{
    /// <summary>
    /// A quick suite for comparing this PC against itself: single core, all cores, memory bandwidth, timer precision and
    /// (if asked) the disk. It's a synthetic score, not frames per second, so it's best for "did that change help?".
    /// </summary>
    public static class Bench
    {
        public sealed class Result { public double Single, Multi, MemGBs, TimerMs, DiskW, DiskR; public double Index => Math.Round(Single * 1.2 + Multi * 0.12 + MemGBs * 12 + (DiskW + DiskR) * 0.02 + 400 / Math.Max(0.3, TimerMs)); }

        private static double Spin(TimeSpan len)
        {
            // integer mixing like a game's simulation step; millions of rounds per second
            var sw = Stopwatch.StartNew(); ulong x = 0x9E3779B97F4A7C15, rounds = 0;
            while (sw.Elapsed < len)
            {
                for (int i = 0; i < 100_000; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; x *= 0x2545F4914F6CDD1D; }
                rounds += 100_000;
            }
            GC.KeepAlive(x);
            return rounds / sw.Elapsed.TotalSeconds / 1e6;
        }

        public static double SingleCore() { Spin(TimeSpan.FromMilliseconds(200)); return Math.Round(Spin(TimeSpan.FromSeconds(1.5)), 1); }

        public static double AllCores()
        {
            int n = Environment.ProcessorCount; var results = new double[n];
            Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = n }, i => results[i] = Spin(TimeSpan.FromSeconds(2)));
            return Math.Round(results.Sum(), 0);
        }

        public static double Memory()
        {
            var a = new byte[256 << 20]; var b = new byte[256 << 20];
            new Random(1).NextBytes(a.AsSpan(0, 1 << 20));
            Buffer.BlockCopy(a, 0, b, 0, a.Length); // warm up and fault the pages in
            var sw = Stopwatch.StartNew(); int loops = 0;
            while (sw.Elapsed.TotalSeconds < 1.5) { Buffer.BlockCopy(a, 0, b, 0, a.Length); loops++; }
            return Math.Round(loops * (double)a.Length * 2 / sw.Elapsed.TotalSeconds / 1e9, 1); // read + write
        }

        /// <summary>How long a 1 ms sleep really takes on average. Lower is better (0.5 to 1 ms is great, 15 ms is Windows' slowest).</summary>
        public static double TimerGranularity()
        {
            var sw = new Stopwatch(); double total = 0;
            for (int i = 0; i < 60; i++) { sw.Restart(); Thread.Sleep(1); total += sw.Elapsed.TotalMilliseconds; }
            return Math.Round(total / 60, 2);
        }

        public static (double w, double r) Disk()
        {
            string f = Path.Combine(Path.GetTempPath(), $"lucado-bench-{Guid.NewGuid():N}.tmp");
            var buf = new byte[4 << 20]; new Random(2).NextBytes(buf);
            try
            {
                var sw = Stopwatch.StartNew();
                using (var fs = new FileStream(f, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough))
                    for (int i = 0; i < 64; i++) fs.Write(buf, 0, buf.Length);
                double w = 256 / sw.Elapsed.TotalSeconds;
                sw.Restart();
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None, 1, FileOptions.SequentialScan))
                    while (fs.Read(buf, 0, buf.Length) > 0) { }
                double r = 256 / sw.Elapsed.TotalSeconds;
                return (Math.Round(w), Math.Round(r));
            }
            finally { try { File.Delete(f); } catch { } }
        }

        public static Result Run(bool disk, Action<string> say)
        {
            var r = new Result();
            say("Single core…"); r.Single = SingleCore();
            say("All cores…"); r.Multi = AllCores();
            say("Memory…"); r.MemGBs = Memory();
            say("Timer…"); r.TimerMs = TimerGranularity();
            if (disk) { say("Disk (256 MB, deleted after)…"); (r.DiskW, r.DiskR) = Disk(); }
            return r;
        }

        /// <summary>
        /// "Prove it": three rounds that alternate between how Windows had it and how the booster sets it (fast timer, high
        /// priority, fastest plan). A difference only counts if it's bigger than the round-to-round noise. Everything is put back.
        /// </summary>
        public static string Prove(Action<string> say)
        {
            var me = Process.GetCurrentProcess();
            var prio = me.PriorityClass;
            string plan = System.Text.RegularExpressions.Regex.Match(Native.PowerCfg("/getactivescheme"), "[0-9a-fA-F-]{36}").Value;
            var stock = new List<(double s, double t)>(); var tuned = new List<(double s, double t)>();
            try
            {
                for (int round = 1; round <= 3; round++)
                {
                    say($"Round {round} of 3: as Windows had it…");
                    Native.HoldFastTimer(false); me.PriorityClass = ProcessPriorityClass.Normal; if (plan.Length > 0) Native.PowerCfg("/setactive " + plan);
                    Thread.Sleep(400); stock.Add((SingleCore(), TimerGranularity()));
                    say($"Round {round} of 3: boosted…");
                    Native.HoldFastTimer(true); me.PriorityClass = ProcessPriorityClass.High; Native.PowerCfg("/setactive " + Booster.High);
                    Thread.Sleep(400); tuned.Add((SingleCore(), TimerGranularity()));
                }
            }
            finally
            {
                Native.HoldFastTimer(Store.State.HoldTimerAlways); me.PriorityClass = prio; if (plan.Length > 0) Native.PowerCfg("/setactive " + plan);
            }
            string Line(string what, IEnumerable<double> a, IEnumerable<double> b, bool lowerBetter)
            {
                double ma = a.Average(), mb = b.Average(), noise = Math.Max(Sd(a), Sd(b)) * 2;
                double delta = lowerBetter ? ma - mb : mb - ma, pct = ma == 0 ? 0 : delta / ma * 100;
                if (Math.Abs(ma - mb) <= noise) return $"{what}: no difference beyond the noise ({ma:0.##} vs {mb:0.##}).";
                return $"{what}: {(delta > 0 ? "better" : "worse")} by {Math.Abs(pct):0.#}% ({ma:0.##} → {mb:0.##}).";
            }
            return Line("Single core", stock.Select(x => x.s), tuned.Select(x => x.s), false) + "\n" + Line("Timer precision", stock.Select(x => x.t), tuned.Select(x => x.t), true) + "\nYour PC is back exactly as it was.";
        }

        private static double Sd(IEnumerable<double> v) { var l = v.ToList(); double m = l.Average(); return Math.Sqrt(l.Sum(x => (x - m) * (x - m)) / Math.Max(1, l.Count - 1)); }
    }
}
