using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LucadoBooster.Core
{
    public sealed class Finding
    {
        public string Title = "", Detail = "", Level = "Worth fixing"; // Fix now, Worth fixing, Note
        public int Cost;                                                 // points off the condition score
        public string Page;                                              // where to go when it takes more than one click
        public Func<string> Fix;                                         // null when there's nothing to click
    }

    /// <summary>Looks the PC over and lists what's holding it back, each with a fix where one is safe to offer.</summary>
    public static class Findings
    {
        public static List<Finding> Check()
        {
            var f = new List<Finding>();
            void Tw(string id, string title, string detail, int cost, string level = "Worth fixing")
            {
                var t = Tweaks.All.FirstOrDefault(x => x.Id == id);
                if (t == null || !t.Fits() || t.Applied) return;
                f.Add(new Finding { Title = title, Detail = detail, Cost = cost, Level = level, Fix = t.Locked ? null : () => Tweaks.ApplyOne(t) });
            }

            if (Hw.RefreshMax > Hw.RefreshNow)
                f.Add(new Finding { Title = $"Your screen is running at {Hw.RefreshNow} Hz but can do {Hw.RefreshMax} Hz", Detail = "Every game is capped by this. It's the single biggest free upgrade on this PC.", Level = "Fix now", Cost = 14, Fix = () => Hw.SetMaxRefresh() ? null : "Windows didn't accept the change. Set it in Settings, Display, Advanced display." });
            if (Live.Ram >= 85)
                f.Add(new Finding { Title = $"Memory is {Live.Ram:0}% full", Detail = "When RAM runs out Windows starts trimming programs, which is what a stutter late in a match feels like. Close browsers or let the booster trim them.", Level = "Fix now", Cost = 10, Fix = () => { Memory.TrimAll(); return null; } });
            else if (Hw.RamBytes > 0 && Hw.RamBytes < 15L * 1024 * 1024 * 1024)
                f.Add(new Finding { Title = $"{Hw.RamBytes / 1073741824.0:0} GB of RAM", Detail = "16 GB is the floor for most new games. Keep browsers closed while you play, or let ease-background-apps do it for you.", Level = "Note", Cost = 4 });
            if (Hw.MemorySticks == 1)
                f.Add(new Finding { Title = "One stick of RAM", Detail = "A single stick runs in single channel, which halves memory bandwidth. A matching second stick can add real frames in CPU-heavy games.", Level = "Note", Cost = 3 });
            try
            {
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
                double free = d.AvailableFreeSpace / (double)d.TotalSize;
                if (free < 0.1) f.Add(new Finding { Title = $"Your system drive is {100 - free * 100:0}% full", Detail = "Windows needs room for updates, the page file and shader caches. Clean up or move a game to another drive.", Level = "Fix now", Cost = 10, Page = "storage" });
            }
            catch { }
            foreach (var d in DriveHealth.Last ?? new()) if (d.Bad) f.Add(new Finding { Title = $"{d.Name} may be failing", Detail = "The drive itself reports a problem. Back up what matters today, then see the details on the Storage page.", Level = "Fix now", Cost = 20, Page = "storage" });
            foreach (var c in (Crashes.Last ?? new()).Where(c => c.Pc && c.Kind is "gpu" or "blue" or "hardware" or "memory").Where(c => c.When.Count(w => DateTime.Now - w < TimeSpan.FromDays(14)) >= (c.Kind == "blue" ? 1 : 2)).Take(3))
                f.Add(new Finding { Title = $"{c.Title}, {c.When.Count} time{(c.When.Count == 1 ? "" : "s")} this month", Detail = $"{c.What} {c.Try}", Level = "Worth fixing", Cost = 8, Page = "crashes" });
            Tw("plan-high", "Windows is saving power", "The High performance plan keeps the CPU ready. Autopilot switches to it during games, this makes it permanent.", 4);
            Tw("dvr-off", "Background game recording is on", "Xbox Game Bar is recording the last few minutes behind every game.", 7);
            Tw("gamemode", "Game Mode is off", "Windows Update and maintenance can run in the middle of a game.", 6);
            Tw("mmcss-games", "Games don't go first yet", "Windows can put games ahead of other work on the CPU and graphics card. Right now it doesn't.", 4);
            Tw("mouse-accel", "Mouse acceleration is on", "The same hand movement lands in different places depending on speed.", 4);
            Tw("cpu-max", "The CPU is capped below 100%", "Something set the maximum processor state lower, which turns boost clocks off.", 8, "Fix now");
            Tw("sticky", "Sticky Keys pops up when you tap Shift", "Five taps on Shift throws you out to the desktop.", 2);
            if (Store.State.LastDriverCount > 0 && DateTime.Now - Store.State.LastDriverCheck < TimeSpan.FromDays(14))
                f.Add(new Finding { Title = $"{Store.State.LastDriverCount} driver update{(Store.State.LastDriverCount == 1 ? "" : "s")} waiting", Detail = "Windows Update has newer drivers for this PC. Install them on the Drivers page.", Level = "Worth fixing", Cost = 5, Page = "drivers" });
            var gpuDate = GpuDriverDate();
            if (gpuDate != DateTime.MinValue && (DateTime.Now - gpuDate).TotalDays > 120)
                f.Add(new Finding { Title = $"Your graphics driver is {(int)(DateTime.Now - gpuDate).TotalDays / 30} months old", Detail = "New drivers fix crashes and add performance for recent games. Check the Drivers page or your graphics card's app.", Level = "Worth fixing", Cost = 6, Page = "drivers" });
            if (SystemInformation.OnBattery) f.Add(new Finding { Title = "Running on battery", Detail = "Laptops cut CPU and GPU power hard on battery. Plug in for games.", Level = "Note", Cost = 0 });
            int startup = StartupApps.List().Count(e => e.Enabled);
            if (startup > 12) f.Add(new Finding { Title = $"{startup} programs start with Windows", Detail = "Every one is running in the background while you play. Switch off the ones you don't need on the Startup apps page.", Level = "Worth fixing", Cost = 4, Page = "startup" });
            if (!Native.IsAdmin) f.Add(new Finding { Title = "Running without administrator rights", Detail = "Everything here works, but machine-wide tweaks stay locked until Lucado Booster is restarted as administrator.", Level = "Note", Cost = 0, Fix = () => { Elevation.Restart(); return null; } });
            return f.OrderBy(x => x.Level == "Fix now" ? 0 : x.Level == "Worth fixing" ? 1 : 2).ThenByDescending(x => x.Cost).ToList();
        }

        private static DateTime _gpuDate = DateTime.MaxValue;
        public static DateTime GpuDriverDate()
        {
            if (_gpuDate != DateTime.MaxValue) return _gpuDate;
            _gpuDate = Drivers.Installed().FirstOrDefault(d => d.Class == "DISPLAY" && !d.Device.Contains("Basic"))?.Date ?? DateTime.MinValue;
            return _gpuDate;
        }

        public static int Score(List<Finding> f) => Math.Clamp(100 - f.Sum(x => x.Cost), 0, 100);

        public static string Verdict(int score) => score >= 95 ? "Ready to race" : score >= 85 ? "Nearly ready" : score >= 70 ? "Give it a tune-up" : score >= 50 ? "Bring it into the pits" : "Leave it on the jacks";
    }
}
