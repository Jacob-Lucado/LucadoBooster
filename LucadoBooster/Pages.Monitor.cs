using LucadoBooster.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static LucadoBooster.Ui;

namespace LucadoBooster
{
    public partial class MainWindow
    {
        // =============== Autopilot ===============
        private void PilotPage()
        {
            var s = Store.State;
            Head("Autopilot", "Runs on its own from the tray. Start a game from any launcher and it gets its profile; close it and everything goes back.");
            Add(Card(Stack(
                Switch("Auto-boost games", $"Watching {Autopilot.Library.Count} games from Steam, Epic, GOG, Xbox, Riot, Ubisoft, Battle.net, EA and the ones you added.", s.AutoBoost, v => { s.AutoBoost = v; Store.Save(); UpdateChrome(); }),
                Switch("Wave slow traffic aside", "While you play, a background program that hogs the CPU has to let your game past until it settles down.", s.ProBalance, v => { s.ProBalance = v; Store.Save(); }),
                Switch("Focus boost", "The window you're using gets above-normal priority while it's in front, and goes back when you switch away.", s.FocusBoost, v => { s.FocusBoost = v; Store.Save(); }),
                Switch("Pin games to performance cores", Hw.Hybrid ? $"Your CPU has {Hw.PCores} performance and {Hw.ECores} efficiency cores. Games stay on the fast ones." : "Your CPU has one kind of core, so there's nothing to pin to. Leave it on in case that changes.", s.PerformanceCores, v => { s.PerformanceCores = v; Store.Save(); }),
                Switch("Count frames", Native.IsAdmin ? "Records the frame rate of every session, with the slowest 1% and 0.1%. Windows reports the frames; nothing touches the game." : "Needs administrator rights.", s.CountFrames, v => { s.CountFrames = v; Store.Save(); }),
                Switch("Pause notifications while playing", "Windows pop-ups are held until the game closes.", s.QuietNotifications, v => { s.QuietNotifications = v; Store.Save(); }),
                Switch("Hold a 0.5 ms timer all the time", "Normally it's held only while a game runs. Some people like it on the desktop too. Costs a little battery.", s.HoldTimerAlways, v => { s.HoldTimerAlways = v; Store.Save(); if (!v) Native.HoldFastTimer(false); }),
                Switch("Power saver when I'm away", $"After {s.IdleMinutes} minutes without mouse or keyboard (and no game), switch to Power saver. Your plan comes back the moment you return.", s.IdlePowerSaver, v => { s.IdlePowerSaver = v; Store.Save(); }),
                Row(T("Away after", 13, "Muted", null, new Thickness(0, 4, 10, 0)), Seg(new[] { ("5", "5 min"), ("15", "15 min"), ("30", "30 min"), ("60", "1 hour") }, s.IdleMinutes.ToString(), v => { s.IdleMinutes = int.Parse(v); Store.Save(); })))));
            Add(Card(Stack(H2("Default game profile"), Sub("Used for every game you haven't set up on its own. Open a game on the Games page to change just that one."),
                Switch("Fastest power plan", "", s.BoostPowerPlan, v => { s.BoostPowerPlan = v; Store.Save(); }),
                Switch("High priority", "", s.BoostPriority, v => { s.BoostPriority = v; Store.Save(); }),
                Switch("0.5 ms timer", "", s.BoostTimer, v => { s.BoostTimer = v; Store.Save(); }),
                Switch("High performance GPU", "", s.BoostGpuPreference, v => { s.BoostGpuPreference = v; Store.Save(); }),
                Switch("Ease background apps", "Browsers, cloud sync and updaters drop to below normal. OBS, Discord, Streamify and VR apps are never touched.", s.CalmBackground, v => { s.CalmBackground = v; Store.Save(); }),
                Switch("Free their memory too", "", s.TrimOnLaunch, v => { s.TrimOnLaunch = v; Store.Save(); }))));
            MakeRoom();
            var log = Stack(H2("What it's been doing"));
            lock (Balancer.Log) foreach (string l in Enumerable.Reverse(Balancer.Log).Take(40)) log.Children.Add(Mono(l, 12, "Muted"));
            if (Balancer.Log.Count == 0) log.Children.Add(Sub("Nothing yet. Traffic control, rules and idle power show up here as they happen."));
            Add(Card(log));
            Add(Card(Stack(H2("Never touched"), Sub("Anti-cheat (BattlEye, Easy Anti-Cheat, Vanguard, FACEIT, EA AntiCheat), Windows system processes, game files and drivers. Every change uses settings you could make yourself in Windows, and every one is undoable."))));
        }

        // =============== Processes ===============
        private string _procFilter = "";
        private void ProcessesPage()
        {
            Head("Processes", "What's running, heaviest first. Change a priority or cores now, or press Keep to make it stick every time that program starts.");
            var samples = new Dictionary<int, TimeSpan>(); var at = DateTime.Now;
            var find = new TextBox { Text = _procFilter, Tag = "Find a program", Width = 280, Margin = new Thickness(0, 4, 8, 4), VerticalAlignment = VerticalAlignment.Center };
            var list = new StackPanel();
            find.TextChanged += (_, _) => { _procFilter = find.Text; Fill(); };
            Add(Row(find, Btn("Free memory", () => Toast($"Freed {Hw.Size(Math.Max(0, Memory.TrimAll()))} of memory.")), Btn("Refresh", Fill)));
            Add(new Border { Height = 12 });
            Add(list);
            if (Store.State.Rules.Count > 0)
            {
                var rules = Stack(H2("Kept rules"));
                foreach (var r in Store.State.Rules.ToList())
                {
                    var d = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                    var del = Btn("Remove", () => { Store.State.Rules.Remove(r); Store.Save(); Render(); }, false, true); DockPanel.SetDock(del, Dock.Right); d.Children.Add(del);
                    d.Children.Add(T($"{r.Name} · {r.Priority}{(r.Cores == "All" ? "" : " · " + r.Cores + " cores")}"));
                    rules.Children.Add(d);
                }
                Add(Card(rules));
            }
            void Fill()
            {
                list.Children.Clear();
                var rows = new List<(Process p, double cpu, long ram)>();
                var now = DateTime.Now;
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.Id <= 4) continue;
                        if (_procFilter.Length > 0 && !p.ProcessName.Contains(_procFilter, StringComparison.OrdinalIgnoreCase)) continue;
                        double cpu = 0; var t = p.TotalProcessorTime;
                        if (samples.TryGetValue(p.Id, out var prev)) cpu = (t - prev).TotalMilliseconds / Math.Max(1, (now - at).TotalMilliseconds) / Environment.ProcessorCount * 100;
                        samples[p.Id] = t;
                        rows.Add((p, cpu, p.WorkingSet64));
                    }
                    catch { }
                }
                at = now;
                foreach (var (p, cpu, ram) in rows.OrderByDescending(r => r.cpu).ThenByDescending(r => r.ram).Take(60))
                {
                    bool prot = Booster.Protected.Contains(p.ProcessName);
                    string prio; try { prio = Balancer.Pretty(p.PriorityClass); } catch { prio = "?"; }
                    var d = new DockPanel();
                    var actions = new WrapPanel();
                    if (!prot)
                    {
                        foreach (var (lbl, cls) in new[] { ("Low", ProcessPriorityClass.BelowNormal), ("Normal", ProcessPriorityClass.Normal), ("Above", ProcessPriorityClass.AboveNormal), ("High", ProcessPriorityClass.High) })
                            actions.Children.Add(Btn(lbl, () => { try { p.PriorityClass = cls; Toast($"{p.ProcessName} set to {Balancer.Pretty(cls)}"); } catch (Exception e) { Toast($"Windows refused: {e.Message}"); } Fill(); }, false, true));
                        if (Hw.Hybrid) actions.Children.Add(Btn("P cores", () => { try { p.ProcessorAffinity = (IntPtr)(long)Hw.PMask; Toast($"{p.ProcessName} pinned to performance cores"); } catch (Exception e) { Toast(e.Message); } }, false, true));
                        actions.Children.Add(Btn("Keep", () =>
                        {
                            string pr; try { pr = p.PriorityClass.ToString(); } catch { pr = "Normal"; }
                            Store.State.Rules.RemoveAll(r => r.Name.Equals(p.ProcessName, StringComparison.OrdinalIgnoreCase));
                            Store.State.Rules.Add(new ProcessRule { Name = p.ProcessName, Priority = pr, Cores = "All" }); Store.Save(); Toast($"Kept: {p.ProcessName} stays {pr} from now on."); Render();
                        }, false, true));
                        actions.Children.Add(Btn("End", () => { if (MessageBox.Show(this, $"End {p.ProcessName}? Anything unsaved in it is lost.", "Lucado Booster", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { try { p.Kill(); } catch (Exception e) { Toast(e.Message); } Fill(); } }, false, true));
                    }
                    else actions.Children.Add(Tag(p.ProcessName.Contains("anti", StringComparison.OrdinalIgnoreCase) || p.ProcessName.StartsWith("BE") || p.ProcessName == "vgc" ? "anti-cheat, left alone" : "protected", "Muted"));
                    DockPanel.SetDock(actions, Dock.Right); d.Children.Add(actions);
                    var name = Titled();
                    name.Children.Add(T(p.ProcessName, 13.5, "Text", FontWeights.SemiBold));
                    if (Autopilot.CurrentProcess?.Id == p.Id) name.Children.Add(Tag("game", "Good"));
                    d.Children.Add(Stack(name, Mono($"pid {p.Id} · {cpu:0.0}% cpu · {ram / 1048576.0:0} MB · {prio}", 11.5, "Muted")));
                    if (!prot) Fold(d, actions, 620, new Thickness(0, 8, 0, 0));
                    list.Children.Add(Card(d, new Thickness(0, 0, 0, 6), 10));
                }
            }
            Fill();
        }

        // =============== Sessions (black box) ===============
        private void SessionsPage()
        {
            var all = Store.State.Sessions;
            var top = Stack(Label("Race recorder"), T(Autopilot.Current != null ? $"Recording {Autopilot.Current.Name}" : "Waiting", 24, "Text", FontWeights.Bold),
                Sub("Starts when autopilot boosts a game, stops when you close it. It only records boosted games, and the recordings stay on this PC."));
            if (Autopilot.Current != null) { var sp = new Spark { Source = () => Live.CpuHist, Height = 60 }; _live.Add(sp.InvalidateVisual); top.Children.Add(sp); }
            Add(Card(top));
            if (WeekCard() is { } week) Add(week); if (YearCard() is { } yr) Add(yr); Add(Suspects());
            if (all.Count == 0) { Add(Card(Sub("No sessions yet. Play a game from your library with autopilot on and it shows up here afterwards."))); return; }

            Add(T($"By game · {all.Select(x => x.Game).Distinct().Count()}", 12, "Muted", FontWeights.Bold, new Thickness(0, 4, 0, 8)));
            foreach (var g in all.GroupBy(x => x.Game).OrderByDescending(g => g.Sum(x => (x.Ended - x.Started).TotalHours)))
            {
                var runs = g.ToList(); double hrs = runs.Sum(x => (x.Ended - x.Started).TotalHours);
                var d = new DockPanel();
                var stats = Stack(KV("CPU average", $"{runs.Average(x => x.AvgCpu):0}%"), KV("GPU average", $"{runs.Average(x => x.AvgGpu):0}%"), KV("Peak memory", $"{runs.Max(x => x.PeakRamPct):0}%"), runs.Any(x => x.AvgFps > 0) ? KV("Average FPS", $"{runs.Where(x => x.AvgFps > 0).Average(x => x.AvgFps):0}", "Good") : null);
                stats.Width = 230; DockPanel.SetDock(stats, Dock.Right); d.Children.Add(stats);
                string compare = runs.Count < 2 ? "One run so far, nothing to compare yet." : Compare(runs);
                if (runs.Any(x => x.Plain)) compare = Trial.Check(runs.Where(x => x.AvgFps > 0 && (x.Ended - x.Started).TotalMinutes >= 5).ToList()).Verdict;
                d.Children.Add(Stack(T(g.Key, 16, "Text", FontWeights.Bold), Row(Chip($"{runs.Count} run{(runs.Count == 1 ? "" : "s")} · {Hours(hrs)}")), Sub(compare)));
                Add(Card(d, new Thickness(0, 0, 0, 8)));
            }

            Add(T($"Recorded sessions · {all.Count} kept", 12, "Muted", FontWeights.Bold, new Thickness(0, 10, 0, 8)));
            foreach (var r in Enumerable.Reverse(all).Take(25))
            {
                var line = r.Timeline.Select(x => (double)x).ToList(); var gl = r.GpuLine.Select(x => (double)x).ToList();
                var cpu = new Spark { Source = () => line, Height = 60 }; var gpu = new Spark { Source = () => gl, Height = 60, Stroke = B("Good"), Fill = false };
                var chart = new Grid(); chart.Children.Add(cpu); chart.Children.Add(gpu);
                var d = new DockPanel();
                if (r.FpsLine.Count > 1) { var fl = r.FpsLine.Select(x => (double)x).ToList(); chart.Children.Add(new Spark { Source = () => fl, Height = 60, Stroke = B("Warn"), Fill = false, AutoMax = true }); }
                var stats = Stack(r.AvgFps > 0 ? KV("FPS average", $"{r.AvgFps:0}", "Good") : null, r.AvgFps > 0 ? KV("1% / 0.1% low", $"{r.Low1:0} / {r.Low01:0}") : null, r.PeakGpuTemp > 0 ? KV("GPU peak", $"{r.PeakGpuTemp:0} °C", r.PeakGpuTemp >= 85 ? "Warn" : "Text") : null, KV("CPU average", $"{r.AvgCpu:0}% (game)"), KV("CPU peak", $"{r.PeakCpu:0}%"), KV("GPU average", $"{r.AvgGpu:0}%"), KV("Memory peak", $"{r.PeakRamPct:0}%"), KV("Calmed / demoted", $"{r.Calmed} / {r.Demoted}"));
                stats.Width = 230; stats.Margin = new Thickness(16, 0, 0, 0); DockPanel.SetDock(stats, Dock.Right); d.Children.Add(stats);
                string note = r.PeakRamPct >= 90 ? $"Memory reached {r.PeakRamPct:0}%: Windows will have started trimming programs, which is what a stutter late in a match looks like." :
                              r.PeakCpu >= 98 ? $"The CPU hit {r.PeakCpu:0}%: this game was CPU-bound at times. Closing background apps or a lower crowd/physics setting helps." :
                              r.AvgGpu >= 95 ? "The graphics card ran flat out: lower resolution scale or turn on DLSS/FSR for more frames." :
                              $"Peak CPU {r.PeakCpu:0}% and peak memory {r.PeakRamPct:0}%: nothing in this session was close to a limit.";
                var title = Titled(); title.Children.Add(T(r.Game, 16, "Text", FontWeights.Bold)); title.Children.Add(Tag(Hours((r.Ended - r.Started).TotalHours), "Muted")); if (r.Plain) title.Children.Add(Tag("without the boost", "Purple"));
                d.Children.Add(Stack(title, Mono($"{r.Started:MMM d, yyyy h:mm tt}", 11, "Muted"), chart, Wrap(r.Applied.Select(a => (UIElement)Chip(a)).ToArray()), Sub(note), StutterList(r), SongList(r), Row(Btn("Copy picture", () => { try { Clipboard.SetImage(Picture(r)); Toast("Copied. Paste it into Discord or a post."); } catch (Exception e) { Toast(e.Message); } }, false, true), Btn("Save picture", () => SavePicture(r), false, true), Btn("Post to Game Junkies", () => ShareSession(r), true, true))));
                Add(Card(d, new Thickness(0, 0, 0, 10)));
            }
            Add(Row(Btn("Forget history", () => { if (MessageBox.Show(this, "Delete every recorded session?", "Lucado Booster", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { Store.State.Sessions.Clear(); Store.Save(); Render(); } })));
        }

        private static string Compare(List<SessionReport> runs)
        {
            var last = runs[^1]; var rest = runs.Take(runs.Count - 1).ToList();
            double avg = rest.Average(x => x.AvgCpu), diff = last.AvgCpu - avg;
            string band = Math.Abs(diff) < Math.Max(3, avg * 0.1) ? "in the same band as" : diff > 0 ? "heavier than" : "lighter than";
            return $"Your last run averaged {last.AvgCpu:0}% CPU, {band} your other {rest.Count} run{(rest.Count == 1 ? "" : "s")} ({avg:0}%).";
        }

        private static string Hours(double h) => h < 1 ? $"{h * 60:0} min" : $"{(int)h}h {(h - (int)h) * 60:00}m";

        // =============== Benchmark ===============
        private string _benchNote = "";
        private void BenchPage()
        {
            var runs = Store.State.Benchmarks;
            var last = runs.LastOrDefault();
            var status = Sub("");
            var head = new DockPanel();
            double idx = last == null ? 0 : new Bench.Result { Single = last.CpuSingle, Multi = last.CpuMulti, MemGBs = last.MemoryGBs, DiskW = last.DiskWriteMBs, DiskR = last.DiskReadMBs, TimerMs = 1 }.Index;
            var dial = new Gauge { Caption = "Lucado index", Value = () => idx, Max = Math.Max(4000, idx * 1.2), Width = 140, Height = 140, Color = B("Purple") };
            DockPanel.SetDock(dial, Dock.Right); head.Children.Add(dial);
            var note = new TextBox { Text = "", Tag = "Like: before the update", Width = 200, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Button run = null, prove = null;
            run = Btn("Run suite", async () =>
            {
                run.IsEnabled = false; prove.IsEnabled = false;
                bool disk = Store.State.BenchDisk; string label = note.Text.Trim();
                var r = await Task.Run(() => Bench.Run(disk, m => Dispatcher.BeginInvoke(() => status.Text = m)));
                runs.Add(new BenchRun { CpuSingle = r.Single, CpuMulti = r.Multi, MemoryGBs = r.MemGBs, DiskWriteMBs = r.DiskW, DiskReadMBs = r.DiskR, Note = label.Length > 0 ? label : $"timer {r.TimerMs} ms" });
                Store.Save(); Render();
            }, true);
            prove = Btn("Prove it", async () =>
            {
                run.IsEnabled = false; prove.IsEnabled = false;
                _benchNote = await Task.Run(() => Bench.Prove(m => Dispatcher.BeginInvoke(() => status.Text = m)));
                Render();
            });
            head.Children.Add(Stack(H1("Take it for a lap"), Sub("Times your CPU, memory and timer. The numbers are for racing this PC against itself, so do a lap before a change and another one after. It doesn't measure frames per second."),
                Row(run, prove, Switch("Include a disk pass (256 MB, deleted after)", "", Store.State.BenchDisk, v => { Store.State.BenchDisk = v; Store.Save(); })),
                Row(T("Label this run", 12.5, "Muted", null, new Thickness(0, 6, 8, 0)), note), status));
            Add(Card(head));
            if (_benchNote.Length > 0) Add(Card(Stack(Label("Head to head"), T(_benchNote, 13.5))));
            else Add(Card(Stack(Label("Head to head"), H2("Stock against tuned, best of three"), Sub("Laps with Windows' own settings and laps with ours, taking turns three times. If the gap is smaller than the usual wobble between laps, we call it a draw. Everything is put back afterwards."))));
            if (last != null)
                Add(Cols(5, Stat($"{last.CpuSingle:0}", "Single core", "M ops/s"), Stat($"{last.CpuMulti:0}", "All cores", $"across {Hw.Logical} threads"), Stat($"{last.MemoryGBs:0.0}", "Memory", "GB/s copy"),
                    Stat(last.DiskWriteMBs > 0 ? $"{last.DiskWriteMBs:0}/{last.DiskReadMBs:0}" : "-", "Disk", "MB/s write/read"), Stat($"{Bench.TimerGranularity():0.00}", "Timer now", "ms per 1 ms sleep")));
            if (runs.Count > 0)
            {
                var hist = Stack(Label($"History · {runs.Count} runs"));
                double max = runs.Max(r => r.CpuMulti);
                foreach (var r in Enumerable.Reverse(runs))
                {
                    var d = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                    var val = Mono($"{r.CpuMulti:0}", 12, "Accent"); val.Width = 60; val.TextAlignment = TextAlignment.Right; DockPanel.SetDock(val, Dock.Right); d.Children.Add(val);
                    var lbl = Stack(T(r.Note, 12.5), Mono($"{r.At:yyyy-MM-dd HH:mm}", 10.5, "Muted")); lbl.Width = 220; DockPanel.SetDock(lbl, Dock.Left); d.Children.Add(lbl);
                    d.Children.Add(Bar(r.CpuMulti / Math.Max(1, max)));
                    hist.Children.Add(d);
                }
                Add(Card(hist));
            }
        }

        // =============== Network ===============
        private List<NetResult> _netLast;
        private List<(string name, string ip, double ms)> _dnsLast;
        private void NetPage()
        {
            Head("Network", "Latency, jitter and packet loss to the services games talk to, plus which DNS answers fastest from where you are.");
            var status = Sub("");
            Button go = null;
            go = Btn("Run the test", async () =>
            {
                go.IsEnabled = false; var res = new List<NetResult>();
                foreach (var (n, h) in Net.Targets) { status.Text = $"Testing {n}…"; res.Add(await Net.Probe(n, h)); }
                Store.State.NetRuns.Add(new NetRun { Results = res }); Store.Save();
                _netLast = res; status.Text = "Network test finished."; Render();
            }, true);
            Add(Card(Stack(KV("Connection", Net.Adapter(), Net.OnWifi() ? "Warn" : "Text"), KV("DNS in use", string.Join(", ", Net.Current())),
                Net.OnWifi() ? Sub("You're on Wi-Fi. A cable usually halves jitter and removes the random lag spikes Wi-Fi gets from neighbors and microwaves.") : null,
                Row(go, Btn("Flush DNS", () => { Net.FlushDns(); Toast("DNS cache flushed."); })), status)));
            LivePingCard();
            // ---- speed test ----
            var sp = Store.State.SpeedRuns.LastOrDefault();
            var spStatus = Sub(sp == null ? "Download, upload and latency to the nearest Cloudflare server. Takes about 20 seconds and uses around 300 MB on a fast line." : $"Last test {sp.At:MMM d, h:mm tt} · {sp.Server}");
            var spBar = Bar(0); spBar.Visibility = Visibility.Collapsed;
            Button spGo = null;
            spGo = Btn("Run speed test", async () =>
            {
                spGo.IsEnabled = false; spBar.Visibility = Visibility.Visible;
                try
                {
                    var r = await SpeedTest.Run((msg, frac) => Dispatcher.BeginInvoke(() => { spStatus.Text = msg; if (((Grid)spBar.Child).Children[1] is Border f) { f.Tag = frac; f.Width = Math.Max(8, ((Grid)spBar.Child).ActualWidth * frac); } }));
                    Store.State.SpeedRuns.Add(r); Store.Save(); Render();
                }
                catch (Exception e) { spStatus.Text = e.Message; spGo.IsEnabled = true; spBar.Visibility = Visibility.Collapsed; }
            }, true);
            var speed = Stack(H2("Internet speed"), spStatus, spBar);
            if (sp != null)
            {
                speed.Children.Add(Cols(5, Stat($"{sp.DownMbps:0}", "Download", "Mbps", "Good"), Stat($"{sp.UpMbps:0}", "Upload", "Mbps", "Purple"), Stat($"{sp.IdleMs:0}", "Ping", "ms idle"),
                    Stat($"{sp.LoadedMs:0}", "Ping under load", "ms while downloading", sp.LoadedMs - sp.IdleMs > 40 ? "Warn" : "Accent"), Stat(sp.Grade, "Bufferbloat", $"±{sp.JitterMs:0} ms jitter", sp.Grade is "A" or "B" ? "Good" : sp.Grade == "C" ? "Warn" : "Bad")));
                speed.Children.Add(Sub(SpeedTest.Verdict(sp)));
                if (Store.State.SpeedRuns.Count > 1)
                {
                    var hist = Stack(Label("History")); double max = Store.State.SpeedRuns.Max(x => x.DownMbps);
                    foreach (var r in Enumerable.Reverse(Store.State.SpeedRuns).Take(8))
                    {
                        var d = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                        var v = Mono($"↓{r.DownMbps:0}  ↑{r.UpMbps:0}  {r.IdleMs:0}/{r.LoadedMs:0} ms", 11.5, "Accent"); v.Width = 230; DockPanel.SetDock(v, Dock.Right); d.Children.Add(v);
                        var l = Mono($"{r.At:MMM d HH:mm}", 11, "Muted"); l.Width = 110; DockPanel.SetDock(l, Dock.Left); d.Children.Add(l);
                        d.Children.Add(Bar(r.DownMbps / Math.Max(1, max)));
                        hist.Children.Add(d);
                    }
                    speed.Children.Add(hist);
                }
            }
            speed.Children.Add(Row(spGo));
            Add(Card(speed));

            var show = _netLast ?? Store.State.NetRuns.LastOrDefault()?.Results;
            if (show != null)
            {
                var prev = Store.State.NetRuns.Count >= 2 ? Store.State.NetRuns[^2].Results : null;
                var tbl = Stack(Label("Results"));
                foreach (var r in show.OrderBy(x => x.LossPct >= 100 ? 9999 : x.AvgMs))
                {
                    string col = r.LossPct > 2 || r.AvgMs > 120 ? "Bad" : r.AvgMs > 60 || r.JitterMs > 10 ? "Warn" : "Good";
                    var p = prev?.FirstOrDefault(x => x.Host == r.Host);
                    string trend = p == null || p.AvgMs == 0 ? "" : r.AvgMs < p.AvgMs - 3 ? $"  ↓ {p.AvgMs - r.AvgMs:0} ms" : r.AvgMs > p.AvgMs + 3 ? $"  ↑ {r.AvgMs - p.AvgMs:0} ms" : "";
                    var d = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                    var v = Mono(r.LossPct >= 100 ? "no answer" : $"{r.AvgMs:0} ms · ±{r.JitterMs:0} · {r.LossPct:0}% loss{trend}", 12.5, col); DockPanel.SetDock(v, Dock.Right); d.Children.Add(v);
                    d.Children.Add(Stack(T(r.Name, 13.5, "Text", FontWeights.SemiBold), Mono(r.Host, 10.5, "Muted")));
                    tbl.Children.Add(d);
                }
                Add(Card(tbl));
            }
            Button dnsBtn = null;
            dnsBtn = Btn("Find the fastest DNS", async () => { dnsBtn.IsEnabled = false; _dnsLast = await Net.DnsTest(); Render(); });
            var dns = Stack(H2("DNS"), Sub("DNS turns names like steampowered.com into addresses. A slow one adds delay every time a game or launcher looks something up."), Row(dnsBtn));
            if (_dnsLast != null)
                foreach (var (n, ip, ms) in _dnsLast)
                {
                    var d = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                    if (n != "Yours now") { var use = Btn("Use this", () => Toast(Net.SetDns(ip) ?? $"Now using {n} DNS ({ip})."), false, true); use.IsEnabled = Native.IsAdmin; DockPanel.SetDock(use, Dock.Right); d.Children.Add(use); }
                    var v = Mono(ms < 0 ? "no answer" : $"{ms:0.0} ms", 12.5, ms < 0 ? "Bad" : "Accent"); v.Margin = new Thickness(0, 0, 14, 0); DockPanel.SetDock(v, Dock.Right); d.Children.Add(v);
                    d.Children.Add(T($"{n}  ·  {ip}"));
                    dns.Children.Add(d);
                }
            if (_dnsLast != null) dns.Children.Add(Row(Btn("Go back to my router's DNS", () => Toast(Net.SetDns("auto") ?? "Back to automatic DNS."), false, true), Native.IsAdmin ? null : Sub("   Switching DNS needs administrator rights.")));
            Add(Card(dns));
        }
    }
}
