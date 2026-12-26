using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace LucadoBooster.Core
{
    /// <summary>Everything Lucado Booster keeps, in one JSON file under %AppData%\LucadoBooster. Nothing is uploaded.</summary>
    public sealed class AppState
    {
        public bool AutoBoost { get; set; } = true;
        public bool StartWithWindows { get; set; } = true;
        public bool StartMinimized { get; set; } = true;
        public bool BoostPowerPlan { get; set; } = true;
        public bool BoostPriority { get; set; } = true;
        public bool BoostTimer { get; set; } = true;
        public bool BoostGpuPreference { get; set; } = true;
        public bool CalmBackground { get; set; } = true;
        public bool TrimOnLaunch { get; set; } = true;
        public bool AutoCleanWeekly { get; set; } = true;
        public bool AutoUpdate { get; set; } = true;
        /// <summary>Where the window was and how big.</summary>
        public string WindowAt { get; set; } = "";
        /// <summary>The theme that's on, and what was picked on top of it. An empty top is the theme's own.</summary>
        public string Look { get; set; } = "pit";
        public string LookTop { get; set; } = "";
        public bool ShowFree { get; set; } = true;
        public bool LookFromGame { get; set; }
        /// <summary>Whether the account had a supporter pass the last time the site was asked.</summary>
        public bool Pass { get; set; }
        public List<Look> MyLooks { get; set; } = new();
        public bool ProBalance { get; set; } = true;
        public bool FocusBoost { get; set; } = true;
        public bool PerformanceCores { get; set; } = true;
        public bool IdlePowerSaver { get; set; }
        public bool QuietNotifications { get; set; } = true;
        public bool HoldTimerAlways { get; set; }
        public bool BenchDisk { get; set; }
        public DateTime LastDriverCheck { get; set; } = DateTime.MinValue;
        public int LastDriverCount { get; set; }
        public bool DriverAutoCheck { get; set; } = true;
        public bool DriverAutoInstall { get; set; }
        public bool DriverRestorePoint { get; set; } = true;
        public int IdleMinutes { get; set; } = 15;
        /// <summary>Per-game settings, by the game's folder. A game with no entry uses the boost settings.</summary>
        public Dictionary<string, GameProfile> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Priority and core rules the user pinned to a program; applied whenever it runs.</summary>
        public List<ProcessRule> Rules { get; set; } = new();
        public List<BenchRun> Benchmarks { get; set; } = new();
        public List<NetRun> NetRuns { get; set; } = new();
        public List<SpeedResult> SpeedRuns { get; set; } = new();
        /// <summary>Startup entries Lucado Booster switched off, with everything needed to switch them back on.</summary>
        public List<StartupEntry> StartupOff { get; set; } = new();
        public DateTime LastAutoClean { get; set; } = DateTime.MinValue;
        /// <summary>Games the user turned auto-boost off for, by exe path.</summary>
        public HashSet<string> Skipped { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Exes the user added by hand (games no launcher knows about).</summary>
        public List<string> Extra { get; set; } = new();
        public List<SessionReport> Sessions { get; set; } = new();
        public List<Change> Journal { get; set; } = new();
        public HudSettings Hud { get; set; } = new();
        public CrosshairSettings Crosshair { get; set; } = new();
        /// <summary>Shortcut keys that work anywhere, by what they do. Empty means none.</summary>
        public Dictionary<string, string> Hotkeys { get; set; } = new() { ["hud"] = "Ctrl+Alt+F", ["crosshair"] = "Ctrl+Alt+X", ["memory"] = "Ctrl+Alt+M", ["autopilot"] = "Ctrl+Alt+B" };
        public bool PauseServices { get; set; }
        public List<string> PausedServices { get; set; } = new() { "WSearch", "SysMain", "DiagTrack", "DoSvc", "MapsBroker", "WerSvc" };
        public List<string> CloseList { get; set; } = new();
        public bool ReopenAfter { get; set; } = true;
        public bool AutoStandby { get; set; }
        public int StandbyBelowMb { get; set; } = 1024;
        public string PingHost { get; set; } = "1.1.1.1";
        public bool CountFrames { get; set; } = true;
        /// <summary>Minutes played, by day and game.</summary>
        public Dictionary<string, Dictionary<string, double>> Played { get; set; } = new();
        public bool PlayedImported { get; set; }
        public int BreakEvery { get; set; }
        public int DailyLimit { get; set; }
        public int HeatAlert { get; set; } = 88;
        public bool DiskAlert { get; set; } = true;
        public DateTime LastDiskAlert { get; set; } = DateTime.MinValue;
        /// <summary>Games being tested with and without the boost, by folder.</summary>
        public HashSet<string> Trials { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public string HelpKey { get; set; } = "";
        public bool HelpUsed { get; set; }
        public long HelpSeen { get; set; }
        /// <summary>Lets this PC update the person's Game Junkies page. Never leaves with an export.</summary>
        public string SiteKey { get; set; } = "";
        public bool ShareGame { get; set; } = true;
        public bool ShareRig { get; set; } = true;
    }

    /// <summary>The numbers shown over a game.</summary>
    public sealed class HudSettings
    {
        public bool On { get; set; }
        public bool OnlyInGame { get; set; } = true;
        public string Corner { get; set; } = "TopLeft";      // TopLeft, TopRight, BottomLeft, BottomRight
        public string Layout { get; set; } = "Column";       // Column, Bar
        public double Scale { get; set; } = 1;
        public double Back { get; set; } = 0.7;             // how solid the background is
        public bool Fps { get; set; } = true;
        public bool Graph { get; set; } = true;
        public bool Cpu { get; set; } = true;
        public bool Gpu { get; set; } = true;
        public bool Ram { get; set; } = true;
        public bool Ping { get; set; }
        public bool Clock { get; set; }
        public bool Song { get; set; }                       // what Streamify is playing
    }

    public sealed class CrosshairSettings
    {
        public bool On { get; set; }
        public bool OnlyInGame { get; set; } = true;
        public string Shape { get; set; } = "Cross";         // Cross, Dot, CrossDot, Circle, T, X
        public string Color { get; set; } = "#4ADE80";
        public double Size { get; set; } = 10;
        public double Thickness { get; set; } = 2;
        public double Gap { get; set; } = 4;
        public double Opacity { get; set; } = 1;
        public bool Outline { get; set; } = true;
        public int X { get; set; }
        public int Y { get; set; }
    }

    public sealed class GameProfile
    {
        public string Priority { get; set; } = "High";        // High, AboveNormal, Normal
        public bool PowerPlan { get; set; } = true;
        public bool Timer { get; set; } = true;
        public bool Calm { get; set; } = true;
        public bool PerformanceCores { get; set; } = true;
        public bool NoFullscreenOptimizations { get; set; }
        public bool Gpu { get; set; } = true;
        public string Notes { get; set; } = "";
    }

    public sealed class ProcessRule
    {
        public string Name { get; set; } = "";                // process name without .exe
        public string Priority { get; set; } = "Normal";      // Idle, BelowNormal, Normal, AboveNormal, High
        public string Cores { get; set; } = "All";            // All, Performance, Efficiency
    }

    public sealed class BenchRun
    {
        public DateTime At { get; set; } = DateTime.Now;
        public double CpuSingle { get; set; }   // points, higher is better
        public double CpuMulti { get; set; }
        public double MemoryGBs { get; set; }
        public double DiskWriteMBs { get; set; }
        public double DiskReadMBs { get; set; }
        public string Note { get; set; } = "";
    }

    public sealed class NetRun
    {
        public DateTime At { get; set; } = DateTime.Now;
        public List<NetResult> Results { get; set; } = new();
    }

    public sealed class NetResult
    {
        public string Name { get; set; } = "";
        public string Host { get; set; } = "";
        public double AvgMs { get; set; }
        public double JitterMs { get; set; }
        public double LossPct { get; set; }
    }

    public sealed class StartupEntry
    {
        public string Name { get; set; } = "";
        public string Where { get; set; } = "";    // HKCU, HKLM, Folder, CommonFolder
        public string Command { get; set; } = "";  // the Run value, or the shortcut's path
        public DateTime At { get; set; } = DateTime.Now;
    }

    /// <summary>One thing Lucado Booster changed, with the value it replaced, so it can always be put back.</summary>
    public sealed class Change
    {
        public DateTime At { get; set; } = DateTime.Now;
        public string Kind { get; set; } = "";     // powerplan, priority, gpupref, timer
        public string Target { get; set; } = "";   // what it changed (a plan guid, a process, a registry value name)
        public string Before { get; set; } = "";   // the old value
        public string After { get; set; } = "";
        public string Label { get; set; } = "";    // how it reads in History
        public string Group { get; set; } = "";    // the tweak it belongs to, so a tweak can be undone on its own
        public bool Reverted { get; set; }
    }

    /// <summary>What happened while a boosted game ran.</summary>
    public sealed class SessionReport
    {
        public string Game { get; set; } = "";
        public DateTime Started { get; set; }
        public DateTime Ended { get; set; }
        public double AvgCpu { get; set; }
        public double PeakRamMb { get; set; }
        public int Calmed { get; set; }
        public List<string> Applied { get; set; } = new();
        public string Folder { get; set; } = "";
        public double AvgRamPct { get; set; }
        public int Demoted { get; set; }
        public List<int> Timeline { get; set; } = new();   // whole-PC CPU % every couple of seconds
        public List<int> GpuLine { get; set; } = new();
        public double PeakCpu { get; set; }
        public double PeakRamPct { get; set; }
        public double AvgGpu { get; set; }
        public int Processes { get; set; }
        public string Profile { get; set; } = "";
        public double AvgFps { get; set; }
        public double Low1 { get; set; }
        public double Low01 { get; set; }
        public List<int> FpsLine { get; set; } = new();
        public double PeakGpuTemp { get; set; }
        /// <summary>Played without the boost, as the other half of "does it help?".</summary>
        public bool Plain { get; set; }
        public List<StutterNote> Stutters { get; set; } = new();
        public List<SongNote> Songs { get; set; } = new();
        /// <summary>Whether stutters were looked for, so "none" can be told from "not measured".</summary>
        public bool Watched { get; set; }
    }

    public static class Store
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LucadoBooster");
        private static readonly string FilePath = Path.Combine(Dir, "state.json");
        private static readonly object Gate = new();
        public static AppState State { get; private set; } = new();
        public static GameProfile ProfileFor(Game g)
        {
            if (g == null) return new GameProfile();
            if (!State.Profiles.TryGetValue(g.Folder, out var p))
            {
                var s = State;
                p = new GameProfile { Priority = s.BoostPriority ? "High" : "Normal", PowerPlan = s.BoostPowerPlan, Timer = s.BoostTimer, Calm = s.CalmBackground, Gpu = s.BoostGpuPreference, PerformanceCores = s.PerformanceCores };
            }
            return p;
        }

        // what belongs to this PC or this person, and has no business on another one
        private static readonly string[] Stay = { "Journal", "StartupOff", "HelpKey", "HelpUsed", "HelpSeen", "SiteKey", "Pass", "Sessions", "Played", "PlayedImported", "Benchmarks", "NetRuns", "SpeedRuns", "LastDriverCheck", "LastDriverCount", "LastAutoClean", "LastDiskAlert" };

        /// <summary>Settings, game profiles, rules, the overlay and the crosshair in one file. No history and nothing personal.</summary>
        public static void Export(string path)
        {
            var o = JsonSerializer.SerializeToNode(State).AsObject(); foreach (string k in Stay) o.Remove(k);
            o["LucadoBooster"] = 1; File.WriteAllText(path, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }

        /// <summary>Takes the settings from a file and leaves everything else as it is. Returns what went wrong, or null.</summary>
        public static string Import(string path)
        {
            try
            {
                var from = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path)) as System.Text.Json.Nodes.JsonObject;
                if (from?["LucadoBooster"] == null) return "That isn't a Lucado Booster settings file.";
                var o = JsonSerializer.SerializeToNode(State).AsObject();
                foreach (var (k, v) in System.Linq.Enumerable.ToList(from)) if (o.ContainsKey(k) && Array.IndexOf(Stay, k) < 0) o[k] = v?.DeepClone();
                var next = JsonSerializer.Deserialize<AppState>(o); if (next == null) return "That file couldn't be read.";
                State = next; Repair(); Save(); return null;
            }
            catch { return "That file couldn't be read."; }
        }

        public static void Load()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                if (File.Exists(FilePath)) State = JsonSerializer.Deserialize<AppState>(File.ReadAllText(FilePath)) ?? new AppState();
            }
            catch
            {
                // an unreadable file is kept next to the new one, since it holds what's needed to undo things
                try { File.Copy(FilePath, FilePath + ".broken", true); } catch { }
                State = new AppState();
            }
            Repair();
        }

        private static void Repair()
        {
            // reading from the file drops the "upper and lower case are the same" rule for folder names, so put it back
            State.Profiles = new Dictionary<string, GameProfile>(State.Profiles ?? new(), StringComparer.OrdinalIgnoreCase);
            State.Played ??= new(); State.HelpKey ??= ""; State.SiteKey ??= "";
            State.Hud ??= new(); State.Crosshair ??= new(); State.Hotkeys ??= new(); State.CloseList ??= new(); State.PausedServices ??= new();
            State.Trials = new HashSet<string>(State.Trials ?? new(), StringComparer.OrdinalIgnoreCase);
            State.Skipped = new HashSet<string>(State.Skipped ?? new(), StringComparer.OrdinalIgnoreCase);
        }

        public static void Save()
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    // Keep the files small: the last 60 sessions and 400 changes are plenty.
                    if (State.Sessions.Count > 60) State.Sessions.RemoveRange(0, State.Sessions.Count - 60);
                    // Only changes that were already put back are dropped. One still in effect holds the old value, and undo needs it however old it is.
                    for (int i = 0, extra = State.Journal.Count - 400; i < State.Journal.Count && extra > 0;) if (State.Journal[i].Reverted) { State.Journal.RemoveAt(i); extra--; } else i++;
                    if (State.Benchmarks.Count > 40) State.Benchmarks.RemoveRange(0, State.Benchmarks.Count - 40);
                    if (State.NetRuns.Count > 40) State.NetRuns.RemoveRange(0, State.NetRuns.Count - 40);
                    if (State.SpeedRuns.Count > 40) State.SpeedRuns.RemoveRange(0, State.SpeedRuns.Count - 40);
                    string tmp = FilePath + ".tmp";
                    string text; lock (State.Played) text = JsonSerializer.Serialize(State, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(tmp, text);
                    File.Move(tmp, FilePath, true);
                }
                catch { /* a missed save is retried on the next change */ }
            }
        }
    }
}
