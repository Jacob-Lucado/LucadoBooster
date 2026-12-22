using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static LucadoBooster.Ui;

namespace LucadoBooster
{
    /// <summary>A small card at the top of the screen. Clicks go through it and it never takes focus from a game.</summary>
    public sealed class Nudge : Window
    {
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetLong(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetLong(IntPtr h, int i, int v);
        private static Nudge _open;

        public static void Show(string title, string text)
        {
            _open?.Close();
            _open = new Nudge(title, text); _open.Show();
        }

        private Nudge(string title, string text)
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
            var s = Stack(T(title, 15, "Text", FontWeights.Bold), Sub(text)); s.MaxWidth = 380;
            Content = new Border { Background = B("Panel"), BorderBrush = B("Accent"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 13, 18, 14), Child = s };
            SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; SetLong(h, -20, GetLong(h, -20) | 0x20 | 0x80 | 0x08000000); };
            Loaded += (_, _) =>
            {
                Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - ActualWidth) / 2; Top = SystemParameters.WorkArea.Top + 24;
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
                t.Tick += (_, _) => { t.Stop(); var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(400)); a.Completed += (_, _) => Close(); BeginAnimation(OpacityProperty, a); };
                t.Start();
            };
            Closed += (_, _) => { if (_open == this) _open = null; };
        }
    }
}
