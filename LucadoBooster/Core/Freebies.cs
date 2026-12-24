using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace LucadoBooster.Core
{
    /// <summary>Games that cost nothing right now and stay yours, from steamvaluechecker.com. Nothing about this PC is sent.</summary>
    public static class Freebies
    {
        public sealed record Free(string Title, string Shop, string Url, string Art, DateTime? Ends);
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
        private static DateTime _at = DateTime.MinValue; private static bool _busy;
        public static List<Free> Now { get; private set; } = new();
        public static event Action Changed;

        /// <summary>Asks again after a few hours. A miss is tried again in ten minutes.</summary>
        public static async void Look()
        {
            if (!Store.State.ShowFree || _busy || DateTime.UtcNow - _at < TimeSpan.FromHours(4)) return; _busy = true;
            try
            {
                using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://steamvaluechecker.com/api/booster/free"));
                string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                Now = doc.RootElement.GetProperty("games").EnumerateArray().Select(e => new Free(S(e, "title"), S(e, "shop"), S(e, "url"), S(e, "art"), e.TryGetProperty("ends", out var x) && x.TryGetInt64(out long ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : null))
                    .Where(f => f.Title.Length > 0 && f.Url.StartsWith("https://") && !(f.Ends < DateTime.Now)).ToList();
                _at = DateTime.UtcNow; Changed?.Invoke();
            }
            catch { _at = DateTime.UtcNow - TimeSpan.FromHours(4) + TimeSpan.FromMinutes(10); }
            finally { _busy = false; }
        }
    }
}
