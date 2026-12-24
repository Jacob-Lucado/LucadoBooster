using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace LucadoBooster.Mac
{
    /// <summary>The app's look, in one place: the same pit garage colors as the Windows app.</summary>
    internal static class Ui
    {
        public static readonly IBrush Bg = Brush("#17131A"), Panel = Brush("#211B25"), Line = Brush("#3D3343"), Track = Brush("#2F2735"),
            Text = Brush("#FFF4E6"), Muted = Brush("#B9AAB6"), Accent = Brush("#FFB02E"), Good = Brush("#4CD7A0"), Warn = Brush("#FFCF5C"),
            Bad = Brush("#FF5C6C"), Purple = Brush("#5BC8F5"), Ink = Brush("#2A1206");

        public static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

        public static TextBlock H1(string t) => new() { Text = t, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = Text, Margin = new Thickness(0, 0, 0, 4) };
        public static TextBlock H2(string t) => new() { Text = t, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Text, Margin = new Thickness(0, 0, 0, 6) };
        public static TextBlock P(string t, IBrush color = null, double size = 13) => new() { Text = t, FontSize = size, Foreground = color ?? Muted, TextWrapping = TextWrapping.Wrap };

        public static Border Card(Control child, double pad = 18) => new()
        {
            Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(20),
            Padding = new Thickness(pad), Margin = new Thickness(0, 0, 0, 14), Child = child
        };

        public static Button Btn(string t, bool primary = false)
        {
            var b = new Button
            {
                Content = t, Padding = new Thickness(14, 7), CornerRadius = new CornerRadius(14), FontWeight = FontWeight.SemiBold,
                Background = primary ? Accent : Track, Foreground = primary ? Ink : Text, BorderBrush = Line, BorderThickness = new Thickness(primary ? 0 : 1)
            };
            return b;
        }

        public static StackPanel Row(params Control[] kids)
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            foreach (var k in kids) s.Children.Add(k);
            return s;
        }

        public static StackPanel Stack(double spacing, params Control[] kids)
        {
            var s = new StackPanel { Spacing = spacing };
            foreach (var k in kids) s.Children.Add(k);
            return s;
        }

        public static Border Pill(string t, IBrush color) => new()
        {
            Background = Track, CornerRadius = new CornerRadius(99), Padding = new Thickness(10, 3),
            Child = new TextBlock { Text = t, Foreground = color, FontSize = 12, FontWeight = FontWeight.SemiBold }
        };

        public static string Time(int ms) => ms <= 0 ? "0:00" : $"{ms / 60000}:{ms / 1000 % 60:00}";
    }
}
