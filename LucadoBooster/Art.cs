using LucadoBooster.Core;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static LucadoBooster.Ui;

namespace LucadoBooster
{
    /// <summary>Game covers from the launcher's own files, or the program's icon when there's no cover.</summary>
    public static class Art
    {
        private static readonly ConcurrentDictionary<string, (ImageSource img, bool cover)> Kept = new();

        public static Border Of(Game g, double w, double h)
        {
            var b = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(Math.Min(10, w / 8)), Background = B("Panel2"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), ClipToBounds = true };
            var letter = T(g.Name.Length > 0 ? g.Name[..1].ToUpperInvariant() : "?", w * 0.4, "Muted", FontWeights.Bold); letter.HorizontalAlignment = HorizontalAlignment.Center; letter.VerticalAlignment = VerticalAlignment.Center;
            b.Child = letter;
            void Show((ImageSource img, bool cover) x)
            {
                if (x.img == null) return;
                if (x.cover) { b.Child = null; b.Background = new ImageBrush(x.img) { Stretch = Stretch.UniformToFill }; }
                else b.Child = new Image { Source = x.img, Width = Math.Min(48, w * 0.6), Height = Math.Min(48, w * 0.6) };
            }
            if (g.Folder.Length == 0) return b;
            if (Kept.TryGetValue(g.Folder, out var have)) { Show(have); return b; }
            Task.Run(() => Load(g)).ContinueWith(t => { if (t.IsCompletedSuccessfully) { Kept[g.Folder] = t.Result; b.Dispatcher.BeginInvoke(() => Show(t.Result)); } });
            return b;
        }

        /// <summary>Loads covers ahead of time, for pictures that are drawn in one go.</summary>
        public static Task Warm(System.Collections.Generic.IEnumerable<Game> games) => Task.WhenAll(System.Linq.Enumerable.Select(games, g => Task.Run(() => { if (g.Folder.Length > 0 && !Kept.ContainsKey(g.Folder)) Kept[g.Folder] = Load(g); })));

        /// <summary>A cover from the site, for a game that isn't on this PC.</summary>
        public static Border Web(string title, int appId, double w, double h)
        {
            var b = Of(new Game { Name = title }, w, h); var img = new BitmapImage(); img.BeginInit(); img.UriSource = new Uri($"https://steamvaluechecker.com/art/portrait/{appId}.jpg"); img.DecodePixelWidth = 240; img.EndInit();
            void Show() { b.Child = null; b.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill }; }
            if (img.IsDownloading) img.DownloadCompleted += (_, _) => Show(); else Show(); return b;
        }

        private static (ImageSource, bool) Load(Game g)
        {
            try
            {
                if (g.Cover.Length > 0 && File.Exists(g.Cover))
                {
                    var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelWidth = 240; i.UriSource = new Uri(g.Cover); i.EndInit(); i.Freeze(); return (i, true);
                }
                if (File.Exists(g.Exe))
                {
                    using var ico = System.Drawing.Icon.ExtractAssociatedIcon(g.Exe);
                    if (ico != null) { var s = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); s.Freeze(); return (s, false); }
                }
            }
            catch { }
            return (null, false);
        }
    }

    /// <summary>Two thumbsticks drawn as they're held, with the trail they leave.</summary>
    public sealed class Sticks : FrameworkElement
    {
        public Pads.Pad Now; public double Dead; public bool Here;
        private readonly System.Collections.Generic.Queue<Point> _l = new(), _r = new();
        public Sticks() { Height = 170; }
        public void Push(Pads.Pad p, bool here) { Now = p; Here = here; void Q(System.Collections.Generic.Queue<Point> q, short x, short y) { q.Enqueue(new Point(x / 32768.0, -y / 32768.0)); while (q.Count > 90) q.Dequeue(); } Q(_l, p.LX, p.LY); Q(_r, p.RX, p.RY); InvalidateVisual(); }
        protected override void OnRender(DrawingContext dc)
        {
            double r = Math.Min(70, ActualWidth / 4 - 10); if (r < 20) return;
            void One(double cx, System.Collections.Generic.Queue<Point> q, short x, short y)
            {
                var c = new Point(cx, 85); dc.DrawEllipse(B("Panel2"), new Pen(B("Line"), 1.5), c, r, r);
                if (Dead > 0) dc.DrawEllipse(null, new Pen(B("Warn"), 1) { DashStyle = DashStyles.Dash }, c, r * Dead, r * Dead);
                var line = new Pen(B("Line"), 1); dc.DrawLine(line, new Point(c.X - r, c.Y), new Point(c.X + r, c.Y)); dc.DrawLine(line, new Point(c.X, c.Y - r), new Point(c.X, c.Y + r));
                if (!Here) return;
                foreach (var p in q) dc.DrawEllipse(B("Brand"), null, new Point(c.X + p.X * r, c.Y + p.Y * r), 1.6, 1.6);
                dc.DrawEllipse(B("Accent"), null, new Point(c.X + x / 32768.0 * r, c.Y - y / 32768.0 * r), 7, 7);
            }
            One(r + 6, _l, Now.LX, Now.LY); One(3 * r + 40, _r, Now.RX, Now.RY);
        }
    }
}
