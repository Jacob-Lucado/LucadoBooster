using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LucadoBooster.Core
{
    /// <summary>
    /// Keeps Lucado Booster up to date by itself. It checks steamvaluechecker.com a minute after starting and every six hours,
    /// downloads a newer version in the background, checks it against its fingerprint, and swaps itself over the next time
    /// no game is running. Your settings and history live in AppData, so they carry over untouched.
    /// </summary>
    public static class Updater
    {
        private const string Feed = "https://steamvaluechecker.com/booster/latest";
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
        private static Timer _timer;
        private static string _ready; // a downloaded, checked new exe waiting to be swapped in
        private static int _busy;

        public static event Action<string> Status;
        public static Version Current => Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
        public static string CurrentText => $"{Current.Major}.{Current.Minor}.{Current.Build}";
        public static string Latest { get; private set; } = "";
        public static string LastMessage { get; private set; } = "";

        static Updater() { Http.DefaultRequestHeaders.UserAgent.ParseAdd($"LucadoBooster/{CurrentText}"); }

        public static void Start()
        {
            CleanupOld();
            _timer = new Timer(_ => _ = Tick(false), null, TimeSpan.FromMinutes(1), TimeSpan.FromHours(6));
        }

        /// <summary>For the button in Settings: checks right away, and installs straight away if nothing is running.</summary>
        public static Task CheckNow() => Tick(true);

        /// <summary>The autopilot calls this whenever a game closes, so a waiting update goes in between sessions.</summary>
        public static void GameEnded() { if (_ready != null && Store.State.AutoUpdate) Install(); }

        private static async Task Tick(bool manual)
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                if (_ready != null) { if (Autopilot.Current == null && (manual || Store.State.AutoUpdate)) Install(); return; }
                if (!manual && !Store.State.AutoUpdate) return;
                Say("Checking for updates…");
                using var doc = JsonDocument.Parse(await Http.GetStringAsync(Feed));
                var r = doc.RootElement;
                string ver = r.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
                string exe = r.TryGetProperty("exe", out var e) ? e.GetString() ?? "" : "";
                string sum = r.TryGetProperty("sha256", out var s) ? s.GetString() ?? "" : "";
                Latest = ver;
                if (!Version.TryParse(ver, out var newest) || newest <= Normalize(Current)) { Say($"You're on the latest version ({CurrentText})."); return; }
                if (!exe.StartsWith("https://") || !sum.StartsWith("https://")) { Say($"Version {ver} is out, but its download isn't ready yet."); return; }

                Say($"Downloading version {ver}…");
                string want = (await Http.GetStringAsync(sum)).Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
                string tmp = Path.Combine(Path.GetTempPath(), $"LucadoBooster-{ver}.exe");
                await using (var src = await Http.GetStreamAsync(exe))
                await using (var dst = File.Create(tmp)) await src.CopyToAsync(dst);
                string got;
                await using (var f = File.OpenRead(tmp)) got = Convert.ToHexString(await SHA256.HashDataAsync(f)).ToLowerInvariant();
                if (got != want) { File.Delete(tmp); Say("The update didn't download cleanly. It'll try again later."); return; }

                _ready = tmp;
                if (Autopilot.Current == null) Install();
                else Say($"Version {ver} is ready. It goes in when you stop playing.");
            }
            catch (Exception ex) { Say(manual ? $"Couldn't check for updates: {ex.Message}" : LastMessage); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

        /// <summary>
        /// A running program can't overwrite itself, but Windows lets it rename itself. So the current exe steps aside as
        /// .old, the new one takes its name, starts up in the tray, and this copy quits. The new copy deletes the .old file.
        /// </summary>
        private static void Install()
        {
            string me = Environment.ProcessPath, next = _ready;
            if (string.IsNullOrEmpty(me) || next == null || !File.Exists(next)) { _ready = null; return; }
            string old = me + ".old";
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(me, old);
                try { File.Move(next, me); }
                catch { File.Move(old, me); throw; } // put things back if the new file couldn't go in
                _ready = null;
                Say("Updating…");
                Process.Start(new ProcessStartInfo(me, $"--tray --updated --wait {Environment.ProcessId}") { UseShellExecute = false });
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => ((App)System.Windows.Application.Current).Quit());
            }
            catch (Exception ex) { Say($"Couldn't install the update: {ex.Message}"); }
        }

        private static void CleanupOld()
        {
            try { string old = Environment.ProcessPath + ".old"; if (File.Exists(old)) File.Delete(old); } catch { /* still closing; next start gets it */ }
            try { foreach (var f in Directory.GetFiles(Path.GetTempPath(), "LucadoBooster-*.exe")) if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-1)) File.Delete(f); } catch { }
        }

        private static void Say(string msg) { LastMessage = msg; Status?.Invoke(msg); }
    }
}
