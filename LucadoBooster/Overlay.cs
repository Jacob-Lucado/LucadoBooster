using LucadoBooster.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LucadoBooster
{
    /// <summary>A see-through window that sits over the game and lets every click and key through to it.</summary>
    public class GlassWindow : Window
    {
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        public GlassWindow()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true; ShowInTaskbar = false; ShowActivated = false;
            ResizeMode = ResizeMode.NoResize; Focusable = false; IsHitTestVisible = false; WindowStartupLocation = WindowStartupLocation.Manual; Title = "Lucado Booster overlay";
            // click-through, never takes focus, and stays out of Alt+Tab
            SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000); };
        }

        /// <summary>Some games push themselves back on top; this gently takes the spot again without stealing focus.</summary>
        public void StayOnTop() { var h = new WindowInteropHelper(this).Handle; if (h != IntPtr.Zero) SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x13); }

        /// <summary>The screen the game is on (or the main one), in WPF's units.</summary>
        protected Rect Area()
        {
            var screen = System.Windows.Forms.Screen.PrimaryScreen;
            try { if (Autopilot.CurrentProcess is { } p && p.MainWindowHandle != IntPtr.Zero) screen = System.Windows.Forms.Screen.FromHandle(p.MainWindowHandle); } catch { }
            var b = screen.Bounds; var dpi = VisualTreeHelper.GetDpi(this);
            return new Rect(b.X / dpi.DpiScaleX, b.Y / dpi.DpiScaleY, b.Width / dpi.DpiScaleX, b.Height / dpi.DpiScaleY);
        }
    }

    /// <summary>Frame rate, load, temperature and ping over the game.</summary>
    public sealed class HudWindow : GlassWindow
    {
        private readonly Border _card = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 10, 7), HorizontalAlignment = HorizontalAlignment.Left };
        private readonly FrameGraph _graph = new() { Width = 132, Height = 30, Margin = new Thickness(0, 4, 0, 0) };
        private string _shape = "";
        private readonly Dictionary<string, (TextBlock value, TextBlock unit)> _cells = new();

        public HudWindow() { SizeToContent = SizeToContent.WidthAndHeight; Content = _card; }

        private static SolidColorBrush C(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
        private static readonly SolidColorBrush Good = C("#4ADE80"), Warn = C("#FBBF24"), Bad = C("#F87171"), White = C("#F4F8FD"), Dim = C("#A9BAD2");

        private void Build(HudSettings s)
        {
            _cells.Clear();
            bool bar = s.Layout == "Bar";
            var panel = new StackPanel { Orientation = bar ? Orientation.Horizontal : Orientation.Vertical };
            void Cell(string id, string name, string unit)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = bar ? new Thickness(0, 0, 14, 0) : new Thickness(0, 1, 0, 1) };
                row.Children.Add(new TextBlock { Text = name, Foreground = Dim, FontSize = 12, Width = bar ? double.NaN : 44, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                var v = new TextBlock { Foreground = White, FontSize = id == "fps" ? 17 : 13, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Cascadia Mono, Consolas"), VerticalAlignment = VerticalAlignment.Center };
                var u = new TextBlock { Text = unit, Foreground = Dim, FontSize = 11, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(v); row.Children.Add(u); panel.Children.Add(row); _cells[id] = (v, u);
            }
            if (s.Fps) { Cell("fps", "FPS", ""); Cell("low", "1% low", ""); }
            if (s.Cpu) Cell("cpu", "CPU", "%");
            if (s.Gpu) Cell("gpu", "GPU", "%");
            if (s.Ram) Cell("ram", "RAM", "GB");
            if (s.Ping) Cell("ping", "Ping", "ms");
            if (s.Clock) Cell("clock", "Time", "");
            if (s.Song) { Cell("song", "Song", ""); var v = _cells["song"].value; v.MaxWidth = 190; v.TextTrimming = TextTrimming.CharacterEllipsis; v.TextWrapping = TextWrapping.NoWrap; v.FontFamily = new FontFamily("Segoe UI"); }
            if (s.Fps && s.Graph) { if (_graph.Parent is Panel old) old.Children.Remove(_graph); panel.Children.Add(_graph); }
            _card.Child = panel;
            _card.LayoutTransform = new ScaleTransform(s.Scale, s.Scale);
            _card.Background = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Clamp(s.Back, 0, 1)), 8, 13, 24));
            _card.Effect = s.Back < 0.2 ? new DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Opacity = 1, Color = Colors.Black } : null;
        }

        public void Paint()
        {
            var s = Store.State.Hud;
            string shape = System.Text.Json.JsonSerializer.Serialize(s);
            if (shape != _shape) { _shape = shape; Build(s); }
            void Set(string id, string text, Brush color = null, string unit = null) { if (_cells.TryGetValue(id, out var c)) { c.value.Text = text; c.value.Foreground = color ?? White; if (unit != null) c.unit.Text = unit; } }
            if (s.Fps)
            {
                var (fps, low, ms) = Frames.Now();
                if (fps > 0) { Set("fps", $"{fps:0}", fps >= 60 ? Good : fps >= 30 ? Warn : Bad, $"{ms:0.0} ms"); Set("low", $"{low:0}", low >= 50 ? White : low >= 30 ? Warn : Bad); }
                else { Set("fps", "-", Dim, !Native.IsAdmin ? "needs admin" : Autopilot.Current == null ? "no game" : "waiting"); Set("low", "-", Dim); }
                if (s.Graph) _graph.InvalidateVisual();
            }
            Brush Load(double v) => v >= 95 ? Bad : v >= 80 ? Warn : White;
            Set("cpu", $"{Live.Cpu:0}", Load(Live.Cpu), Live.ClockMhz > 0 ? $"% {Live.ClockMhz / 1000:0.0} GHz" : "%");
            Set("gpu", $"{Live.Gpu:0}", White, Core.Gpu.Has ? $"% {Core.Gpu.Temp:0}° {Core.Gpu.Watts:0} W" : "%");
            Set("ram", $"{Live.RamUsedGb:0.0}", Load(Live.Ram), $"of {Live.RamTotalGb:0} GB");
            if (s.Ping) { LivePing.Want(); Set("ping", LivePing.Now > 0 ? $"{LivePing.Now:0}" : "-", LivePing.Now > 100 ? Bad : LivePing.Now > 60 ? Warn : White, LivePing.Loss > 0 ? $"ms {LivePing.Loss:0}% lost" : "ms"); }
            Set("clock", DateTime.Now.ToString("h:mm tt"));
            if (s.Song) { var (t, by) = Soundtrack.Now(); Set("song", t.Length == 0 ? "Nothing playing" : by.Length > 0 ? $"{t}, {by}" : t, t.Length == 0 ? Dim : White); }
            UpdateLayout();
            var a = Area(); const double m = 14;
            Left = s.Corner.EndsWith("Right") ? a.Right - ActualWidth - m : a.Left + m;
            Top = s.Corner.StartsWith("Bottom") ? a.Bottom - ActualHeight - m : a.Top + m;
        }

        /// <summary>Each of the last 120 frames as a line: flat is smooth, spikes are stutter.</summary>
        private sealed class FrameGraph : FrameworkElement
        {
            private static readonly Pen Line = Make();
            private static Pen Make() { var p = new Pen(Good, 1.4); p.Freeze(); return p; }
            protected override void OnRender(DrawingContext dc)
            {
                var v = Frames.Times(120); if (v.Count < 3) return;
                double top = Math.Max(20, v.Max() * 1.1), w = ActualWidth, h = ActualHeight;
                var g = new StreamGeometry();
                using (var c = g.Open()) for (int i = 0; i < v.Count; i++) { var p = new Point(w * i / (v.Count - 1), h - v[i] / top * h); if (i == 0) c.BeginFigure(p, false, false); else c.LineTo(p, true, false); }
                dc.DrawGeometry(null, Line, g);
            }
        }
    }

    /// <summary>A crosshair in the middle of the screen, drawn by Windows and not by the game.</summary>
    public sealed class CrosshairWindow : GlassWindow
    {
        private string _shape = "";
        public CrosshairWindow() { Width = 240; Height = 240; }

        public static FrameworkElement Draw(CrosshairSettings s, double box)
        {
            var cv = new Canvas { Width = box, Height = box, Opacity = Math.Clamp(s.Opacity, 0.1, 1), SnapsToDevicePixels = true };
            Brush ink; try { ink = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s.Color)); } catch { ink = Brushes.Lime; }
            double c = box / 2, t = s.Thickness, g = s.Gap, l = s.Size;
            void Bar(double x, double y, double w, double h) { if (s.Outline) Put(x - 1, y - 1, w + 2, h + 2, Brushes.Black); Put(x, y, w, h, ink); }
            void Put(double x, double y, double w, double h, Brush b) { var r = new Rectangle { Width = Math.Max(0.5, w), Height = Math.Max(0.5, h), Fill = b }; Canvas.SetLeft(r, x); Canvas.SetTop(r, y); cv.Children.Add(r); }
            void Round(double d, double stroke, bool fill)
            {
                if (s.Outline) { var o = new Ellipse { Width = d + 2, Height = d + 2, Fill = fill ? Brushes.Black : null, Stroke = fill ? null : Brushes.Black, StrokeThickness = stroke + 2 }; Canvas.SetLeft(o, c - d / 2 - 1); Canvas.SetTop(o, c - d / 2 - 1); cv.Children.Add(o); }
                var e = new Ellipse { Width = d, Height = d, Fill = fill ? ink : null, Stroke = fill ? null : ink, StrokeThickness = stroke }; Canvas.SetLeft(e, c - d / 2); Canvas.SetTop(e, c - d / 2); cv.Children.Add(e);
            }
            if (s.Shape is "Cross" or "CrossDot" or "T" or "X")
            {
                if (s.Shape != "T") Bar(c - t / 2, c - g - l, t, l);
                Bar(c - t / 2, c + g, t, l); Bar(c - g - l, c - t / 2, l, t); Bar(c + g, c - t / 2, l, t);
            }
            if (s.Shape is "Dot" or "CrossDot") Round(s.Shape == "Dot" ? Math.Max(2, l * 0.6) : Math.Max(2, t + 0.5), 0, true);
            if (s.Shape == "Circle") Round(l * 2, t, false);
            if (s.Shape == "X") cv.RenderTransform = new RotateTransform(45, c, c);
            return cv;
        }

        public void Paint()
        {
            var s = Store.State.Crosshair;
            string shape = System.Text.Json.JsonSerializer.Serialize(s);
            if (shape != _shape) { _shape = shape; Content = Draw(s, 240); }
            var a = Area();
            Left = a.Left + a.Width / 2 - 120 + s.X; Top = a.Top + a.Height / 2 - 120 + s.Y;
        }
    }

    /// <summary>Shows and hides the overlays, and listens for the shortcut keys.</summary>
    public static class Overlays
    {
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);
        private static HudWindow _hud; private static CrosshairWindow _cross;
        private static HwndSource _keys;
        private static readonly DispatcherTimer Tick = new() { Interval = TimeSpan.FromMilliseconds(500) };
        public static event Action Changed;
        /// <summary>Shortcuts another program already has.</summary>
        public static readonly HashSet<string> Taken = new();
        /// <summary>While the Overlay page is open both are shown, game or not, so you can see what you're changing.</summary>
        public static bool Preview;

        public static readonly (string id, string name)[] Actions = { ("hud", "Show or hide the numbers"), ("crosshair", "Show or hide the crosshair"), ("memory", "Free memory"), ("autopilot", "Turn autopilot on or off") };

        public static void Start()
        {
            _keys = new HwndSource(new HwndSourceParameters("LucadoBooster.Keys") { Width = 0, Height = 0, WindowStyle = 0 });
            _keys.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) => { if (msg == 0x0312) { Run((int)w); handled = true; } return IntPtr.Zero; });
            Bind();
            Tick.Tick += (_, _) => { try { Sync(); } catch { } };
            Tick.Start();
        }

        public static void Stop() { Tick.Stop(); _hud?.Close(); _cross?.Close(); if (_keys != null) { for (int i = 0; i < Actions.Length; i++) UnregisterHotKey(_keys.Handle, i + 1); _keys.Dispose(); _keys = null; } }

        public static void Sync()
        {
            bool game = Autopilot.Current != null;
            var h = Store.State.Hud; var c = Store.State.Crosshair;
            bool hud = h.On && (game || Preview || !h.OnlyInGame), cross = c.On && (game || Preview || !c.OnlyInGame);
            if (hud) { if (_hud == null) { _hud = new HudWindow(); _hud.Show(); } _hud.Paint(); _hud.StayOnTop(); } else if (_hud != null) { _hud.Close(); _hud = null; }
            if (cross) { if (_cross == null) { _cross = new CrosshairWindow(); _cross.Show(); } _cross.Paint(); _cross.StayOnTop(); } else if (_cross != null) { _cross.Close(); _cross = null; }
        }

        private static void Run(int id)
        {
            var s = Store.State;
            switch (id >= 1 && id <= Actions.Length ? Actions[id - 1].id : "")
            {
                case "hud": s.Hud.On = !s.Hud.On; break;
                case "crosshair": s.Crosshair.On = !s.Crosshair.On; break;
                case "autopilot": s.AutoBoost = !s.AutoBoost; Balancer.Say(s.AutoBoost ? "Autopilot on" : "Autopilot off"); break;
                case "memory": System.Threading.Tasks.Task.Run(() => { long n = Memory.TrimAll(); Balancer.Say($"Freed {Hw.Size(Math.Max(0, n))} of memory"); }); break;
                default: return;
            }
            Store.Save(); Sync(); Changed?.Invoke();
        }

        public static bool Parse(string text, out uint mods, out uint key)
        {
            mods = 0x4000; key = 0; // don't repeat while it's held down
            foreach (string part in (text ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                switch (part)
                {
                    case "Ctrl": mods |= 2; break;
                    case "Alt": mods |= 1; break;
                    case "Shift": mods |= 4; break;
                    default: if (Enum.TryParse(part, true, out Key k)) key = (uint)KeyInterop.VirtualKeyFromKey(k); break;
                }
            return key != 0;
        }

        public static void Bind()
        {
            if (_keys == null) return;
            Taken.Clear();
            for (int i = 0; i < Actions.Length; i++)
            {
                UnregisterHotKey(_keys.Handle, i + 1);
                if (Store.State.Hotkeys.TryGetValue(Actions[i].id, out string t) && Parse(t, out uint m, out uint k) && !RegisterHotKey(_keys.Handle, i + 1, m, k)) Taken.Add(Actions[i].id);
            }
        }
    }
}
