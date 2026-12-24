using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LucadoBooster.Core;

namespace LucadoBooster.Mac
{
    public sealed class MainWindow : Window
    {
        private readonly ContentControl _page = new();
        private readonly List<(Button btn, Func<Control> make)> _nav = new();
        private Action<Snapshot> _onSnap = _ => { };
        private Snapshot _last;
        private Process _awake;
        private readonly Border _updateBar = new() { IsVisible = false, Background = Ui.Track, Padding = new Thickness(14, 8), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 0, 14) };
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

        public MainWindow()
        {
            Title = "Lucado Booster";
            Width = 1040; Height = 700; MinWidth = 860; MinHeight = 580;
            Background = Ui.Bg;
            try { Icon = new WindowIcon(typeof(MainWindow).Assembly.GetManifestResourceStream("icon.png")); } catch { }

            var side = new StackPanel { Spacing = 4, Margin = new Thickness(14, 18) };
            Bitmap logo = null; try { logo = new Bitmap(typeof(MainWindow).Assembly.GetManifestResourceStream("icon.png")!); } catch { }
            var brand = Ui.Row(new Image { Width = 34, Height = 34, Source = logo }, Ui.Stack(0, new TextBlock { Text = "Lucado", FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Ui.Text }, new TextBlock { Text = "Booster", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Ui.Accent }));
            brand.Margin = new Thickness(4, 0, 0, 18);
            side.Children.Add(brand);
            AddNav(side, "◉  Monitor", Monitor);
            AddNav(side, "🎮  Play", Play);
            AddNav(side, "⚡  Boost", Boost);
            AddNav(side, "✦  Clean up", Clean);
            AddNav(side, "⇅  Network", Network);
            AddNav(side, "⚙  Settings", About);

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*") };
            grid.Children.Add(new Border { Background = Ui.Panel, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = side });
            var main = new DockPanel { Margin = new Thickness(28, 22) };
            DockPanel.SetDock(_updateBar, Dock.Top);
            main.Children.Add(_updateBar);
            main.Children.Add(new ScrollViewer { Content = _page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            Grid.SetColumn(main, 1);
            grid.Children.Add(main);
            Content = grid;
            Show(0);

            // the live readings, every two seconds
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    try { var s = await MacSystem.ReadAsync(); _last = s; Dispatcher.UIThread.Post(() => _onSnap(s)); }
                    catch (Exception e) { App.Log("Reading the system failed: " + e.Message); }
                    await Task.Delay(2000);
                }
            });
            _ = CheckUpdatesAsync();
            DispatcherTimer.Run(() => { _ = CheckUpdatesAsync(); return true; }, TimeSpan.FromHours(6));
        }

        // the icons are different widths, so each sits in a fixed column to keep the names lined up
        private static Control NavLabel(string label)
        {
            var parts = label.Split("  ", 2);
            var icon = new TextBlock { Text = parts[0], Width = 22, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Text = parts[^1], Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            return new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, name } };
        }

        private void AddNav(StackPanel side, string label, Func<Control> make)
        {
            int i = _nav.Count;
            var b = new Button { Content = NavLabel(label), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 9), CornerRadius = new CornerRadius(9), Background = Brushes.Transparent, Foreground = Ui.Muted, BorderThickness = new Thickness(0), FontSize = 14 };
            b.Click += (_, _) => Show(i);
            _nav.Add((b, make));
            side.Children.Add(b);
        }

        private void Show(int i)
        {
            for (int k = 0; k < _nav.Count; k++) { _nav[k].btn.Background = k == i ? Ui.Track : Brushes.Transparent; _nav[k].btn.Foreground = k == i ? Ui.Text : Ui.Muted; }
            _onSnap = _ => { };
            _page.Content = _nav[i].make();
            if (_last != null) _onSnap(_last);
        }

        private static (Border card, Action<double, string> set) Gauge(string label, IBrush color)
        {
            var value = new TextBlock { FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Ui.Text, Text = "…" };
            var sub = Ui.P("", Ui.Muted, 12);
            var bar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 6, MinWidth = 0, Foreground = color, Background = Ui.Track, CornerRadius = new CornerRadius(3) };
            var card = Ui.Card(Ui.Stack(6, Ui.P(label, Ui.Muted, 13), value, bar, sub));
            card.Margin = new Thickness(0, 0, 12, 12);
            return (card, (pct, text) => { value.Text = pct < 0 ? "—" : $"{pct:0}%"; bar.Value = Math.Max(0, pct); sub.Text = text; bar.Foreground = pct >= 90 ? Ui.Bad : pct >= 75 ? Ui.Warn : color; });
        }

        // ================= Monitor =================
        private Control Monitor()
        {
            var (cpuC, cpu) = Gauge("Processor", Ui.Accent);
            var (memC, mem) = Gauge("Memory", Ui.Purple);
            var (diskC, disk) = Gauge("Storage", Ui.Good);
            var (batC, bat) = Gauge("Battery", Ui.Warn);
            var gauges = new UniformGrid { Columns = 4 };
            foreach (var c in new[] { cpuC, memC, diskC, batC }) gauges.Children.Add(c);

            var spec = Ui.P("Reading your Mac…", Ui.Text, 13);
            _ = Task.Run(async () =>
            {
                var (chip, model, os, cores, gpu) = await MacSystem.InfoAsync();
                Dispatcher.UIThread.Post(() => spec.Text = string.Join("   ·   ", new[] { chip, gpu.Length > 0 && gpu != chip ? gpu : "", cores > 0 ? $"{cores} cores" : "", os, model }.Where(x => !string.IsNullOrWhiteSpace(x))));
            });

            var top = new StackPanel { Spacing = 4 };
            _onSnap = s =>
            {
                cpu(s.Cpu, "All cores");
                mem(s.MemTotal > 0 ? s.MemUsed * 100.0 / s.MemTotal : -1, $"{Cleaner.Size(s.MemUsed)} of {Cleaner.Size(s.MemTotal)}" + (s.MemFreePct >= 0 && s.MemFreePct < 20 ? "  ·  under pressure" : ""));
                disk(s.DiskTotal > 0 ? (s.DiskTotal - s.DiskFree) * 100.0 / s.DiskTotal : -1, $"{Cleaner.Size(s.DiskFree)} free");
                bat(s.Battery, s.Battery < 0 ? "No battery" : s.Charging ? "Plugged in" : "On battery");
                top.Children.Clear();
                foreach (var (pid, name, c, m) in s.Top.Take(7))
                {
                    var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,80,90,Auto"), Height = 34 };
                    g.Children.Add(new TextBlock { Text = name, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                    var tc = new TextBlock { Text = $"{c:0.#}%", Foreground = c > 50 ? Ui.Warn : Ui.Muted, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(tc, 1); g.Children.Add(tc);
                    var tm = new TextBlock { Text = Cleaner.Size(m), Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(tm, 2); g.Children.Add(tm);
                    top.Children.Add(g);
                }
            };

            return Ui.Stack(0, Ui.H1("Monitor"), Ui.Card(spec, 14), gauges,
                Ui.Card(Ui.Stack(6, Ui.H2("Busiest right now"), new Grid { ColumnDefinitions = new ColumnDefinitions("*,80,90"), Children = { Ui.P("App", Ui.Muted, 11), Ui.P("CPU", Ui.Muted, 11).Col(1), Ui.P("Memory", Ui.Muted, 11).Col(2) } }, top)));
        }

        // Everyday apps that are fine to close before a game. Matched by id, so they're found in any language.
        private static readonly HashSet<string> Usual = new(StringComparer.OrdinalIgnoreCase)
        {
            "com.apple.mail", "com.apple.MobileSMS", "com.apple.Photos", "com.apple.iCal", "com.apple.Notes", "com.apple.reminders", "com.apple.Maps", "com.apple.news", "com.apple.stocks", "com.apple.TV", "com.apple.podcasts", "com.apple.Preview",
            "com.microsoft.Word", "com.microsoft.Excel", "com.microsoft.Powerpoint", "com.microsoft.teams2", "com.microsoft.Outlook", "com.tinyspeck.slackmacgap", "us.zoom.xos", "com.apple.iWork.Pages", "com.apple.iWork.Numbers", "com.apple.iWork.Keynote"
        };

        // ================= Play =================
        private Control Play()
        {
            var list = new StackPanel { Spacing = 6 };
            var msg = Ui.P("Pick a game. Lucado Booster closes the everyday apps you leave checked below, keeps the Mac awake, then starts it through Steam.");
            var close = new CheckBox { Content = "Close everyday apps first (Mail, Messages, Photos, Office and so on)", IsChecked = true, Foreground = Ui.Text };
            var stay = new CheckBox { Content = "Keep the Mac awake while I play", IsChecked = true, Foreground = Ui.Text };
            var games = MacSystem.SteamGames();
            if (games.Count == 0) list.Children.Add(Ui.P("No Steam games found on this Mac yet. Install one in Steam and it shows up here."));
            foreach (var game in games)
            {
                var go = Ui.Btn("Boost and play", true);
                go.Click += async (_, _) =>
                {
                    go.IsEnabled = false; int n = 0;
                    if (close.IsChecked == true) foreach (var a in (await MacSystem.OpenAppsAsync()).Where(a => Usual.Contains(a.Id))) { await MacSystem.QuitAppAsync(a.Id); n++; }
                    if (stay.IsChecked == true) StartAwake();
                    Sh.Open("steam://rungameid/" + game.Id);
                    msg.Text = $"Starting {game.Name}{(n > 0 ? $". Closed {n} app{(n == 1 ? "" : "s")} first" : "")}. Play in full screen so macOS turns on Game Mode."; msg.Foreground = Ui.Good;
                    await Task.Delay(3000); go.IsEnabled = true;
                };
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,90,Auto") };
                g.Children.Add(new TextBlock { Text = game.Name, Foreground = Ui.Text, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                g.Children.Add(new TextBlock { Text = game.Size > 0 ? Cleaner.Size(game.Size) : "", Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }.Col(1));
                g.Children.Add(go.Col(2));
                list.Children.Add(new Border { Background = Ui.Track, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 9), Child = g });
            }
            return Ui.Stack(0, Ui.H1("Play"), msg.With(new Thickness(0, 0, 0, 14)), Ui.Card(Ui.Stack(6, close, stay)), Ui.Card(Ui.Stack(10, Ui.H2("Your Steam games"), list)));
        }

        // ================= Boost =================
        private Control Boost()
        {
            var apps = new StackPanel { Spacing = 2 };
            var picks = new Dictionary<string, CheckBox>();
            var appsMsg = Ui.P("Looking for open apps…");
            var quit = Ui.Btn("Quit the checked apps", true);
            var refresh = Ui.Btn("Refresh");
            async Task loadApps()
            {
                appsMsg.Text = "Looking for open apps…";
                var list = await MacSystem.OpenAppsAsync();
                apps.Children.Clear(); picks.Clear();
                foreach (var a in list)
                {
                    var cb = new CheckBox { Content = a.Name, IsChecked = Usual.Contains(a.Id), Foreground = Ui.Text };
                    picks[a.Id] = cb; apps.Children.Add(cb);
                }
                appsMsg.Text = list.Count == 0 ? "No other apps open (or macOS hasn't allowed Lucado Booster to see them yet. Click Refresh and choose OK)." : "Close what you don't need while you play. Each app is asked to quit normally, so nothing unsaved gets lost.";
            }
            refresh.Click += async (_, _) => await loadApps();
            quit.Click += async (_, _) =>
            {
                var chosen = picks.Where(p => p.Value.IsChecked == true).Select(p => p.Key).ToList();
                if (chosen.Count == 0) { appsMsg.Text = "Check the apps you want to close first."; return; }
                quit.IsEnabled = false;
                foreach (string a in chosen) await MacSystem.QuitAppAsync(a);
                await Task.Delay(1500);
                await loadApps();
                appsMsg.Text = $"Asked {chosen.Count} app{(chosen.Count == 1 ? "" : "s")} to quit.";
                quit.IsEnabled = true;
            };
            _ = loadApps();

            var awake = new ToggleSwitch { IsChecked = _awake is { HasExited: false }, OnContent = "On", OffContent = "Off" };
            awake.IsCheckedChanged += (_, _) => { if (awake.IsChecked == true) StartAwake(); else StopAwake(); };

            var adminMsg = Ui.P("");
            Button admin(string label, string cmd, string done)
            {
                var b = Ui.Btn(label);
                b.Click += async (_, _) =>
                {
                    b.IsEnabled = false; adminMsg.Text = "macOS will ask for your password…"; adminMsg.Foreground = Ui.Muted;
                    bool ok = await Sh.AdminAsync(cmd);
                    adminMsg.Text = ok ? done : "That didn't go through (cancelled or not allowed).";
                    adminMsg.Foreground = ok ? Ui.Good : Ui.Warn;
                    b.IsEnabled = true;
                };
                return b;
            }

            return Ui.Stack(0, Ui.H1("Boost"),
                Ui.P("Free up your Mac before you play.").With(new Thickness(0, 0, 0, 14)),
                Ui.Card(Ui.Stack(8, Ui.H2("Close background apps"), appsMsg, apps, Ui.Row(quit, refresh))),
                Ui.Card(Ui.Stack(8, Ui.H2("Keep the Mac awake"), Ui.P("Stops the screen dimming and the Mac sleeping during long sessions or downloads, until you turn it off or close Lucado Booster."), awake)),
                Ui.Card(Ui.Stack(10, Ui.H2("One-click fixes"),
                    Ui.P("These need your Mac password once each. macOS asks for it, not Lucado Booster."),
                    Ui.Row(admin("Free up memory", "/usr/sbin/purge", "Memory freed."),
                           admin("Flush DNS", "/usr/bin/dscacheutil -flushcache; /usr/bin/killall -HUP mDNSResponder", "DNS cache cleared. Sites and game servers get looked up fresh."),
                           admin("Turn off Low Power Mode", "/usr/bin/pmset -a lowpowermode 0", "Low Power Mode is off, so the Mac runs at full speed.")),
                    adminMsg)),
                Ui.Card(Ui.Stack(6, Ui.H2("Good to know"),
                    Ui.P("macOS Sonoma and newer turn on Game Mode by themselves when a game goes full screen, which gives the game first pick of the CPU and GPU and cuts Bluetooth lag. Play in full screen to get it.", Ui.Muted, 12))));
        }

        private void StartAwake()
        {
            StopAwake();
            try { _awake = Process.Start(new ProcessStartInfo("/usr/bin/caffeinate", "-dimsu -w " + Environment.ProcessId) { UseShellExecute = false }); }
            catch (Exception e) { App.Log("caffeinate failed: " + e.Message); }
        }

        public void StopAwake()
        {
            try { if (_awake is { HasExited: false }) _awake.Kill(); } catch { }
            _awake = null;
        }

        // ================= Clean =================
        private Control Clean()
        {
            var spots = Cleaner.Spots();
            var rows = new StackPanel { Spacing = 6 };
            var boxes = new List<(CheckBox cb, TextBlock size, CleanSpot spot)>();
            foreach (var s in spots)
            {
                var cb = new CheckBox { IsChecked = s.OnByDefault, VerticalAlignment = VerticalAlignment.Center };
                var size = new TextBlock { Text = "…", Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("36,*,Auto") };
                g.Children.Add(cb);
                var t = Ui.Stack(1, new TextBlock { Text = s.Name, Foreground = Ui.Text, FontWeight = FontWeight.SemiBold }, Ui.P(s.Desc, Ui.Muted, 12)); Grid.SetColumn(t, 1); g.Children.Add(t);
                Grid.SetColumn(size, 2); g.Children.Add(size);
                rows.Children.Add(new Border { Background = Ui.Track, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10), Child = g });
                boxes.Add((cb, size, s));
            }
            var total = Ui.H2("Scanning…");
            var msg = Ui.P("");
            var go = Ui.Btn("Clean up", true); go.IsEnabled = false;
            var confirm = Ui.Btn("Yes, delete them", true); confirm.IsVisible = false;
            var cancel = Ui.Btn("Cancel"); cancel.IsVisible = false;
            var trash = Ui.Btn("Empty the Trash");
            void sum() => total.Text = $"{Cleaner.Size(boxes.Where(b => b.cb.IsChecked == true).Sum(b => b.spot.Size))} can be cleared";
            async Task scan()
            {
                go.IsEnabled = false; total.Text = "Scanning…";
                var on = boxes.Where(b => b.spot.OnByDefault || b.cb.IsChecked == true).ToList();
                await Cleaner.ScanAsync(on.Select(b => b.spot));
                foreach (var b in on) b.size.Text = b.spot.Files == 0 ? "Clean" : Cleaner.Size(b.spot.Size);
                sum(); go.IsEnabled = true;
            }
            foreach (var b in boxes) b.cb.IsCheckedChanged += (_, _) => sum();
            go.Click += (_, _) => { go.IsVisible = false; confirm.IsVisible = cancel.IsVisible = true; msg.Text = "This deletes the checked files for good. Apps rebuild their caches as they need them."; msg.Foreground = Ui.Warn; };
            // Looking inside Downloads makes macOS ask for permission, so it's only scanned once it's checked.
            foreach (var b in boxes.Where(x => !x.spot.OnByDefault)) { b.size.Text = "Check to scan"; b.cb.IsCheckedChanged += async (_, _) => { if (b.cb.IsChecked == true && b.spot.Files == 0) { b.size.Text = "…"; await Cleaner.ScanAsync([b.spot]); b.size.Text = b.spot.Files == 0 ? "Clean" : Cleaner.Size(b.spot.Size); sum(); } }; }
            cancel.Click += (_, _) => { go.IsVisible = true; confirm.IsVisible = cancel.IsVisible = false; msg.Text = ""; };
            confirm.Click += async (_, _) =>
            {
                confirm.IsEnabled = cancel.IsEnabled = false; msg.Text = "Cleaning…"; msg.Foreground = Ui.Muted;
                long freed = await Cleaner.CleanAsync(boxes.Where(b => b.cb.IsChecked == true).Select(b => b.spot));
                confirm.IsEnabled = cancel.IsEnabled = true; confirm.IsVisible = cancel.IsVisible = false; go.IsVisible = true;
                msg.Text = $"Freed {Cleaner.Size(freed)}. Anything an app had open was left alone."; msg.Foreground = Ui.Good;
                await scan();
            };
bool sureTrash = false;
            trash.Click += async (_, _) =>
            {
                if (!sureTrash) { sureTrash = true; trash.Content = "Empty it for good?"; await Task.Delay(4000); sureTrash = false; trash.Content = "Empty the Trash"; return; }
                sureTrash = false; trash.IsEnabled = false; await Cleaner.EmptyTrashAsync(); msg.Text = "Trash emptied."; msg.Foreground = Ui.Good; trash.IsEnabled = true;
            };
            _ = scan();
            return Ui.Stack(0, Ui.H1("Clean up"), Ui.P("Clear out junk your Mac doesn't need. Your documents, photos and settings are never touched.").With(new Thickness(0, 0, 0, 14)),
                Ui.Card(Ui.Stack(10, total, rows, Ui.Row(go, confirm, cancel, trash), msg)),
                BigFiles());
        }

        private static Control BigFiles()
        {
            var list = new StackPanel { Spacing = 6 };
            var find = Ui.Btn("Find big files");
            find.Click += async (_, _) =>
            {
                find.IsEnabled = false; list.Children.Clear(); list.Children.Add(Ui.P("Looking through your folders…"));
                var big = await Cleaner.BiggestAsync();
                list.Children.Clear();
                if (big.Count == 0) list.Children.Add(Ui.P("Nothing over 100 MB in your folders."));
                foreach (var (path, size) in big)
                {
                    var show = Ui.Btn("Show in Finder"); show.Padding = new Thickness(10, 4); show.Click += (_, _) => _ = Sh.RunAsync("/usr/bin/open", "-R", path);
                    var g = new Grid { ColumnDefinitions = new ColumnDefinitions("80,*,Auto") };
                    g.Children.Add(new TextBlock { Text = Cleaner.Size(size), Foreground = Ui.Accent, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
                    var name = Ui.Stack(1, new TextBlock { Text = System.IO.Path.GetFileName(path), Foreground = Ui.Text, TextTrimming = TextTrimming.CharacterEllipsis }, new TextBlock { Text = System.IO.Path.GetDirectoryName(path), Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
                    g.Children.Add(name.Col(1)); g.Children.Add(show.Col(2));
                    list.Children.Add(new Border { Background = Ui.Track, CornerRadius = new CornerRadius(9), Padding = new Thickness(12, 8), Child = g });
                }
                find.IsEnabled = true;
            };
            return Ui.Card(Ui.Stack(10, Ui.H2("Big files"), Ui.P("Lists the largest files in Downloads, Movies, Documents, Desktop and Music. It only looks: what goes is up to you."), list, Ui.Row(find)));
        }

        // ================= Network =================
        private Control Network()
        {
            var pingRows = new StackPanel { Spacing = 6 };
            var pingBtn = Ui.Btn("Test latency", true);
            (string name, string host)[] targets = [("Cloudflare", "1.1.1.1"), ("Google", "8.8.8.8"), ("Steam", "steamcommunity.com"), ("Epic Games", "epicgames.com")];
            pingBtn.Click += async (_, _) =>
            {
                pingBtn.IsEnabled = false; pingRows.Children.Clear();
                foreach (var (name, host) in targets)
                {
                    var line = Ui.P($"{name}: testing…", Ui.Text, 13);
                    pingRows.Children.Add(line);
                    var (avg, jitter, loss) = await PingAsync(host);
                    line.Text = avg < 0 ? $"{name}: no answer" : $"{name}: {avg:0} ms   ·   jitter {jitter:0} ms   ·   {loss:0}% lost";
                    line.Foreground = avg < 0 || loss > 5 ? Ui.Bad : avg > 80 ? Ui.Warn : Ui.Good;
                }
                pingBtn.IsEnabled = true;
            };

            var speedBtn = Ui.Btn("Run speed test", true);
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, MinWidth = 0, Foreground = Ui.Accent, Background = Ui.Track, CornerRadius = new CornerRadius(3) };
            var speedMsg = Ui.P("Measures download, upload and lag under load against Cloudflare's speed servers. Takes about 20 seconds.");
            var results = Ui.P("", Ui.Text, 15);
            speedBtn.Click += async (_, _) =>
            {
                speedBtn.IsEnabled = false; results.Text = "";
                try
                {
                    var r = await SpeedTest.Run((label, p) => Dispatcher.UIThread.Post(() => { speedMsg.Text = label; bar.Value = p; }));
                    results.Text = $"↓ {r.DownMbps:0} Mbps     ↑ {r.UpMbps:0} Mbps     Ping {r.IdleMs:0} ms     Under load {r.LoadedMs:0} ms (grade {r.Grade})";
                    speedMsg.Text = SpeedTest.Verdict(r) + (r.Server.Length > 0 ? $"  ({r.Server})" : "");
                }
                catch (Exception e) { speedMsg.Text = "The speed test couldn't finish: " + e.Message; }
                speedBtn.IsEnabled = true;
            };

            return Ui.Stack(0, Ui.H1("Network"),
                Ui.Card(Ui.Stack(10, Ui.H2("Latency"), Ui.P("How quickly your Mac hears back from big services. Lower is better for online games."), pingRows, Ui.Row(pingBtn))),
                Ui.Card(Ui.Stack(10, Ui.H2("Internet speed"), speedMsg, bar, results, Ui.Row(speedBtn))));
        }

        private static async Task<(double avg, double jitter, double loss)> PingAsync(string host)
        {
            var times = new List<long>(); int lost = 0;
            using var p = new Ping();
            for (int i = 0; i < 8; i++)
            {
                try { var r = await p.SendPingAsync(host, 1500); if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime); else lost++; }
                catch { lost++; }
                await Task.Delay(150);
            }
            if (times.Count == 0) return (-1, 0, 100);
            double jitter = times.Count > 1 ? times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
            return (times.Average(), jitter, lost * 100.0 / 8);
        }

        // ================= About =================
        private Control About()
        {
            var check = Ui.Btn("Check for updates");
            var msg = Ui.P("");
            check.Click += async (_, _) => { check.IsEnabled = false; msg.Text = "Checking…"; msg.Text = await CheckUpdatesAsync(true); check.IsEnabled = true; };
            var page = Ui.Btn("Lucado Booster page"); page.Click += (_, _) => Sh.Open("https://steamvaluechecker.com/booster");
            var x = Ui.Btn("Follow Jacob Lucado on X"); x.Click += (_, _) => Sh.Open("https://x.com/intent/follow?screen_name=twit_user69");
            return Ui.Stack(0, Ui.H1("Settings"), Ui.Card(Skins.Shelf()),
                Ui.Card(Ui.Stack(10, Ui.P($"Lucado Booster {App.Version} for Mac", Ui.Text, 14), Ui.Row(check, page), msg)),
                Ui.Card(Ui.Stack(8, Ui.H2("Credits"), Ui.P("Made by Jacob Lucado.", Ui.Text), Ui.Row(x))));
        }

        private async Task<string> CheckUpdatesAsync(bool manual = false)
        {
            try
            {
                var j = JsonNode.Parse(await Http.GetStringAsync("https://steamvaluechecker.com/booster/latest"));
                string v = (string)j?["version"] ?? "";
                bool arm = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64;
                string url = (string)j?[arm ? "mac_arm64" : "mac_intel"];
                if (string.IsNullOrEmpty(url) || !System.Version.TryParse(v, out var latest)) return manual ? "Couldn't check right now. Try again in a bit." : "";
                if (!System.Version.TryParse(App.Version, out var mine) || latest <= mine) return "You're on the newest version.";
                Dispatcher.UIThread.Post(() =>
                {
                    var get = Ui.Btn("Download", true); get.Click += (_, _) => Sh.Open(url);
                    var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                    g.Children.Add(new TextBlock { Text = $"Lucado Booster {v} is out. Download it, then drag it into Applications to replace this one.", Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
                    Grid.SetColumn(get, 1); g.Children.Add(get);
                    _updateBar.Child = g; _updateBar.IsVisible = true;
                });
                return $"Lucado Booster {v} is out. Use the Download button at the top.";
            }
            catch { return manual ? "Couldn't check right now. Try again in a bit." : ""; }
        }
    }

    internal static class ControlExt
    {
        public static T With<T>(this T c, Thickness m) where T : Control { c.Margin = m; return c; }
        public static T Col<T>(this T c, int col) where T : Control { Grid.SetColumn(c, col); return c; }
    }
}
