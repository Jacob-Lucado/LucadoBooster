using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LucadoBooster.Core
{
    public sealed record Friend(string Name, string Slug, string Game, string Song);
    public sealed record Pick(int AppId, string Title, bool Done, int Minutes, int Pct);
    public sealed record Squad(int Id, string Title, DateTime Starts, int Size, List<string> People, string Voice, bool CanOpen);

    /// <summary>
    /// The person's Steam Value Checker account, if they sign in. Their Game Junkies page can then show the game that's running, the
    /// last session and this PC's parts. Nothing is sent without signing in, and each part has its own switch.
    /// </summary>
    public static class Account
    {
        private const string Site = "https://steamvaluechecker.com";
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
        private static Timer _timer; private static string _told = "", _rigTold; private static DateTime _toldAt; private static CancellationTokenSource _login;
        public static event Action Changed;
        /// <summary>A supporter pass started or ended.</summary>
        public static event Action PassChanged;
        public static bool SignedIn => _demo || Store.State.SiteKey.Length > 0;
        private static bool _demo;
        /// <summary>For pictures of the page in every window size: somebody made up, and nothing is sent.</summary>
        public static void Demo()
        {
            _demo = true; Name = "Test Player"; Page = "/junkies/u/test"; ChatReady = ChatOn = true; Channel = "testplayer"; Card = Site + "/gamecard?k=demo";
            Squads = new() { new(1, "Baldur's Gate 3: a very long subtitle", DateTime.Now.AddMinutes(25), 4, new() { "Test Player", "Sam", "Someone with a long name" }, "", true), new(2, "Deep Rock Galactic", DateTime.Now.AddMinutes(-5), 4, new() { "Sam", "Test Player" }, "https://discord.gg/x", true) };
            PickYear = 2027; Picks = new() { new(1086940, "Baldur's Gate 3: a very long subtitle", false, 2460, 41), new(367520, "Hollow Knight", true, 1900, 78), new(1145360, "Hades", false, 0, 0) };
            Friends = new() { new("Sam", "sam", "Elden Ring", ""), new("Alex", "alex", "", "Resonance by HOME") }; Changed?.Invoke();
        }
        public static string Name { get; private set; } = "";
        /// <summary>The Game Junkies page, or empty when they haven't made one.</summary>
        public static string Page { get; private set; } = "";
        public static string Code { get; private set; } = "";
        public static string LoginUrl { get; private set; } = "";
        public static string Said { get; private set; } = "";
        public static List<Friend> Friends { get; private set; } = new();
        public static List<Squad> Squads { get; private set; } = new();
        /// <summary>The games they mean to finish this year, from Game Junkies.</summary>
        public static List<Pick> Picks { get; private set; } = new();
        public static int PickYear { get; private set; }
        public static event Action PicksChanged;
        /// <summary>The address of the game card for OBS. Anyone who has it can see the game and the PC's parts, nothing else.</summary>
        public static string Card { get; private set; } = "";
        public static bool ChatOn { get; private set; }
        /// <summary>The Twitch channel linked on the site, or empty.</summary>
        public static string Channel { get; private set; } = "";
        public static bool ChatReady { get; private set; }
        /// <summary>A squad is about to start.</summary>
        public static event Action<string, string> Remind;
        private static readonly HashSet<string> _reminded = new(); private static bool _watched;

        private static async Task<JsonElement> Call(string path, object body = null)
        {
            if (_demo) throw new HttpRequestException("Nothing is sent from a demo.");
            using var req = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, Site + "/api/booster/" + path);
            if (SignedIn) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Store.State.SiteKey);
            if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var res = await Http.SendAsync(req).ConfigureAwait(false); string text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (res.StatusCode == HttpStatusCode.Unauthorized && SignedIn) { Forget(); Said = "This PC was signed out. Sign in again to keep your page up to date."; Changed?.Invoke(); }
            JsonElement o = default; try { using var d = JsonDocument.Parse(text); o = d.RootElement.Clone(); } catch { }
            if (!res.IsSuccessStatusCode) throw new HttpRequestException(o.ValueKind == JsonValueKind.Object && o.TryGetProperty("error", out var e) ? e.GetString() : $"The site answered {(int)res.StatusCode}.");
            return o;
        }
        private static string Str(JsonElement o, string k) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        private static void Forget() { Store.State.SiteKey = ""; bool had = Store.State.Pass; Store.State.Pass = false; Store.Save(); if (had) PassChanged?.Invoke(); Name = Page = _told = Card = Channel = ""; _rigTold = null; Friends = new(); Squads = new(); Picks = new(); ChatOn = _watched = false; }

        // ---------- signing in: a code here, a yes in the browser ----------
        public static async Task SignIn()
        {
            _login?.Cancel(); var stop = _login = new CancellationTokenSource(); Said = "Getting a code…"; Code = LoginUrl = ""; Changed?.Invoke();
            try
            {
                var o = await Call("login/start", new { device_name = Environment.MachineName }); string device = Str(o, "device"), url = Str(o, "url"); Code = Str(o, "code");
                if (device.Length == 0 || !url.StartsWith(Site + "/", StringComparison.Ordinal)) throw new HttpRequestException("The site's answer didn't make sense. Try again in a minute.");
                LoginUrl = url; Said = "Approve it in your browser. This updates by itself."; Changed?.Invoke(); Open(url);
                for (var until = DateTime.Now.AddMinutes(10); DateTime.Now < until;)
                {
                    await Task.Delay(2000, stop.Token); JsonElement p;
                    try { p = await Call("login/poll", new { device }); } catch (HttpRequestException e) when (e.Message.StartsWith("This sign-in", StringComparison.Ordinal)) { throw; } catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !stop.IsCancellationRequested) { continue; } // a hiccup
                    string key = Str(p, "token"); if (key.Length == 0) continue;
                    Store.State.SiteKey = key; Store.Save(); Name = Str(p, "name"); Code = LoginUrl = ""; Said = ""; Changed?.Invoke(); await Refresh(); await Rig(); return;
                }
                Said = "The code ran out. Press Sign in for a new one.";
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) { Said = e is HttpRequestException { StatusCode: null } h && h.InnerException == null ? h.Message : "Couldn't reach steamvaluechecker.com. Check your connection and try again."; }
            Code = LoginUrl = ""; Changed?.Invoke();
        }
        public static void Cancel() { _login?.Cancel(); Code = LoginUrl = Said = ""; Changed?.Invoke(); }
        public static async Task SignOut() { try { await Call("unlink", new { }); } catch { } Forget(); Said = ""; Changed?.Invoke(); }
        public static void Open(string url) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }
        public static void OpenPage() => Open(Site + (Page.Length > 0 ? Page : "/junkies"));

        public static async Task Refresh()
        {
            if (!SignedIn) return;
            try
            {
                var o = await Call("me"); Name = Str(o, "name"); if (o.TryGetProperty("supporter", out var pass) && (pass.ValueKind == JsonValueKind.True) != Store.State.Pass) { Store.State.Pass = !Store.State.Pass; Store.Save(); PassChanged?.Invoke(); } string p = Str(o, "page"); Page = p.StartsWith("/junkies/", StringComparison.Ordinal) ? p : "";
                if (o.TryGetProperty("people", out var l) && l.ValueKind == JsonValueKind.Array)
                    Friends = l.EnumerateArray().Select(x => new Friend(Str(x, "name"), Str(x, "slug"), Str(x, "game"), Str(x, "song"))).Where(x => x.Name.Length > 0 && Regex.IsMatch(x.Slug, "^[\\w-]{1,40}$")).ToList();
                if (o.TryGetProperty("squads", out var q) && q.ValueKind == JsonValueKind.Array) Squads = q.EnumerateArray().Select(ReadSquad).Where(x => x != null).ToList();
                if (o.TryGetProperty("chat", out var c) && c.ValueKind == JsonValueKind.Object) { ChatOn = Yes(c, "on"); ChatReady = Yes(c, "ready"); Channel = Str(c, "channel"); }
                TakePicks(await Call("list")); Changed?.Invoke();
            }
            catch { } // next time
        }
        private static void TakePicks(JsonElement o)
        {
            if (!o.TryGetProperty("games", out var l) || l.ValueKind != JsonValueKind.Array) return;
            static int Int(JsonElement x, string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) ? (int)Math.Clamp(d, 0, int.MaxValue) : -1;
            int year = PickYear; var had = Picks; PickYear = Math.Max(0, Int(o, "year"));
            Picks = l.EnumerateArray().Select(x => new Pick(Int(x, "appid"), Str(x, "title"), Int(x, "done") > 0, Int(x, "minutes"), Int(x, "pct"))).Where(x => x.AppId > 0 && x.Title.Length > 0).ToList();
            if (year != PickYear || !had.SequenceEqual(Picks)) PicksChanged?.Invoke();
        }
        /// <summary>Ticks a game off the year's list, or puts it back. Gives back what went wrong, or null.</summary>
        public static async Task<string> Tick(Pick p, bool done)
        {
            try { TakePicks(await Call("list", new { appid = p.AppId, done })); Changed?.Invoke(); return null; }
            catch (Exception e) { return e is HttpRequestException { InnerException: null } ? e.Message : "Couldn't reach steamvaluechecker.com. Try again in a minute."; }
        }
        public static int SteamId(Game g) => AppId(g);
        private static bool Yes(JsonElement o, string k) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        private static Squad ReadSquad(JsonElement x)
        {
            try
            {
                x.TryGetProperty("voice", out var v); string url = Str(v, "url"); if (!url.StartsWith("https://discord.gg/", StringComparison.Ordinal)) url = "";
                return new Squad(x.GetProperty("id").GetInt32(), Str(x, "title"), DateTimeOffset.FromUnixTimeMilliseconds(x.GetProperty("starts").GetInt64()).LocalDateTime, x.GetProperty("size").GetInt32(), x.GetProperty("people").EnumerateArray().Select(p => p.GetString()).ToList(), url, Yes(v, "can"));
            }
            catch { return null; }
        }

        /// <summary>Ten minutes before a squad starts and again when it does, over the game if one is open.</summary>
        private static void Squadron()
        {
            foreach (var q in Squads)
            {
                double left = (q.Starts - DateTime.Now).TotalMinutes; string part = left is > 1 and <= 10 ? "soon" : left is <= 1 and > -3 ? "now" : null;
                if (part == null || !_reminded.Add($"{q.Id}{part}")) continue;
                var others = q.People.Where(p => p != Name).ToList(); string who = others.Count == 0 ? "Nobody else has joined yet." : others.Count == 1 ? $"{others[0]} is in." : $"{others[0]} and {others.Count - 1} more are in.";
                Remind?.Invoke(part == "soon" ? $"{q.Title} squad in {Math.Ceiling(left):0} minutes" : $"Your {q.Title} squad is starting", who + (q.Voice.Length > 0 ? " Voice is open." : ""));
            }
        }

        public static async Task GetCard(bool fresh = false)
        {
            try { string k = Str(await Call("card", new { fresh }), "key"); if (Regex.IsMatch(k, @"^[\w-]{24}$")) Card = Site + "/gamecard?k=" + k; Said = ""; } catch (Exception e) { Said = e is HttpRequestException ? e.Message : "Couldn't reach steamvaluechecker.com. Try again in a minute."; }
            Changed?.Invoke();
        }
        public static async Task Chat(bool on) { try { await Call("chat", new { on }); ChatOn = on; } catch { } Changed?.Invoke(); }

        /// <summary>Opens a squad's voice channel in Discord, making it first if nobody has.</summary>
        public static void OpenSquad(Squad q) => Open(q.Voice.Length > 0 ? q.Voice : Site + "/junkies/squads");

        // ---------- what gets shared ----------
        /// <summary>The PC's parts, sent when they change or the switch does.</summary>
        public static async Task Rig()
        {
            if (!SignedIn) return;
            object rig = Store.State.ShareRig ? new { cpu = Regex.Replace(Hw.Cpu, @"\s*\d+-Core Processor|\(R\)|\(TM\)| CPU @.*$", ""), gpu = Regex.Replace(Hw.Gpu, @"\(R\)|\(TM\)", ""), ramGB = (int)Math.Round(Hw.RamBytes / 1073741824.0), screen = Hw.Width > 0 ? $"{Hw.Width} x {Hw.Height}{(Hw.RefreshNow > 0 ? $", {Hw.RefreshNow} Hz" : "")}" : "" } : new { };
            string s = JsonSerializer.Serialize(rig); if (s == _rigTold) return;
            try { await Call("rig", rig); _rigTold = s; } catch { }
        }

        private static int AppId(Game g) => int.TryParse(Regex.Match(g?.Launch ?? "", @"^steam://(?:rungameid|run)/(\d{1,9})").Groups[1].Value, out int n) ? n : 0;

        /// <summary>Looks every five seconds: a new game goes out right away, and one that's still running once a minute, or every time while a game card is open.</summary>
        private static async Task Tick()
        {
            if (!SignedIn) return;
            var g = Store.State.ShareGame ? Autopilot.Current : null; string now = g?.Name ?? "";
            if (now == _told && (now.Length == 0 || (DateTime.Now - _toldAt).TotalSeconds < (_watched ? 4 : 60))) return;
            var f = Frames.Now();
            try { _watched = Yes(await Call("now", new { title = now, appid = AppId(g), fps = (int)Math.Round(f.fps), low = (int)Math.Round(f.low), temp = Gpu.Has ? (int)Math.Round((double)Gpu.Temp) : 0 }), "watched"); _told = now; _toldAt = DateTime.Now; } catch { }
        }

        /// <summary>A session ended: how long and how smooth.</summary>
        public static void Ended(SessionReport r, Game g)
        {
            if (!SignedIn || !Store.State.ShareGame) return; double min = (r.Ended - r.Started).TotalMinutes; if (min < 5) return; _told = "";
            _ = Task.Run(async () => { try { await Call("session", new { title = r.Game, appid = AppId(g), minutes = (int)Math.Round(min), fps = (int)Math.Round(r.AvgFps), low = (int)Math.Round(r.Low1) }); } catch { } });
        }

        /// <summary>Posts a session on the person's Game Junkies timeline. Gives back the post's address, or says why it didn't work.</summary>
        public static async Task<string> Share(SessionReport r, Game g)
        {
            var src = r.FpsLine; int step = Math.Max(1, (int)Math.Ceiling(src.Count / 70.0)); var line = Enumerable.Range(0, src.Count / step).Select(i => (int)Math.Round(src.Skip(i * step).Take(step).Average())).ToList();
            var o = await Call("share", new { title = r.Game, appid = AppId(g), minutes = Math.Max(1, (int)Math.Round((r.Ended - r.Started).TotalMinutes)), fps = (int)Math.Round(r.AvgFps), low = (int)Math.Round(r.Low1), stutters = r.Watched ? r.Stutters.Count : (int?)null, temp = (int)Math.Round(r.PeakGpuTemp), songs = r.Songs.OrderByDescending(x => x.Seconds).Take(3).Select(x => new { t = x.Title, a = x.Artist, f = (int)x.Fps }).ToList(), line, gpu = Store.State.ShareRig ? Regex.Replace(Hw.Gpu, @"\(R\)|\(TM\)", "") : "", cpu = Store.State.ShareRig ? Regex.Replace(Hw.Cpu, @"\s*\d+-Core Processor|\(R\)|\(TM\)| CPU @.*$", "") : "" }).ConfigureAwait(false);
            return Site + Str(o, "url");
        }

        private static int _n, _busy;
        public static void Start() => _timer = new Timer(async _ => 
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return; // the last look is still waiting on the network
            try { await Tick(); if (_n++ % 36 == 0) { await Refresh(); await Rig(); } Squadron(); } catch { } finally { _busy = 0; }
        }, null, TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(5));
    }
}
