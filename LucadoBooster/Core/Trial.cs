using System;
using System.Collections.Generic;
using System.Linq;

namespace LucadoBooster.Core
{
    /// <summary>
    /// Does boosting help this game on this PC? It's played boosted and plain in turns, and the frame rates are compared.
    /// The answer can be no, and then it says so.
    /// </summary>
    public static class Trial
    {
        public sealed class Result { public int Boosted, Plain; public double FpsB, FpsP, LowB, LowP, StutB, StutP; public string Verdict = ""; public bool Ready; public string Brush = "Muted"; }

        /// <summary>Sessions that count: long enough to say something, with a frame rate.</summary>
        public static List<SessionReport> Runs(Game g) => Store.State.Sessions.ToList().Where(s => s.Folder.Equals(g.Folder, StringComparison.OrdinalIgnoreCase) && s.AvgFps > 0 && (s.Ended - s.Started).TotalMinutes >= 5).ToList();

        public static Result Check(List<SessionReport> runs)
        {
            var b = runs.Where(r => !r.Plain).TakeLast(8).ToList(); var p = runs.Where(r => r.Plain).TakeLast(8).ToList();
            var o = new Result { Boosted = b.Count, Plain = p.Count };
            if (b.Count == 0 || p.Count == 0) { o.Verdict = "Play it a few times for at least five minutes. Every other session is played without the boost."; return o; }
            double PerHour(List<SessionReport> l) { double h = l.Sum(r => (r.Ended - r.Started).TotalHours); return h <= 0 ? 0 : l.Sum(r => r.Stutters.Count) / h; }
            o.FpsB = b.Average(r => r.AvgFps); o.FpsP = p.Average(r => r.AvgFps); o.LowB = b.Average(r => r.Low1); o.LowP = p.Average(r => r.Low1); o.StutB = PerHour(b); o.StutP = PerHour(p);
            if (b.Count < 2 || p.Count < 2) { o.Verdict = "An early look. Two sessions of each are needed before it means anything."; return o; }
            o.Ready = true;
            // the change has to be bigger than how much sessions differ among themselves
            double Swing(List<SessionReport> l, Func<SessionReport, double> f) { double a = l.Average(f); return a <= 0 ? 0 : Math.Sqrt(l.Average(r => Math.Pow(f(r) - a, 2))) / a; }
            double noise = Math.Max(0.03, Math.Max(Swing(b, r => r.Low1), Swing(p, r => r.Low1))), avgNoise = Math.Max(0.03, Math.Max(Swing(b, r => r.AvgFps), Swing(p, r => r.AvgFps)));
            double low = o.LowP > 0 ? o.LowB / o.LowP - 1 : 0, avg = o.FpsP > 0 ? o.FpsB / o.FpsP - 1 : 0;
            bool lowUp = low > noise, avgUp = avg > avgNoise, lowDown = low < -noise, avgDown = avg < -avgNoise;
            if ((lowUp || avgUp) && !lowDown && !avgDown) { o.Brush = "Good"; o.Verdict = lowUp ? $"It helps. The slowest moments run {low * 100:0}% faster" + (avgUp ? $", and the average is up {avg * 100:0}%." : ".") : $"It helps. The average is up {avg * 100:0}%."; }
            else if ((lowDown || avgDown) && !lowUp && !avgUp) { o.Brush = "Warn"; o.Verdict = "This game runs better without the boost here. Turn Boost off for it on the Games page."; }
            else o.Verdict = "No real difference on this PC. What you see is the normal change from one session to the next.";
            return o;
        }
    }
}
