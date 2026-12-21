using LucadoBooster.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace LucadoBooster
{
    public partial class MainWindow : Window
    {
        private string _page = "home";
        private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(2) };

        public MainWindow()
        {
            InitializeComponent();
            Autopilot.Changed += OnChanged;
            _tick.Tick += (_, _) => { UpdatePilot(); if (_page == "home") Render(); };
            _tick.Start();
            Closing += (s, e) => { e.Cancel = true; Hide(); }; // closing tucks it into the tray; Quit lives there
            Render();
            UpdatePilot();
        }

        private void OnChanged() => Dispatcher.BeginInvoke(() => { UpdatePilot(); Render(); });

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton r && r.Tag is string t) { _page = t; if (Page != null) Render(); }
        }

        private void UpdatePilot()
        {
            if (PilotState == null) return;
            if (!Store.State.AutoBoost) { PilotState.Text = "Autopilot off"; PilotState.Foreground = Brush("Muted"); PilotSub.Text = "Turn it on in Settings"; return; }
            PilotState.Foreground = Brush("Good");
            if (Autopilot.Current != null) { PilotState.Text = "Boosting"; PilotSub.Text = Autopilot.Current.Name; }
            else { PilotState.Text = "Autopilot on"; PilotSub.Text = $"Watching {Autopilot.Library.Count} games"; }
        }

        private void Render()
        {
            Page.Children.Clear();
            switch (_page)
            {
                case "games": Games(); break;
                case "tweaks": Tweaks(); break;
                case "clean": Clean(); break;
                case "history": History(); break;
                case "settings": Settings(); break;
                default: Home(); break;
            }
        }

        // ---------- pages ----------

        private void Home()
        {
            Head("Dashboard", "Launch a game and it gets boosted on its own. Close it and everything goes back the way it was.");
            var c = Card();
            if (Autopilot.Current != null)
            {
                var since = DateTime.Now - Autopilot.CurrentSince;
                c.Children.Add(H2($"🔥 {Autopilot.Current.Name}"));
                c.Children.Add(Sub($"Boosted for {since:h\\:mm\\:ss} · from {Autopilot.Current.Source}"));
                c.Children.Add(Chips(Autopilot.CurrentApplied));
            }
            else
            {
                c.Children.Add(H2("Nothing running"));
                c.Children.Add(Sub(Store.State.AutoBoost ? "Start any game from your library. You don't need this window open." : "Autopilot is off. Turn it on in Settings to boost games as they start."));
            }

            var s = Store.State.Sessions;
            var stats = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
            stats.Children.Add(Stat(Autopilot.Library.Count.ToString(), "games found"));
            stats.Children.Add(Stat(s.Count.ToString(), "boosted sessions"));
            stats.Children.Add(Stat(Hours(s.Sum(x => (x.Ended - x.Started).TotalHours)), "played boosted"));
            stats.Children.Add(Stat($"{Native.CurrentTimerMs():0.0} ms", "system timer now"));
            Page.Children.Add(stats);

            var last = s.LastOrDefault();
            if (last != null)
            {
                var l = Card();
                l.Children.Add(H2("Last session"));
                l.Children.Add(Sub($"{last.Game} · {Hours((last.Ended - last.Started).TotalHours)} · average CPU {last.AvgCpu}% · peak RAM {last.PeakRamMb:0} MB"));
                l.Children.Add(Chips(last.Applied));
            }
            var u = Card();
            u.Children.Add(H2("Safety net"));
            int open = Store.State.Journal.Count(x => !x.Reverted);
            u.Children.Add(Sub(open == 0 ? "Everything is at your normal settings." : $"{open} change(s) are active right now and will be undone when the game closes."));
            u.Children.Add(Row(Btn("Undo everything now", (_, _) => { int n = Booster.UndoAll(); Toast($"Put back {n} change(s)."); Render(); })));
        }

        private void Games()
        {
            Head("Games", "Found automatically from Steam, Epic and GOG. Switch one off to leave it alone.");
            Page.Children.Add(Row(Btn("Scan again", (_, _) => { Autopilot.Rescan(); Render(); }), Btn("Add a game…", (_, _) => AddGame())));
            if (Autopilot.Library.Count == 0) { var c = Card(); c.Children.Add(Sub("No games found yet. Use “Add a game…” to pick an .exe.")); return; }
            foreach (var g in Autopilot.Library.OrderBy(x => x.Name))
            {
                var c = Card();
                var grid = new DockPanel();
                var cb = new CheckBox { IsChecked = !Store.State.Skipped.Contains(g.Folder), Content = "Boost", VerticalAlignment = VerticalAlignment.Center };
                cb.Click += (_, _) => { if (cb.IsChecked == true) Store.State.Skipped.Remove(g.Folder); else Store.State.Skipped.Add(g.Folder); Store.Save(); };
                DockPanel.SetDock(cb, Dock.Right);
                grid.Children.Add(cb);
                var info = new StackPanel();
                info.Children.Add(new TextBlock { Text = g.Name, FontWeight = FontWeights.SemiBold, FontSize = 15 });
                info.Children.Add(Sub($"{g.Source} · {g.Folder}"));
                grid.Children.Add(info);
                c.Children.Add(grid);
                ((Border)c.Parent).Padding = new Thickness(16, 12, 16, 12);
            }
        }

        private void Tweaks()
        {
            Head("Boost settings", "What happens while a game is running. Every change is recorded and undone when you stop playing.");
            var s = Store.State;
            var c = Card();
            c.Children.Add(Toggle("Switch to the fastest power plan", "Ultimate or High performance while you play, then back to yours.", s.BoostPowerPlan, v => s.BoostPowerPlan = v));
            c.Children.Add(Toggle("Give the game high priority", "Windows hands the game CPU time first. Never Realtime, so mouse and audio stay smooth.", s.BoostPriority, v => s.BoostPriority = v));
            c.Children.Add(Toggle("Hold the system timer at 0.5 ms", "Smoother frame pacing in a lot of games. Released when the game closes.", s.BoostTimer, v => s.BoostTimer = v));
            c.Children.Add(Toggle("Use the high performance GPU", "Helps laptops with two graphics chips. Skipped if you already picked one in Windows.", s.BoostGpuPreference, v => s.BoostGpuPreference = v));
            c.Children.Add(Toggle("Ease background apps", "Browsers, cloud sync and updaters drop to below normal priority. OBS, Discord, Streamify and VR apps are never touched.", s.CalmBackground, v => s.CalmBackground = v));
            c.Children.Add(Toggle("Free their memory too", "Trims the eased apps' memory when the game starts.", s.TrimOnLaunch, v => s.TrimOnLaunch = v));
            var n = Card();
            n.Children.Add(H2("Never touched"));
            n.Children.Add(Sub("Anti-cheat (BattlEye, Easy Anti-Cheat, Vanguard, FACEIT), Windows system processes, game files and drivers. Lucado Booster only uses the same settings you could change yourself in Windows."));
        }

        private List<Junk> _junk;
        private void Clean()
        {
            Head("Clean up", "Temp files and shader caches. Everything goes to the Recycle Bin, so you can always get it back.");
            Page.Children.Add(Row(Btn("Look for junk", (_, _) => { _junk = Cleaner.Find(); Render(); })));
            if (_junk == null) return;
            if (_junk.Count == 0) { Card().Children.Add(Sub("Nothing worth cleaning right now.")); return; }
            var picks = new List<(CheckBox cb, Junk j)>();
            var c = Card();
            foreach (var j in _junk)
            {
                var cb = new CheckBox { IsChecked = j.Safe, Content = new TextBlock { Text = $"{j.Label} · {Cleaner.Pretty(j.Bytes)}\n{j.Why}" } };
                picks.Add((cb, j));
                c.Children.Add(cb);
            }
            long total = _junk.Sum(x => x.Bytes);
            c.Children.Add(Row(Btn($"Clean selected", async (s, _) =>
            {
                if (s is Button b) { b.IsEnabled = false; b.Content = "Cleaning…"; }
                var chosen = picks.Where(p => p.cb.IsChecked == true).Select(p => p.j).ToList();
                long freed = await System.Threading.Tasks.Task.Run(() => Cleaner.Clean(chosen));
                Toast($"Moved {Cleaner.Pretty(freed)} to the Recycle Bin. Anything Windows was still using was left alone."); _junk = null; Render();
            }, true)));
            c.Children.Insert(0, Sub($"Found {Cleaner.Pretty(total)}."));
        }

        private void History()
        {
            Head("History", "Every boosted session, newest first.");
            var s = Store.State.Sessions;
            if (s.Count == 0) { Card().Children.Add(Sub("Play something and your sessions show up here.")); return; }
            var top = s.GroupBy(x => x.Game).Select(g => (g.Key, g.Sum(x => (x.Ended - x.Started).TotalHours))).OrderByDescending(x => x.Item2).Take(5).ToList();
            var t = Card();
            t.Children.Add(H2("Most played"));
            double max = top.Max(x => x.Item2);
            foreach (var (game, hrs) in top)
            {
                t.Children.Add(new TextBlock { Text = $"{game} · {Hours(hrs)}", Margin = new Thickness(0, 6, 0, 2) });
                t.Children.Add(new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Brush("Brand"), HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(8, 520 * hrs / Math.Max(max, 0.01)) });
            }
            foreach (var r in Enumerable.Reverse(s).Take(40))
            {
                var c = Card();
                c.Children.Add(new TextBlock { Text = r.Game, FontWeight = FontWeights.SemiBold, FontSize = 15 });
                c.Children.Add(Sub($"{r.Started:MMM d, h:mm tt} · {Hours((r.Ended - r.Started).TotalHours)} · CPU {r.AvgCpu}% · peak RAM {r.PeakRamMb:0} MB"));
                c.Children.Add(Chips(r.Applied));
            }
        }

        private void Settings()
        {
            Head("Settings", "");
            var s = Store.State;
            var c = Card();
            c.Children.Add(Toggle("Autopilot", "Boost games automatically as they start.", s.AutoBoost, v => { s.AutoBoost = v; UpdatePilot(); }));
            c.Children.Add(Toggle("Start with Windows", "Sits quietly in the tray so autopilot is always on.", s.StartWithWindows, v => { s.StartWithWindows = v; WinStartup.Apply(v); }));
            c.Children.Add(Toggle("Update automatically", "Downloads new versions in the background and installs them when you're not playing.", s.AutoUpdate, v => s.AutoUpdate = v));
            c.Children.Add(Toggle("Clean up once a week", "Clears the safe items in Clean up while you're not playing.", s.AutoCleanWeekly, v => s.AutoCleanWeekly = v));
            var a = Card();
            a.Children.Add(H2("About"));
            a.Children.Add(Sub($"Lucado Booster {Updater.CurrentText} · made by Jacob Lucado"));
            var upd = Sub(string.IsNullOrEmpty(Updater.LastMessage) ? "" : Updater.LastMessage);
            a.Children.Add(upd);
            Action<string> onStatus = m => Dispatcher.BeginInvoke(() => upd.Text = m);
            Updater.Status += onStatus;
            upd.Unloaded += (_, _) => Updater.Status -= onStatus;
            a.Children.Add(Row(Btn("Check for updates", async (_, _) => await Updater.CheckNow())));
            a.Children.Add(Row(Btn("Follow @twit_user69 on X", (_, _) => Open("https://x.com/intent/follow?screen_name=twit_user69")), Btn("steamvaluechecker.com", (_, _) => Open("https://steamvaluechecker.com"))));
        }

        // ---------- helpers ----------

        private void AddGame()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Games (*.exe)|*.exe", Title = "Pick a game" };
            if (d.ShowDialog(this) != true) return;
            if (!Store.State.Extra.Contains(d.FileName)) Store.State.Extra.Add(d.FileName);
            Store.Save(); Autopilot.Rescan(); Render();
        }

        private static void Open(string url) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }
        private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
        private static string Hours(double h) => h < 1 ? $"{h * 60:0} min" : $"{h:0.#} h";

        private void Head(string title, string sub)
        {
            Page.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("H1") });
            if (!string.IsNullOrEmpty(sub)) Page.Children.Add(new TextBlock { Text = sub, Style = (Style)FindResource("Sub"), Margin = new Thickness(0, 0, 0, 18) });
        }

        private StackPanel Card()
        {
            var inner = new StackPanel();
            Page.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = inner });
            return inner;
        }

        private TextBlock H2(string t) => new() { Text = t, Style = (Style)FindResource("H2") };
        private TextBlock Sub(string t) => new() { Text = t, Style = (Style)FindResource("Sub") };

        private Border Stat(string big, string label)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = big, FontSize = 24, FontWeight = FontWeights.Bold, Foreground = Brush("Accent") });
            sp.Children.Add(Sub(label));
            return new Border { Style = (Style)FindResource("Card"), Child = sp, Width = 190, Margin = new Thickness(0, 0, 12, 0) };
        }

        private WrapPanel Chips(IEnumerable<string> items)
        {
            var w = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var i in items ?? Enumerable.Empty<string>())
                w.Children.Add(new Border { Background = Brush("Panel2"), BorderBrush = Brush("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6), Child = new TextBlock { Text = i, FontSize = 12 } });
            return w;
        }

        private Button Btn(string text, RoutedEventHandler click, bool primary = false)
        {
            var b = new Button { Content = text };
            if (primary) b.Style = (Style)FindResource("Primary");
            b.Click += click;
            return b;
        }

        private static StackPanel Row(params UIElement[] items)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 14) };
            foreach (var i in items) p.Children.Add(i);
            return p;
        }

        private UIElement Toggle(string title, string desc, bool value, Action<bool> set)
        {
            var cb = new CheckBox { IsChecked = value, Margin = new Thickness(0, 8, 0, 8) };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(Sub(desc));
            cb.Content = sp;
            cb.Click += (_, _) => { set(cb.IsChecked == true); Store.Save(); };
            return cb;
        }

        private void Toast(string msg) => MessageBox.Show(this, msg, "Lucado Booster");
    }
}
