using LucadoBooster.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace LucadoBooster
{
    /// <summary>Color sums.</summary>
    internal static class Hue
    {
        public static Color Parse(string hex, Color or)
        {
            hex = (hex ?? "").Trim().TrimStart('#'); if (hex.Length != 6 || !int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out int v)) return or;
            return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }
        public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        public static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
        public static double Light(Color c) { static double L(byte v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); } return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B); }
        public static double Contrast(Color a, Color b) { double x = Light(a), y = Light(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
        /// <summary>The color, moved toward black or white until it stands out enough from the other one.</summary>
        public static Color Until(Color c, Color from, double want) { Color to = Light(from) > 0.18 ? Colors.Black : Colors.White; for (int i = 0; i < 24 && Contrast(c, from) < want; i++) c = Mix(c, to, 0.09); return c; }
        public static (double H, double S, double L) Hsl(Color c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, hi = Math.Max(r, Math.Max(g, b)), lo = Math.Min(r, Math.Min(g, b)), l = (hi + lo) / 2, d = hi - lo; if (d < 0.0001) return (0, 0, l);
            double h = hi == r ? (g - b) / d + (g < b ? 6 : 0) : hi == g ? (b - r) / d + 2 : (r - g) / d + 4; return (h * 60, Math.Min(1, d / (1 - Math.Abs(2 * l - 1))), l);
        }
        public static Color From(double h, double s, double l) { double a = s * Math.Min(l, 1 - l); byte F(double n) { double k = (n + h / 30) % 12; return (byte)Math.Round(255 * (l - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)))); } return Color.FromRgb(F(0), F(8), F(4)); }

        /// <summary>The color a picture is remembered by: the hue there's most of, counting strong colors more.</summary>
        public static Color? OfPicture(BitmapSource pic)
        {
            BitmapSource small = new FormatConvertedBitmap(new TransformedBitmap(pic, new ScaleTransform(36.0 / pic.PixelWidth, 36.0 / pic.PixelHeight)), PixelFormats.Bgr32, null, 0); int w = small.PixelWidth, h = small.PixelHeight; byte[] px = new byte[w * h * 4]; small.CopyPixels(px, w * 4, 0);
            double[] weight = new double[24], x = new double[24], y = new double[24], sat = new double[24]; double all = 0;
            for (int i = 0; i < px.Length; i += 4) { (double hue, double s, double l) = Hsl(Color.FromRgb(px[i + 2], px[i + 1], px[i])); double k = s * s * (1 - Math.Abs(2 * l - 1)); if (l < 0.12 || k < 0.02) continue; int b = (int)(hue / 15) % 24; double a = hue * Math.PI / 180; weight[b] += k; sat[b] += s * k; x[b] += Math.Cos(a) * k; y[b] += Math.Sin(a) * k; all += k; }
            if (all < w * h * 0.012) return null; int best = 0; double top = 0; for (int i = 0; i < 24; i++) { double v = weight[i] > 0 ? weight[i] + (weight[(i + 1) % 24] + weight[(i + 23) % 24]) * 0.5 : 0; if (v > top) { top = v; best = i; } }
            return From((Math.Atan2(y[best], x[best]) * 180 / Math.PI + 360) % 360, Math.Clamp(sat[best] / weight[best], 0.35, 1), 0.6);
        }
    }

    /// <summary>A theme worked out into brushes, checked so everything can be read.</summary>
    public sealed class Paint
    {
        private readonly Dictionary<string, Brush> _b = new(); public Color Bg, Panel, Text, Muted, Accent, Ink; public FontFamily Big, Font; public Look Look; public bool Dark;
        public Brush this[string key] => _b[key];
        public IEnumerable<KeyValuePair<string, Brush>> All => _b;

        public Paint(Look l, Color? game = null)
        {
            Look = l; Big = Looks.Letters(l.Big, true); Font = Looks.Letters(l.Font); Bg = Hue.Parse(l.Bg, Color.FromRgb(23, 19, 26)); Dark = Hue.Light(Bg) < 0.2; Panel = Hue.Parse(l.Panel, Looks.PanelFor(Bg)); Color far = Dark ? Color.FromRgb(246, 246, 250) : Color.FromRgb(18, 18, 26);
            Text = Hue.Until(Hue.Parse(l.Text, far), Panel, 8); Muted = Hue.Until(l.Muted.Length > 0 ? Hue.Parse(l.Muted, far) : Hue.Mix(Text, Panel, 0.3), Panel, 4.7); Accent = Hue.Parse(l.Accent, Colors.Orange); Color other = Hue.Parse(l.Accent2, Accent);
            if (game is { } g) { (double h, double s, _) = Hue.Hsl(g); Accent = Hue.From(h, Math.Clamp(s, 0.55, 0.95), Dark ? 0.66 : 0.42); other = Hue.From((h + 338) % 360, Math.Clamp(s, 0.55, 0.95), Dark ? 0.6 : 0.4); }
            Accent = Hue.Until(Accent, Panel, 3.1); Ink = Hue.Contrast(Accent, Colors.White) >= 4.5 ? Colors.White : Hue.From(Hue.Hsl(Accent).H, 0.6, 0.09); if (Hue.Contrast(other, Ink) < 4.2) other = Accent;
            Color panel2 = Hue.Mix(Panel, Text, 0.07); void S(string k, Color c) { SolidColorBrush b = new(c); b.Freeze(); _b[k] = b; }
            S("Bg", Bg); S("Panel", Panel); S("Panel2", panel2); S("Line", Hue.Mix(Panel, Text, 0.17)); S("Text", Text); S("Muted", Muted); S("Accent", Accent); S("Track", Hue.Mix(Panel, Text, 0.11)); S("Ink", Ink);
            S("Good", Hue.Until(Color.FromRgb(0x4C, 0xD7, 0xA0), Panel, 3.4)); S("Warn", Hue.Until(Color.FromRgb(0xFF, 0xCF, 0x5C), Panel, 3.4)); S("Bad", Hue.Until(Color.FromRgb(0xFF, 0x5C, 0x6C), Panel, 3.4)); S("Purple", Hue.Until(Color.FromRgb(0x5B, 0xC8, 0xF5), Panel, 3.4)); S("Hero", Accent); S("HeroInk", Ink);
            LinearGradientBrush brand = new(other, Accent, new Point(0, 0), new Point(1, 1)); brand.Freeze(); _b["Brand"] = brand;
        }

        /// <summary>The top of the Pit board has its own two colors, for text on a picture or on a black screen.</summary>
        public void Top(string top)
        {
            (Color back, Color ink) = top switch { "pit" => (Accent, Ink), "timing" or "dials" => (Looks.Black, Hue.Until(top == "timing" ? Accent : Color.FromRgb(0xF4, 0xF4, 0xF6), Looks.Black, 7)), _ => (Panel, Text) };
            SolidColorBrush a = new(back), b = new(ink); a.Freeze(); b.Freeze(); _b["Hero"] = a; _b["HeroInk"] = b;
        }
    }

    /// <summary>The themes, the one that's on, and the ones the person made.</summary>
    internal static class Looks
    {
        public static readonly Color Black = Color.FromRgb(13, 14, 17); public static event Action Changed;
        public static readonly IReadOnlyList<Look> Built = new Look[]
        {
            new() { Id = "pit", Name = "Pit garage", Blurb = "Plum asphalt, warning-light amber, and Nib in the kart.", Bg = "#17131A", Panel = "#211B25", Text = "#FFF4E6", Muted = "#B9AAB6", Accent = "#FFB02E", Accent2 = "#FF6A3D" },
            new() { Id = "night", Name = "Night race", Blurb = "The rainbow road, with your verdict over it.", Bg = "#0E0B24", Panel = "#1A163B", Text = "#F3F0FF", Muted = "#ABA3D6", Accent = "#FF5FC8", Accent2 = "#7B6BFF", Top = "track", Track = "sky", Big = "Round" },
            new() { Id = "dash", Name = "Dashboard", Blurb = "Three big dials for your processor, graphics and memory.", Bg = "#15171B", Panel = "#1F2227", Text = "#F1F3F5", Muted = "#A6ACB5", Accent = "#FF4B3A", Accent2 = "#FF7A45", Top = "dials", Big = "Desk", Font = "Desk" },
            new() { Id = "timing", Name = "Timing screen", Blurb = "The board over the start line: dot letters, everything live.", Bg = "#0A0D0C", Panel = "#141917", Text = "#EAF3EE", Muted = "#9CAEA5", Accent = "#7CF0A8", Top = "timing", Big = "Dots", Font = "Desk" },
            new() { Id = "poster", Name = "Fight night", Blurb = "The game you played last, on the poster, one press from starting.", Bg = "#221014", Panel = "#34181E", Text = "#FFEFE8", Muted = "#DDB1AA", Accent = "#FFD23F", Accent2 = "#FF8A3D", Top = "poster", Big = "Poster" },
            new() { Id = "clean", Name = "Day shift", Blurb = "Light, blue and tidy. No characters.", Bg = "#E3EAF2", Panel = "#F8FAFD", Text = "#14243A", Muted = "#4B5F78", Accent = "#1B62D1", Top = "plain", Big = "Round" },
            new() { Id = "rally", Name = "Forest rally", Blurb = "Mud green and marker orange, with Moss co-driving.", Bg = "#18221A", Panel = "#233126", Text = "#F1F5E6", Muted = "#AEBFA6", Accent = "#FF9A3D", Driver = "moss", Big = "Round" },
            new() { Id = "woods", Name = "Mushroom cup", Blurb = "Race day in the woods.", Bg = "#23170F", Panel = "#352419", Text = "#FFF2DD", Muted = "#D8BB98", Accent = "#FF7466", Accent2 = "#FFB15C", Top = "track", Track = "woods", Big = "Round" },
            new() { Id = "lava", Name = "Cinder pit", Blurb = "For the PC that already runs hot.", Bg = "#1D0D0A", Panel = "#311713", Text = "#FFEEE6", Muted = "#E0AE9C", Accent = "#FF7433", Accent2 = "#FF3D2E", Top = "track", Track = "lava", Big = "Poster" },
            new() { Id = "snow", Name = "Snow stage", Blurb = "Ice blue and one red scarf.", Bg = "#D0E3F0", Panel = "#F1F8FC", Text = "#10304A", Muted = "#3C5C76", Accent = "#C2253A", Driver = "snowman", Big = "Round" },
            new() { Id = "neon", Name = "Neon arcade", Blurb = "A cube in a crown, and a lot of purple.", Bg = "#130A2C", Panel = "#22134C", Text = "#F5EEFF", Muted = "#BBA6F0", Accent = "#36E0E8", Accent2 = "#6C8BFF", Top = "track", Track = "neon", Big = "Round" },
            new() { Id = "bubble", Name = "Bubblegum", Blurb = "Pink all over. The slime drives.", Bg = "#FFC4DF", Panel = "#FFEDF5", Text = "#4A0F33", Muted = "#863A65", Accent = "#B4176F", Driver = "slime", Big = "Round" },
            new() { Id = "streamify", Name = "Streamify", Blurb = "The same navy and blue as Streamify, for when both are open.", Bg = "#0F1724", Panel = "#162134", Text = "#E6EDF6", Muted = "#93A6BE", Accent = "#4DA3FF", Accent2 = "#7C6CFF", Driver = "bolt", Big = "Round" },
            new() { Id = "junkies", Name = "Game Junkies", Blurb = "Navy and violet, with your last game up top.", Bg = "#12172E", Panel = "#1F2549", Text = "#EEF0FF", Muted = "#A9B0DB", Accent = "#9A8CFF", Accent2 = "#5FA8FF", Top = "poster", Big = "Round" },
            new() { Id = "midnight", Name = "Midnight", Blurb = "True black for OLED screens.", Bg = "#000000", Panel = "#0E0F12", Text = "#ECEDF2", Muted = "#A3A6B3", Accent = "#8EA2FF", Top = "dials", Big = "Round" },
            new() { Id = "contrast", Name = "High contrast", Blurb = "Black, white and yellow. The easiest one to read.", Bg = "#000000", Panel = "#0C0C0C", Text = "#FFFFFF", Muted = "#E4E4E4", Accent = "#FFE600", Top = "plain", Big = "Windows" }
        };
        public static readonly IReadOnlyList<(string Id, string Name)> Tops = new[] { ("pit", "Driver"), ("track", "Track"), ("dials", "Dials"), ("timing", "Timing screen"), ("poster", "Game poster"), ("plain", "Just the words") };
        public static readonly IReadOnlyList<(string Id, string Name)> Drivers = new[] { ("kart", "Nib's kart"), ("nib", "Nib"), ("moss", "Moss"), ("bolt", "Bolt"), ("quill", "Quill"), ("shroom", "Shroom"), ("slime", "Slime"), ("cube", "Cube"), ("snowman", "Snowman") };
        public static readonly IReadOnlyList<(string Id, string Name)> Tracks = new[] { ("sky", "Rainbow road"), ("woods", "Woods"), ("snow", "Snow"), ("lava", "Volcano"), ("crystal", "Crystal cave"), ("neon", "Neon club") };
        public static readonly IReadOnlyList<(string Id, string Name)> Bigs = new[] { ("Pit", "Garage"), ("Round", "Heavy"), ("Poster", "Poster"), ("Desk", "Narrow"), ("Dots", "Dots"), ("Windows", "Plain") };

        public static List<Look> Mine => Store.State.MyLooks ??= new();
        /// <summary>A settings file can come from anywhere, so the themes in it are checked first.</summary>
        private static void Check() { Mine.RemoveAll(l => l?.Id?.StartsWith("own-", StringComparison.Ordinal) != true); foreach (Look l in Mine) Tidy(l); }
        public static Look Find(string id) => Built.Concat(Mine).FirstOrDefault(l => l.Id == id);
        /// <summary>Themes that come with a supporter pass.</summary>
        private static readonly HashSet<string> Supporter = new() { "night", "timing", "neon", "bubble" };
        public static bool Locked(Look l) => Supporter.Contains(l.Id) && !Store.State.Pass && !Showing;
        public static bool ForSupporters(Look l) => Supporter.Contains(l.Id);
        /// <summary>For the pictures of every theme.</summary>
        internal static bool Showing;
        /// <summary>The theme that's on. A supporter theme rests while there's no pass, and comes back with the next one.</summary>
        public static Look Current => Find(Store.State.Look) is { } l && !Locked(l) ? l : Built[0];
        public static string Top => Tops.Any(t => t.Id == Store.State.LookTop) ? Store.State.LookTop : Current.Top;
        public static Paint Now { get; private set; } = new(Built[0]);

        /// <summary>The game that's open, or else the last one played.</summary>
        public static Game LastGame => Autopilot.Current ?? Store.State.Sessions.ToList().AsEnumerable().Reverse().Select(s => Autopilot.Library.ToList().FirstOrDefault(g => g.Folder.Equals(s.Folder, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(g => g != null);
        private static string _cover = ""; private static Color? _color;
        private static Color? GameColor()
        {
            if (!Store.State.LookFromGame) return null; string c = LastGame?.Cover ?? ""; if (c == _cover) return _color; _cover = c; _color = null;
            if (c.Length > 0 && Pic(c, 64) is BitmapSource p) try { _color = Hue.OfPicture(p); } catch (Exception e) { App.Note(e); } return _color;
        }

        /// <summary>Puts the theme's colors where the whole app looks for them.</summary>
        public static void Apply()
        {
            Check();
            Now = new Paint(Current, GameColor()); Now.Top(Top); ResourceDictionary r = Application.Current.Resources; foreach (var b in Now.All) r[b.Key] = b.Value; r["BgColor"] = Now.Bg; r["Big"] = Now.Big;
            foreach (Window w in Application.Current.Windows) if (w is MainWindow) w.FontFamily = Now.Font; Changed?.Invoke();
        }
        public static void Use(string id) { if (Find(id) is not { } l || Locked(l)) return; Store.State.Look = id; Store.State.LookTop = ""; Store.Save(); Apply(); }
        public static void UseTop(string id) { Store.State.LookTop = id == Current.Top ? "" : id; Store.Save(); Apply(); }
        public static void FromGame(bool on) { Store.State.LookFromGame = on; _cover = "-"; Store.Save(); Apply(); }
        public static void GameChanged() { if (Store.State.LookFromGame && (LastGame?.Cover ?? "") != _cover) Apply(); }
        public static void Keep(Look l) { Tidy(l); int at = Mine.FindIndex(m => m.Id == l.Id); if (at >= 0) Mine[at] = l; else Mine.Add(l); Use(l.Id); }
        public static void Remove(Look l) { Mine.RemoveAll(m => m.Id == l.Id); if (Store.State.Look == l.Id) Use("pit"); else { Store.Save(); Apply(); } }

        private static readonly Regex Good = new("^#[0-9a-fA-F]{6}$"); public static Color PanelFor(Color bg) => Hue.Mix(bg, Colors.White, Hue.Light(bg) > 0.2 ? 0.6 : 0.07);
        private static void Tidy(Look l)
        {
            static string C(string v, string or) => v != null && Good.IsMatch(v) ? v.ToUpperInvariant() : or; l.Name = new string((l.Name ?? "").Where(c => !char.IsControl(c)).Take(30).ToArray()).Trim(); if (l.Name.Length == 0) l.Name = "My theme"; l.Blurb = "";
            l.Bg = C(l.Bg, "#17131A"); l.Panel = C(l.Panel, Hue.Hex(PanelFor(Hue.Parse(l.Bg, Colors.Black)))); l.Accent = C(l.Accent, "#FFB02E"); l.Accent2 = C(l.Accent2, ""); l.Text = C(l.Text, ""); l.Muted = C(l.Muted, "");
            if (Tops.All(t => t.Id != l.Top)) l.Top = "pit"; if (Drivers.All(t => t.Id != l.Driver)) l.Driver = "kart"; if (Bigs.All(t => t.Id != l.Big)) l.Big = "Pit"; l.Font = l.Font == "Desk" ? "Desk" : ""; l.Track ??= "sky";
        }
        public static Look Fresh() => new() { Id = "own-" + Guid.NewGuid().ToString("N")[..8], Name = "My theme", Bg = "#10262B", Panel = Hue.Hex(PanelFor(Hue.Parse("#10262B", Colors.Black))), Accent = "#FF9E7A" };
        public static string Code(Look l) { l = l.Copy(); l.Id = l.Blurb = ""; if (Tracks.All(t => t.Id != l.Track)) l.Track = "sky"; return "LBT1." + Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(l))); }
        public static Look FromCode(string code)
        {
            code = (code ?? "").Trim(); if (!code.StartsWith("LBT1.") || code.Length > 4000) return null;
            try { Look l = JsonSerializer.Deserialize<Look>(Encoding.UTF8.GetString(Convert.FromBase64String(code[5..]))); if (l == null) return null; l.Id = Fresh().Id; Tidy(l); if (Tracks.All(t => t.Id != l.Track)) l.Track = "sky"; return l; } catch { return null; }
        }

        public static FontFamily Letters(string id, bool big = false)
        {
            string name = id switch { "Pit" => "Lucado Pit", "Round" => "Streamify Big", "Poster" => "Streamify Poster", "Desk" => big ? "Lucado Narrow" : "Streamify Desk", "Dots" => "Streamify Dots", "Windows" => null, _ => "" };
            return name == null ? new FontFamily("Segoe UI Variable Display Semibold, Segoe UI Semibold, Segoe UI") : name == "" ? new FontFamily("Segoe UI Variable Text, Segoe UI") : new FontFamily(new Uri("pack://application:,,,/"), $"/LucadoBooster;component/Assets/#{name}, Segoe UI");
        }
        private static readonly Dictionary<string, ImageSource> Kept = new();
        public static ImageSource Pic(string at, int width)
        {
            if (string.IsNullOrEmpty(at)) return null; string key = width + at; if (Kept.TryGetValue(key, out var had)) return had;
            try { BitmapImage p = new(); p.BeginInit(); p.UriSource = new Uri(at); p.DecodePixelWidth = width; p.CacheOption = BitmapCacheOption.OnLoad; p.EndInit(); p.Freeze(); if (Kept.Count > 60) Kept.Clear(); return Kept[key] = p; } catch { return null; }
        }
        public const string Art = "pack://application:,,,/Assets/";
        public static ImageSource Track(string id, int width) => (Tracks.Any(t => t.Id == id) ? Pic($"{Art}track-{id}.jpg", width) : Pic(id, width)) ?? Pic(Art + "track-sky.jpg", width);
        public static ImageSource Driver(string id, int width) => id == "kart" ? Pic(Art + "pit.png", width) : Pic($"{Art}driver-{id}.png", width);
    }

    /// <summary>The top of the Pit board: how the PC is doing and the start button, drawn one of six ways.</summary>
    internal sealed class Hero : Border
    {
        private readonly Paint _p; private Brush Ink => _p["HeroInk"];
        private TextBlock Big(string s, double size) => new() { Text = s, FontSize = size, FontFamily = _p.Big, Foreground = Ink, TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.08, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
        private TextBlock Line(string s, double size = 15.5, bool bold = true) => new() { Text = s, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, FontFamily = _p.Font, Foreground = Ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };

        public Hero(Paint p, string top, string head, string line, UIElement below, string cover, List<Action> live, bool still = false)
        {
            _p = p; p.Top(top); CornerRadius = new CornerRadius(28); Background = p["Hero"]; ClipToBounds = true; TextBlock title = Big(head, top is "timing" ? 52 : 46); StackPanel words = new() { Margin = new Thickness(28, 26, 20, 26), VerticalAlignment = VerticalAlignment.Center, Children = { title, Line(line) } }; if (below != null) words.Children.Add(below);
            SizeChanged += (_, e) => { title.FontSize = e.NewSize.Width < 560 ? 36 : top is "timing" ? 52 : 46; title.LineHeight = title.FontSize * 1.08; if (top is "track" or "poster") Clip = new RectangleGeometry(new Rect(e.NewSize), 28, 28); };
            if (top == "track") words.Margin = new Thickness(24, 20, 24, 20); Grid g = new(); Child = g;
            switch (top)
            {
                case "pit": Side(g, words, new Image { Source = Looks.Driver(p.Look.Driver, 620), Stretch = Stretch.Uniform, MaxHeight = 290, Margin = new Thickness(0, 14, p.Look.Driver == "kart" ? 14 : 44, 0), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right }, 1.25, 1); break;
                case "track":
                    MinHeight = 300; g.Children.Add(new Border { Background = new ImageBrush(Looks.Track(p.Look.Track, still ? 700 : 1600)) { Stretch = Stretch.UniformToFill } });
                    g.Children.Add(new Border { Background = p["Panel"], CornerRadius = new CornerRadius(22), Margin = new Thickness(18), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Child = words }); break;
                case "dials":
                    WrapPanel dials = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 18, 20, 18) };
                    foreach ((string name, Func<double> v) in Numbers(still).Take(3)) { Dial d = new(name, v, p); dials.Children.Add(d); if (!still) live?.Add(d.InvalidateVisual); }
                    Side(g, words, dials, 1, 1.15, 860, true); break;
                case "timing":
                    StackPanel rows = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 22, 28, 22) };
                    foreach ((string name, Func<double> v) in Numbers(still))
                    {
                        TextBlock a = Big(name, 24), b = Big("", 24); Revs r = new() { Value = v, Paint = p, Height = 20, Margin = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center }; a.Width = 96; b.Width = 58; b.TextAlignment = TextAlignment.Right; void Set() { b.Text = $"{v():0}"; r.InvalidateVisual(); } Set(); if (!still) live?.Add(Set);
                        DockPanel d = new() { Margin = new Thickness(0, 7, 0, 7) }; DockPanel.SetDock(a, Dock.Left); DockPanel.SetDock(b, Dock.Right); d.Children.Add(a); d.Children.Add(b); d.Children.Add(r); rows.Children.Add(d);
                    }
                    Side(g, words, rows, 1.1, 1, 760, true); break;
                case "poster":
                    ImageSource art = Looks.Pic(cover, still ? 300 : 620); FrameworkElement side = art != null ? new Border { Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top }, MinHeight = 280 } : new Border { Background = p["Accent"], MinHeight = 280, Child = new Image { Source = Looks.Driver(p.Look.Driver, 620), Stretch = Stretch.Uniform, MaxHeight = 270, VerticalAlignment = VerticalAlignment.Bottom } };
                    Side(g, words, side, 1.6, 1); break;
                default: g.Children.Add(words); break;
            }
            foreach (Image i in Images(g)) RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
        }

        private static IEnumerable<Image> Images(DependencyObject o) { foreach (object c in LogicalTreeHelper.GetChildren(o)) { if (c is Image i) yield return i; if (c is DependencyObject d) foreach (Image x in Images(d)) yield return x; } }
        private static IEnumerable<(string, Func<double>)> Numbers(bool still) => still ? new (string, Func<double>)[] { ("CPU", () => 34), ("GPU", () => 88), ("RAM", () => 61), ("Disk", () => 12) } : new (string, Func<double>)[] { ("CPU", () => Live.Cpu), ("GPU", () => Live.Gpu), ("RAM", () => Live.Ram), ("Disk", () => Live.Disk) };

        /// <summary>The words with something next to them. In a narrow window it goes away, or below the words when it's worth keeping.</summary>
        private static void Side(Grid g, FrameworkElement words, FrameworkElement side, double a, double b, double under = 640, bool keep = false)
        {
            for (int i = 0; i < 2; i++) { g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i == 0 ? a : b, GridUnitType.Star) }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); } Grid.SetColumn(side, 1); g.Children.Add(words); g.Children.Add(side);
            g.SizeChanged += (_, e) =>
            {
                bool slim = e.NewSize.Width < under; if (!keep) side.Visibility = slim ? Visibility.Collapsed : Visibility.Visible; else { Grid.SetColumn(side, slim ? 0 : 1); Grid.SetRow(side, slim ? 1 : 0); side.Margin = new Thickness(slim ? 20 : 10, slim ? 0 : 20, 20, 20); }
                g.ColumnDefinitions[1].Width = slim ? new GridLength(0) : new GridLength(b, GridUnitType.Star);
            };
        }
    }

    /// <summary>A dial with a needle, like the one behind a steering wheel.</summary>
    internal sealed class Dial : FrameworkElement
    {
        private readonly string _name; private readonly Func<double> _v; private readonly Paint _p; private double _at = -1;
        public Dial(string name, Func<double> v, Paint p) { _name = name; _v = v; _p = p; Width = 176; Height = 176; Margin = new Thickness(5); }
        protected override void OnRender(DrawingContext dc)
        {
            double v = Math.Clamp(_v(), 0, 100); _at = _at < 0 ? v : v * 0.7 + _at * 0.3; Point c = new(88, 88); Brush ink = _p["HeroInk"], hot = new SolidColorBrush(Hue.Until(_p.Accent, Looks.Black, 4)); Point At(double part, double r) { double a = (135 + part * 270) * Math.PI / 180; return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)); }
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(24, 26, 31)), new Pen(new SolidColorBrush(Color.FromRgb(58, 62, 71)), 3), c, 84, 84); double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            FormattedText F(string s, double size, FontFamily f, Brush b, bool bold = false) => new(s, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(f, FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, b, dpi);
            for (int i = 0; i <= 20; i++) { bool big = i % 4 == 0; dc.DrawLine(new Pen(i >= 17 ? hot : ink, big ? 3 : 1.5), At(i / 20.0, big ? 66 : 70), At(i / 20.0, 76)); if (big) { var n = F($"{i * 5}", 11.5, _p.Font, i >= 17 ? hot : ink, true); Point q = At(i / 20.0, 54); dc.DrawText(n, new Point(q.X - n.Width / 2, q.Y - n.Height / 2)); } }
            var name = F(_name, 14, _p.Font, ink, true); dc.DrawText(name, new Point(c.X - name.Width / 2, 104)); var num = F($"{v:0}", 32, _p.Big, ink); dc.DrawText(num, new Point(c.X - num.Width / 2, 120));
            Pen needle = new(hot, 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; dc.DrawLine(needle, At(_at / 100, -14), At(_at / 100, 62)); dc.DrawEllipse(hot, null, c, 9, 9); dc.DrawEllipse(new SolidColorBrush(Looks.Black), null, c, 3.5, 3.5);
        }
    }

    // ----- the Themes page -----
    public partial class MainWindow
    {
        private Look _make; private string _makePick = "bg"; private bool _makeOpen;

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr w, int what, ref int v, int size);
        /// <summary>The window's own title bar takes the theme's colors, on the Windows versions that can.</summary>
        private void DressBar()
        {
            FontFamily = Looks.Now.Font; IntPtr h = new WindowInteropHelper(this).Handle; if (h == IntPtr.Zero) return; static int C(Color c) => c.R | c.G << 8 | c.B << 16;
            int dark = Looks.Now.Dark ? 1 : 0, bar = C(Looks.Now.Bg), ink = C(Looks.Now.Text); try { DwmSetWindowAttribute(h, 20, ref dark, 4); DwmSetWindowAttribute(h, 35, ref bar, 4); DwmSetWindowAttribute(h, 36, ref ink, 4); } catch { }
        }

        /// <summary>A small picture of the Pit board in a theme.</summary>
        private static FrameworkElement Mini(Look l, string top, double w, Color? game = null)
        {
            Paint p = new(l, game); TextBlock X(string s, double size, string b, FontFamily f) => new() { Text = s, FontSize = size, Foreground = p[b], FontFamily = f, VerticalAlignment = VerticalAlignment.Center };
            StackPanel nav = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 18) }; nav.Children.Add(new Border { Background = p["Text"], CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 8, 16, 8), Child = X("Garage", 19, "Bg", p.Big) }); foreach (string s in new[] { "Race day", "Workshop", "Test track" }) { var t = X(s, 19, "Muted", p.Big); t.Margin = new Thickness(24, 0, 0, 0); nav.Children.Add(t); }
            StackPanel lamps = new() { Orientation = Orientation.Horizontal }; for (int i = 0; i < 5; i++) lamps.Children.Add(new Ellipse { Width = 34, Height = 34, Margin = new Thickness(5), Fill = p[i < 3 ? "Bad" : "Track"] });
            StackPanel below = new() { Children = { new Border { Background = p["Bg"], CornerRadius = new CornerRadius(26), Padding = new Thickness(8, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 14), Child = lamps } } }; Hero hero = new(p, top, "Ready to race", "Nib checked everything over.", below, null, null, true) { Height = 300, Margin = new Thickness(0, 0, 0, 16) };
            below.Children.Add(new Border { Background = p["HeroInk"], CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 10, 18, 10), HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = "Start the race", FontSize = 16, FontWeight = FontWeights.SemiBold, FontFamily = p.Font, Foreground = p["Hero"] } });
            Border Box(string name, bool gears)
            {
                StackPanel s = new() { Children = { X(name, 21, "Text", p.Big) } }; if (gears) { StackPanel r = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) }; for (int i = 1; i < 6; i++) { var n = X($"{i}", 26, i == 4 ? "Ink" : "Text", p.Big); n.HorizontalAlignment = HorizontalAlignment.Center; r.Children.Add(new Border { Background = p[i == 4 ? "Accent" : "Panel2"], CornerRadius = new CornerRadius(14), Width = 62, Height = 62, Margin = new Thickness(0, 0, 9, 0), Child = n }); } s.Children.Add(r); }
                else foreach (double v in new[] { 34.0, 88 }) s.Children.Add(new Revs { Value = () => v, Paint = p, Margin = new Thickness(0, 12, 0, 0) }); return new Border { Background = p["Panel"], CornerRadius = new CornerRadius(20), Padding = new Thickness(20, 16, 20, 18), Child = s };
            }
            Grid two = new() { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = new GridLength(16) }, new ColumnDefinition() } }; Border a = Box("Gear", true), b = Box("Right now", false); Grid.SetColumn(b, 2); two.Children.Add(a); two.Children.Add(b);
            Border all = new() { Width = 900, Height = 530, Background = p["Bg"], Padding = new Thickness(24, 20, 24, 0), ClipToBounds = true, Child = new StackPanel { Children = { nav, hero, two } } }; double h = Math.Round(w * 530 / 900);
            return new Border { Width = w, Height = h, IsHitTestVisible = false, Clip = new RectangleGeometry(new Rect(0, 0, w, h), 10, 10), Child = new Viewbox { Stretch = Stretch.Fill, Child = all } };
        }

        private Border Pick(UIElement inside, bool on, string say, Action a)
        {
            Border b = new() { Child = inside, Background = Ui.B("Panel"), BorderBrush = Ui.B(on ? "Accent" : "Panel"), BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(20), Padding = new Thickness(9), Margin = new Thickness(0, 0, 12, 12), Cursor = System.Windows.Input.Cursors.Hand, Focusable = true, VerticalAlignment = VerticalAlignment.Top };
            System.Windows.Automation.AutomationProperties.SetName(b, say); b.MouseLeftButtonUp += (_, e) => { if (!e.Handled) a(); }; b.KeyDown += (s, e) => { if (e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space && e.OriginalSource == s) { e.Handled = true; a(); } }; return b;
        }

        private void LooksPage()
        {
            Head("Themes", "New colors and letters everywhere, and another top for your Pit board. Your boosts and settings stay as they are.");
            Add(Ui.Row(Ui.Btn("Make your own", () => { _make = Looks.Fresh(); _makeOpen = true; Render(); }, true), Ui.Btn("Surprise me", () => { var l = Looks.Built.Concat(Looks.Mine).Where(x => x.Id != Looks.Current.Id && !Looks.Locked(x)).ToList(); Looks.Use(l[Random.Shared.Next(l.Count)].Id); Toast($"{Looks.Current.Name} it is."); }), Ui.Btn("Paste a theme code", () => { string c = ""; try { c = Clipboard.GetText(); } catch { } var l = Looks.FromCode(c); if (l == null) { Toast("There's no theme code on your clipboard. Copy one that starts with LBT1 and press this again."); return; } Looks.Keep(l); Toast($"Added {l.Name}, and it's on."); })));
            var game = Ui.Switch("Take the accent color from my game", Looks.LastGame is { Cover.Length: > 0 } g ? $"From the cover of the game you're in, or the last one you played: {g.Name}." : "From the cover of the game you're in, or the last one you played. It works with Steam games.", Store.State.LookFromGame, Looks.FromGame); game.Margin = new Thickness(0, 12, 0, 16); Add(game);
            if (_makeOpen && _make != null) Add(Maker());

            WrapPanel Shelf(IEnumerable<Look> all)
            {
                WrapPanel w = new(); foreach (Look l in all)
                {
                    bool on = l.Id == Looks.Current.Id; TextBlock state = Ui.T(on ? "On now" : Looks.ForSupporters(l) ? "Supporter" : "", 12, on ? "Accent" : "Muted", FontWeights.Bold); state.VerticalAlignment = VerticalAlignment.Center; DockPanel head = new() { Margin = new Thickness(4, 10, 4, 0) }; DockPanel.SetDock(state, Dock.Right); head.Children.Add(state); head.Children.Add(Ui.T(l.Name, 15, "Text", FontWeights.SemiBold));
                    StackPanel s = new() { Width = 282, Children = { Mini(l, l.Top, 282), head } }; if (l.Blurb.Length > 0) { var t = Ui.Sub(l.Blurb); t.Margin = new Thickness(4, 1, 4, 4); t.Height = 36; s.Children.Add(t); }
                    if (Looks.Mine.Contains(l)) { Button D(string x, Action a) { var b = Ui.Btn(x, a, false, true); b.Click += (_, e) => e.Handled = true; return b; } s.Children.Add(Ui.Row(D("Change", () => { _make = l.Copy(); _makeOpen = true; Render(); Scroller.ScrollToTop(); }), D("Copy code", () => { try { Clipboard.SetText(Looks.Code(l)); Toast($"The code for {l.Name} is copied. Send it to a friend, and they paste it here."); } catch { Toast("Another program is using the clipboard. Try again."); } }), D("Delete", () => { Looks.Remove(l); Toast($"{l.Name} is gone."); }))); }
                    w.Children.Add(Pick(s, on, $"Use {l.Name}", () => { if (!Looks.Locked(l)) { Looks.Use(l.Id); return; } Toast(Account.SignedIn ? $"{l.Name} comes with a supporter pass. The same pass opens the extra themes on the site and in Streamify." : $"{l.Name} comes with a supporter pass. Have one? Sign in under Game Junkies."); }));
                }
                return w;
            }
            if (Looks.Mine.Count > 0) { Add(Ui.H2("Yours")); Add(Shelf(Looks.Mine)); Add(Ui.H2("From the garage")); }
            Add(Shelf(Looks.Built)); if (!Store.State.Pass) Add(Ui.Card(Ui.Stack(Ui.T("Four of these come with a supporter pass: Night race, Timing screen, Neon arcade and Bubblegum. One pass opens the extra themes here, in Streamify, in the phone apps and on the site.", 13.5), Ui.Row(Ui.Btn("See the pass", () => Open("https://steamvaluechecker.com/tip")), Account.SignedIn ? null : Ui.Btn("Sign in", () => Go("account")))))); var h = Ui.H2("Top of the Pit board"); h.Margin = new Thickness(0, 14, 0, 2); Add(h); var why = Ui.Sub("Put any top with the colors you have on. Changing themes goes back to the theme's own."); why.Margin = new Thickness(0, 0, 0, 10); Add(why);
            WrapPanel tops = new(); foreach ((string id, string name) in Looks.Tops) { bool on = id == Looks.Top; var n = Ui.T(on ? name + ", on now" : name, 13, "Text", FontWeights.SemiBold); n.Margin = new Thickness(4, 8, 4, 0); tops.Children.Add(Pick(new StackPanel { Width = 208, Children = { Mini(Looks.Current, id, 208), n } }, on, $"Use the {name} top", () => Looks.UseTop(id))); } Add(tops);
        }

        private UIElement Maker()
        {
            Look l = _make; Border look = new() { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left }; TextBox name = new() { Text = l.Name, MaxLength = 30, Tag = "Name", MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 220 }, hex = new() { MaxLength = 7, Width = 110 }; name.TextChanged += (_, _) => l.Name = name.Text;
            System.Windows.Automation.AutomationProperties.SetName(name, "Theme name"); System.Windows.Automation.AutomationProperties.SetName(hex, "Color code"); bool setting = false; Slider S(string say, double most) { Slider s = new() { Minimum = 0, Maximum = most, Width = 220, IsMoveToPointEnabled = true }; System.Windows.Automation.AutomationProperties.SetName(s, say); return s; } Slider hue = S("Color", 360), sat = S("Strength", 100), lit = S("Brightness", 100);
            System.Windows.Threading.DispatcherTimer soon = new() { Interval = TimeSpan.FromMilliseconds(90) }; soon.Tick += (_, _) => { soon.Stop(); look.Child = Mini(l, l.Top, 380); }; void Again() { soon.Stop(); soon.Start(); }
            string Get() => _makePick == "bg" ? l.Bg : _makePick == "panel" ? l.Panel : l.Accent; Border dot = new() { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Margin = new Thickness(0, 0, 10, 0) };
            void Fill() { setting = true; Color c = Hue.Parse(Get(), Colors.Gray); (double h, double s, double b) = Hue.Hsl(c); if (s > 0.02) hue.Value = h; sat.Value = s * 100; lit.Value = b * 100; hex.Text = Get(); dot.Background = new SolidColorBrush(c); setting = false; }
            void Put(string v) { if (_makePick == "bg") { bool own = l.Panel != Hue.Hex(Looks.PanelFor(Hue.Parse(l.Bg, Colors.Black))); l.Bg = v; if (!own) l.Panel = Hue.Hex(Looks.PanelFor(Hue.Parse(v, Colors.Black))); } else if (_makePick == "panel") l.Panel = v; else { l.Accent = v; l.Accent2 = ""; } l.Text = l.Muted = ""; Again(); }
            foreach (Slider s in new[] { hue, sat, lit }) s.ValueChanged += (_, _) => { if (setting) return; Color c = Hue.From(hue.Value % 360, sat.Value / 100, lit.Value / 100); Put(Hue.Hex(c)); hex.Text = Hue.Hex(c); dot.Background = new SolidColorBrush(c); };
            hex.LostFocus += (_, _) => { string v = "#" + hex.Text.Trim().TrimStart('#'); if (Regex.IsMatch(v, "^#[0-9a-fA-F]{6}$")) Put(v.ToUpperInvariant()); Fill(); }; hex.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) System.Windows.Input.Keyboard.ClearFocus(); };
            FrameworkElement Named(string s, UIElement e) { var t = Ui.Label(s); t.Margin = new Thickness(0, 12, 0, 6); return Ui.Stack(t, e); } FrameworkElement Slide(string s, Slider e) { var t = Ui.T(s, 13, "Muted"); t.Width = 84; t.VerticalAlignment = VerticalAlignment.Center; return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3), Children = { t, e } }; }
            var note = Ui.Sub(Looks.Tracks.All(t => t.Id != l.Track) ? Path.GetFileName(l.Track) : ""); void Own() { var d = new Microsoft.Win32.OpenFileDialog { Title = "Pick a picture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.webp;*.bmp" }; if (d.ShowDialog(this) != true) return; try { string dir = Path.Combine(Store.Dir, "themes"); Directory.CreateDirectory(dir); string to = Path.Combine(dir, $"{l.Id}-{Guid.NewGuid().ToString("N")[..6]}{Path.GetExtension(d.FileName)}"); File.Copy(d.FileName, to); if (Looks.Pic(to, 64) == null) { File.Delete(to); Toast("Lucado Booster can't open that picture."); return; } l.Track = to; note.Text = Path.GetFileName(d.FileName); Again(); } catch (Exception e) { App.Note(e); Toast("That picture couldn't be copied."); } }
            var colors = Ui.Stack(Named("Name", name), Named("Colors", Ui.Seg(new[] { ("bg", "Background"), ("panel", "Cards"), ("accent", "Accent") }, _makePick, v => { _makePick = v; Fill(); })), Slide("Color", hue), Slide("Strength", sat), Slide("Brightness", lit), new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = { dot, hex } });
            var rest = Ui.Stack(Named("Top of the Pit board", Ui.Seg(Looks.Tops, l.Top, v => { l.Top = v; Again(); })), Named("Driver", Ui.Seg(Looks.Drivers, l.Driver, v => { l.Driver = v; Again(); })), Named("Track", Ui.Seg(Looks.Tracks.Append(("own", "My own picture")), Looks.Tracks.Any(t => t.Id == l.Track) ? l.Track : "own", v => { if (v == "own") Own(); else { l.Track = v; note.Text = ""; Again(); } })), note, Named("Headlines", Ui.Seg(Looks.Bigs, l.Big, v => { l.Big = v; Again(); })), Named("Other letters", Ui.Seg(new[] { ("", "Windows"), ("Desk", "Narrow") }, l.Font, v => { l.Font = v; Again(); })));
            Fill(); look.Child = Mini(l, l.Top, 380); var left = Ui.Stack(look, colors); var pair = Pair(left, rest); rest.Margin = new Thickness(7, 0, 0, 0);
            return Ui.Card(Ui.Stack(Ui.H2(Looks.Mine.Any(m => m.Id == l.Id) ? "Change this theme" : "Make a theme"), pair, Ui.Sub("The text color picks itself, so you can always read it."), Ui.Row(Ui.Btn("Save and use it", () => { _makeOpen = false; Looks.Keep(l); Toast($"{l.Name} is on."); }, true), Ui.Btn("Cancel", () => { _makeOpen = false; Render(); }))));
        }
    }
}
