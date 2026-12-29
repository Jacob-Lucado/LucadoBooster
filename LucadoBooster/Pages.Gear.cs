using LucadoBooster.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using static LucadoBooster.Ui;

namespace LucadoBooster
{
    public partial class MainWindow
    {
        // =============== Crash doctor ===============
        private int _crDays = 30; private bool _crBusy, _crOther;
        private void CrashesPage()
        {
            Head("Crash doctor", "Windows writes down every crash, blue screen and driver restart. This reads those notes and says what they mean and what to try. It only reads, and nothing leaves your PC.");
            Add(Row(Seg(new[] { ("7", "7 days"), ("30", "30 days"), ("90", "90 days") }, _crDays.ToString(), v => { _crDays = int.Parse(v); LoadCrashes(); }), Btn("Read again", LoadCrashes)));
            Add(new Border { Height = 12 });
            if (Crashes.Last == null || _crBusy) { Add(Card(Sub("Reading Windows' records…"))); if (!_crBusy) LoadCrashes(); return; }
            if (Crashes.Problem.Length > 0) Add(Card(T(Crashes.Problem, 13, "Warn")));
            var all = Crashes.Last; var mine = all.Where(c => c.Kind != "app").ToList(); var other = all.Where(c => c.Kind == "app").ToList();
            int pc = mine.Where(c => c.Pc).Sum(c => c.When.Count), games = mine.Where(c => !c.Pc).Sum(c => c.When.Count);
            Add(Cols(3, Stat(games.ToString(), "Game crashes", $"in {_crDays} days", games == 0 ? "Good" : "Warn"), Stat(pc.ToString(), "PC problems", "blue screens, driver restarts, power", pc == 0 ? "Good" : "Bad"), Stat(other.Sum(c => c.When.Count).ToString(), "Other programs", "apps that aren't games", "Muted")));
            // different games crashing points at the PC, not at the games
            var hit = mine.Where(c => c.Kind == "game").Select(c => c.Title).Distinct().Count();
            if (hit >= 3) Add(Card(Stack(H2("Several different games crash"), Sub($"{hit} of your games crashed in {_crDays} days. When it isn't just one, the cause is usually the PC: the graphics driver, a memory or graphics overclock, or heat. Start there before you reinstall any of them."))));
            if (mine.Count == 0) Add(Card(Stack(H2("Nothing to worry about"), Sub($"No game crashes, blue screens or driver restarts in the last {_crDays} days."))));
            foreach (var c in mine) Add(CrashCard(c));
            if (other.Count > 0)
            {
                Add(Row(Btn(_crOther ? "Hide other programs" : $"Show other programs ({other.Count})", () => { _crOther = !_crOther; Render(); })));
                Add(new Border { Height = 8 });
                if (_crOther) foreach (var c in other.Take(40)) Add(CrashCard(c));
            }
        }

        private UIElement CrashCard(Crash c)
        {
            string col = c.Kind is "blue" or "hardware" or "disk" ? "Bad" : c.Kind == "app" ? "Muted" : "Warn";
            var d = new DockPanel();
            var bar = new Border { Width = 3, Background = B(col), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 14, 0) }; DockPanel.SetDock(bar, Dock.Left); d.Children.Add(bar);
            var title = new WrapPanel(); title.Children.Add(T(c.Title, 15, "Text", FontWeights.SemiBold)); if (c.When.Count > 1) title.Children.Add(Tag($"{c.When.Count} times", col));
            var tryIt = string.IsNullOrEmpty(c.Try) ? null : T("Try this: " + c.Try, 13, "Text", null, new Thickness(0, 6, 0, 0));
            var act = c.Kind == "gpu" || c.Try.Contains("Drivers page") ? Btn("Open Drivers", () => Go("drivers"), false, true) : c.Try.Contains("Storage page") ? Btn("Open Storage", () => Go("storage"), false, true) : c.Try.Contains("Windows Memory Diagnostic") ? Btn("Open Memory Diagnostic", () => Open("mdsched.exe"), false, true) : null;
            d.Children.Add(Stack(title, Sub(c.What), tryIt, Mono($"Last: {c.Last:MMM d, h:mm tt}   {c.Detail}", 11, "Muted"), act == null ? null : Row(act)));
            ((FrameworkElement)((Panel)d.Children[1]).Children[tryIt == null ? 2 : 3]).Margin = new Thickness(0, 6, 0, 0);
            return Card(d, new Thickness(0, 0, 0, 8), 14);
        }

        private async void LoadCrashes()
        {
            if (_crBusy) return; _crBusy = true; int days = _crDays;
            if (_page == "crashes" && Crashes.Last != null) Render();
            try { await Task.Run(() => Crashes.Read(days)); } catch { /* the page says there's nothing to show */ }
            _crBusy = false; if (_page == "crashes") { if (days != _crDays) LoadCrashes(); else Render(); }
        }

        // =============== Gear test ===============
        [StructLayout(LayoutKind.Sequential)] private struct RawDevice { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
        [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(RawDevice[] d, uint n, uint size);
        [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr h, uint cmd, IntPtr data, ref uint size, uint header);
        private HwndSourceHook _rawHook; private IntPtr _rawBuf;
        private readonly Queue<long> _moves = new(); private int _rateNow, _rateBest;
        private readonly long[] _upAt = new long[3]; private readonly int[] _clicks = new int[3], _faults = new int[3];
        private readonly HashSet<Key> _held = new(); private int _heldMost; private bool _keysOn; private Action _keysPaint;

        private void GearStart()
        {
            if (_rawHook != null) return;
            var src = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle); if (src == null) return;
            _rawBuf = Marshal.AllocHGlobal(256); _rawHook = RawInput; src.AddHook(_rawHook);
            RegisterRawInputDevices(new[] { new RawDevice { Page = 1, Usage = 2, Target = src.Handle } }, 1, (uint)Marshal.SizeOf<RawDevice>());
        }
        private void GearStop()
        {
            _keysOn = false; _held.Clear(); _keysPaint = null;
            if (_rawHook == null) return;
            // 1 = stop sending mouse data to this window
            RegisterRawInputDevices(new[] { new RawDevice { Page = 1, Usage = 2, Flags = 1 } }, 1, (uint)Marshal.SizeOf<RawDevice>());
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.RemoveHook(_rawHook); _rawHook = null; Marshal.FreeHGlobal(_rawBuf); _rawBuf = IntPtr.Zero;
        }

        private IntPtr RawInput(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg != 0x00FF || _rawBuf == IntPtr.Zero) return IntPtr.Zero;
            uint size = 256; if (GetRawInputData(l, 0x10000003, _rawBuf, ref size, 24) is uint.MaxValue or 0 || Marshal.ReadInt32(_rawBuf) != 0) return IntPtr.Zero;
            long now = Stopwatch.GetTimestamp();
            if (Marshal.ReadInt32(_rawBuf, 36) != 0 || Marshal.ReadInt32(_rawBuf, 40) != 0)
            {
                _moves.Enqueue(now); while (_moves.Count > 0 && now - _moves.Peek() > Stopwatch.Frequency) _moves.Dequeue();
                _rateNow = _moves.Count; _rateBest = Math.Max(_rateBest, _rateNow);
            }
            int b = (ushort)Marshal.ReadInt16(_rawBuf, 28);
            for (int i = 0; i < 3; i++)
            {
                if ((b & (1 << (i * 2))) != 0) { _clicks[i]++; if (_upAt[i] > 0 && (now - _upAt[i]) * 1000.0 / Stopwatch.Frequency < 40) _faults[i]++; }
                if ((b & (2 << (i * 2))) != 0) _upAt[i] = now;
            }
            return IntPtr.Zero;
        }

        private static int NearRate(int hz) => new[] { 125, 250, 500, 1000, 2000, 4000, 8000 }.OrderBy(x => Math.Abs(Math.Log((double)x / Math.Max(1, hz)))).First();

        private void GearPage()
        {
            GearStart();
            Head("Gear test", "Check your mouse, keyboard and controller without a website. Nothing is recorded.");

            // ---- mouse ----
            var now = T("0", 34, "Accent", FontWeights.Bold); var best = Sub(""); var clicks = Sub("");
            void Mouse()
            {
                if (_moves.Count > 0 && Stopwatch.GetTimestamp() - _moves.Last() > Stopwatch.Frequency / 2) { _moves.Clear(); _rateNow = 0; }
                now.Text = $"{_rateNow} Hz";
                best.Text = _rateBest < 40 ? "Move the mouse in fast circles for a couple of seconds." : $"Fastest so far: {_rateBest} times a second, so your mouse is set to about {NearRate(_rateBest)} Hz." + (NearRate(_rateBest) <= 250 ? " Most gaming mice can do 1000. Look for “polling rate” or “report rate” in the mouse's app." : "");
                int f = _faults.Sum(); clicks.Text = _clicks.Sum() == 0 ? "Click each button one at a time to check for double clicks." : $"Left {_clicks[0]}, right {_clicks[1]}, middle {_clicks[2]}. " + (f == 0 ? "No faulty double clicks." : $"{f} click{(f == 1 ? "" : "s")} came less than 40 ms after the last one. Nobody clicks that fast, so the switch is probably wearing out.");
                clicks.Foreground = B(f > 0 ? "Warn" : "Muted");
            }
            Mouse();
            Add(Card(Stack(H2("Mouse"), now, best, new Border { Height = 8 }, clicks, Row(Btn("Start over", () => { _rateBest = 0; _moves.Clear(); Array.Clear(_clicks); Array.Clear(_faults); Array.Clear(_upAt); Mouse(); }, false, true)))));

            // ---- keyboard ----
            var chips = new WrapPanel { MinHeight = 32, Margin = new Thickness(0, 10, 0, 4) }; var most = Sub(""); Button keys = null;
            _keysPaint = () =>
            {
                chips.Children.Clear(); foreach (var k in _held) chips.Children.Add(Chip(KeyName(k)));
                if (_held.Count == 0) chips.Children.Add(Sub(_keysOn ? "Hold down as many keys as you can." : "Press Start, then hold keys down. Shortcuts are off while it runs."));
                most.Text = _heldMost == 0 ? "" : $"Most keys at once: {_heldMost}. " + (_heldMost >= 6 ? "Plenty for any game." : "If more were down and didn't show, the keyboard can't send that combination.");
                keys.Content = _keysOn ? "Stop" : "Start";
            };
            keys = Btn("Start", () => { _keysOn = !_keysOn; _held.Clear(); if (_keysOn) _heldMost = 0; _keysPaint(); }, true, true);
            keys.Focusable = false; _keysPaint();
            Add(Card(Stack(H2("Keyboard"), Sub("Cheaper keyboards drop keys when several are held. Try the ones you use together, like W, A, Shift and Space."), chips, most, Row(keys))));

            // ---- controller ----
            var sticks = new Sticks { HorizontalAlignment = HorizontalAlignment.Stretch }; var pad = Sub("Looking for a controller…"); var held = Mono("", 12); var drift = T("", 13.5, "Text", null, new Thickness(0, 6, 0, 0));
            int id = -1, frame = 0; bool testing = false; DateTime until = default; var seen = new List<Pads.Pad>(); Button check = null, buzz = null;
            check = Btn("Check for drift", () => { testing = true; seen.Clear(); until = DateTime.Now.AddSeconds(4); drift.Text = "Let go of both sticks and leave them alone for four seconds."; check.IsEnabled = false; }, true, true);
            buzz = Btn("Rumble", async () => { int i = id; Pads.Rumble(i, 0.6); await Task.Delay(450); Pads.Rumble(i, 0); }, false, true);
            void Poll()
            {
                frame++;
                if (id < 0 && frame % 60 == 1) id = Pads.Find(); // looking at an empty slot is slow, so not every frame
                bool here = Pads.Read(id, out var p); if (!here) id = -1;
                sticks.Push(p, here); check.IsEnabled = here && !testing; buzz.IsEnabled = here;
                pad.Text = here ? $"Controller {id + 1} connected. Left trigger {p.LT * 100 / 255}%, right trigger {p.RT * 100 / 255}%." : "No controller found. Xbox controllers work right away. PlayStation ones show up here through DS4Windows.";
                held.Text = here ? Pads.Held(p.Buttons) : "";
                if (!testing) return;
                if (!here) { testing = false; drift.Text = "The controller was unplugged."; return; }
                if ((until - DateTime.Now).TotalSeconds < 3) seen.Add(p); // the first second is for letting go
                if (DateTime.Now < until || seen.Count == 0) return;
                testing = false;
                double Off(Func<Pads.Pad, (short x, short y)> f) => seen.Max(q => { var (x, y) = f(q); return Math.Sqrt((double)x * x + (double)y * y) / 32768; });
                double l = Off(q => (q.LX, q.LY)), r = Off(q => (q.RX, q.RY)), top = Math.Max(l, r);
                if (top > 0.6) { drift.Text = "A stick was still being pushed. Try again with your hands off."; return; }
                sticks.Dead = Math.Min(0.6, Math.Ceiling(top * 100 + 2) / 100);
                drift.Text = $"Left stick rests {l * 100:0.0}% off center, right stick {r * 100:0.0}%. " + (top < 0.08 ? "That's normal." : top < 0.2 ? "Some wear, still fine with a dead zone." : "That's real drift. A dead zone hides it for now, but the stick is on its way out.") + $" A dead zone of {sticks.Dead * 100:0}% in the game covers it (the dashed ring).";
            }
            EventHandler tick = (_, _) => { if (IsVisible && WindowState != WindowState.Minimized) Poll(); };
            sticks.Loaded += (_, _) => { CompositionTarget.Rendering -= tick; CompositionTarget.Rendering += tick; }; sticks.Unloaded += (_, _) => { CompositionTarget.Rendering -= tick; Pads.Rumble(id, 0); };
            Add(Card(Stack(H2("Controller"), pad, sticks, held, drift, Row(check, buzz))));

            var fast = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) }; fast.Tick += (_, _) => Mouse();
            now.Loaded += (_, _) => fast.Start(); now.Unloaded += (_, _) => fast.Stop();
        }

        private static string KeyName(Key k) => k switch { Key.LeftShift => "Left Shift", Key.RightShift => "Right Shift", Key.LeftCtrl => "Left Ctrl", Key.RightCtrl => "Right Ctrl", Key.LeftAlt => "Left Alt", Key.RightAlt => "Right Alt", Key.Return => "Enter", Key.Back => "Backspace", Key.Capital => "Caps Lock", Key.Escape => "Esc", >= Key.D0 and <= Key.D9 => ((int)(k - Key.D0)).ToString(), Key.OemComma => ",", Key.OemPeriod => ".", Key.OemMinus => "-", Key.OemPlus => "=", _ => k.ToString() };

        /// <summary>While the keyboard test runs, keys are shown and do nothing else.</summary>
        private bool TestKey(KeyEventArgs e, bool down)
        {
            if (!_keysOn || _page != "gear") return false;
            var k = e.Key == Key.System ? e.SystemKey : e.Key; e.Handled = true;
            if (down ? _held.Add(k) : _held.Remove(k)) { _heldMost = Math.Max(_heldMost, _held.Count); _keysPaint?.Invoke(); }
            return true;
        }

        // =============== games: covers, starting them, the picture ===============
        private void PlayGame(Game g)
        {
            Toast($"Starting {g.Name}…");
            try
            {
                string what = g.Launch.Length > 0 ? g.Launch : g.Exe;
                // through Explorer when this app runs as administrator, so the game doesn't get those rights too
                if (Native.IsAdmin) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{what}\"") { UseShellExecute = false, WorkingDirectory = System.IO.Path.GetDirectoryName(g.Exe) ?? "" });
                else Process.Start(new ProcessStartInfo(what) { UseShellExecute = true, WorkingDirectory = g.Launch.Length > 0 ? "" : System.IO.Path.GetDirectoryName(g.Exe) });
            }
            catch (Exception e) { Toast($"{g.Name} didn't start: {e.Message}"); }
        }
        private static bool CanPlay(Game g) => g.Launch.Length > 0 || System.IO.File.Exists(g.Exe);

        private UIElement JumpBack()
        {
            var recent = Store.State.Sessions.ToList().AsEnumerable().Reverse().Select(s => Autopilot.Library.FirstOrDefault(g => g.Folder.Equals(s.Folder, StringComparison.OrdinalIgnoreCase))).Where(g => g != null && CanPlay(g)).Distinct().Take(6).ToList();
            if (recent.Count == 0) return null;
            var row = new WrapPanel();
            foreach (var g in recent)
            {
                var last = Store.State.Sessions.Last(s => s.Folder.Equals(g.Folder, StringComparison.OrdinalIgnoreCase));
                var name = T(g.Name, 12.5, "Text", FontWeights.SemiBold, new Thickness(0, 6, 0, 0)); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
                var b = new Button { Width = 124, Padding = new Thickness(8), Margin = new Thickness(0, 0, 10, 10), Background = Brushes.Transparent, ToolTip = $"Play {g.Name}", HorizontalContentAlignment = HorizontalAlignment.Left, Content = Stack(Art.Of(g, 104, 156), name, T(last.AvgFps > 0 ? $"{last.AvgFps:0} FPS last time" : $"{last.Started:MMM d}", 11.5, "Muted")) };
                System.Windows.Automation.AutomationProperties.SetName(b, $"Play {g.Name}");
                b.Click += (_, _) => PlayGame(g); row.Children.Add(b);
            }
            return Card(Stack(Label("Jump back in"), row));
        }

        /// <summary>Free games to claim, with the store and when the offer ends. Hidden when there are none, or when it's switched off.</summary>
        private UIElement FreeNow()
        {
            if (!Store.State.ShowFree) return null;
            Freebies.Look();
            var list = Freebies.Now.Where(f => !(f.Ends < DateTime.Now)).Take(6).ToList(); if (list.Count == 0) return null;
            var row = new WrapPanel();
            foreach (var f in list)
            {
                var letter = T(f.Title[..1].ToUpperInvariant(), 30, "Muted", FontWeights.Bold); letter.HorizontalAlignment = HorizontalAlignment.Center; letter.VerticalAlignment = VerticalAlignment.Center;
                var art = new Border { Width = 176, Height = 82, CornerRadius = new CornerRadius(8), Background = B("Panel2"), Child = letter };
                if (f.Art.StartsWith("https://"))
                {
                    var img = new System.Windows.Media.Imaging.BitmapImage(); img.BeginInit(); img.UriSource = new Uri(f.Art); img.DecodePixelWidth = 352; img.EndInit();
                    void Show() { art.Child = null; art.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill }; }
                    if (img.IsDownloading) img.DownloadCompleted += (_, _) => Show(); else Show();
                }
                TextBlock Line(string s, double size, string color, FontWeight w) { var t = T(s, size, color, w); t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxWidth = 176; return t; }
                double days = f.Ends is DateTime e ? (e - DateTime.Now).TotalDays : 99;
                var name = Line(f.Title, 12.5, "Text", FontWeights.SemiBold); name.Margin = new Thickness(0, 6, 0, 0);
                var b = new Button { Width = 196, Padding = new Thickness(8), Margin = new Thickness(0, 0, 8, 8), Background = Brushes.Transparent, ToolTip = $"Get {f.Title} on {f.Shop}", HorizontalContentAlignment = HorizontalAlignment.Left,
                    Content = Stack(art, name, Line(f.Shop + (days < 1 ? ", ends today" : days < 14 ? $", {Math.Ceiling(days):0} days left" : ""), 11.5, days < 1 ? "Warn" : "Muted", FontWeights.Normal)) };
                System.Windows.Automation.AutomationProperties.SetName(b, $"Get {f.Title} free on {f.Shop}");
                b.Click += (_, _) => Account.Open(f.Url); row.Children.Add(b);
            }
            return Card(Stack(Label("Free to keep right now"), row));
        }

        /// <summary>One session as a picture for Discord or X.</summary>
        private static System.Windows.Media.Imaging.BitmapSource Picture(SessionReport r)
        {
            var g = Autopilot.Library.FirstOrDefault(x => x.Folder.Equals(r.Folder, StringComparison.OrdinalIgnoreCase));
            var name = T(r.Game, 44, "Text", FontWeights.Bold); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
            UIElement Big(string v, string k, string c) => new StackPanel { Margin = new Thickness(0, 0, 54, 0), Children = { T(v, 58, c, FontWeights.Bold), T(k, 19, "Muted") } };
            var nums = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 26, 0, 22) };
            if (r.AvgFps > 0) { nums.Children.Add(Big($"{r.AvgFps:0}", "FPS average", "Good")); nums.Children.Add(Big($"{r.Low1:0}", "1% low", "Accent")); if (r.Watched) nums.Children.Add(Big(r.Stutters.Count.ToString(), r.Stutters.Count == 1 ? "stutter" : "stutters", r.Stutters.Count > 10 ? "Warn" : "Text")); }
            else { nums.Children.Add(Big($"{r.AvgGpu:0}%", "GPU average", "Good")); nums.Children.Add(Big($"{r.PeakCpu:0}%", "CPU peak", "Accent")); }
            var line = (r.FpsLine.Count > 1 ? r.FpsLine : r.GpuLine).Select(x => (double)x).ToList();
            var left = Stack(name, T($"{Hours((r.Ended - r.Started).TotalHours)} on {r.Started:MMMM d}", 21, "Muted"), nums, new Spark { Source = () => line, AutoMax = r.FpsLine.Count > 1, Height = 150, Stroke = B("Good") }, T($"{Hw.Cpu} · {Hw.Gpu}", 17, "Muted", null, new Thickness(0, 18, 0, 0)));
            if (r.Songs.Count > 0) { var ost = T($"Played to {string.Join(" / ", r.Songs.OrderByDescending(x => x.Seconds).Take(2).Select(Soundtrack.Name))}", 17, "Muted", null, new Thickness(0, 6, 0, 0)); ost.TextWrapping = TextWrapping.NoWrap; ost.TextTrimming = TextTrimming.CharacterEllipsis; left.Children.Add(ost); }
            var main = new DockPanel(); if (g != null) { var art = Art.Of(g, 270, 405); art.Margin = new Thickness(40, 0, 0, 0); art.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(art, Dock.Right); main.Children.Add(art); }
            main.Children.Add(left);
            var foot = T("Lucado Booster   steamvaluechecker.com/booster", 18, "Muted"); DockPanel.SetDock(foot, Dock.Bottom);
            var all = new DockPanel { Margin = new Thickness(54, 46, 54, 38) }; all.Children.Add(foot); all.Children.Add(main);
            var logo = new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/creator.png")), Width = 620, Opacity = 0.06, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var root = new Grid { Width = 1200, Height = 675, Background = B("Bg"), Children = { logo, all } };
            root.Measure(new Size(1200, 675)); root.Arrange(new Rect(0, 0, 1200, 675)); root.UpdateLayout();
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(1200, 675, 96, 96, PixelFormats.Pbgra32); bmp.Render(root); bmp.Freeze(); return bmp;
        }

        private readonly HashSet<DateTime> _posted = new();
        private async void ShareSession(SessionReport r)
        {
            if (!Account.SignedIn) { Toast("Sign in on the Game Junkies page first, then this posts for you."); return; }
            if (!_posted.Add(r.Started)) { Toast("You already posted that one."); return; }
            Toast("Posting...");
            try { string url = await Account.Share(r, Autopilot.Library.FirstOrDefault(x => x.Folder.Equals(r.Folder, StringComparison.OrdinalIgnoreCase))); Toast("Posted."); Account.Open(url); }
            catch (Exception e) { _posted.Remove(r.Started); Toast(e is System.Net.Http.HttpRequestException ? e.Message : "Couldn't reach steamvaluechecker.com. Try again in a minute."); }
        }

        private void SavePicture(SessionReport r)
        {
            string safe = string.Concat(r.Game.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
            var d = new Microsoft.Win32.SaveFileDialog { FileName = $"{safe} {r.Started:yyyy-MM-dd}.png", Filter = "Picture|*.png", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
            if (d.ShowDialog(this) != true) return;
            try { WritePng(Picture(r), d.FileName); Toast("Saved."); } catch (Exception e) { Toast(e.Message); }
        }
        private static void WritePng(System.Windows.Media.Imaging.BitmapSource b, string path) { var png = new System.Windows.Media.Imaging.PngBitmapEncoder(); png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); using var f = System.IO.File.Create(path); png.Save(f); }

        // =============== stutters and the test, for the Sessions and Games pages ===============
        private UIElement Suspects()
        {
            var runs = Store.State.Sessions.Where(s => s.Watched).TakeLast(20).ToList(); int total = runs.Sum(r => r.Stutters.Count);
            if (runs.Count == 0) return Card(Stack(H2("Stutter detective"), Sub(Native.IsAdmin ? "The next time you play, every hitch is written down together with what got busy at that moment." : "It needs to see frame timings, and Windows only shares those with administrators. Restart as administrator and play something."), Native.IsAdmin ? null : Row(Btn("Restart as administrator", Elevation.Restart, true, true))));
            var s = Stack(H2("What got in the way"), Sub(total == 0 ? $"Not one stutter in your last {runs.Count} session{(runs.Count == 1 ? "" : "s")}." : $"{total} stutter{(total == 1 ? "" : "s")} in your last {runs.Count} session{(runs.Count == 1 ? "" : "s")}, by what was busy at that moment."));
            if (total == 0) return Card(s);
            foreach (var x in runs.SelectMany(r => r.Stutters).GroupBy(n => n.Who.Length > 0 ? n.Who : "·" + n.Why).Select(x => (key: x.Key, n: x.Count(), note: x.First())).OrderByDescending(x => x.n).Take(6))
            {
                string title = x.note.Who.Length > 0 ? Stutters.Pretty(x.note.Who) : x.note.Why switch { "loading" => "The game, loading from the drive", "memory" => "Memory nearly full", _ => "The game itself" };
                string tip = x.note.Who.Length > 0 ? Stutters.Advice(x.note.Who) : x.note.Why switch { "loading" => "Moving the game to an SSD helps if it isn't on one yet.", "memory" => "Close browsers first, or let the Autopilot page close them for you.", _ => "Nothing on your PC got in the way. New games often do this while they build shaders, and it gets better the longer you play." };
                var d = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
                bool closable = x.note.Who.Length > 0 && !Booster.Protected.Contains(x.note.Who) && Stutters.Advice(x.note.Who).Length == 0, listed = Store.State.CloseList.Contains(x.note.Who, StringComparer.OrdinalIgnoreCase);
                if (closable) { var b = listed ? (UIElement)T("Closes before games", 12, "Good", FontWeights.SemiBold) : Btn("Close it before games", () => { Store.State.CloseList.Add(x.note.Who); Store.Save(); Toast($"{title} is closed before a boosted game and opened again after."); Render(); }, false, true); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); }
                d.Children.Add(Stack(T($"{title}: {x.n}", 14, "Text", FontWeights.SemiBold), tip.Length > 0 ? Sub(tip) : null)); s.Children.Add(d); s.Children.Add(Bar(x.n / (double)total, 0, x.note.Who.Length > 0 ? "Warn" : "Accent", 5));
            }
            return Card(s);
        }

        private static UIElement StutterList(SessionReport r)
        {
            if (!r.Watched) return null;
            if (r.Stutters.Count == 0) return T("No stutters.", 13, "Good", null, new Thickness(0, 8, 0, 0));
            var s = Stack(T($"{r.Stutters.Count} stutter{(r.Stutters.Count == 1 ? "" : "s")}. The worst:", 13, "Text", FontWeights.SemiBold, new Thickness(0, 8, 0, 2)));
            foreach (var n in r.Stutters.OrderByDescending(x => x.Ms).Take(4)) s.Children.Add(Sub($"{TimeSpan.FromSeconds(n.At):h\\:mm\\:ss} in, {n.Ms} ms: {Stutters.Text(n)}."));
            return s;
        }

        /// <summary>The last seven days on one card, next to the seven before them.</summary>
        private UIElement WeekCard()
        {
            var now = DateTime.Now; var week = Store.State.Sessions.Where(x => x.Ended > now.AddDays(-7)).ToList(); if (week.Count == 0) return null;
            var before = Store.State.Sessions.Where(x => x.Ended <= now.AddDays(-7) && x.Ended > now.AddDays(-14)).ToList();
            double Hrs(IEnumerable<SessionReport> l) => l.Sum(x => (x.Ended - x.Started).TotalHours);
            var games = week.GroupBy(x => x.Game).OrderByDescending(Hrs).ToList(); var fast = week.Where(x => x.AvgFps > 0).ToList();
            double hours = Hrs(week), was = Hrs(before); int bumps = week.Where(x => x.Watched).Sum(x => x.Stutters.Count);
            var songs = week.SelectMany(x => x.Songs).GroupBy(x => (x.Title, x.Artist)).OrderByDescending(x => x.Sum(y => y.Seconds)).FirstOrDefault()?.First();
            UIElement Cell(string big, string small) { var s = Stack(Ui.Big(big, 26), Sub(small)); s.Margin = new Thickness(0, 0, 30, 8); s.MaxWidth = 230; return s; }
            string change = before.Count == 0 ? "played" : Math.Abs(hours - was) < 0.5 ? "played, same as the week before" : $"played, {Hours(Math.Abs(hours - was))} {(hours > was ? "more" : "less")} than the week before";
            var row = Wrap(new[] { Cell(Hours(hours), change), Cell(games[0].Key, $"most played, {Hours(Hrs(games[0]))}"),
                fast.Count > 0 ? Cell($"{fast.Max(x => x.AvgFps):0} FPS", $"best session, in {fast.OrderByDescending(x => x.AvgFps).First().Game}") : null,
                week.Any(x => x.Watched) ? Cell(bumps.ToString(), bumps == 1 ? "stutter all week" : "stutters all week") : null,
                songs != null ? Cell(songs.Title, songs.Artist.Length > 0 ? $"on the most while you played, by {songs.Artist}" : "on the most while you played") : null }.Where(x => x != null).ToArray());
            return Card(Stack(H2("Your week"), row));
        }

        // =============== the year ===============
        /// <summary>From the middle of December until the end of January there's a look back at the year that's ending or just ended.</summary>
        private static int LookBack() { var d = DateTime.Today; return d.Month == 12 && d.Day >= 15 ? d.Year : d.Month == 1 ? d.Year - 1 : 0; }
        private sealed record YearOf(int Year, double Hours, int Days, List<(string game, double hours)> Games, DateTime Big, double BigHours, int Streak, double[] Months);
        private static YearOf ReadYear(int year)
        {
            var days = new SortedDictionary<DateTime, double>(); var games = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase); var months = new double[12];
            lock (Store.State.Played) foreach (var (key, list) in Store.State.Played)
            {
                if (!DateTime.TryParseExact(key, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) || d.Year != year) continue;
                foreach (var (g, m) in list) games[g] = games.GetValueOrDefault(g) + m / 60;
                double h = list.Values.Sum() / 60; if (h <= 0) continue; days[d] = h; months[d.Month - 1] += h;
            }
            if (days.Count == 0 || days.Values.Sum() < 1) return null;
            int run = 0, best = 0; DateTime last = default; foreach (var d in days.Keys) { run = d == last.AddDays(1) ? run + 1 : 1; best = Math.Max(best, run); last = d; }
            var big = days.MaxBy(x => x.Value); return new YearOf(year, days.Values.Sum(), days.Count, games.Select(x => (x.Key, x.Value)).OrderByDescending(x => x.Value).ToList(), big.Key, big.Value, best, months);
        }
        private static Game Find(string name) => Autopilot.Library.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        private UIElement YearCard()
        {
            int y = LookBack(); if (y == 0 || ReadYear(y) is not { } r) return null;
            UIElement Cell(string big, string small) { var s = Stack(Ui.Big(big, 26), Sub(small)); s.Margin = new Thickness(0, 0, 30, 8); s.MaxWidth = 230; return s; }
            var row = Wrap(Cell(Hours(r.Hours), $"played on this PC, over {r.Days} day{(r.Days == 1 ? "" : "s")}"), Cell(r.Games[0].game, $"most played, {Hours(r.Games[0].hours)}"), Cell($"{r.Big:MMMM d}", $"biggest day, {Hours(r.BigHours)}"), r.Streak > 1 ? Cell($"{r.Streak} days", "longest streak") : null);
            return Card(Stack(H2($"Your {y} on this PC"), row, Sub("Counted since you installed Lucado Booster. It stays here until the end of January."), Row(Btn("Save the picture", async () =>
            {
                var d = new Microsoft.Win32.SaveFileDialog { FileName = $"My {y} in games.png", Filter = "Picture|*.png", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
                if (d.ShowDialog(this) != true) return;
                try { await Art.Warm(r.Games.Take(5).Select(x => Find(x.game)).Where(x => x != null)); WritePng(YearPicture(r), d.FileName); Toast("Saved."); } catch (Exception e) { Toast(e.Message); }
            }, true), Btn("Your whole year on Game Junkies", () => Account.Open("https://steamvaluechecker.com/junkies/year")))));
        }
        /// <summary>The year as a picture: the numbers, the covers and a bar for every month.</summary>
        private static System.Windows.Media.Imaging.BitmapSource YearPicture(YearOf r)
        {
            UIElement Big(string v, string k, string c) => new StackPanel { Margin = new Thickness(0, 0, 48, 0), Children = { T(v, 50, c, FontWeights.Bold), T(k, 19, "Muted") } };
            var nums = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 24), Children = { Big(Hours(r.Hours), "played", "Good"), Big(r.Games.Count.ToString(), r.Games.Count == 1 ? "game" : "games", "Accent"), Big(r.Days.ToString(), r.Days == 1 ? "day" : "days", "Text"), Big($"{r.Big:MMM d}", $"biggest day, {Hours(r.BigHours)}", "Text") } };
            var covers = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (name, hours) in r.Games.Take(5))
            {
                var g = Find(name) ?? new Game { Name = name };
                var t = T(name, 17, "Text", FontWeights.SemiBold, new Thickness(0, 8, 0, 0)); t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis;
                covers.Children.Add(new StackPanel { Width = 150, Margin = new Thickness(0, 0, 18, 0), Children = { Art.Of(g, 150, 225), t, T(Hours(hours), 16, "Muted") } });
            }
            var bars = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom }; double top = Math.Max(0.1, r.Months.Max());
            for (int i = 0; i < 12; i++) bars.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(3, 0, 3, 0), Children = { new Border { Width = 13, Height = 4 + 226 * r.Months[i] / top, CornerRadius = new CornerRadius(4, 4, 0, 0), Background = B(r.Months[i] > 0 ? "Accent" : "Panel2") }, new TextBlock { Text = "JFMAMJJASOND"[i].ToString(), FontSize = 14, Foreground = B("Muted"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) } } });
            var low = new DockPanel(); DockPanel.SetDock(bars, Dock.Right); low.Children.Add(bars); low.Children.Add(covers);
            var foot = T("Lucado Booster   steamvaluechecker.com/booster", 18, "Muted"); DockPanel.SetDock(foot, Dock.Bottom);
            var all = new DockPanel { Margin = new Thickness(54, 40, 54, 34) }; all.Children.Add(foot); all.Children.Add(Stack(T($"My {r.Year} in games", 46, "Text", FontWeights.Bold), nums, low));
            var logo = new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/creator.png")), Width = 620, Opacity = 0.06, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var root = new Grid { Width = 1200, Height = 675, Background = B("Bg"), Children = { logo, all } };
            root.Measure(new Size(1200, 675)); root.Arrange(new Rect(0, 0, 1200, 675)); root.UpdateLayout();
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(1200, 675, 96, 96, PixelFormats.Pbgra32); bmp.Render(root); bmp.Freeze(); return bmp;
        }

        /// <summary>The year's list from Game Junkies, with a play button on whatever is installed here.</summary>
        private UIElement YearList()
        {
            if (!Account.SignedIn || Account.PickYear == 0) return null; var picks = Account.Picks;
            if (picks.Count == 0) return Card(Stack(H2($"Your {Account.PickYear} list"), Sub("Pick up to twelve games you're finally going to finish. They show up here with a play button, and get ticked off as you beat them."), Row(Btn("Pick your games", () => Account.Open("https://steamvaluechecker.com/junkies/list"), true))));
            var row = new WrapPanel(); int done = picks.Count(p => p.Done);
            foreach (var p in picks.OrderBy(p => p.Done))
            {
                var here = Autopilot.Library.FirstOrDefault(g => Account.SteamId(g) == p.AppId); bool play = here != null && CanPlay(here) && !p.Done;
                var name = T(p.Title, 12.5, "Text", FontWeights.SemiBold, new Thickness(0, 6, 0, 0)); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
                string say = p.Done ? "Finished" : play ? "Press to play" : here == null ? "Not installed" : "";
                var b = new Button { Width = 124, Padding = new Thickness(8), Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Left, ToolTip = play ? $"Play {p.Title}" : $"{p.Title} on Game Junkies", Content = Stack(here != null ? Art.Of(here, 104, 156) : Art.Web(p.Title, p.AppId, 104, 156), name, T(say, 11.5, p.Done ? "Good" : "Muted")), Opacity = p.Done ? 0.6 : 1 };
                System.Windows.Automation.AutomationProperties.SetName(b, play ? $"Play {p.Title}" : p.Title);
                b.Click += (_, _) => { if (play) PlayGame(here); else Account.Open($"https://steamvaluechecker.com/junkies/game/{p.AppId}"); };
                var tick = Btn(p.Done ? "Not yet" : "Finished it", async () => { string bad = await Account.Tick(p, !p.Done); Toast(bad ?? (p.Done ? "Back on the list." : $"{p.Title} is done. Nice one.")); if (bad != null) Render(); }, false, true); tick.Margin = new Thickness(8, 0, 0, 0); tick.HorizontalAlignment = HorizontalAlignment.Left;
                var cell = Stack(b, tick); cell.Margin = new Thickness(0, 0, 10, 12); row.Children.Add(cell);
            }
            return Card(Stack(H2($"Your {Account.PickYear} list"), Sub($"{done} of {picks.Count} finished."), row, Row(Btn("Change the list", () => Account.Open("https://steamvaluechecker.com/junkies/list"), false, true))));
        }

        /// <summary>What was playing while the game ran.</summary>
        private static UIElement SongList(SessionReport r)
        {
            if (r.Songs.Count == 0) return null;
            var s = Stack(T($"Played to {r.Songs.Count} song{(r.Songs.Count == 1 ? "" : "s")}", 13, "Text", FontWeights.SemiBold, new Thickness(0, 8, 0, 2)));
            foreach (var x in r.Songs.OrderByDescending(x => x.Seconds).Take(5)) s.Children.Add(Sub($"{Soundtrack.Name(x)}{(x.Fps > 0 ? $", {x.Fps:0} FPS" : "")}"));
            if (Soundtrack.Smoothest(r.Songs) is { } best) s.Children.Add(T($"It ran best during {best.Title}.", 13, "Good"));
            return s;
        }

        private UIElement TrialCard(Game g)
        {
            var st = Store.State; bool on = st.Trials.Contains(g.Folder); var runs = Trial.Runs(g); var t = Trial.Check(runs);
            var s = Stack(Switch("Test if boosting helps this game", "Every other session is played without the boost, and the frame rates are compared. Needs administrator rights to count frames.", on, v => { if (v) st.Trials.Add(g.Folder); else st.Trials.Remove(g.Folder); Store.Save(); Render(); }));
            if (!on && t.Plain == 0) return s;
            s.Children.Add(T(t.Verdict, 14, t.Ready ? t.Brush == "Muted" ? "Text" : t.Brush : "Muted", t.Ready ? FontWeights.SemiBold : null, new Thickness(0, 6, 0, 6)));
            if (t.Boosted > 0 && t.Plain > 0) { s.Children.Add(KV($"Boosted ({t.Boosted})", $"{t.FpsB:0} FPS, 1% low {t.LowB:0}, {t.StutB:0.#} stutters an hour")); s.Children.Add(KV($"Without ({t.Plain})", $"{t.FpsP:0} FPS, 1% low {t.LowP:0}, {t.StutP:0.#} stutters an hour")); }
            else s.Children.Add(Sub($"So far: {t.Boosted} boosted, {t.Plain} without."));
            return s;
        }

        // =============== drive health ===============
        private bool _dhBusy;
        private UIElement HealthCard()
        {
            if (DriveHealth.Last == null) { if (!_dhBusy) { _dhBusy = true; Task.Run(DriveHealth.Read).ContinueWith(_ => Dispatcher.BeginInvoke(() => { _dhBusy = false; if (_page == "storage") Render(); })); } return Card(Stack(H2("Drive health"), Sub("Asking your drives…"))); }
            var s = Stack(H2("Drive health"), Sub(Native.IsAdmin ? "What each drive says about itself." : "What each drive says about itself. Restart as administrator to see wear, heat and hours too."));
            foreach (var d in DriveHealth.Last)
            {
                var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; var h = T(d.Bad && d.Health == "Healthy" ? "Back it up" : d.Health, 13.5, d.Bad ? "Bad" : d.Health == "Healthy" ? "Good" : "Muted", FontWeights.Bold); DockPanel.SetDock(h, Dock.Right); row.Children.Add(h);
                var bits = new List<string> { d.Type, Hw.Size(d.Size) };
                if (d.Wear >= 0 && d.Type != "Hard drive") bits.Add($"{Math.Max(0, 100 - d.Wear)}% of its life left"); if (d.Temp > 0) bits.Add($"{d.Temp} °C"); if (d.Hours > 0) bits.Add($"on for {d.Hours:N0} hours"); if (d.BadReads > 0) bits.Add($"{d.BadReads:N0} failed reads");
                row.Children.Add(Stack(T(d.Name, 14, "Text", FontWeights.SemiBold), Sub(string.Join(", ", bits)))); s.Children.Add(row);
            }
            if (DriveHealth.Last.Count == 0) s.Children.Add(Sub("Windows didn't list any drives here."));
            return Card(s);
        }
    }
}
