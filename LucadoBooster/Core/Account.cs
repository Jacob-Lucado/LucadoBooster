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
        public static bool SignedIn => Store.State.SiteKey.Length > 0;
        public static string Name { get; private set; } = "";
        /// <summary>The Game Junkies page, or empty when they haven't made one.</summary>
        public static string Page { get; private set; } = "";
        public static string Code { get; private set; } = "";
        public static string LoginUrl { get; private set; } = "";
        public static string Said { get; private set; } = "";
        public static List<Friend> Friends { get; private set; } = new();

        private static async Task<JsonElement> Call(string path, object body = null)
        {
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
        private static void Forget() { Store.State.SiteKey = ""; Store.Save(); Name = Page = _told = ""; _rigTold = null; Friends = new(); }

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
                var o = await Call("me"); Name = Str(o, "name"); string p = Str(o, "page"); Page = p.StartsWith("/junkies/", StringComparison.Ordinal) ? p : "";
                if (o.TryGetProperty("people", out var l) && l.ValueKind == JsonValueKind.Array)
                    Friends = l.EnumerateArray().Select(x => new Friend(Str(x, "name"), Str(x, "slug"), Str(x, "game"), Str(x, "song"))).Where(x => x.Name.Length > 0 && Regex.IsMatch(x.Slug, "^[\\w-]{1,40}$")).ToList();
                Changed?.Invoke();
            }
            catch { } // next time
        }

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

        /// <summary>Looks every fifteen seconds: a new game goes out right away, and one that's still running every two minutes.</summary>
        private static async Task Tick()
        {
            if (!SignedIn) return;
            var g = Store.State.ShareGame ? Autopilot.Current : null; string now = g?.Name ?? "";
            if (now == _told && (now.Length == 0 || DateTime.Now - _toldAt < TimeSpan.FromMinutes(2))) return;
            try { await Call("now", new { title = now, appid = AppId(g), fps = (int)Math.Round(Frames.Now().fps) }); _told = now; _toldAt = DateTime.Now; } catch { }
        }

        /// <summary>A session ended: how long and how smooth.</summary>
        public static void Ended(SessionReport r, Game g)
        {
            if (!SignedIn || !Store.State.ShareGame) return; double min = (r.Ended - r.Started).TotalMinutes; if (min < 5) return; _told = "";
            _ = Task.Run(async () => { try { await Call("session", new { title = r.Game, appid = AppId(g), minutes = (int)Math.Round(min), fps = (int)Math.Round(r.AvgFps), low = (int)Math.Round(r.Low1) }); } catch { } });
        }

        private static int _n;
        public static void Start() => _timer = new Timer(async _ => { try { await Tick(); if (_n++ % 40 == 0) { await Refresh(); await Rig(); } } catch { } }, null, TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(15));
    }
}
