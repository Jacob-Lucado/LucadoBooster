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
        public DateTime LastAutoClean { get; set; } = DateTime.MinValue;
        /// <summary>Games the user turned auto-boost off for, by exe path.</summary>
        public HashSet<string> Skipped { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Exes the user added by hand (games no launcher knows about).</summary>
        public List<string> Extra { get; set; } = new();
        public List<SessionReport> Sessions { get; set; } = new();
        public List<Change> Journal { get; set; } = new();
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
    }

    public static class Store
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LucadoBooster");
        private static readonly string FilePath = Path.Combine(Dir, "state.json");
        private static readonly object Gate = new();
        public static AppState State { get; private set; } = new();

        public static void Load()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                if (File.Exists(FilePath)) State = JsonSerializer.Deserialize<AppState>(File.ReadAllText(FilePath)) ?? new AppState();
            }
            catch { State = new AppState(); }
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
                    if (State.Journal.Count > 400) State.Journal.RemoveRange(0, State.Journal.Count - 400);
                    string tmp = FilePath + ".tmp";
                    File.WriteAllText(tmp, JsonSerializer.Serialize(State, new JsonSerializerOptions { WriteIndented = true }));
                    File.Move(tmp, FilePath, true);
                }
                catch { /* a missed save is retried on the next change */ }
            }
        }
    }
}
