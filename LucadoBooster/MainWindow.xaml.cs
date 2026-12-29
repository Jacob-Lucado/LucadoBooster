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

        private static readonly (string id, string label, string section)[] Pages =
        {
            ("home", "Pit board", "Garage"), ("games", "Games", "Garage"), ("pilot", "Autopilot", "Garage"), ("journal", "Changes", "Garage"),
            ("overlay", "Overlay", "Race day"), ("sessions", "Sessions", "Race day"), ("play", "Play time", "Race day"),
            ("tweaks", "Tweaks", "Workshop"), ("startup", "Startup apps", "Workshop"), ("procs", "Processes", "Workshop"), ("drivers", "Drivers", "Workshop"), ("storage", "Storage", "Workshop"),
            ("bench", "Benchmark", "Test track"), ("gear", "Gear test", "Test track"), ("net", "Network", "Test track"), ("crashes", "Crash doctor", "Test track"), ("system", "System", "Test track"),
            // these are the icons in the corner
            ("settings", "Settings", ""), ("account", "Game Junkies", ""), ("looks", "Themes", ""), ("help", "Help", "")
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
            // on a narrow window the name and the button make way for the rooms
            SizeChanged += (_, e) => { Brand.Visibility = e.NewSize.Width < 1080 ? Visibility.Collapsed : Visibility.Visible; BoostBtn.Visibility = e.NewSize.Width < 900 ? Visibility.Collapsed : Visibility.Visible; foreach (var r in _rooms.Values) r.FontSize = e.NewSize.Width < 780 ? 14 : 17; };
            BuildNav();
            PaletteBtn.Click += (_, _) => Palette(); BoostBtn.Click += (_, _) => BoostNow();
            HelpBtn.Click += (_, _) => Go("help"); LooksBtn.Click += (_, _) => Go("looks"); Looks.Changed += () => Dispatcher.BeginInvoke(() => { DressBar(); PaintNav(); Render(); }); SourceInitialized += (_, _) => DressBar(); AccountBtn.Click += (_, _) => Go("account"); SettingsBtn.Click += (_, _) => Go("settings");
            _noteTimer.Tick += (_, _) => { _noteTimer.Stop(); Note.Visibility = Visibility.Collapsed; };
            Autopilot.Changed += () => Dispatcher.BeginInvoke(() => { Looks.GameChanged(); if (_page is "home" or "pilot" or "sessions") Render(); });
            Account.PicksChanged += () => Dispatcher.BeginInvoke(() => { if (_page == "home") Render(); });
            Freebies.Changed += () => Dispatcher.BeginInvoke(() => { if (_page == "home") Render(); });
            Balancer.Event += e => Dispatcher.BeginInvoke(() => { if (_page == "home") Toast(e); });
            _tick.Tick += (_, _) => { foreach (var a in _live.ToList()) try { a(); } catch { } };
            _tick.Start();
            Closing += (s, e) => { e.Cancel = true; KeepSpot(); Hide(); };
            IsVisibleChanged += (_, _) => Overlays.Preview = _page == "overlay" && IsVisible;
            Overlays.Changed += () => Dispatcher.BeginInvoke(() => { if (_page is "overlay" or "pilot") Render(); });
            PreviewKeyDown += Keys; PreviewKeyUp += (_, e) => TestKey(e, false);
            // keys let go in another window never say so here
            Deactivated += (_, _) => { if (_held.Count > 0) { _held.Clear(); _keysPaint?.Invoke(); } };
            // once at the start, so the dashboard can mention what it finds
            Task.Run(() => { Crashes.Read(); DriveHealth.Read(); }).ContinueWith(_ => Dispatcher.BeginInvoke(() => { if (_page == "home") Render(); }));
            UpdatePower(); Go("home");
        }

        private readonly Dictionary<string, RadioButton> _rooms = new();
        private readonly Dictionary<string, string> _lastIn = new();   // the page you were on in each room
        private string _room;
        private static string RoomOf(string id) => Pages.First(p => p.id == id).section;

        private void BuildNav()
        {
            foreach (string room in Pages.Select(p => p.section).Where(x => x.Length > 0).Distinct())
            {
                var r = new RadioButton { Style = S("Room"), GroupName = "rooms", Content = room };
                r.Click += (_, _) => Go(_lastIn.TryGetValue(room, out var last) ? last : Pages.First(p => p.section == room).id);
                Nav.Children.Add(r); _rooms[room] = r;
            }
        }

        /// <summary>Shows the pages of the room this page is in.</summary>
        private void PaintNav()
        {
            string room = RoomOf(_page);
            foreach (var (name, r) in _rooms) r.IsChecked = name == room;
            if (room.Length > 0) _lastIn[room] = _page;
            if (room != _room)
            {
                _room = room; SubNav.Children.Clear(); _navButtons.Clear();
                foreach (var (id, label, _) in Pages.Where(p => p.section == room && room.Length > 0))
                {
                    var count = T("", 11.5, "Muted", FontWeights.Bold, new Thickness(6, 1, 0, 0));
                    var r = new RadioButton { Style = S("Sub1"), GroupName = "pages", Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = label }, count } } };
                    r.Click += (_, _) => Go(id); SubNav.Children.Add(r); _navButtons[id] = r;
                }
            }
            if (_navButtons.TryGetValue(_page, out var on)) on.IsChecked = true;
            foreach (var (b, id) in new[] { (HelpBtn, "help"), (AccountBtn, "account"), (LooksBtn, "looks"), (SettingsBtn, "settings") }) b.Foreground = B(id == _page ? "Accent" : "Text");
        }

        private void UpdateBadges()
        {
            void Set(string id, int n) { if (_navButtons.TryGetValue(id, out var r) && r.Content is StackPanel d && d.Children[1] is TextBlock b) { b.Text = n > 0 ? n.ToString() : ""; b.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed; } }
            Set("tweaks", Tweaks.All.Count(t => t.Fits() && !t.Applied));
            Set("games", Autopilot.Library.Count);
            Set("journal", Store.State.Journal.Count(c => !c.Reverted));
            Set("drivers", Store.State.LastDriverCount);
        }

        public void Go(string id)
        {
            if (_page == "gear" && id != "gear") GearStop();
            _page = id;
            HelpDesk.Page = Pages.First(p => p.id == id).label; HelpDesk.Note($"Page: {HelpDesk.Page}");
            PaintNav();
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
                case "looks": LooksPage(); break;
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
            UpdateBadges(); NameThem(Page);
        }

        /// <summary>Switches and boxes without words of their own take the words next to them, so a screen reader can say what they do.</summary>
        private static void NameThem(DependencyObject o)
        {
            foreach (var k in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>())
            {
                if (k is CheckBox { Content: null } or ComboBox or TextBox or Slider or Button { Content: null } && string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(k)))
                {
                    string near = (k as TextBox)?.Tag as string ?? "";
                    for (DependencyObject up = o; near.Length == 0 && up != null && up is not StackPanel { Name: "Page" }; up = LogicalTreeHelper.GetParent(up)) near = Words(up);
                    if (near.Length > 0) System.Windows.Automation.AutomationProperties.SetName(k, near);
                }
                NameThem(k);
            }
        }
        private static string Words(DependencyObject o) { if (o is TextBlock t) return t.Text; if (o is Button or ComboBox) return ""; foreach (var k in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>()) if (Words(k) is { Length: > 1 } s) return s; return ""; }

        private void Add(UIElement e) => Page.Children.Add(e);
        private void Head(string title, string sub) { Add(H1(title)); if (!string.IsNullOrEmpty(sub)) { var s = Sub(sub); s.Margin = new Thickness(0, 0, 0, 18); s.MaxWidth = 900; s.HorizontalAlignment = HorizontalAlignment.Left; Add(s); } }
        private readonly DispatcherTimer _noteTimer = new() { Interval = TimeSpan.FromSeconds(6) };
        private void Toast(string msg) { if (string.IsNullOrEmpty(msg)) return; NoteText.Text = msg; Note.Visibility = Visibility.Visible; _noteTimer.Stop(); _noteTimer.Start(); }
        private void Say(string msg) => MessageBox.Show(this, msg, "Lucado Booster");

        /// <summary>Redraws the page that shows whether autopilot is on.</summary>
        private void UpdateChrome() { if (_page == "home") Render(); }

        // ---------- power mode ----------
        private int _mode = 2;
        private void UpdatePower()
        {
            string a = Regex.Match(Native.PowerCfg("/getactivescheme"), "[0-9a-fA-F-]{36}").Value;
            _mode = a.Equals(Booster.Ultimate, StringComparison.OrdinalIgnoreCase) ? 4 : a.Equals(Booster.High, StringComparison.OrdinalIgnoreCase) ? 3 : a.Equals(Modes[0].guid, StringComparison.OrdinalIgnoreCase) ? 1 : 2;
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
            _mode = next; Toast($"Gear {next + 1}: {Modes[next].name}"); if (_page == "home") Render();
        }

        // ---------- boost now: everything in the safe catalogue that's off, plus memory and the timer ----------
        private void BoostNow()
        {
            // input tweaks change how the mouse and keyboard feel, so they're left for the person to pick on the Tweaks page
            var open = Tweaks.Open(Tweaks.Bundles[0]).Where(t => t.Category != "Input").ToList();
            int done = open.Count(t => Tweaks.ApplyOne(t) == null);
            long freed = Memory.TrimAll();
            Render();
            Toast($"Green light. {done} fix{(done == 1 ? "" : "es")} turned on, {Hw.Size(Math.Max(0, freed))} of memory freed.");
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
            foreach (var p in Pages) actions.Add(("Go to " + p.label, () => Go(p.id)));
            actions.Add(("Report a problem or ask for help", () => Go("help")));
            actions.Add(("Green light: turn on every gentle fix", BoostNow));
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
            foreach (var l in Looks.Mine.Concat(Looks.Built)) actions.Add(("Theme: " + l.Name, () => Looks.Use(l.Id)));
            foreach (var g in Autopilot.Library.Where(CanPlay)) actions.Add(("Play " + g.Name, () => PlayGame(g)));
            foreach (var t in Tweaks.All.Where(t => t.Fits())) actions.Add(((t.Applied ? "Revert: " : "Apply: ") + t.Name, () => { string err = t.Applied ? Tweaks.RevertOne(t) : Tweaks.ApplyOne(t); Toast(err ?? $"Done: {t.Name}"); Render(); }));

            var win = new Window { Owner = this, Foreground = B("Text"), FontFamily = FontFamily, Width = 560, Height = 440, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = B("Panel"), WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, BorderBrush = B("Line"), BorderThickness = new Thickness(1) };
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
                    Songs = new List<SongNote> { new() { Title = "Night Drive", Artist = "Test Band", Seconds = 240, Fps = 131 }, new() { Title = "Second Wind", Artist = "Someone Else", Seconds = 200, Fps = 126 }, new() { Title = "A song with quite a long name, live at the big hall", Artist = "The Long Name Orchestra", Seconds = 90, Fps = 122 } },
                    Applied = new List<string> { "High priority" }, Stutters = new List<StutterNote> { new() { At = 340, Ms = 180, Who = "chrome", Why = "cpu" }, new() { At = 900, Ms = 95, Who = "MsMpEng", Why = "disk" }, new() { At = 1500, Ms = 70, Why = "game" } } });
            for (int i = 0; i < 40; i++) Store.State.Played[PlayTime.Key(DateTime.Today.AddDays(-i * 2 - i / 7))] = new() { ["Test game"] = 60 + i % 5 * 40, [i % 3 == 0 ? "A game with a really quite long name" : "Something else"] = 45 };
            Autopilot.Library.Add(new Game { Name = "Test game", Folder = Environment.SystemDirectory, Exe = System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe"), Source = "Added by you" }); _gameOpen = Environment.SystemDirectory;
        }

        /// <summary>For testing: every page at several window sizes, then quit.</summary>
        public Task Sizes(string dir, Action done)
        {
            Looks.Showing = true; TestGame(); System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "log.txt"), $"headline letters: {(new Typeface(BigFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var gt) ? string.Join(",", gt.FamilyNames.Values) : "none")}\n");
            return SizeTour.Run(this, dir, Pages.Select(p => (p.id, (Func<Task>)(() => { Go(p.id); return Task.CompletedTask; }))).Append(("signedin", () => { Account.Demo(); Go("account"); return Task.CompletedTask; })).Append(("signedin-home", () => { Go("home"); if (LookBack() is int y and > 0 && ReadYear(y) is { } r) WritePng(YearPicture(r), System.IO.Path.Combine(dir, "year.png")); return Task.CompletedTask; }))
                .Concat(Looks.Built.Skip(1).Select(l => ("look-" + l.Id, (Func<Task>)(async () => { Looks.Use(l.Id); await Task.Delay(300); Go("home"); }))))
                .Append(("in-snow", async () => { Looks.Use("snow"); await Task.Delay(300); Go("tweaks"); })).Append(("in-clean", async () => { Looks.Use("clean"); await Task.Delay(300); Go("overlay"); }))
                .Where(p => Environment.GetCommandLineArgs() is var a && (Array.IndexOf(a, "--only") is var o && (o < 0 || o + 1 >= a.Length || p.Item1.StartsWith(a[o + 1], StringComparison.Ordinal)))), new[] { (700, 440), (860, 560), (1320, 860), (2560, 1400) }, done);
        }

        public Task UseAll(string dir, Action done)
        {
            TestGame(); return UseTour.Run(this, dir, Pages.Select(p => (p.id, (Func<Task>)(() => { Go(p.id); return Task.CompletedTask; }))), "quit|update|Get it|restart as|restart to|reboot|shut ?down|sign out|as admin|end task|close them|uninstall", () => (Page, _page), done);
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
