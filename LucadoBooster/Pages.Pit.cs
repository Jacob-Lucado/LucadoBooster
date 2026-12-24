using LucadoBooster.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static LucadoBooster.Ui;

namespace LucadoBooster
{
    // The pit board: your PC is the kart, Nib is the driver, and this page says what to do before the race.
    public partial class MainWindow
    {
        private string _raceGame = "";
        private bool _racing;

        private static TextBlock Ink(TextBlock t) { t.Foreground = B("Ink"); return t; }

        private void HomePage()
        {
            var findings = Findings.Check();
            var jobs = findings.Where(f => f.Level != "Note").ToList(); var notes = findings.Where(f => f.Level == "Note").ToList();
            var now = Autopilot.Current;

            // ----- the driver -----
            var pit = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/pit.png")), Stretch = Stretch.Uniform, Margin = new Thickness(0, 14, 14, 0), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right, MaxHeight = 290 };
            RenderOptions.SetBitmapScalingMode(pit, BitmapScalingMode.HighQuality);
            string head = now != null ? "On track" : Findings.Verdict(Findings.Score(findings));
            string line = now != null ? $"{now.Name} since {Autopilot.CurrentSince:h:mm tt}{(Autopilot.Plain ? ", without the boost" : "")}. Everything goes back when you close it."
                : jobs.Count == 0 ? "Nib checked everything over and found nothing to fix." : $"Nib found {jobs.Count} job{(jobs.Count == 1 ? "" : "s")} to do on this PC first.";
            var words = Stack(Ink(Big(head, 46, new Thickness(0))), Ink(T(line, 15.5, "Text", FontWeights.SemiBold, new Thickness(0, 4, 0, 0))));
            if (now != null) words.Children.Add(Row(Autopilot.CurrentApplied.Select(a => (UIElement)Chip(a)).ToArray())); else words.Children.Add(StartLights());
            words.Margin = new Thickness(28, 26, 10, 26); words.VerticalAlignment = VerticalAlignment.Center;
            var hero = new Grid(); hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) }); hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(pit, 1); hero.Children.Add(words); hero.Children.Add(pit);
            hero.SizeChanged += (_, e) => { bool slim = e.NewSize.Width < 640; pit.Visibility = slim ? Visibility.Collapsed : Visibility.Visible; hero.ColumnDefinitions[1].Width = slim ? new GridLength(0) : new GridLength(1, GridUnitType.Star); };
            Add(new Border { Background = B("Accent"), CornerRadius = new CornerRadius(28), Child = hero, Margin = new Thickness(0, 0, 0, 14) });

            // ----- gears and shift lights -----
            var gears = new WrapPanel();
            for (int i = 0; i < Modes.Length; i++)
            {
                int to = i; var b = new Button { Content = Stack(Big((i + 1).ToString(), 24, new Thickness(0)), T(Modes[i].name, 11.5, "Text")), Width = 92, Padding = new Thickness(6, 8, 6, 8), Margin = new Thickness(0, 0, 8, 8) };
                foreach (TextBlock t in ((StackPanel)b.Content).Children) { t.HorizontalAlignment = HorizontalAlignment.Center; if (i == _mode) t.Foreground = B("Ink"); }
                if (i == _mode) b.Background = B("Accent");
                b.Click += (_, _) => { if (to != _mode) ShiftPower(to - _mode); };
                gears.Children.Add(b);
            }
            var pilot = Switch("Autopilot", Store.State.AutoBoost ? $"Watching {Autopilot.Library.Count} game{(Autopilot.Library.Count == 1 ? "" : "s")}. Start one and it's boosted." : "Off. Games run the way Windows left them.", Store.State.AutoBoost, v => { Store.State.AutoBoost = v; Store.Save(); Render(); });
            pilot.Margin = new Thickness(0, 8, 0, 0);
            var gearCard = Card(Stack(H2("Gear"), gears, pilot));

            var dash = Stack(H2("Right now"));
            foreach (var (name, val, text) in new (string, Func<double>, Func<string>)[] {
                ("CPU", () => Live.Cpu, () => $"{Live.Cpu:0}%, {Live.ClockMhz / 1000:0.0} GHz"), ("Graphics", () => Live.Gpu, () => Core.Gpu.Has ? $"{Live.Gpu:0}%, {Core.Gpu.Temp:0} °C" : $"{Live.Gpu:0}%"),
                ("Memory", () => Live.Ram, () => $"{Live.RamUsedGb:0.0} of {Live.RamTotalGb:0} GB"), ("Disk", () => Live.Disk, () => $"{Live.Disk:0}%") })
            {
                var revs = new Revs { Value = val }; var txt = T(text(), 13, "Text", FontWeights.SemiBold); txt.Width = 124; txt.TextAlignment = TextAlignment.Right; txt.VerticalAlignment = VerticalAlignment.Center;
                var lab = T(name, 13, "Muted", FontWeights.SemiBold); lab.Width = 72; lab.VerticalAlignment = VerticalAlignment.Center;
                var d = new DockPanel { Margin = new Thickness(0, 4, 0, 4) }; DockPanel.SetDock(lab, Dock.Left); DockPanel.SetDock(txt, Dock.Right); d.Children.Add(lab); d.Children.Add(txt); d.Children.Add(revs); dash.Children.Add(d);
                _live.Add(() => { revs.InvalidateVisual(); txt.Text = text(); });
            }
            Add(Pair(gearCard, Card(dash)));

            if (JumpBack() is UIElement jump) Add(jump);

            // ----- the job list, next to the lap board -----
            var list = Stack(H2(jobs.Count == 0 ? "No jobs left" : "Jobs before the race"));
            if (jobs.Count == 0) list.Children.Add(Sub("Nib is waxing the kart. Come back after a Windows update, that's when things get switched back."));
            foreach (var f in jobs) list.Children.Add(Job(f));
            if (jobs.Count(f => f.Fix != null) > 1) list.Children.Add(Row(Btn("Do all the quick ones", () => { int n = 0; foreach (var f in jobs.Where(f => f.Fix != null)) if (f.Fix() == null) n++; Hw.Screen(); Render(); Toast($"{n} job{(n == 1 ? "" : "s")} done."); }, true)));
            foreach (var f in notes) list.Children.Add(Job(f));

            var side = Stack(Card(LapBoard()), Card(Stack(H2("Your kart"), KV("CPU", Hw.Cpu), KV("Graphics", Hw.Gpu), KV("Memory", Hw.Memory), KV("Screen", Hw.Display, Hw.RefreshMax > Hw.RefreshNow ? "Warn" : "Text"), KV("Drive", Hw.SystemDisk), KV("Windows", Hw.Windows),
                Row(Btn("Everything about it", () => Go("system"), false, true)))));
            Add(Pair(Card(list), side));
        }

        /// <summary>Two things side by side, or one under the other when the window is narrow.</summary>
        private static Grid Pair(FrameworkElement a, FrameworkElement b)
        {
            var g = new Grid(); for (int i = 0; i < 2; i++) { g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); }
            a.Margin = new Thickness(0, 0, 7, 14); b.Margin = new Thickness(7, 0, 0, 14); Grid.SetColumn(b, 1); g.Children.Add(a); g.Children.Add(b);
            if (b is Panel) b.Margin = new Thickness(7, 0, 0, 0);
            g.SizeChanged += (_, e) =>
            {
                bool slim = e.NewSize.Width < 760; if (slim == (Grid.GetRow(b) == 1)) return;
                Grid.SetRow(b, slim ? 1 : 0); Grid.SetColumn(b, slim ? 0 : 1); g.ColumnDefinitions[1].Width = slim ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
                a.Margin = new Thickness(0, 0, slim ? 0 : 7, 14); b.Margin = new Thickness(slim ? 0 : 7, 0, 0, b is Panel ? 0 : 14);
            };
            return g;
        }

        private UIElement Job(Finding f)
        {
            var d = new DockPanel { Margin = new Thickness(0, 10, 0, 2) };
            var dot = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = B(f.Level == "Fix now" ? "Bad" : f.Level == "Note" ? "Line" : "Accent"), Margin = new Thickness(0, 4, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(dot, Dock.Left); d.Children.Add(dot);
            Button b = f.Fix != null ? Btn(f.Title.Contains("administrator") ? "Restart as admin" : "Fix it", () => { string err = f.Fix(); Hw.Screen(); Render(); Toast(err ?? $"Done: {f.Title}"); }, f.Level == "Fix now", true) : f.Page != null ? Btn("Show me", () => Go(f.Page), false, true) : null;
            if (b != null) { b.VerticalAlignment = VerticalAlignment.Top; b.Margin = new Thickness(12, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); }
            d.Children.Add(Stack(T(f.Title, 14.5, "Text", FontWeights.SemiBold), Sub(f.Detail)));
            return d;
        }

        // ----- the start: five checks, five lights, then the game -----
        private UIElement StartLights()
        {
            var games = Store.State.Sessions.ToList().AsEnumerable().Reverse().Select(s => Autopilot.Library.FirstOrDefault(g => g.Folder.Equals(s.Folder, StringComparison.OrdinalIgnoreCase)))
                .Concat(Autopilot.Library.OrderBy(g => g.Name)).Where(g => g != null && CanPlay(g)).Distinct().ToList();
            var lamps = Enumerable.Range(0, 5).Select(_ => new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = B("Track"), Margin = new Thickness(5) }).ToList();
            var row = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var l in lamps) row.Children.Add(l);
            var box = new Border { Background = B("Bg"), CornerRadius = new CornerRadius(26), Padding = new Thickness(8, 4, 8, 4), Child = row, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0) };
            if (games.Count == 0) return Stack(box, Ink(T("Add a game on the Games page and you can start it from here.", 13, "Text", null, new Thickness(0, 10, 0, 0))));

            var say = Ink(T("Five quick checks, then your game starts.", 13, "Text", null, new Thickness(0, 10, 0, 0)));
            var pick = new ComboBox { Width = 220, Margin = new Thickness(0, 0, 8, 6), VerticalAlignment = VerticalAlignment.Center };
            foreach (var g in games) pick.Items.Add(new ComboBoxItem { Content = g.Name, Tag = g });
            pick.SelectedIndex = Math.Max(0, games.FindIndex(g => g.Folder == _raceGame));
            pick.SelectionChanged += (_, _) => _raceGame = ((pick.SelectedItem as ComboBoxItem)?.Tag as Game)?.Folder ?? "";
            Button go = null;
            go = Btn("Start the race", async () =>
            {
                if (_racing || (pick.SelectedItem as ComboBoxItem)?.Tag is not Game g) return;
                _racing = true; go.IsEnabled = pick.IsEnabled = false;
                try
                {
                    var checks = new Func<Task<(bool ok, string text)>>[]
                    {
                        async () => { long n = await Task.Run(() => Memory.TrimAll()); return (Live.Ram < 85, $"Memory: freed {Hw.Size(Math.Max(0, n))}, {100 - Live.Ram:0}% left"); },
                        () => { var x = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\"); double left = x.AvailableFreeSpace / 1073741824.0; return Task.FromResult((left > 10, $"Drive: {left:0} GB free")); },
                        () => Task.FromResult((Hw.RefreshNow >= Hw.RefreshMax, Hw.RefreshNow >= Hw.RefreshMax ? $"Screen: {Hw.RefreshNow} Hz" : $"Screen: {Hw.RefreshNow} Hz, it can do {Hw.RefreshMax}")),
                        async () => { LivePing.Want(); await Task.Delay(700); return (LivePing.Now > 0 && LivePing.Now < 80, LivePing.Now > 0 ? $"Network: {LivePing.Now:0} ms" : "Network: no answer, fine if you play offline"); },
                        () => Task.FromResult((Store.State.AutoBoost, Store.State.AutoBoost ? "Autopilot: boosts the moment it opens" : "Autopilot is off, so this one runs stock"))
                    };
                    for (int i = 0; i < 5; i++)
                    {
                        (bool ok, string text) r; try { r = await checks[i](); } catch (Exception e) { App.Note(e); r = (false, "That check didn't work"); }
                        lamps[i].Background = B(r.ok ? "Bad" : "Accent"); say.Text = r.text; await Task.Delay(620);
                    }
                    // like the real thing: all of them go out and you're off
                    foreach (var l in lamps) l.Background = B("Good"); say.Text = $"Go! {g.Name} is on its way."; PlayGame(g); await Task.Delay(1600);
                    foreach (var l in lamps) l.Background = B("Track");
                }
                finally { _racing = false; go.IsEnabled = pick.IsEnabled = true; }
            });
            go.Background = B("Ink"); go.Foreground = B("Text"); go.BorderBrush = B("Ink");
            return Stack(box, say, Row(pick, go));
        }

        // ----- best laps: each game's best average frame rate, and how the last session compared -----
        private UIElement LapBoard()
        {
            var s = Stack(H2("Lap board"));
            var by = Store.State.Sessions.Where(x => x.AvgFps > 0).GroupBy(x => x.Game).OrderByDescending(g => g.Max(x => x.Ended)).Take(4).ToList();
            if (by.Count == 0) { s.Children.Add(Sub(Native.IsAdmin ? "Play a game with autopilot on. Your best average frame rate goes up here, and every session after that tries to beat it." : "Your best frame rates go up here. Counting frames needs administrator rights, so restart as admin to start the board.")); return s; }
            foreach (var g in by)
            {
                var best = g.OrderByDescending(x => x.AvgFps).First(); var last = g.OrderBy(x => x.Ended).Last(); double gap = last.AvgFps - best.AvgFps;
                var num = Big($"{best.AvgFps:0}", 26, new Thickness(12, 0, 0, 0)); num.Foreground = B("Accent"); var fps = T(" fps", 12, "Muted"); fps.VerticalAlignment = VerticalAlignment.Bottom; fps.Margin = new Thickness(0, 0, 0, 5);
                var right = new StackPanel { Orientation = Orientation.Horizontal, Children = { num, fps } }; var d = new DockPanel { Margin = new Thickness(0, 4, 0, 6) }; DockPanel.SetDock(right, Dock.Right); d.Children.Add(right);
                d.Children.Add(Stack(T(g.Key, 14.5, "Text", FontWeights.SemiBold), T(last == best ? (g.Count() > 1 ? "Last session was your best yet" : "First time out") : gap > -1 ? "Last session matched it" : $"Last session was {-gap:0} behind", 12.5, last == best ? "Purple" : "Muted")));
                s.Children.Add(d);
            }
            s.Children.Add(Row(Btn("All sessions", () => Go("sessions"), false, true)));
            return s;
        }
    }
}
