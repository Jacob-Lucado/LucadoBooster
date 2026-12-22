using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace LucadoBooster.Core
{
    /// <summary>
    /// Applies a boost while a game runs and puts every value back when it closes. Each change is written to the journal
    /// with the value it replaced before anything is touched, so a crash or a power cut can always be undone on the next start.
    /// Only Windows' own knobs are used: the power plan, process priority, the timer, and the per-app GPU choice.
    /// No game files, memory, drivers or anti-cheat are ever touched.
    /// </summary>
    public sealed class Booster
    {
        public const string Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61", High = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        private const string GpuKey = @"Software\Microsoft\DirectX\UserGpuPreferences";

        /// <summary>Processes that are never slowed down or touched: Windows itself, anti-cheat, streaming, voice, VR and music.</summary>
        public static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
        {
            "System", "Idle", "csrss", "wininit", "winlogon", "services", "lsass", "smss", "svchost", "dwm", "explorer", "audiodg", "fontdrvhost", "MsMpEng", "SecurityHealthService",
            "beservice", "beservice_x64", "beclient", "beclient_x64", "EasyAntiCheat", "EasyAntiCheat_EOS", "vgc", "vgtray", "FACEIT", "faceitservice", "EAAntiCheat.GameServiceLauncher", "mhyprot",
            "obs64", "obs32", "Streamlabs OBS", "XSplit.Core", "vMix", "vMix64", "Meld Studio", "TikTok LIVE Studio", "Streamify", "LucadoBooster",
            "Discord", "DiscordPTB", "DiscordCanary", "TeamSpeak", "ts3client_win64", "Mumble", "Spotify", "pear-desktop", "YouTube Music",
            "vrserver", "vrcompositor", "vrmonitor", "vrdashboard", "OVRServer_x64", "OVRServiceLauncher", "VirtualDesktop.Streamer", "XSOverlay", "OVR Toolkit"
        };

        /// <summary>Background apps that are fine to slow down a little while a game runs (they keep working, just politely).</summary>
        public static readonly HashSet<string> Calmable = new(StringComparer.OrdinalIgnoreCase)
        {
            "chrome", "msedge", "firefox", "opera", "brave", "vivaldi", "OneDrive", "Dropbox", "GoogleDriveFS", "iCloudDrive", "SearchApp", "SearchHost",
            "MicrosoftEdgeUpdate", "GoogleUpdate", "AdobeARM", "Creative Cloud", "CCXProcess", "EpicWebHelper", "steamwebhelper", "Teams", "ms-teams", "Slack", "WhatsApp", "Telegram"
        };

        private readonly List<(int pid, ProcessPriorityClass before, string name)> _calmed = new();
        private bool _timerHeld;
        private Change _plan, _gpu, _fso, _toast;
        private bool _services, _closed;
        public List<string> Applied { get; } = new();

        public void Apply(Process game, Game info)
        {
            var s = Store.State;
            var pr = Store.ProfileFor(info);
            Applied.Clear();
            // Each step stands on its own: one that Windows refuses is skipped, and the rest still happen.
            void step(Action a) { try { a(); } catch { /* skipped */ } }
            if (pr.PowerPlan) step(TryPowerPlan);
            if (pr.Priority != "Normal") TryPriority(game, pr.Priority == "AboveNormal" ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.High);
            if (pr.Timer && Native.HoldFastTimer(true)) { _timerHeld = true; Log("timer", "0.5ms", "", "on", "Fast system timer (0.5 ms) while playing"); Applied.Add("Fast timer"); }
            if (pr.Gpu) step(() => TryGpu(string.IsNullOrEmpty(Exe(game)) ? info?.Exe : Exe(game)));
            if (pr.PerformanceCores) TryPCores(game);
            if (pr.NoFullscreenOptimizations) step(() => TryFso(Exe(game)));
            if (s.QuietNotifications) step(TryQuiet);
            if (pr.Calm) step(() => Calm(s.TrimOnLaunch));
            if (s.CloseList.Count > 0) step(() => { int n = Closer.Close(); _closed = true; if (n > 0) Applied.Add($"{n} program{(n == 1 ? "" : "s")} closed"); });
            if (s.PauseServices) step(() => { int n = Services.Pause(); _services = true; if (n > 0) Applied.Add($"{n} Windows service{(n == 1 ? "" : "s")} paused"); });
            Store.Save();
        }

        public void Revert()
        {
            if (_timerHeld) { Native.HoldFastTimer(false); _timerHeld = false; MarkReverted("timer"); }
            foreach (var (pid, before, _) in _calmed)
                try { using var p = Process.GetProcessById(pid); p.PriorityClass = before; } catch { /* closed meanwhile */ }
            _calmed.Clear();
            if (_plan != null) { Native.PowerCfg("/setactive " + _plan.Before); _plan.Reverted = true; _plan = null; }
            if (_gpu != null) { RestoreGpu(_gpu); _gpu.Reverted = true; _gpu = null; }
            if (_fso != null) { try { Tweaks.RestoreReg(_fso); _fso.Reverted = true; } catch { /* stays in the journal, so the next start puts it back */ } _fso = null; }
            if (_toast != null) { try { Tweaks.RestoreReg(_toast); _toast.Reverted = true; } catch { /* same */ } _toast = null; }
            if (_services) { Services.Resume(); _services = false; }
            if (_closed) { Closer.Reopen(); _closed = false; }
            Store.Save();
        }

        /// <summary>On chips with performance and efficiency cores, keeps the game on the fast ones. Ends with the game, nothing to undo.</summary>
        private void TryPCores(Process game)
        {
            if (!Hw.Hybrid || Hw.PMask == 0) return;
            try { game.ProcessorAffinity = (IntPtr)(long)Hw.PMask; Applied.Add($"Pinned to {Hw.PCores} performance cores"); } catch { }
        }

        /// <summary>Turns off fullscreen optimizations for this exe while it runs (the same box as in its Properties, Compatibility tab).</summary>
        private void TryFso(string exe)
        {
            if (string.IsNullOrEmpty(exe)) return;
            const string path = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
            string cur = Tweaks.Read("HKCU", path, exe) as string ?? "";
            if (cur.Contains("DISABLEDXMAXIMIZEDWINDOWEDMODE")) return;
            string next = string.IsNullOrEmpty(cur) ? "~ DISABLEDXMAXIMIZEDWINDOWEDMODE" : cur + " DISABLEDXMAXIMIZEDWINDOWEDMODE";
            Tweaks.Write("", $"Fullscreen optimizations off for {Path.GetFileName(exe)}", "HKCU", path, exe, next, RegistryValueKind.String);
            _fso = Store.State.Journal.Last();
            Applied.Add("Fullscreen optimizations off");
        }

        /// <summary>Silences Windows' pop-up notifications while you play and brings them back after.</summary>
        private void TryQuiet()
        {
            const string path = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";
            if (Tweaks.Read("HKCU", path, "ToastEnabled") is int v && v == 0) return;
            Tweaks.Write("", "Notifications paused while playing", "HKCU", path, "ToastEnabled", 0);
            _toast = Store.State.Journal.Last();
            Applied.Add("Notifications paused");
        }

        public int CalmedCount => _calmed.Count;

        private void TryPowerPlan()
        {
            string active = Regex.Match(Native.PowerCfg("/getactivescheme"), "[0-9a-fA-F-]{36}").Value;
            string list = Native.PowerCfg("/list");
            string target = list.Contains(Ultimate, StringComparison.OrdinalIgnoreCase) ? Ultimate : High;
            if (string.IsNullOrEmpty(active) || active.Equals(target, StringComparison.OrdinalIgnoreCase)) return;
            if (!list.Contains(target, StringComparison.OrdinalIgnoreCase)) return; // some laptops hide High performance; leave them alone
            _plan = Log("powerplan", "active", active, target, target == Ultimate ? "Power plan set to Ultimate Performance" : "Power plan set to High performance");
            Store.Save(); // written before the switch, so a crash can still undo it
            Native.PowerCfg("/setactive " + target);
            Applied.Add(target == Ultimate ? "Ultimate Performance plan" : "High performance plan");
        }

        private void TryPriority(Process game, ProcessPriorityClass want)
        {
            try
            {
                if (game.PriorityClass is ProcessPriorityClass.High or ProcessPriorityClass.RealTime || game.PriorityClass == want) return;
                var before = game.PriorityClass;
                game.PriorityClass = want; // High at most, never Realtime: Realtime can starve mouse and audio
                Log("priority", game.ProcessName, before.ToString(), want.ToString(), $"{game.ProcessName} set to {(want == ProcessPriorityClass.High ? "High" : "Above normal")} priority");
                Applied.Add(want == ProcessPriorityClass.High ? "High priority" : "Above normal priority");
            }
            catch { /* protected game process: fine */ }
        }

        private void TryGpu(string exe)
        {
            if (string.IsNullOrEmpty(exe)) return;
            using var key = Registry.CurrentUser.CreateSubKey(GpuKey);
            string existing = key?.GetValue(exe) as string;
            if (!string.IsNullOrEmpty(existing)) return; // the user already chose a GPU for this game in Windows Settings; respect it
            _gpu = Log("gpupref", exe, "", "GpuPreference=2;", $"High performance GPU for {Path.GetFileName(exe)}");
            Store.Save();
            key?.SetValue(exe, "GpuPreference=2;");
            Applied.Add("High performance GPU");
        }

        public static void RestoreGpu(Change c)
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(GpuKey);
                if (string.IsNullOrEmpty(c.Before)) key?.DeleteValue(c.Target, false); else key?.SetValue(c.Target, c.Before);
            }
            catch { }
        }

        private void Calm(bool trim)
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (!Calmable.Contains(p.ProcessName) || Protected.Contains(p.ProcessName)) continue;
                    var before = p.PriorityClass;
                    if (before is ProcessPriorityClass.BelowNormal or ProcessPriorityClass.Idle) continue;
                    p.PriorityClass = ProcessPriorityClass.BelowNormal;
                    _calmed.Add((p.Id, before, p.ProcessName));
                    if (trim) Native.Trim(p);
                }
                catch { }
                finally { p.Dispose(); }
            }
            if (_calmed.Count > 0) { Log("calm", "background", "", _calmed.Count.ToString(), $"Eased {_calmed.Count} background apps (browsers, sync and updaters)"); Applied.Add($"{_calmed.Count} background apps eased"); }
        }

        private static Change Log(string kind, string target, string before, string after, string label)
        {
            var c = new Change { Kind = kind, Target = target, Before = before, After = after, Label = label, Reverted = kind is "priority" or "calm" };
            Store.State.Journal.Add(c);
            return c;
        }

        private static void MarkReverted(string kind)
        {
            foreach (var c in Store.State.Journal.Where(x => x.Kind == kind && !x.Reverted)) c.Reverted = true;
        }

        public static string Exe(Process p) { try { return Native.ProcessPath(p.Id); } catch { return ""; } }

        /// <summary>
        /// Puts back anything still marked as changed: after a crash, or when the user presses "Undo everything".
        /// Power plans go back to what they were, GPU choices are removed or restored, the timer is released.
        /// </summary>
        public static int UndoAll()
        {
            int n = 0;
            foreach (var c in Store.State.Journal.Where(x => !x.Reverted && string.IsNullOrEmpty(x.Group)).Reverse().ToList())
            {
                try
                {
                    if (c.Kind == "powerplan" && !string.IsNullOrEmpty(c.Before)) Native.PowerCfg("/setactive " + c.Before);
                    else if (c.Kind == "gpupref") RestoreGpu(c);
                    else if (c.Kind == "timer") Native.HoldFastTimer(false);
                    else if (c.Kind == "service") Services.Start(c.Target);
                    else if (c.Kind == "reg") Tweaks.RestoreReg(c);
                    c.Reverted = true; n++;
                }
                catch { }
            }
            Store.Save();
            return n;
        }
    }
}
