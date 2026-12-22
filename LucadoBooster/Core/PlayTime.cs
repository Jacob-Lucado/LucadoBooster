using System;
using System.Collections.Generic;
using System.Linq;

namespace LucadoBooster.Core
{
    /// <summary>Counts how long each game was played per day, and speaks up about breaks, a daily limit, heat and a full drive.</summary>
    public static class PlayTime
    {
        /// <summary>Something to show over the game: a title and a line of text.</summary>
        public static event Action<string, string> Nudge;
        private static DateTime _last = DateTime.MinValue, _saved = DateTime.Now, _hotSince = DateTime.MinValue, _hotTold = DateTime.MinValue;
        private static double _sinceBreak;   // seconds in a row
        private static string _limitTold = "";
        private static DateTime _ended = DateTime.MinValue;

        public static string Key(DateTime d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        private static Dictionary<string, Dictionary<string, double>> Days => Store.State.Played;

        /// <summary>Sessions recorded before play time was counted, added once.</summary>
        public static void Start()
        {
            if (Store.State.PlayedImported) return;
            lock (Days) foreach (var s in Store.State.Sessions) Put(s.Started, s.Game, (s.Ended - s.Started).TotalMinutes);
            Store.State.PlayedImported = true; Store.Save();
        }

        private static void Put(DateTime day, string game, double minutes)
        {
            if (minutes <= 0 || string.IsNullOrWhiteSpace(game)) return;
            if (!Days.TryGetValue(Key(day), out var d)) Days[Key(day)] = d = new();
            d[game] = d.GetValueOrDefault(game) + minutes;
            foreach (string old in Days.Keys.OrderBy(k => k).Take(Math.Max(0, Days.Count - 400)).ToList()) Days.Remove(old); // a bit over a year
        }

        public static double Minutes(DateTime day, string game = null) { lock (Days) return Days.TryGetValue(Key(day), out var d) ? game == null ? d.Values.Sum() : d.GetValueOrDefault(game) : 0; }
        public static List<(string game, double minutes)> Games(int days)
        {
            lock (Days) return Enumerable.Range(0, days).Select(i => Key(DateTime.Today.AddDays(-i))).Where(Days.ContainsKey).SelectMany(k => Days[k]).GroupBy(x => x.Key).Select(g => (g.Key, g.Sum(x => x.Value))).OrderByDescending(x => x.Item2).ToList();
        }

        /// <summary>The autopilot calls this every couple of seconds while a game is running.</summary>
        public static void Playing(string game)
        {
            var now = DateTime.Now; double sec = (now - _last).TotalSeconds;
            if (_last == DateTime.MinValue && now - _ended > TimeSpan.FromMinutes(10)) _sinceBreak = 0; // ten minutes away counts as a break
            _last = now;
            if (sec <= 0 || sec > 60) return; // the first look, or the PC was asleep
            lock (Days) Put(now, game, sec / 60);
            _sinceBreak += sec;
            var s = Store.State;
            if (s.BreakEvery > 0 && _sinceBreak >= s.BreakEvery * 60) { _sinceBreak = 0; Nudge?.Invoke("Time for a break", $"You've been playing for {Text(s.BreakEvery)}. Stretch, get some water, rest your eyes."); }
            if (s.DailyLimit > 0 && _limitTold != Key(now) && Minutes(now) >= s.DailyLimit) { _limitTold = Key(now); Nudge?.Invoke("That's your limit for today", $"You've played {Text(Minutes(now))}. You picked this limit on the Play time page."); }
            if (s.HeatAlert > 0 && Gpu.Has && Gpu.Temp >= s.HeatAlert)
            {
                if (_hotSince == DateTime.MinValue) _hotSince = now;
                // a short spike is normal, half a minute isn't
                if (now - _hotSince > TimeSpan.FromSeconds(30) && now - _hotTold > TimeSpan.FromMinutes(15)) { _hotTold = now; Nudge?.Invoke("Your graphics card is hot", $"It's been at {Gpu.Temp:0} °C or so for a while. Check the fans and dust, or cap your frame rate."); }
            }
            else _hotSince = DateTime.MinValue;
            if (now - _saved > TimeSpan.FromMinutes(5)) { _saved = now; Store.Save(); }
        }

        public static void Stopped() { _last = DateTime.MinValue; _ended = DateTime.Now; }
        public static void Show(string title, string text) => Nudge?.Invoke(title, text);

        /// <summary>Tells once a day when the Windows drive is nearly full. Games and updates start failing there.</summary>
        public static void CheckDisk()
        {
            if (!Store.State.DiskAlert || Store.State.LastDiskAlert.Date == DateTime.Today) return;
            try
            {
                var c = new System.IO.DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory));
                if (c.AvailableFreeSpace > 10L << 30) return;
                Store.State.LastDiskAlert = DateTime.Now; Store.Save();
                Nudge?.Invoke("Your Windows drive is almost full", $"{Hw.Size(c.AvailableFreeSpace)} left. Open Storage in Lucado Booster to free some.");
            }
            catch { }
        }

        public static string Text(double minutes) => minutes < 1 ? "0 min" : minutes < 60 ? $"{minutes:0} min" : $"{(int)(minutes / 60)} h{((int)minutes % 60 == 0 ? "" : $" {(int)minutes % 60} min")}";
    }
}
