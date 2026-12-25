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
        private System.Threading.Timer _live;

        public static string LogFile => System.IO.Path.Combine(Store.Dir, "problems.log");
        /// <summary>Writes a problem down so it can be looked at later. The log starts over once it passes half a megabyte.</summary>
        public static void Note(Exception e)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Store.Dir);
                if (System.IO.File.Exists(LogFile) && new System.IO.FileInfo(LogFile).Length > 512 * 1024) System.IO.File.Delete(LogFile);
                HelpDesk.Note($"Problem: {e.GetType().Name}: {e.Message}"); System.IO.File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} v{Updater.CurrentText}\n{e}\n\n");
            }
            catch { }
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            // a mistake in one button shouldn't close the app in the middle of someone's game
            DispatcherUnhandledException += (_, x) => { Note(x.Exception); x.Handled = _window != null; };
            AppDomain.CurrentDomain.UnhandledException += (_, x) => { if (x.ExceptionObject is Exception ex) { Note(ex); if (x.IsTerminating) HelpDesk.Crashed(ex); } };
            // after an update, the old copy may still be closing: give it a moment before claiming the single-copy lock
            int wi = Array.IndexOf(e.Args, "--wait");
            if (wi >= 0 && wi + 1 < e.Args.Length && int.TryParse(e.Args[wi + 1], out int oldPid))
                try { System.Diagnostics.Process.GetProcessById(oldPid).WaitForExit(15000); } catch { /* already gone */ }
            _single = new Mutex(true, "LucadoBooster.Single", out bool first);
            // one copy at a time: opening it again brings the running one to the front
            var wake = new EventWaitHandle(false, EventResetMode.AutoReset, "LucadoBooster.Show");
            if (!first) { if (!e.Args.Contains("--tray")) wake.Set(); Shutdown(); return; }
            new Thread(() => { while (true) { wake.WaitOne(); Dispatcher.BeginInvoke(ShowWindow); } }) { IsBackground = true }.Start();

            Store.Load(); Looks.Apply(); Account.PassChanged += () => Dispatcher.BeginInvoke(Looks.Apply);
            if (e.Args.Contains("--shots") || e.Args.Contains("--sizes") || e.Args.Contains("--use")) Store.State.AutoUpdate = false; // the test copy would replace itself halfway through
            Hw.Read();
            Live.Start();
            // live numbers run all the time (not only while the window is open), since the session race recorder reads them
            _live = new System.Threading.Timer(_ => { try { Live.Sample(); } catch { } }, null, 0, 1000);
            WinStartup.Apply(Store.State.StartWithWindows);
            Autopilot.Start();
            Updater.Start();
            Balancer.Start();
            Overlays.Start();
            PlayTime.Start();
            PlayTime.Nudge += (title, text) => Dispatcher.BeginInvoke(() => LucadoBooster.Nudge.Show(title, text));
            HelpDesk.Note($"Opened Lucado Booster {Updater.CurrentText}");
            HelpDesk.Answered += what => Dispatcher.BeginInvoke(() => _tray?.ShowBalloonTip(5000, "Support answered you", $"{what}. Open Lucado Booster, Help to read it.", Forms.ToolTipIcon.None));
            HelpDesk.Start();
            Account.Remind += (title, text) => Dispatcher.BeginInvoke(() => LucadoBooster.Nudge.Show(title, text));
            Account.Start(); NowFile.Start();

            _tray = new Forms.NotifyIcon { Text = "Lucado Booster", Visible = true, Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath) };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open Lucado Booster", null, (_, _) => ShowWindow());
            menu.Items.Add("Undo everything", null, (_, _) => Booster.UndoAll());
            menu.Items.Add("Quit", null, (_, _) => Quit());
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (_, _) => ShowWindow();
            Autopilot.DriversFound += n => Dispatcher.BeginInvoke(() => _tray?.ShowBalloonTip(5000, "Driver updates", $"{n} gaming driver update{(n == 1 ? "" : "s")} available. Open Lucado Booster, Drivers to install.", Forms.ToolTipIcon.None));
            Autopilot.Changed += () => Dispatcher.BeginInvoke(() =>
            {
                if (Autopilot.Current != null) _tray.ShowBalloonTip(3000, "Boosted", $"{Autopilot.Current.Name}: {string.Join(", ", Autopilot.CurrentApplied)}", Forms.ToolTipIcon.None);
            });

            if (e.Args.Contains("--updated")) _tray.ShowBalloonTip(4000, "Lucado Booster updated", $"You're on version {Updater.CurrentText}.", Forms.ToolTipIcon.None);

            bool tray = e.Args.Contains("--tray") || Store.State.StartMinimized && e.Args.Contains("--tray");
            if (!tray) { ShowWindow(); string crash = HelpDesk.TakeCrash(); if (crash.Length > 0) _window.ReportCrash(crash); }

            int shots = Array.IndexOf(e.Args, "--shots"); // for testing: a picture of every page, then quit
            if (shots >= 0 && shots + 1 < e.Args.Length) _ = _window.Shots(e.Args[shots + 1], Quit);
            int use = Array.IndexOf(e.Args, "--use"); // for testing: every button on every page
            if (use >= 0 && use + 1 < e.Args.Length) _ = _window.UseAll(e.Args[use + 1], Quit);
            int sizes = Array.IndexOf(e.Args, "--sizes");
            if (sizes >= 0 && sizes + 1 < e.Args.Length) _ = _window.Sizes(e.Args[sizes + 1], Quit);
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
            _window?.KeepSpot();
            Overlays.Stop();
            Autopilot.Stop();
            Balancer.Stop();
            Frames.Close();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            Shutdown();
        }
    }
}
