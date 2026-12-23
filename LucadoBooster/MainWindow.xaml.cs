using LucadoBooster.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static LucadoBooster.Ui;

namespace LucadoBooster
{
    public partial class MainWindow : Window
    {
        private string _page = "home";
        private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
        /// <summary>Bits of the current page that update every second without rebuilding the page.</summary>
        private readonly List<Action> _live = new();
        private readonly Dictionary<string, RadioButton> _navButtons = new();
        private readonly Spark _topSpark = new() { Source = () => Live.CpuHist, Fill = false };

        private static readonly (string id, string label, string section)[] Pages =
        {
            ("home", "⌂  Dashboard", "Monitor"), ("pilot", "⚡  Autopilot", "Monitor"), ("overlay", "◫  Overlay", "Monitor"), ("procs", "≡  Processes", "Monitor"), ("sessions", "∿  Sessions", "Monitor"), ("play", "◷  Play time", "Monitor"), ("bench", "▮  Benchmark", "Monitor"), ("net", "◎  Network", "Monitor"),
            ("tweaks", "⚙  Tweaks", "Tune"), ("games", "🎮  Games", "Tune"), ("startup", "⏻  Startup apps", "Tune"), ("gear", "⌖  Gear test", "Tune"),
            ("storage", "▤  Storage", "Machine"), ("drivers", "⬆  Drivers", "Machine"), ("crashes", "✚  Crash doctor", "Machine"), ("journal", "↺  Changes", "Machine"), ("system", "▣  System", "Machine"), ("settings", "☰  Settings", "Machine"), ("account", "◉  Game Junkies", "Machine"), ("help", "?  Help", "Machine")
        };

        // power modes, slowest to fastest, by Windows' plan ids
        private static readonly (string name, string guid)[] Modes =
        {
            ("Super save", "a1841308-3541-4fab-bc81-f71556f20b4a"), ("Power save", "a1841308-3541-4fab-bc81-f71556f20b4a"), ("Balanced", "381b4222-f694-41f0-9685-ff5bb260df2e"),
            ("Full speed", Booster.High), ("Super speed", Booster.Ultimate)
        };

        public MainWindow()
        {
            InitializeComponent();
            // open no bigger than the screen it's on
            MinWidth = Math.Min(MinWidth, SystemParameters.WorkArea.Width); MinHeight = Math.Min(MinHeight, SystemParameters.WorkArea.Height);
            Width = Math.Min(Width, SystemParameters.WorkArea.Width - 24); Height = Math.Min(Height, SystemParameters.WorkArea.Height - 24);
            if (WindowFit.Put(this, Store.State.WindowAt) && Store.State.WindowAt.EndsWith("|full")) WindowState = WindowState.Maximized;
            Loaded += (_, _) => Dispatcher.BeginInvoke(() => WindowFit.Keep(this), System.Windows.Threading.DispatcherPriority.Loaded);
            StateChanged += (_, _) => { if (WindowState == WindowState.Normal && IsVisible) Dispatcher.BeginInvoke(() => WindowFit.Keep(this), System.Windows.Threading.DispatcherPriority.Loaded); };
            Ver.Text = "v" + Updater.CurrentText; SVer.Text = "v" + Updater.CurrentText;
            Machine.Text = $"{(Hw.IsLaptop ? "Laptop" : "Desktop")} · {Hw.Cpu} · {Hw.Gpu}";
            TopSpark.Child = _topSpark;
            // on a narrow window the little graph and the shortcut hint make way for the numbers
            SizeChanged += (_, e) => { var v = e.NewSize.Width < 1140 ? Visibility.Collapsed : Visibility.Visible; TopSpark.Visibility = v; PaletteBtn.Visibility = v; TopClock.Visibility = TopTimer.Visibility = e.NewSize.Width < 960 ? Visibility.Collapsed : Visibility.Visible; AdminBadge.Visibility = e.NewSize.Width < 760 ? Visibility.Collapsed : Visibility.Visible; Machine.MaxWidth = e.NewSize.Width < 960 ? 230 : 330; };
            BuildNav();
            AdminBadge.BorderBrush = Native.IsAdmin ? B("Good") : B("Warn");
            AdminText.Text = Native.IsAdmin ? "Administrator" : "Standard user"; AdminText.Foreground = AdminBadge.BorderBrush;
            ElevateBtn.Visibility = Native.IsAdmin ? Visibility.Collapsed : Visibility.Visible;
            ElevateBtn.Click += (_, _) => Elevation.Restart();
            PaletteBtn.Click += (_, _) => Palette();
            BoostBtn.Click += (_, _) => BoostNow();
            PowerLeft.Click += (_, _) => ShiftPower(-1); PowerRight.Click += (_, _) => ShiftPower(1);
            for (int i = 0; i < 5; i++) PowerSteps.Children.Add(new Border { Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(2) });
            Autopilot.Changed += () => Dispatcher.BeginInvoke(() => { UpdateChrome(); if (_page is "home" or "pilot" or "sessions") Render(); });
            Balancer.Event += e => Dispatcher.BeginInvoke(() => SEvent.Text = e);
            _tick.Tick += (_, _) => { UpdateChrome(); foreach (var a in _live.ToList()) try { a(); } catch { } };
            _tick.Start();
            Closing += (s, e) => { e.Cancel = true; KeepSpot(); Hide(); };
            IsVisibleChanged += (_, _) => Overlays.Preview = _page == "overlay" && IsVisible;
            Overlays.Changed += () => Dispatcher.BeginInvoke(() => { UpdateChrome(); if (_page is "overlay" or "pilot") Render(); });
            PreviewKeyDown += Keys; PreviewKeyUp += (_, e) => TestKey(e, false);
            // keys let go in another window never say so here
            Deactivated += (_, _) => { if (_held.Count > 0) { _held.Clear(); _keysPaint?.Invoke(); } };
            // once at the start, so the dashboard can mention what it finds
            Task.Run(() => { Crashes.Read(); DriveHealth.Read(); }).ContinueWith(_ => Dispatcher.BeginInvoke(() => { if (_page == "home") Render(); }));
            UpdatePower(); UpdateChrome(); Render();
        }

        private void BuildNav()
        {
            Nav.Children.Clear(); _navButtons.Clear();
            string section = null;
            foreach (var (id, label, sec) in Pages)
            {
                if (sec != section) { Nav.Children.Add(new TextBlock { Text = sec, Style = S("Section") }); section = sec; }
                var r = new RadioButton { Style = S("Nav"), GroupName = "nav", Tag = id, IsChecked = id == _page };
                var d = new DockPanel();
                var badge = new TextBlock { FontSize = 11, Foreground = B("Muted"), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(badge, Dock.Right); d.Children.Add(badge);
                // the icons are different widths, so each gets a fixed column to keep the names lined up
                var parts = label.Split("  ", 2);
                var ico = new TextBlock { Text = parts[0], Width = 20, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 9, 0) };
                DockPanel.SetDock(ico, Dock.Left); d.Children.Add(ico); d.Children.Add(new TextBlock { Text = parts[^1] });
                r.Content = d; r.Checked += (_, _) => Go(id);
                Nav.Children.Add(r); _navButtons[id] = r;
            }
            UpdateBadges();
        }

        private void UpdateBadges()
        {
            void Set(string id, string t) { if (_navButtons.TryGetValue(id, out var r) && r.Content is DockPanel d && d.Children[0] is TextBlock b) b.Text = t; }
            Set("tweaks", Tweaks.All.Count(t => t.Fits() && !t.Applied).ToString());
            Set("games", Autopilot.Library.Count.ToString());
            Set("journal", Store.State.Journal.Count(c => !c.Reverted).ToString());
            Set("drivers", Store.State.LastDriverCount > 0 ? Store.State.LastDriverCount.ToString() : "");
        }

        public void Go(string id)
        {
            if (_page == "gear" && id != "gear") GearStop();
            _page = id;
            HelpDesk.Page = Pages.First(p => p.id == id).label.Split("  ", 2)[^1]; HelpDesk.Note($"Page: {HelpDesk.Page}");
            if (_navButtons.TryGetValue(id, out var r) && r.IsChecked != true) r.IsChecked = true;
            Scroller.ScrollToTop();
            Render();
        }

        public Exception LastProblem;
        public void Render()
        {
            _live.Clear();
            Overlays.Preview = _page == "overlay" && IsVisible;
            Page.Children.Clear();
            try
            {
            switch (_page)
            {
                case "pilot": PilotPage(); break;
                case "overlay": OverlayPage(); break;
                case "procs": ProcessesPage(); break;
                case "sessions": SessionsPage(); break;
                case "play": PlayPage(); break;
                case "help": HelpPage(); break;
                case "account": AccountPage(); break;
                case "gear": GearPage(); break;
                case "crashes": CrashesPage(); break;
                case "bench": BenchPage(); break;
                case "net": NetPage(); break;
                case "tweaks": TweaksPage(); break;
                case "games": GamesPage(); break;
                case "startup": StartupPage(); break;
                case "storage": StoragePage(); break;
                case "drivers": DriversPage(); break;
                case "journal": JournalPage(); break;
                case "system": SystemPage(); break;
                case "settings": SettingsPage(); break;
                default: HomePage(); break;
            }
            }
            catch (Exception e)
            {
                // one broken page says so and leaves the rest of the app alone
                App.Note(e); LastProblem = e;
                Add(Card(Stack(H2("This page couldn't open"), Sub(e.Message), Row(Btn("Try again", Render, true), Btn("Open the log", () => Open(App.LogFile))))));
            }
            UpdateBadges();
        }

        private void Add(UIElement e) => Page.Children.Add(e);
        private void Head(string title, string sub) { Add(H1(title)); if (!string.IsNullOrEmpty(sub)) { var s = Sub(sub); s.Margin = new Thickness(0, 0, 0, 18); s.MaxWidth = 900; s.HorizontalAlignment = HorizontalAlignment.Left; Add(s); } }
        private void Toast(string msg) { SEvent.Text = msg; }
        private void Say(string msg) => MessageBox.Show(this, msg, "Lucado Booster");

        private void UpdateChrome()
        {
            TCpu.Text = $"{Live.Cpu:0}%"; TGpu.Text = $"{Live.Gpu:0}%"; TRam.Text = $"{Live.RamUsedGb:0.0}/{Live.RamTotalGb:0}G";
            TClock.Text = Live.ClockMhz > 0 ? $"{Live.ClockMhz:0} MHz" : "-"; TTimer.Text = $"{Native.CurrentTimerMs():0.00} ms";
            _topSpark.InvalidateVisual();
            if (!Store.State.AutoBoost) { PilotState.Text = "Autopilot off"; PilotState.Foreground = B("Muted"); PilotSub.Text = "Turn it on in Autopilot"; }
            else if (Autopilot.Current != null) { PilotState.Text = Autopilot.Plain ? "Playing plain" : "Boosting"; PilotState.Foreground = B("Good"); PilotSub.Text = $"{Autopilot.Current.Name} · {DateTime.Now - Autopilot.CurrentSince:h\\:mm\\:ss}"; }
            else { PilotState.Text = "Autopilot on"; PilotState.Foreground = B("Good"); PilotSub.Text = $"Watching {Autopilot.Library.Count} games · {Live.Procs:0} processes"; }
            SPilot.Text = Store.State.AutoBoost ? "Autopilot on" : "Autopilot off";
            SUndo.Text = $"{Store.State.Journal.Count(c => !c.Reverted)} undo points";
        }

        // ---------- power mode ----------
        private int _mode = 2;
        private void UpdatePower()
        {
            string a = Regex.Match(Native.PowerCfg("/getactivescheme"), "[0-9a-fA-F-]{36}").Value;
            _mode = a.Equals(Booster.Ultimate, StringComparison.OrdinalIgnoreCase) ? 4 : a.Equals(Booster.High, StringComparison.OrdinalIgnoreCase) ? 3 : a.Equals(Modes[0].guid, StringComparison.OrdinalIgnoreCase) ? 1 : 2;
            PaintPower();
        }
        private void PaintPower()
        {
            PowerName.Text = Modes[_mode].name;
            for (int i = 0; i < 5; i++) ((Border)PowerSteps.Children[i]).Background = i <= _mode ? B("Brand") : B("Track");
        }
        private void ShiftPower(int d)
        {
            int next = Math.Clamp(_mode + d, 0, 4);
            if (next == 4 && !Native.PowerCfg("/list").Contains(Booster.Ultimate, StringComparison.OrdinalIgnoreCase))
            {
                if (!Native.IsAdmin) { Toast("Super speed uses the Ultimate Performance plan, which needs admin to add the first time."); return; }
                Native.PowerCfg($"/duplicatescheme {Booster.Ultimate} {Booster.Ultimate}");
            }
            Native.PowerCfg("/setactive " + Modes[next].guid);
            // the two saver steps share Windows' Power saver plan; Super save also caps the CPU at 70% for the quietest fan
            Native.PowerCfg($"/setacvalueindex scheme_current 54533251-82be-4824-96c1-47b60b740d00 bc5038f7-23e0-4960-96da-33abaf5935ec {(next == 0 ? 70 : 100)}");
            Native.PowerCfg("/setactive scheme_current");
            _mode = next; PaintPower(); Toast($"Power mode: {Modes[next].name}");
        }

        // ---------- boost now: everything in the safe catalogue that's off, plus memory and the timer ----------
        private void BoostNow()
        {
            // input tweaks change how the mouse and keyboard feel, so they're left for the person to pick on the Tweaks page
            var open = Tweaks.Open(Tweaks.Bundles[0]).Where(t => t.Category != "Input").ToList();
            int done = open.Count(t => Tweaks.ApplyOne(t) == null);
            long freed = Memory.TrimAll();
            Toast($"Boosted: {done} safe tweak(s) applied, {Hw.Size(Math.Max(0, freed))} of memory freed.");
            Render();
        }

        // ---------- keyboard: Ctrl+K for the command list, Ctrl+1..9 for pages ----------
        private void Keys(object sender, KeyEventArgs e)
        {
            if (TestKey(e, true) || Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key == Key.K) { Palette(); e.Handled = true; return; }
            int n = e.Key >= Key.D1 && e.Key <= Key.D9 ? e.Key - Key.D1 : -1;
            if (n >= 0 && n < Pages.Length) { Go(Pages[n].id); e.Handled = true; }
        }

        private void Palette()
        {
            var actions = new List<(string name, Action run)>();
            foreach (var p in Pages) actions.Add(("Go to " + p.label.Substring(3).Trim(), () => Go(p.id)));
            actions.Add(("Report a problem or ask for help", () => Go("help")));
            actions.Add(("Boost now", BoostNow));
            actions.Add(("Free memory", () => Toast($"Freed {Hw.Size(Math.Max(0, Memory.TrimAll()))} of memory.")));
            actions.Add(("Undo everything Lucado Booster changed", () => { int n = Booster.UndoAll(); Toast($"Put back {n} session change(s)."); }));
            actions.Add(("Clear cached files from memory", () => { double mb = Standby.Clear(); Toast(mb < 0 ? "That needs administrator rights." : $"Cleared {mb / 1024:0.0} GB of cached files."); }));
            actions.Add(("Copy my PC's details", () => { Clipboard.SetText(PcReport()); Toast("Copied."); }));
            actions.Add(("Show or hide the overlay numbers", () => { Store.State.Hud.On = !Store.State.Hud.On; Keep(); }));
            actions.Add(("Show or hide the crosshair", () => { Store.State.Crosshair.On = !Store.State.Crosshair.On; Keep(); }));
            actions.Add(("Rescan games", () => { Autopilot.Rescan(); Toast($"Found {Autopilot.Library.Count} games."); }));
            actions.Add(("Flush DNS", () => { Net.FlushDns(); Toast("DNS cache flushed."); }));
            actions.Add(("Check for updates", async () => await Updater.CheckNow()));
            actions.Add((Store.State.AutoBoost ? "Turn autopilot off" : "Turn autopilot on", () => { Store.State.AutoBoost = !Store.State.AutoBoost; Store.Save(); UpdateChrome(); }));
            if (!Native.IsAdmin) actions.Add(("Restart as administrator", Elevation.Restart));
            foreach (var g in Autopilot.Library.Where(CanPlay)) actions.Add(("Play " + g.Name, () => PlayGame(g)));
            foreach (var t in Tweaks.All.Where(t => t.Fits())) actions.Add(((t.Applied ? "Revert: " : "Apply: ") + t.Name, () => { string err = t.Applied ? Tweaks.RevertOne(t) : Tweaks.ApplyOne(t); Toast(err ?? $"Done: {t.Name}"); Render(); }));

            var win = new Window { Owner = this, Width = 560, Height = 440, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = B("Panel"), WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, BorderBrush = B("Line"), BorderThickness = new Thickness(1) };
            var box = new TextBox { Margin = new Thickness(12), Tag = "Type a page, a game or a tweak" };
            var list = new ListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = B("Text"), Margin = new Thickness(6, 0, 6, 10) };
            void Fill() { list.Items.Clear(); foreach (var a in actions.Where(a => a.name.Contains(box.Text, StringComparison.OrdinalIgnoreCase)).Take(40)) list.Items.Add(new ListBoxItem { Content = a.name, Tag = a.run, Padding = new Thickness(8, 6, 8, 6), Foreground = B("Text") }); if (list.Items.Count > 0) list.SelectedIndex = 0; }
            void Run() { if (list.SelectedItem is ListBoxItem i && i.Tag is Action a) { win.Close(); a(); } }
            box.TextChanged += (_, _) => Fill();
            box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Down) { list.SelectedIndex = Math.Min(list.Items.Count - 1, list.SelectedIndex + 1); e.Handled = true; } else if (e.Key == Key.Up) { list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1); e.Handled = true; } else if (e.Key == Key.Enter) Run(); else if (e.Key == Key.Escape) win.Close(); };
            list.MouseDoubleClick += (_, _) => Run();
            win.Deactivated += (_, _) => { try { win.Close(); } catch { } };
            var dock = new DockPanel(); DockPanel.SetDock(box, Dock.Top); dock.Children.Add(box); dock.Children.Add(list);
            win.Content = dock; Fill(); win.Loaded += (_, _) => box.Focus();
            win.ShowDialog();
        }

        /// <summary>Opens every page in turn and saves what it looks like. Only used by the automatic test.</summary>
        /// <summary>Remembers where the window is and how big, for next time.</summary>
        public void KeepSpot()
        {
            if (!IsVisible) return;
            string at = WindowFit.Spot(this); if (at.Length == 0) return; at += WindowState == WindowState.Maximized ? "|full" : "";
            if (at != Store.State.WindowAt) { Store.State.WindowAt = at; Store.Save(); }
        }

        private void TestGame()
        {
            Store.State.Hud.On = true; Store.State.Hud.Ping = true; Store.State.Crosshair.On = true;
            // made-up sessions, so the pages that need some have something to show
            for (int i = 0; i < 5; i++)
                Store.State.Sessions.Add(new SessionReport { Game = "Test game", Folder = Environment.SystemDirectory, Started = DateTime.Now.AddHours(-30 + i * 5), Ended = DateTime.Now.AddHours(-29 + i * 5), AvgCpu = 40, AvgGpu = 88, PeakCpu = 91, PeakRamPct = 70, Plain = i % 2 == 1, Watched = true, AvgFps = i % 2 == 1 ? 118 + i : 131 + i, Low1 = i % 2 == 1 ? 70 + i : 88 + i, Low01 = 52, FpsLine = Enumerable.Range(0, 90).Select(x => 120 + (int)(12 * Math.Sin(x / 5.0))).ToList(), Timeline = Enumerable.Range(0, 90).Select(x => 40 + x % 9).ToList(), GpuLine = Enumerable.Range(0, 90).Select(x => 85 + x % 7).ToList(),
                    Applied = new List<string> { "High priority" }, Stutters = new List<StutterNote> { new() { At = 340, Ms = 180, Who = "chrome", Why = "cpu" }, new() { At = 900, Ms = 95, Who = "MsMpEng", Why = "disk" }, new() { At = 1500, Ms = 70, Why = "game" } } });
            Autopilot.Library.Add(new Game { Name = "Test game", Folder = Environment.SystemDirectory, Exe = System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe"), Source = "Added by you" }); _gameOpen = Environment.SystemDirectory;
        }

        /// <summary>For testing: every page at several window sizes, then quit.</summary>
        public Task Sizes(string dir, Action done)
        {
            TestGame();
            return SizeTour.Run(this, dir, Pages.Select(p => (p.id, (Func<Task>)(() => { Go(p.id); return Task.CompletedTask; }))).Append(("signedin", () => { Account.Demo(); Go("account"); return Task.CompletedTask; })), new[] { (700, 440), (860, 560), (1320, 860), (2560, 1400) }, done);
        }

        public async Task Shots(string dir, Action done)
        {
            System.IO.Directory.CreateDirectory(dir);
            TestGame();
            foreach (var (id, _, _) in Pages)
            {
                string note = "ok";
                LastProblem = null;
                try { Go(id); } catch (Exception e) { note = e.ToString(); }
                if (LastProblem != null) note = LastProblem.ToString();
                await Task.Delay(2500);
                try
                {
                    if (id == "overlay")
                    {
                        var sb = System.Windows.Forms.Screen.PrimaryScreen.Bounds; using var shot = new System.Drawing.Bitmap(sb.Width, sb.Height);
                        using (var g = System.Drawing.Graphics.FromImage(shot)) g.CopyFromScreen(0, 0, 0, 0, shot.Size);
                        shot.Save(System.IO.Path.Combine(dir, "over-the-desktop.png"));
                    }
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Page.ActualWidth + 40, (int)Math.Min(2600, Page.ActualHeight + 20), 96, 96, PixelFormats.Pbgra32);
                    var v = new DrawingVisual(); using (var dc = v.RenderOpen()) { dc.DrawRectangle(B("Bg"), null, new Rect(0, 0, bmp.Width, bmp.Height)); dc.DrawRectangle(new VisualBrush(Page) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(20, 10, Page.ActualWidth, Page.ActualHeight)); }
                    bmp.Render(v);
                    var png = new System.Windows.Media.Imaging.PngBitmapEncoder(); png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using var f = System.IO.File.Create(System.IO.Path.Combine(dir, id + ".png")); png.Save(f);
                }
                catch (Exception e) { note += " picture: " + e.Message; }
                System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "log.txt"), $"{id}: {note}\n");
            }
            try { WritePng(Picture(Store.State.Sessions[^1]), System.IO.Path.Combine(dir, "session-picture.png")); } catch (Exception e) { System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "log.txt"), $"picture PROBLEM {e}\n"); }
            try { string f = System.IO.Path.Combine(dir, "settings.json"); Store.State.IdleMinutes = 30; Store.Export(f); Store.State.IdleMinutes = 5; string bad = Store.Import(f); System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "log.txt"), $"settings file: {(bad == null && Store.State.IdleMinutes == 30 && Store.State.Sessions.Count >= 5 ? "ok" : "PROBLEM " + bad)}\n"); } catch (Exception e) { System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "log.txt"), $"settings PROBLEM {e}\n"); }
            // count this app's own frames for a few seconds: proof that frame counting works on this PC
            Frames.Watch(Environment.ProcessId);
            var spin = new Border { Width = 40, Height = 40, Background = B("Accent"), RenderTransform = new RotateTransform() }; Page.Children.Insert(0, spin);
            ((RotateTransform)spin.RenderTransform).BeginAnimation(RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 14400, TimeSpan.FromSeconds(48)));
            await Task.Delay(8000);
            var seen = string.Join(", ", Frames.Seen().OrderByDescending(x => x.Value).Take(6).Select(x => { try { return Process.GetProcessById(x.Key).ProcessName + "=" + x.Value; } catch { return x.Key + "=" + x.Value; } }));
            // hold this window still while another program works hard: the detective should name it
            Activate(); Stutters.Start(Environment.ProcessId); await Task.Delay(23000);
            using (var hog = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -Command \"$e=(Get-Date).AddSeconds(5); while((Get-Date) -lt $e){}\"") { UseShellExecute = false, CreateNoWindow = true })) { await Task.Delay(2500); System.Threading.Thread.Sleep(400); await Task.Delay(7000); }
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "log.txt"), $"stutters: {string.Join("; ", Stutters.Found.Select(n => $"{n.At}s {n.Ms}ms {n.Who} {n.Why}"))} (want powershell cpu)\ncrashes: {string.Join("; ", (Crashes.Last ?? new()).Take(8).Select(x => x.Title + " x" + x.When.Count))} {Crashes.Problem}\ndrives: {string.Join("; ", (DriveHealth.Last ?? new()).Select(d => $"{d.Name} {d.Type} {d.Health} wear {d.Wear} temp {d.Temp}"))}\n"); Stutters.Stop();
            var m = Standby.Read();
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "log.txt"), $"frames: listening={Frames.Listening} now={Frames.Now()} session={Frames.Session()} seen: {seen} problem: {Frames.Problem}\nstandby: {m}\nservices: {string.Join(", ", Services.All.Select(x => x.id + "=" + Services.Running(x.id)))}\nping: {LivePing.Now} ms {LivePing.Loss}% lost\nhotkeys taken: {string.Join(",", Overlays.Taken)}\ntweaks: {string.Join(", ", Tweaks.All.Where(t => t.Fits()).Select(t => t.Id + (t.Applied ? "=on" : "")))}\n");
            // turn every safe tweak on, check it took, then put it all back and check that too
            var safe = Tweaks.All.Where(t => t.Fits() && !t.Locked && !t.Applied && t.Category != "GPU and display").ToList();
            foreach (var t in safe) { string err = Tweaks.ApplyOne(t); bool on = t.Applied; string back = Tweaks.RevertOne(t); System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "log.txt"), $"tweak {t.Id}: {(err == null && on && back == null && !t.Applied ? "ok" : $"PROBLEM apply={err} on={on} back={back} after={t.Applied}")}\n"); }
            done();
        }

        private static void Open(string target) { try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { } }
    }
}
