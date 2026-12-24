using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace LucadoBooster
{
    /// <summary>Small builders so every page is put together the same way and feels like the same garage.</summary>
    public static class Ui
    {
        public static Brush B(string key) => (Brush)Application.Current.Resources[key];
        public static Style S(string key) => (Style)Application.Current.Resources[key];

        public static TextBlock T(string text, double size = 13, string brush = "Text", FontWeight? weight = null, Thickness? margin = null)
            => new() { Text = text, FontSize = size, Foreground = B(brush), FontWeight = weight ?? FontWeights.Normal, Margin = margin ?? new Thickness(0), TextWrapping = TextWrapping.Wrap };
        public static FontFamily BigFont => (FontFamily)Application.Current.Resources["Big"];
        /// <summary>Text in the big, friendly headline letters.</summary>
        public static TextBlock Big(string t, double size, Thickness? margin = null) { var x = T(t, size, "Text", null, margin ?? new Thickness(0, 0, 0, 4)); x.FontFamily = BigFont; return x; }
        public static TextBlock H1(string t) => Big(t, 34);
        public static TextBlock H2(string t) => Big(t, 19, new Thickness(0, 0, 0, 8));
        public static TextBlock Sub(string t) => T(t, 13, "Muted");
        public static TextBlock Mono(string t, double size = 12, string brush = "Text") { var x = T(t, size, brush); x.FontFamily = new FontFamily("Cascadia Mono, Consolas"); return x; }
        public static TextBlock Label(string t) => T(t, 13, "Muted", FontWeights.SemiBold, new Thickness(0, 0, 0, 4));

        public static Border Card(UIElement child, Thickness? margin = null, double pad = 18) => new()
        {
            Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(20),
            Padding = new Thickness(pad), Margin = margin ?? new Thickness(0, 0, 0, 14), Child = child
        };

        public static StackPanel Stack(params UIElement[] kids) { var s = new StackPanel(); foreach (var k in kids) if (k != null) s.Children.Add(k); return s; }
        public static WrapPanel Row(params UIElement[] kids) { var s = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }; foreach (var k in kids) if (k != null) { if (k is Button b && b.ReadLocalValue(FrameworkElement.MarginProperty) == DependencyProperty.UnsetValue) b.Margin = new Thickness(0, 0, 8, 6); s.Children.Add(k); } return s; }
        public static WrapPanel Wrap(params UIElement[] kids) { var s = new WrapPanel(); foreach (var k in kids) if (k != null) s.Children.Add(k); return s; }

        public static Button Btn(string text, Action click, bool primary = false, bool small = false)
        {
            var b = new Button { Content = text };
            if (primary) b.Style = S("Primary");
            if (small) { b.Padding = new Thickness(10, 4, 10, 4); b.FontSize = 12; }
            b.Click += (_, _) => click();
            return b;
        }

        /// <summary>A small colored tag, like SAFE or ADMIN.</summary>
        public static Border Tag(string text, string brush = "Accent") => new()
        {
            BorderBrush = B(brush), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = B(brush) }
        };

        /// <summary>Moves what's on the right of a row under it when the window gets narrow, so nothing is cut off.</summary>
        public static DockPanel Fold(DockPanel d, FrameworkElement right, double under, Thickness below = default)
        {
            var side = right.Margin; d.SizeChanged += (_, e) => { if (!e.WidthChanged) return; bool low = e.NewSize.Width < under; DockPanel.SetDock(right, low ? Dock.Bottom : Dock.Right); right.Margin = low ? below : side; }; return d;
        }
        /// <summary>A title and its tags, on a second line when there's no room.</summary>
        public static WrapPanel Titled(params UIElement[] all) { var w = new WrapPanel(); foreach (var x in all) if (x != null) w.Children.Add(x); return w; }

        public static Border Chip(string text) => new()
        {
            Background = B("Panel2"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6),
            Child = new TextBlock { Text = text, FontSize = 12, Foreground = B("Text") }
        };

        public static CheckBox Switch(string title, string desc, bool value, Action<bool> set)
        {
            var cb = new CheckBox { Style = S("Switch"), IsChecked = value };
            cb.Content = Stack(T(title, 14, "Text", FontWeights.SemiBold), string.IsNullOrEmpty(desc) ? null : Sub(desc));
            cb.Click += (_, _) => set(cb.IsChecked == true);
            return cb;
        }

        /// <summary>A row of choices where one is picked.</summary>
        public static WrapPanel Seg(IEnumerable<(string value, string label)> opts, string current, Action<string> pick)
        {
            var row = new WrapPanel();
            string group = Guid.NewGuid().ToString("N");
            foreach (var (v, l) in opts)
            {
                var r = new RadioButton { Style = S("Seg"), Content = l, GroupName = group, IsChecked = v == current };
                r.Checked += (_, _) => pick(v);
                row.Children.Add(r);
            }
            return row;
        }

        /// <summary>A label on the left, a value on the right.</summary>
        public static DockPanel KV(string k, string v, string vb = "Text")
        {
            var d = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var val = Mono(v, 12.5, vb); val.TextAlignment = TextAlignment.Right; val.Margin = new Thickness(12, 0, 0, 0);
            // the name keeps its place and a long value wraps next to it
            var key = Sub(k); key.TextWrapping = TextWrapping.NoWrap; DockPanel.SetDock(key, Dock.Left); d.Children.Add(key); d.Children.Add(val);
            return d;
        }

        public static Border Bar(double frac, double width = 0, string brush = "Brand", double height = 8)
        {
            var g = new Grid { Height = height };
            g.Children.Add(new Border { Background = B("Track"), CornerRadius = new CornerRadius(height / 2) });
            g.Children.Add(new Border { Background = B(brush), CornerRadius = new CornerRadius(height / 2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Tag = Math.Clamp(frac, 0, 1) });
            var holder = new Border { Child = g, Margin = new Thickness(0, 6, 0, 6) };
            if (width > 0) holder.Width = width;
            g.SizeChanged += (_, e) => { var f = (Border)g.Children[1]; f.Width = Math.Max(height, e.NewSize.Width * (double)f.Tag); };
            return holder;
        }

        /// <summary>Lays children out in equal columns.</summary>
        public static UniformGrid Cols(int n, params UIElement[] kids) { var g = new UniformGrid { Columns = n }; foreach (var k in kids) g.Children.Add(k); return g; }

        public static Border Stat(string big, string label, string sub = null, string brush = "Accent")
        {
            var s = Stack(Label(label), new TextBlock { Text = big, FontSize = 27, Foreground = B(brush), FontFamily = BigFont }, sub == null ? null : Sub(sub));
            return Card(s, new Thickness(0, 0, 12, 12), 16);
        }
    }

    /// <summary>A line chart that redraws from a live list of numbers.</summary>
    public sealed class Spark : FrameworkElement
    {
        public Func<IEnumerable<double>> Source;
        public double Max = 100;
        public bool AutoMax;
        public Brush Stroke = Ui.B("Accent");
        public bool Fill = true;

        protected override void OnRender(DrawingContext dc)
        {
            var v = Source?.Invoke()?.ToList() ?? new List<double>();
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            var grid = new Pen(Ui.B("Line"), 1) { DashStyle = DashStyles.Dot };
            for (int i = 1; i < 4; i++) dc.DrawLine(grid, new Point(0, h * i / 4), new Point(w, h * i / 4));
            if (v.Count < 2 || w <= 0) return;
            double max = AutoMax ? Math.Max(1, v.Max() * 1.15) : Max, min = AutoMax ? Math.Max(0, v.Min() * 0.85) : 0;
            var geo = new StreamGeometry();
            using (var c = geo.Open())
            {
                for (int i = 0; i < v.Count; i++)
                {
                    var p = new Point(w * i / (v.Count - 1), h - (v[i] - min) / Math.Max(0.001, max - min) * (h - 4) - 2);
                    if (i == 0) c.BeginFigure(p, false, false); else c.LineTo(p, true, true);
                }
            }
            geo.Freeze();
            if (Fill && Stroke is SolidColorBrush sc)
            {
                var area = geo.Clone();
                var fillGeo = new PathGeometry(); fillGeo.AddGeometry(area);
                var fig = fillGeo.Figures[0]; fig.IsClosed = true; fig.Segments.Add(new LineSegment(new Point(w, h), false)); fig.Segments.Add(new LineSegment(new Point(0, h), false));
                var grad = new LinearGradientBrush(Color.FromArgb(70, sc.Color.R, sc.Color.G, sc.Color.B), Color.FromArgb(0, sc.Color.R, sc.Color.G, sc.Color.B), 90);
                dc.DrawGeometry(grad, null, fillGeo);
            }
            dc.DrawGeometry(null, new Pen(Stroke, 2) { LineJoin = PenLineJoin.Round }, geo);
        }
    }

    /// <summary>Shift lights: a row of blocks that light up from green to red as a number climbs.</summary>
    public sealed class Revs : FrameworkElement
    {
        public Func<double> Value = () => 0;
        /// <summary>Colors of a theme that isn't on, for its picture.</summary>
        public Paint Paint;
        private Brush C(string k) => Paint?[k] ?? Ui.B(k);
        public Revs() { Height = 26; }
        protected override void OnRender(DrawingContext dc)
        {
            const int n = 16; double gap = 4, w = Math.Max(2, (ActualWidth - gap * (n - 1)) / n), v = Math.Clamp(Value(), 0, 100) / 100 * n;
            for (int i = 0; i < n; i++)
            {
                double h = ActualHeight * (0.45 + 0.55 * i / (n - 1));
                dc.DrawRoundedRectangle(i < v ? C(i >= 14 ? "Bad" : i >= 10 ? "Accent" : "Good") : C("Track"), null, new Rect(i * (w + gap), ActualHeight - h, w, h), 3, 3);
            }
        }
    }

    /// <summary>A round gauge with a number in the middle, like a car's dial.</summary>
    public sealed class Gauge : FrameworkElement
    {
        public Func<double> Value = () => 0;
        public string Caption = "", Unit = "%";
        public double Max = 100;
        public Brush Color = Ui.B("Accent");
        public Gauge() { Width = 104; Height = 104; }

        protected override void OnRender(DrawingContext dc)
        {
            double v = Math.Clamp(Value(), 0, Max), w = ActualWidth, r = w / 2 - 7;
            var c = new Point(w / 2, w / 2);
            Point At(double deg) { double a = deg * Math.PI / 180; return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)); }
            void Arc(double from, double sweep, Pen pen)
            {
                if (sweep <= 0.1) return;
                var g = new StreamGeometry();
                using (var x = g.Open()) { x.BeginFigure(At(from), false, false); x.ArcTo(At(from + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false); }
                dc.DrawGeometry(null, pen, g);
            }
            Arc(135, 270, new Pen(Ui.B("Track"), 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
            var brush = v / Max > 0.85 ? Ui.B("Bad") : v / Max > 0.65 ? Ui.B("Warn") : Color;
            Arc(135, 270 * v / Max, new Pen(brush, 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var num = new FormattedText($"{v:0}", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Ui.BigFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), w * 0.27, Ui.B("Text"), dpi);
            dc.DrawText(num, new Point(c.X - num.Width / 2, c.Y - num.Height / 2 - 4));
            var cap = new FormattedText(Caption, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Ui.B("Muted"), dpi);
            dc.DrawText(cap, new Point(c.X - cap.Width / 2, c.Y + num.Height / 2 - 2));
        }
    }
}
