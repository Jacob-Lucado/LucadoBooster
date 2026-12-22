using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LucadoBooster.Core
{
    public sealed record HelpMessage(long Id, bool Staff, string Body, long At);
    public sealed record HelpTicket(long Id, string Subject, string Status, long UpdatedAt, List<HelpMessage> Messages)
    {
        public string State => Status switch { "open" => "Sent, waiting for an answer", "waiting" => "Answered", "resolved" => "Solved", _ => "Closed" };
    }

    /// <summary>Problem reports, questions and ideas sent from the app, and the answers. Nothing is sent until someone presses Send.</summary>
    public static class HelpDesk
    {
        private const string Api = "https://steamvaluechecker.com/api/streamify/v1/help"; // both apps share one desk
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly object Gate = new();
        private static readonly List<string> _trail = new();
        private static readonly DateTime Started = DateTime.Now;
        private static Timer _timer; private static int _n;
        public static List<HelpTicket> Tickets { get; private set; } = new();
        public static event Action Changed;
        public static event Action<string> Answered;
        public static string Page = "Dashboard";

        // ---------- what happened lately ----------
        public static void Note(string what)
        {
            lock (Gate)
            {
                what = Clean(what); if (_trail.Count > 0 && _trail[^1].EndsWith("  " + what)) return;
                _trail.Add($"{DateTime.Now:MMM d HH:mm:ss}  {(what.Length > 180 ? what[..180] : what)}"); if (_trail.Count > 100) _trail.RemoveAt(0);
            }
        }

        /// <summary>Takes out tokens, addresses and the Windows user name.</summary>
        public static string Clean(string s)
        {
            s = Regex.Replace(s ?? "", @"(?i)([a-z]:\\users\\)[^\\\s]+", "$1[you]");
            s = Regex.Replace(s, @"[\w.+-]+@[\w-]+\.[\w.]+", "[email]");
            s = Regex.Replace(s, @"\b\d{1,3}(?:\.\d{1,3}){3}\b", "[address]");
            return Regex.Replace(s, @"\b(?=[\w-]*\d)(?=[\w-]*[A-Za-z])[\w-]{28,}\b", "[hidden]");
        }

        public sealed record Details(string Page, List<string> Trail, List<string> Log, string System, string Uptime)
        {
            public string Text => $"Lucado Booster {Updater.CurrentText}\n{System}\nPage: {Page}\nRunning for: {Uptime}\n\nWhat happened before this\n{string.Join("\n", Trail)}\n\nProblems it wrote down\n{(Log.Count == 0 ? "None" : string.Join("\n", Log))}";
        }
        public static Details Collect()
        {
            var log = new List<string>();
            try { if (File.Exists(App.LogFile)) log = File.ReadAllLines(App.LogFile).Where(l => l.Trim().Length > 0).TakeLast(60).Select(l => { l = Clean(l); return l.Length > 280 ? l[..280] : l; }).ToList(); } catch { }
            var up = DateTime.Now - Started;
            lock (Gate) return new Details(Page, _trail.TakeLast(60).ToList(), log, Clean($"{Hw.Windows}, {Hw.Cpu}, {Hw.Gpu}, {(Native.IsAdmin ? "administrator" : "standard user")}"), up.TotalHours >= 1 ? $"{(int)up.TotalHours} h {up.Minutes} min" : $"{(int)up.TotalMinutes} min");
        }

        // ---------- crashes ----------
        private static string CrashFile => Path.Combine(Store.Dir, "crash.txt");
        public static void Crashed(Exception e) { try { File.WriteAllText(CrashFile, Clean($"{e.GetType().Name}: {e.Message}")); } catch { } }
        public static string TakeCrash() { try { if (!File.Exists(CrashFile)) return ""; string s = File.ReadAllText(CrashFile); File.Delete(CrashFile); return s; } catch { return ""; } }

        // ---------- the site ----------
        private static string Key
        {
            get
            {
                // lets this copy of the app read the answers to its own reports, without an account
                if (Store.State.HelpKey.Length != 48) { Store.State.HelpKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant(); Store.Save(); }
                return Store.State.HelpKey;
            }
        }
        public sealed class HelpException : Exception { public HelpException(string m) : base(m) { } }
        public static string Why(Exception e) => e is HelpException ? e.Message : "Couldn't reach steamvaluechecker.com. Check your connection and try again. What you wrote is still here.";

        private static async Task<JsonElement> Call(HttpMethod how, string path, object body = null)
        {
            using var req = new HttpRequestMessage(how, Api + path);
            req.Headers.Add("X-Help-Key", Key);
            if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var res = await Http.SendAsync(req);
            string text = await res.Content.ReadAsStringAsync();
            JsonElement o = default; try { using var d = JsonDocument.Parse(text); o = d.RootElement.Clone(); } catch { }
            if (!res.IsSuccessStatusCode) throw new HelpException(o.ValueKind == JsonValueKind.Object && o.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : $"The site answered {(int)res.StatusCode}. Try again in a minute.");
            return o;
        }

        public static async Task Send(string kind, string subject, string body, string name, Details d)
        {
            await Call(HttpMethod.Post, "", new { app = "booster", kind, subject, body, name, details = d != null, info = new { version = Updater.CurrentText, system = d?.System, page = d?.Page, uptime = d?.Uptime }, trail = d?.Trail, log = d?.Log });
            Store.State.HelpUsed = true; Store.Save();
            Note("Sent a report"); await Refresh();
        }
        public static async Task Reply(long id, string body) { await Call(HttpMethod.Post, "/reply", new { id, body }); await Refresh(); }
        public static async Task Close(long id) { await Call(HttpMethod.Post, "/close", new { id }); await Refresh(); }

        public static async Task Refresh()
        {
            var o = await Call(HttpMethod.Get, "");
            Tickets = o.GetProperty("tickets").EnumerateArray().Select(t => new HelpTicket(t.GetProperty("id").GetInt64(), t.GetProperty("subject").GetString() ?? "", t.GetProperty("status").GetString() ?? "", t.GetProperty("updated_at").GetInt64(),
                t.GetProperty("messages").EnumerateArray().Select(m => new HelpMessage(m.GetProperty("id").GetInt64(), m.GetProperty("staff").GetBoolean(), m.GetProperty("body").GetString() ?? "", m.GetProperty("at").GetInt64())).ToList())).ToList();
            var newest = Tickets.SelectMany(t => t.Messages.Where(m => m.Staff).Select(m => (t, m))).OrderByDescending(x => x.m.Id).FirstOrDefault();
            if (newest.m != null && newest.m.Id > Store.State.HelpSeen) { Store.State.HelpSeen = newest.m.Id; Store.Save(); Answered?.Invoke(newest.t.Subject); }
            Changed?.Invoke();
        }

        /// <summary>Looks for answers, but only on PCs that sent something. Everyone else's app stays quiet.</summary>
        public static void Start() => _timer = new Timer(async _ =>
        {
            if (!Store.State.HelpUsed || _n++ % (Tickets.Any(t => t.Status is "open" or "waiting") ? 1 : 12) != 0) return;
            try { await Refresh(); } catch { }
        }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));
    }
}
