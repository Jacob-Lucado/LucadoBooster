using LucadoBooster.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static LucadoBooster.Ui;

namespace LucadoBooster
{
    public partial class MainWindow
    {
        // =============== Tweaks ===============
        private string _twFind = "", _twCat = "All", _twShow = "all";
        private readonly HashSet<string> _twWhy = new();
        private void TweaksPage()
        {
            var fits = Tweaks.All.Where(t => t.Fits()).ToList();
            int on = fits.Count(t => t.Applied), locked = fits.Count(t => t.Locked && !t.Applied), offCount = fits.Count - on - locked;
            var listHost = new StackPanel();
            var find = new TextBox { Text = _twFind, Tag = "Find a tweak", Width = 260, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            find.TextChanged += (_, _) => { _twFind = find.Text; Rebuild(); };
            var safeOpen = fits.Where(t => !t.Applied && !t.Locked && t.Risk == Risk.Safe).ToList();
            var top = Stack(
                Row(find, Seg(new[] { ("all", $"All {fits.Count}"), ("on", $"On {on}"), ("off", $"Off {offCount}"), ("locked", $"Locked {locked}") }, _twShow, v => { _twShow = v; Rebuild(); }),
                    safeOpen.Count == 0 ? null : Btn(safeOpen.Count == 1 ? "Turn on the gentle one" : $"Turn on the {safeOpen.Count} gentle ones", () => { int n = safeOpen.Count(t => Tweaks.ApplyOne(t) == null), no = safeOpen.Count - n; Toast(no == 0 ? $"{n} turned on." : n == 0 ? "Windows on this PC doesn't offer what's left, so nothing changed." : $"{n} turned on. Windows on this PC doesn't offer the other {no}."); Render(); }, true)),
                Row(Seg(new[] { ("All", "All") }.Concat(Tweaks.Categories.Select(c => (c, $"{c} {fits.Count(t => t.Category == c)}"))), _twCat, v => { _twCat = v; Rebuild(); })),
                Sub($"{fits.Count} of these fit this PC. {on} on, {offCount} off, {locked} locked{(locked > 0 && !Native.IsAdmin ? " (restart as administrator to unlock)" : "")}"));
            Head("Tweaks", "Settings Windows gets wrong for games. Turn on a whole setup, or go through them one by one. All of them can be turned back off.");
            Add(Card(top));

            // whole setups
            Add(H2("Setups for this " + (Hw.IsLaptop ? "laptop" : "desktop")));
            string suggested = Hw.IsLaptop || Hw.RamBytes < 16L << 30 ? "Road trip" : Hw.Gpu.Contains("RTX") || Hw.Gpu.Contains("RX ") ? "Qualifying" : "Warm-up lap";
            var bundles = new WrapPanel();
            foreach (var b in Tweaks.Bundles)
            {
                var openNow = Tweaks.Open(b); int fitsB = fits.Count(t => b.Pick(t)), onB = fits.Count(t => b.Pick(t) && t.Applied), blocked = fits.Count(t => b.Pick(t) && t.Locked && !t.Applied);
                var s = Stack(T(b.Name, 15, "Text", FontWeights.Bold), b.Name == suggested ? T("Fits this PC best", 12.5, "Good", FontWeights.Bold) : null,
                    Mono($"{onB} of {fitsB} on" + (blocked > 0 ? $", {blocked} locked" : ""), 11, "Accent"), Sub(b.Blurb),
                    Row(Btn(openNow.Count == 0 ? "All set" : $"Apply {openNow.Count}", () => { int n = openNow.Count(t => Tweaks.ApplyOne(t) == null); Toast($"{b.Name}: applied {n}."); Render(); }, b.Name == suggested, true)));
                var c = Card(s, new Thickness(0, 0, 12, 12), 14); c.Width = 236;
                if (b.Name == suggested) { c.BorderBrush = B("Good"); c.BorderThickness = new Thickness(2); }
                ((Button)((Panel)s.Children[^1]).Children[0]).IsEnabled = openNow.Count > 0;
                bundles.Children.Add(c);
            }
            Add(bundles);

            Add(listHost);
            void Rebuild()
            {
                listHost.Children.Clear();
                foreach (string cat in Tweaks.Categories)
                {
                    if (_twCat != "All" && _twCat != cat) continue;
                    var items = fits.Where(t => t.Category == cat && (_twFind.Length == 0 || t.Name.Contains(_twFind, StringComparison.OrdinalIgnoreCase) || t.Id.Contains(_twFind) || t.Why.Contains(_twFind, StringComparison.OrdinalIgnoreCase)))
                        .Where(t => _twShow == "all" || (_twShow == "on" && t.Applied) || (_twShow == "off" && !t.Applied && !t.Locked) || (_twShow == "locked" && t.Locked && !t.Applied)).ToList();
                    if (items.Count == 0) continue;
                    listHost.Children.Add(T($"{cat}  ·  {items.Count(t => t.Applied)} of {items.Count} on", 14, "Text", FontWeights.Bold, new Thickness(0, 14, 0, 6)));
                    foreach (var t in items)
                    {
                        bool applied = t.Applied;
                        var d = new DockPanel();
                        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                        if (applied) { right.Children.Add(T("Applied", 12, "Good", FontWeights.Bold, new Thickness(0, 4, 10, 0))); right.Children.Add(Btn("Revert", () => { Toast(Tweaks.RevertOne(t) ?? $"Reverted: {t.Name}"); Render(); }, false, true)); }
                        else if (t.Locked) right.Children.Add(T("Needs administrator", 12, "Warn", FontWeights.Bold, new Thickness(0, 4, 10, 0)));
                        else right.Children.Add(Btn("Apply", () => { string e = Tweaks.ApplyOne(t); Toast(e ?? $"Applied: {t.Name}{(t.Restart ? ". Takes effect after a restart." : "")}"); Render(); }, true, true));
                        right.Children.Add(Btn(_twWhy.Contains(t.Id) ? "Hide" : "Why", () => { if (!_twWhy.Add(t.Id)) _twWhy.Remove(t.Id); Rebuild(); }, false, true));
                        DockPanel.SetDock(right, Dock.Right); d.Children.Add(right);
                        string riskCol = t.Risk == Risk.Safe ? "Good" : t.Risk == Risk.Moderate ? "Warn" : "Bad";
                        var bar = new Border { Width = 3, Background = B(applied ? "Good" : riskCol), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 12, 0) }; DockPanel.SetDock(bar, Dock.Left); d.Children.Add(bar);
                        var title = new WrapPanel(); title.Children.Add(T(t.Name, 14, "Text", FontWeights.SemiBold));
                        title.Children.Add(Tag(t.Risk.ToString(), riskCol)); title.Children.Add(Tag(t.Impact + " impact", "Accent"));
                        if (t.Admin) title.Children.Add(Tag("admin", "Warn")); if (t.Restart) title.Children.Add(Tag("restart", "Muted"));
                        d.Children.Add(Stack(title, _twWhy.Contains(t.Id) ? Sub(t.Why) : null));
                        listHost.Children.Add(Card(d, new Thickness(0, 0, 0, 6), 12));
                    }
                }
            }
            Rebuild();
        }

        // =============== Games ===============
        private string _gameOpen = "";
        private void GamesPage()
        {
            Head("Games", "Found by reading Steam, Epic, GOG, Xbox, Riot, Ubisoft, Battle.net, EA and Rockstar's own records. Open a game to give it its own profile.");
            Add(Row(Btn("Scan again", () => { Autopilot.Rescan(); Render(); }), Btn("Add a game…", AddGame), Btn("Undo everything", () => { Toast($"Put back {Booster.UndoAll()} session change(s)."); })));
            Add(new Border { Height = 12 });
            if (Autopilot.Library.Count == 0) { Add(Card(Sub("No games found yet. Install one through a launcher and scan again, or use “Add a game…” to pick an .exe."))); return; }
            foreach (var grp in Autopilot.Library.GroupBy(g => g.Source).OrderByDescending(g => g.Count()))
            {
                Add(T($"{grp.Key} · {grp.Count()}", 14, "Text", FontWeights.Bold, new Thickness(0, 10, 0, 6)));
                foreach (var g in grp.OrderBy(x => x.Name))
                {
                    var st = Store.State; bool skip = st.Skipped.Contains(g.Folder); bool custom = st.Profiles.ContainsKey(g.Folder);
                    var runs = st.Sessions.Where(x => x.Folder == g.Folder || x.Game == g.Name).ToList();
                    var d = new DockPanel();
                    var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    if (CanPlay(g)) right.Children.Add(Btn("Play", () => PlayGame(g), false, true));
                    right.Children.Add(Btn(_gameOpen == g.Folder ? "Close" : "Profile", () => { _gameOpen = _gameOpen == g.Folder ? "" : g.Folder; Render(); }, false, true));
                    var cb = new CheckBox { Style = S("Switch"), IsChecked = !skip, Content = "Boost", Margin = new Thickness(10, 0, 0, 0) };
                    cb.Click += (_, _) => { if (cb.IsChecked == true) st.Skipped.Remove(g.Folder); else st.Skipped.Add(g.Folder); Store.Save(); };
                    right.Children.Add(cb);
                    DockPanel.SetDock(right, Dock.Right); d.Children.Add(right);
                    var title = new WrapPanel(); title.Children.Add(T(g.Name, 14.5, "Text", FontWeights.SemiBold)); if (custom) title.Children.Add(Tag("own profile", "Purple")); if (st.Trials.Contains(g.Folder)) title.Children.Add(Tag("testing", "Accent"));
                    if (Autopilot.Current?.Folder == g.Folder) title.Children.Add(Tag("running", "Good"));
                    var info = Stack(title, Mono(g.Folder, 10.5, "Muted"), runs.Count > 0 ? Sub($"{runs.Count} boosted session{(runs.Count == 1 ? "" : "s")} · {Hours(runs.Sum(x => (x.Ended - x.Started).TotalHours))} played · {runs.Average(x => x.AvgCpu):0}% CPU on average") : null);
                    var art = Art.Of(g, 44, 62); art.Margin = new Thickness(0, 0, 14, 0); DockPanel.SetDock(art, Dock.Left); d.Children.Add(art); info.VerticalAlignment = VerticalAlignment.Center;
                    d.Children.Add(info);
                    var body = Stack(d);
                    if (_gameOpen == g.Folder) body.Children.Add(ProfileEditor(g));
                    Add(Card(body, new Thickness(0, 0, 0, 6), 12));
                }
            }
        }

        private UIElement ProfileEditor(Game g)
        {
            var p = Store.ProfileFor(g);
            void Save() { Store.State.Profiles[g.Folder] = p; Store.Save(); }
            var s = Stack(new Border { Height = 1, Background = B("Line"), Margin = new Thickness(0, 12, 0, 12) },
                Row(T("Priority", 13, "Muted", null, new Thickness(0, 4, 12, 0)), Seg(new[] { ("Normal", "Normal"), ("AboveNormal", "Above normal"), ("High", "High") }, p.Priority, v => { p.Priority = v; Save(); })),
                Switch("Fastest power plan while it runs", "", p.PowerPlan, v => { p.PowerPlan = v; Save(); }),
                Switch("Hold the 0.5 ms timer", "", p.Timer, v => { p.Timer = v; Save(); }),
                Switch("High performance GPU", "", p.Gpu, v => { p.Gpu = v; Save(); }),
                Switch("Pin to performance cores", Hw.Hybrid ? "" : "This CPU has one kind of core, so this does nothing here.", p.PerformanceCores, v => { p.PerformanceCores = v; Save(); }),
                Switch("Turn off fullscreen optimizations", "The same box as in the exe's Properties, Compatibility tab. Helps some older games; turned back on when the game closes.", p.NoFullscreenOptimizations, v => { p.NoFullscreenOptimizations = v; Save(); }),
                Switch("Ease background apps", "", p.Calm, v => { p.Calm = v; Save(); }),
                TrialCard(g),
                Row(Btn("Use the default profile", () => { Store.State.Profiles.Remove(g.Folder); Store.Save(); Render(); }, false, true), Btn("Open folder", () => Open(g.Folder), false, true)));
            return s;
        }

        private void AddGame()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Games (*.exe)|*.exe", Title = "Pick a game" };
            if (d.ShowDialog(this) != true) return;
            if (!Store.State.Extra.Contains(d.FileName)) Store.State.Extra.Add(d.FileName);
            Store.Save(); Autopilot.Rescan(); Render();
        }

        // =============== Startup apps ===============
        private void StartupPage()
        {
            var items = StartupApps.List();
            Head("Startup apps", $"{items.Count(i => i.Enabled)} programs start with Windows. Every one of them is running in the background while you play. Switching one off doesn't uninstall it, and you can switch it back on here any time.");
            if (items.Count == 0) { Add(Card(Sub("Nothing starts with Windows."))); return; }
            foreach (var i in items)
            {
                var d = new DockPanel();
                var cb = new CheckBox { Style = S("Switch"), IsChecked = i.Enabled, VerticalAlignment = VerticalAlignment.Center, IsEnabled = !i.NeedsAdmin || Native.IsAdmin };
                cb.Click += (_, _) => { string e = StartupApps.Set(i, cb.IsChecked == true); Toast(e ?? (cb.IsChecked == true ? $"{i.Name} starts with Windows again." : $"{i.Name} no longer starts with Windows. The files stay where they are.")); Render(); };
                DockPanel.SetDock(cb, Dock.Right); d.Children.Add(cb);
                var title = new WrapPanel(); title.Children.Add(T(i.Name, 14, "Text", FontWeights.SemiBold));
                title.Children.Add(Tag(i.Where switch { "HKCU" => "you", "HKLM" => "all users", "Folder" => "startup folder", _ => "all users folder" }, i.NeedsAdmin ? "Warn" : "Muted"));
                if (!i.Enabled) title.Children.Add(Tag("off", "Muted"));
                var cmd = Mono(i.Command, 10.5, "Muted"); cmd.TextTrimming = TextTrimming.CharacterEllipsis; cmd.TextWrapping = TextWrapping.NoWrap;
                d.Children.Add(Stack(title, cmd));
                Add(Card(d, new Thickness(0, 0, 0, 6), 12));
            }
        }
    }
}
