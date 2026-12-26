using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace LucadoBooster.Core
{
    /// <summary>
    /// Runs on its own: every two seconds it looks for a game from the library, boosts it the moment it starts, keeps notes
    /// on how the session went, and puts everything back when the game closes. It also rescans the library every hour and
    /// cleans up once a week if that's turned on. The streamer never has to open the window.
    /// </summary>
    public static class Autopilot
    {
        public static event Action Changed;
        /// <summary>The weekly driver check found gaming driver updates (the tray shows a note).</summary>
        public static event Action<int> DriversFound;
        private static volatile bool _driverBusy;
        private static DateTime _driverRetry = DateTime.MinValue;
        public static List<Game> Library { get; private set; } = new();
        public static Game Current { get; private set; }
        public static Process CurrentProcess { get; private set; }
        public static DateTime CurrentSince { get; private set; }
        /// <summary>This session is being played without the boost, to compare against.</summary>
        public static bool Plain { get; private set; }
        public static List<string> CurrentApplied => Plain ? new List<string> { "Playing without the boost for the test" } : _booster?.Applied ?? new List<string>();

        private static Timer _timer;
        private static Booster _booster;
        private static DateTime _lastScan = DateTime.MinValue;
        private static TimeSpan _lastCpu;
        private static DateTime _lastSample;
        private static double _cpuSum, _peakRam, _peakSys, _peakRamPct, _gpuSum, _peakTemp;
        private static DateTime _heard;
        private static readonly List<int> _line = new(), _gline = new(), _fline = new();
        private static int _samples, _gsamples;
        private static readonly object Gate = new();

        public static void Start()
        {
            // A crash mid-game can leave a power plan or GPU choice behind. Put it back first.
            if (Store.State.Journal.Any(c => !c.Reverted && string.IsNullOrEmpty(c.Group))) Booster.UndoAll();
            // the weekly clean-up counts from the first time the app runs, not from the moment it opens
            if (Store.State.LastAutoClean == DateTime.MinValue) { Store.State.LastAutoClean = DateTime.Now; Store.Save(); }
            Rescan();
            _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        }

        public static void Stop()
        {
            _timer?.Dispose();
            lock (Gate) End(false);
        }

        public static void Rescan()
        {
            Library = Games.Scan();
            _lastScan = DateTime.Now;
            Changed?.Invoke();
        }

        private static void Tick()
        {
            lock (Gate)
            {
                try
                {
                    if (DateTime.Now - _lastScan > TimeSpan.FromHours(1)) Rescan();
                    if (Store.State.AutoCleanWeekly && DateTime.Now - Store.State.LastAutoClean > TimeSpan.FromDays(7) && Current == null)
                    {
                        Cleaner.Clean(Cleaner.Find().Where(x => x.Safe).ToList());
                        Store.State.LastAutoClean = DateTime.Now; Store.Save();
                    }

                    PlayTime.CheckDisk();
                    if (Current == null && Store.State.DriverAutoCheck && DateTime.Now - Store.State.LastDriverCheck > TimeSpan.FromDays(7) && !_driverBusy && DateTime.Now > _driverRetry)
                    {
                        _driverBusy = true;
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            try
                            {
                                var found = Drivers.Check().Where(d => d.Gaming).ToList();
                                if (found.Count > 0)
                                {
                                    DriversFound?.Invoke(found.Count);
                                    if (Store.State.DriverAutoInstall && Native.IsAdmin && Current == null) Drivers.Install(found, _ => { });
                                }
                            }
                            catch { _driverRetry = DateTime.Now.AddHours(2); } // offline or Windows Update is busy: not again for a while
                            finally { _driverBusy = false; }
                        });
                    }

                    if (Current != null)
                    {
                        if (Gone(CurrentProcess)) { End(); Changed?.Invoke(); return; }
                        Sample(); PlayTime.Playing(Current.Name);
                        return;
                    }
                    if (!Store.State.AutoBoost || Library.Count == 0) return;

                    foreach (var p in Process.GetProcesses())
                    {
                        bool keep = false;
                        try
                        {
                            if (p.Id <= 4 || Booster.Protected.Contains(p.ProcessName)) continue;
                            string exe = Booster.Exe(p);
                            var g = Games.Owner(Library, exe);
                            if (g == null || Store.State.Skipped.Contains(g.Folder)) continue;
                            // Wait for a real window, so launchers and shader compilers that start first don't get the boost.
                            if (p.MainWindowHandle == IntPtr.Zero) continue;
                            keep = true; Begin(p, g);
                            Changed?.Invoke();
                            return;
                        }
                        catch { }
                        finally { if (!keep) p.Dispose(); }
                    }
                }
                catch { }
            }
        }

        /// <summary>Whether the game has closed. Anti-cheat can refuse the direct question, so then look for it in the process list.</summary>
        private static bool Gone(Process p)
        {
            if (p == null) return true;
            try { return p.HasExited; }
            catch
            {
                try { using var again = Process.GetProcessById(p.Id); return Native.ProcessPath(again.Id).Length == 0; } catch { return true; }
            }
        }

        private static void Begin(Process p, Game g)
        {
            Current = g; CurrentProcess = p; CurrentSince = DateTime.Now;
            _cpuSum = 0; _peakRam = 0; _samples = 0; _gsamples = 0; _peakSys = 0; _peakRamPct = 0; _gpuSum = 0; _line.Clear(); _gline.Clear(); _fline.Clear(); _peakTemp = 0; Soundtrack.Begin(); _heard = DateTime.UtcNow;
            if (Store.State.CountFrames) { Frames.Watch(p.Id); if (Frames.Listening) Stutters.Start(p.Id); }
            // in a test, every other session is played plain
            var before = Store.State.Trials.Contains(g.Folder) ? Trial.Runs(g) : null;
            Plain = before is { Count: > 0 } && !before[^1].Plain;
            try { _lastCpu = p.TotalProcessorTime; } catch { _lastCpu = TimeSpan.Zero; }
            _lastSample = DateTime.Now;
            _booster = new Booster();
            if (!Plain) _booster.Apply(p, g);
            HelpDesk.Note(Plain ? $"Started {g.Name} without the boost" : $"Boosted {g.Name}");
        }

        private static void Sample()
        {
            try
            {
                // the black box: the whole PC's load, for the chart on the Sessions page
                _line.Add((int)Live.Cpu); _gline.Add((int)Live.Gpu); _gpuSum += Live.Gpu; _gsamples++;
                double fps = Frames.Now().fps; { var t = DateTime.UtcNow; Soundtrack.Tick(Math.Clamp((t - _heard).TotalSeconds, 0, 10), fps); _heard = t; }
                if (fps > 0 || _fline.Count > 0) _fline.Add((int)fps);
                if (Gpu.Has) _peakTemp = Math.Max(_peakTemp, Gpu.Temp);
                double cleared = Plain ? 0 : Standby.Watch(); if (cleared > 100) Balancer.Say($"Memory was running low, cleared {cleared / 1024:0.0} GB of cached files");
                _peakSys = Math.Max(_peakSys, Live.Cpu); _peakRamPct = Math.Max(_peakRamPct, Live.Ram);
                CurrentProcess.Refresh();
                var cpu = CurrentProcess.TotalProcessorTime;
                double wall = (DateTime.Now - _lastSample).TotalMilliseconds;
                if (wall > 0) { _cpuSum += (cpu - _lastCpu).TotalMilliseconds / wall / Environment.ProcessorCount * 100; _samples++; }
                _lastCpu = cpu; _lastSample = DateTime.Now;
                _peakRam = Math.Max(_peakRam, CurrentProcess.WorkingSet64 / 1048576.0);
            }
            catch { /* a protected game keeps its own numbers to itself */ }
        }

        /// <summary>Long sessions are boiled down to at most 400 points by averaging neighbors, so the file stays small.</summary>
        private static List<int> Squeeze(List<int> src)
        {
            if (src.Count <= 400) return new List<int>(src);
            var o = new List<int>(400); double step = src.Count / 400.0;
            for (int i = 0; i < 400; i++) { int a = (int)(i * step), b = Math.Max(a + 1, (int)((i + 1) * step)); o.Add((int)src.Skip(a).Take(b - a).Average()); }
            return o;
        }

        private static void End(bool update = true)
        {
            if (Current == null) return;
            PlayTime.Stopped(); HelpDesk.Note($"{Current.Name} closed");
            var report = new SessionReport
            {
                Game = Current.Name, Started = CurrentSince, Ended = DateTime.Now,
                AvgCpu = _samples > 0 ? Math.Round(_cpuSum / _samples, 1) : 0, PeakRamMb = Math.Round(_peakRam),
                Calmed = _booster?.CalmedCount ?? 0, Applied = new List<string>(CurrentApplied),
                Folder = Current.Folder, Timeline = Squeeze(_line), GpuLine = Squeeze(_gline), PeakCpu = Math.Round(_peakSys), PeakRamPct = Math.Round(_peakRamPct),
                AvgGpu = _gsamples > 0 ? Math.Round(_gpuSum / _gsamples) : 0, Processes = (int)Live.Procs, Demoted = Balancer.Demoted
            };
            var fr = Frames.Session();
            report.AvgFps = Math.Round(fr.avg, 1); report.Low1 = Math.Round(fr.low1, 1); report.Low01 = Math.Round(fr.low01, 1); report.FpsLine = Squeeze(_fline); report.PeakGpuTemp = _peakTemp;
            report.Plain = Plain; report.Watched = fr.frames >= 200; report.Stutters = Stutters.Found.OrderByDescending(x => x.Ms).Take(80).OrderBy(x => x.At).ToList(); Stutters.Stop();
            report.Songs = Soundtrack.End();
            Frames.Close();
            _booster?.Revert();
            if (report.Ended - report.Started > TimeSpan.FromSeconds(30)) Store.State.Sessions.Add(report);
            Account.Ended(report, Current);
            Store.Save();
            CurrentProcess?.Dispose();
            Current = null; CurrentProcess = null; _booster = null; Plain = false;
            if (update) Updater.GameEnded(); // not while quitting, or the update would start the app again
        }
    }
}
