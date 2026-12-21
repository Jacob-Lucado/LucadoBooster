using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace LucadoBooster.Core
{
    /// <summary>Latency, jitter and packet loss to the places games actually talk to, plus which DNS answers fastest.</summary>
    public static class Net
    {
        public static readonly (string name, string host)[] Targets =
        {
            ("Cloudflare", "1.1.1.1"), ("Google", "8.8.8.8"), ("Steam", "api.steampowered.com"), ("Epic Games", "epicgames.com"),
            ("Riot Games", "riotgames.com"), ("Xbox Live", "xbox.com"), ("PlayStation", "playstation.com"), ("Battle.net", "battle.net"),
            ("AWS US East", "dynamodb.us-east-1.amazonaws.com"), ("AWS US West", "dynamodb.us-west-2.amazonaws.com"), ("AWS Europe", "dynamodb.eu-central-1.amazonaws.com"), ("Discord", "discord.com")
        };

        public static async Task<NetResult> Probe(string name, string host, int count = 12)
        {
            var times = new List<double>(); int lost = 0;
            using var ping = new Ping();
            for (int i = 0; i < count; i++)
            {
                double ms = -1;
                try { var r = await ping.SendPingAsync(host, 1000); if (r.Status == IPStatus.Success) ms = r.RoundtripTime; } catch { }
                if (ms < 0) ms = await TcpTime(host); // some hosts ignore pings; a TCP handshake to port 443 measures the same trip
                if (ms < 0) lost++; else times.Add(ms);
                await Task.Delay(120);
            }
            double avg = times.Count > 0 ? times.Average() : 0, jitter = times.Count > 1 ? times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
            return new NetResult { Name = name, Host = host, AvgMs = Math.Round(avg, 1), JitterMs = Math.Round(jitter, 1), LossPct = Math.Round(100.0 * lost / count) };
        }

        private static async Task<double> TcpTime(string host)
        {
            try
            {
                using var c = new TcpClient();
                var sw = Stopwatch.StartNew();
                var t = c.ConnectAsync(host, 443);
                if (await Task.WhenAny(t, Task.Delay(1500)) != t || !c.Connected) return -1;
                return sw.Elapsed.TotalMilliseconds;
            }
            catch { return -1; }
        }

        public static readonly (string name, string ip)[] DnsServers = { ("Cloudflare", "1.1.1.1"), ("Google", "8.8.8.8"), ("Quad9", "9.9.9.9"), ("OpenDNS", "208.67.222.222") };

        /// <summary>How long each DNS server takes to answer, raw UDP queries for a few common names. Your current DNS is included.</summary>
        public static async Task<List<(string name, string ip, double ms)>> DnsTest()
        {
            var list = new List<(string, string, double)>();
            var servers = DnsServers.ToList();
            foreach (var cur in Current().Where(ip => servers.All(s => s.ip != ip))) servers.Insert(0, ("Yours now", cur));
            string[] names = { "steampowered.com", "discord.com", "riotgames.com", "epicgames.com", "twitch.tv" };
            foreach (var (n, ip) in servers)
            {
                var t = new List<double>();
                foreach (string q in names) { double ms = await Query(ip, q); if (ms >= 0) t.Add(ms); }
                list.Add((n, ip, t.Count == 0 ? -1 : Math.Round(t.Average(), 1)));
            }
            return list.OrderBy(x => x.Item3 < 0 ? 9999 : x.Item3).ToList();
        }

        private static async Task<double> Query(string server, string name)
        {
            try
            {
                using var u = new UdpClient();
                var pkt = new List<byte> { 0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
                foreach (string part in name.Split('.')) { pkt.Add((byte)part.Length); pkt.AddRange(System.Text.Encoding.ASCII.GetBytes(part)); }
                pkt.AddRange(new byte[] { 0, 0, 1, 0, 1 });
                var sw = Stopwatch.StartNew();
                await u.SendAsync(pkt.ToArray(), pkt.Count, server, 53);
                var r = u.ReceiveAsync();
                if (await Task.WhenAny(r, Task.Delay(1500)) != r) return -1;
                return sw.Elapsed.TotalMilliseconds;
            }
            catch { return -1; }
        }

        public static List<string> Current() =>
            NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().DnsAddresses).Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).Distinct().ToList();

        /// <summary>Points the active adapters at a DNS server (needs admin). "auto" goes back to what your router hands out.</summary>
        public static string SetDns(string ip)
        {
            if (!Native.IsAdmin) return "Changing DNS needs administrator rights.";
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211))
            {
                string args = ip == "auto" ? $"interface ipv4 set dnsservers name=\"{n.Name}\" source=dhcp" : $"interface ipv4 set dnsservers name=\"{n.Name}\" static {ip} primary";
                try { using var p = Process.Start(new ProcessStartInfo("netsh", args) { UseShellExecute = false, CreateNoWindow = true }); p.WaitForExit(8000); } catch (Exception e) { return e.Message; }
            }
            FlushDns();
            return null;
        }

        public static void FlushDns() { try { using var p = Process.Start(new ProcessStartInfo("ipconfig", "/flushdns") { UseShellExecute = false, CreateNoWindow = true }); p.WaitForExit(5000); } catch { } }

        public static string Adapter()
        {
            var n = NetworkInterface.GetAllNetworkInterfaces().Where(x => x.OperationalStatus == OperationalStatus.Up && x.NetworkInterfaceType != NetworkInterfaceType.Loopback && x.GetIPProperties().GatewayAddresses.Count > 0)
                .OrderBy(x => x.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1).FirstOrDefault();
            if (n == null) return "Not connected";
            string kind = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? "Ethernet" : n.NetworkInterfaceType.ToString();
            return $"{kind} · {n.Description} · {(n.Speed >= 1_000_000_000 ? $"{n.Speed / 1e9:0.#} Gbps" : $"{n.Speed / 1e6:0} Mbps")} link";
        }

        public static bool OnWifi() => Adapter().StartsWith("Wi-Fi");
    }
}
