using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace LucadoBooster.Core
{
    public sealed class SpeedResult
    {
        public DateTime At { get; set; } = DateTime.Now;
        public double DownMbps { get; set; }
        public double UpMbps { get; set; }
        public double IdleMs { get; set; }
        public double LoadedMs { get; set; }   // latency while the download runs: the gap is "bufferbloat"
        public double JitterMs { get; set; }
        public string Server { get; set; } = "";
        public string Grade => (LoadedMs - IdleMs) switch { < 15 => "A", < 40 => "B", < 80 => "C", < 150 => "D", _ => "F" };
    }

    /// <summary>
    /// An internet speed test against Cloudflare's speed servers (the same ones speed.cloudflare.com uses). Several
    /// connections at once so fast lines get filled, latency measured idle and again while downloading.
    /// </summary>
    public static class SpeedTest
    {
        private const string Base = "https://speed.cloudflare.com";
        private static readonly HttpClient Http = new(new SocketsHttpHandler { MaxConnectionsPerServer = 16, PooledConnectionLifetime = TimeSpan.FromMinutes(1) }) { Timeout = TimeSpan.FromSeconds(30) };

        private static async Task<double> Ping(CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            using var r = await Http.GetAsync($"{Base}/__down?bytes=0", HttpCompletionOption.ResponseHeadersRead, ct);
            return sw.Elapsed.TotalMilliseconds;
        }

        public static async Task<SpeedResult> Run(Action<string, double> progress, CancellationToken ct = default)
        {
            var res = new SpeedResult();
            try { using var meta = await Http.GetAsync($"{Base}/meta", ct); string j = await meta.Content.ReadAsStringAsync(ct); var m = System.Text.RegularExpressions.Regex.Match(j, "\"colo\"\\s*:\\s*\\{[^}]*\"city\"\\s*:\\s*\"([^\"]+)\""); res.Server = m.Success ? $"Cloudflare {m.Groups[1].Value}" : "Cloudflare"; } catch { res.Server = "Cloudflare"; }

            // idle latency: the best of a handful, plus how much it wobbles
            progress("Measuring latency…", 0);
            var pings = new List<double>();
            for (int i = 0; i < 10; i++) { try { pings.Add(await Ping(ct)); } catch { } }
            if (pings.Count == 0) throw new InvalidOperationException("Couldn't reach the speed test server. Check your connection.");
            pings.Sort(); res.IdleMs = Math.Round(pings.Take(5).Average(), 1);
            res.JitterMs = Math.Round(pings.Zip(pings.Skip(1), (a, b) => Math.Abs(a - b)).DefaultIfEmpty(0).Average(), 1);

            // download: 6 streams for about 8 seconds, measuring latency on the side while the line is full
            long got = 0; var sw = Stopwatch.StartNew(); var dl = TimeSpan.FromSeconds(8);
            var loaded = new List<double>();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var workers = Enumerable.Range(0, 6).Select(async _ =>
            {
                var buf = new byte[81920];
                while (sw.Elapsed < dl && !cts.IsCancellationRequested)
                {
                    try
                    {
                        using var r = await Http.GetAsync($"{Base}/__down?bytes=25000000", HttpCompletionOption.ResponseHeadersRead, cts.Token);
                        using var s = await r.Content.ReadAsStreamAsync(cts.Token);
                        int n; while (sw.Elapsed < dl && (n = await s.ReadAsync(buf, cts.Token)) > 0) Interlocked.Add(ref got, n);
                    }
                    catch when (sw.Elapsed >= dl || cts.IsCancellationRequested) { break; }
                    catch { await Task.Delay(200); }
                }
            }).ToList();
            var pinger = Task.Run(async () => { while (sw.Elapsed < dl) { try { loaded.Add(await Ping(ct)); } catch { } await Task.Delay(400); } });
            while (sw.Elapsed < dl) { await Task.Delay(250, ct); double mbps = Interlocked.Read(ref got) * 8 / sw.Elapsed.TotalSeconds / 1e6; progress($"Download {mbps:0} Mbps", Math.Min(0.5, sw.Elapsed.TotalSeconds / dl.TotalSeconds * 0.5)); }
            cts.Cancel();
            await Task.WhenAll(workers.Append(pinger).Select(t => t.ContinueWith(_ => { })));
            res.DownMbps = Math.Round(got * 8 / sw.Elapsed.TotalSeconds / 1e6, 1);
            res.LoadedMs = loaded.Count > 0 ? Math.Round(loaded.OrderBy(x => x).ElementAt(loaded.Count / 2), 1) : res.IdleMs;

            // upload: 4 streams of 2 MB chunks for about 7 seconds
            long sent = 0; var sw2 = Stopwatch.StartNew(); var ul = TimeSpan.FromSeconds(7);
            var chunk = new byte[2_000_000]; new Random(3).NextBytes(chunk);
            var up = Enumerable.Range(0, 4).Select(async _ =>
            {
                while (sw2.Elapsed < ul && !ct.IsCancellationRequested)
                {
                    try { using var c = new ByteArrayContent(chunk); using var r = await Http.PostAsync($"{Base}/__up", c, ct); if (sw2.Elapsed < ul + TimeSpan.FromSeconds(1)) Interlocked.Add(ref sent, chunk.Length); }
                    catch { await Task.Delay(200); }
                }
            }).ToList();
            while (sw2.Elapsed < ul) { await Task.Delay(250, ct); double mbps = Interlocked.Read(ref sent) * 8 / sw2.Elapsed.TotalSeconds / 1e6; progress($"Upload {mbps:0} Mbps", 0.5 + Math.Min(0.5, sw2.Elapsed.TotalSeconds / ul.TotalSeconds * 0.5)); }
            await Task.WhenAll(up);
            res.UpMbps = Math.Round(sent * 8 / sw2.Elapsed.TotalSeconds / 1e6, 1);
            progress("Done", 1);
            return res;
        }

        /// <summary>What these numbers mean for gaming and streaming, in a sentence or two.</summary>
        public static string Verdict(SpeedResult r)
        {
            var bits = new List<string>();
            if (r.UpMbps < 6) bits.Add($"Upload is {r.UpMbps:0} Mbps: streaming at 1080p60 needs about 6–8 Mbps, so stream at 720p or lower your bitrate.");
            else bits.Add($"Upload is {r.UpMbps:0} Mbps: enough to stream at {(r.UpMbps >= 12 ? "1080p60 with room to spare" : "1080p at around 6000 kbps")}.");
            double bloat = r.LoadedMs - r.IdleMs;
            if (bloat >= 80) bits.Add($"Latency jumps by {bloat:0} ms when the line is busy (bufferbloat, grade {r.Grade}). Someone downloading will make your games lag. Turning on SQM or QoS in your router fixes this.");
            else if (bloat >= 30) bits.Add($"Latency rises {bloat:0} ms under load (grade {r.Grade}). Mostly fine, but big downloads can cause small lag spikes.");
            else bits.Add($"Latency stays steady under load (grade {r.Grade}), which is what matters most for games.");
            if (r.JitterMs > 10) bits.Add($"Jitter of {r.JitterMs:0} ms is high; on Wi-Fi, a cable usually fixes it.");
            return string.Join(" ", bits);
        }
    }
}
