using LucadoBooster.Core;
using System;
using System.Linq;
using System.Threading;
using System.Windows;
using Forms = System.Windows.Forms;

namespace LucadoBooster
{
    public partial class App : Application
    {
        private static Mutex _single;
        private Forms.NotifyIcon _tray;
        private MainWindow _window;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            _single = new Mutex(true, "LucadoBooster.Single", out bool first);
            if (!first) { Shutdown(); return; } // one copy at a time; the tray icon brings it back

            Store.Load();
            WinStartup.Apply(Store.State.StartWithWindows);
            Autopilot.Start();

            _tray = new Forms.NotifyIcon { Text = "Lucado Booster", Visible = true, Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath) };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open Lucado Booster", null, (_, _) => ShowWindow());
            menu.Items.Add("Undo everything", null, (_, _) => Booster.UndoAll());
            menu.Items.Add("Quit", null, (_, _) => Quit());
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (_, _) => ShowWindow();
            Autopilot.Changed += () => Dispatcher.BeginInvoke(() =>
            {
                if (Autopilot.Current != null) _tray.ShowBalloonTip(3000, "Boosted", $"{Autopilot.Current.Name}: {string.Join(", ", Autopilot.CurrentApplied)}", Forms.ToolTipIcon.None);
            });

            bool tray = e.Args.Contains("--tray") || Store.State.StartMinimized && e.Args.Contains("--tray");
            if (!tray) ShowWindow();
        }

        public void ShowWindow()
        {
            if (_window == null) { _window = new MainWindow(); _window.Closed += (_, _) => _window = null; }
            _window.Show();
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _window.Activate();
        }

        public void Quit()
        {
            Autopilot.Stop();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            Shutdown();
        }
    }
}
