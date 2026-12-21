using LucadoBooster.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static LucadoBooster.Ui;

namespace LucadoBooster
{
    public partial class MainWindow
    {
        // =============== Storage ===============
        private List<Junk> _junk;
        private Storage.Scan _scan;
        private List<List<(string path, long bytes)>> _dupes;
        private List<(string path, long bytes, DateTime touched)> _stale;
        private CancellationTokenSource _scanCts;
        private string _scanStatus = "";

        private void StoragePage()
        {
            // drives
            var drives = new WrapPanel();
            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable))
            {
                double used = 1 - d.AvailableFreeSpace / (double)d.TotalSize;
                var head = new DockPanel(); var free = Mono($"{Hw.Size(d.AvailableFreeSpace)} free", 12, used > 0.9 ? "Bad" : "Good"); DockPanel.SetDock(free, Dock.Right); head.Children.Add(free);
                var nm = new StackPanel { Orientation = Orientation.Horizontal }; nm.Children.Add(T(d.Name, 18, "Text", FontWeights.Bold)); nm.Children.Add(Tag(d.DriveType.ToString(), "Muted")); head.Children.Add(nm);
                string games = Autopilot.Library.Count(g => g.Folder.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase)) is int n && n > 0 ? $" · {n} games" : "";
                var c = Card(Stack(head, Mono($"{(string.IsNullOrEmpty(d.VolumeLabel) ? "Local disk" : d.VolumeLabel)} · {Hw.Size(d.TotalSize - d.AvailableFreeSpace)} of {Hw.Size(d.TotalSize)}{games}", 11, "Muted"),
                    Bar(used, 0, used > 0.9 ? "Bad" : "Brand"), Row(Btn("Scan this drive", () => StartScan(d.RootDirectory.FullName), false, true), Btn("Open", () => Open(d.RootDirectory.FullName), false, true))), new Thickness(0, 0, 12, 12), 14);
                c.Width = 330; drives.Children.Add(c);
            }
            Add(drives);
            if (_scanStatus.Length > 0) Add(Card(Stack(Sub(_scanStatus), _scanCts != null ? Row(Btn("Stop", () => _scanCts?.Cancel(), false, true)) : null)));

            if (_scan != null)
            {
                var folders = Stack(H2($"{_scan.Root}  ·  {Hw.Size(_scan.Total)} in {_scan.Count:N0} files"), Label("Biggest folders"));
                long top = _scan.Folders.FirstOrDefault().bytes;
                foreach (var (p, b) in _scan.Folders.Take(15))
                {
                    var r = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                    var v = Mono(Hw.Size(b), 12, "Accent"); v.Width = 80; v.TextAlignment = TextAlignment.Right; DockPanel.SetDock(v, Dock.Right); r.Children.Add(v);
                    var o = Btn("Open", () => Open(p), false, true); DockPanel.SetDock(o, Dock.Right); r.Children.Add(o);
                    var name = T(p, 12.5); name.Width = 380; name.TextTrimming = TextTrimming.CharacterEllipsis; name.TextWrapping = TextWrapping.NoWrap; DockPanel.SetDock(name, Dock.Left); r.Children.Add(name);
                    r.Children.Add(Bar(b / (double)Math.Max(1, top)));
                    folders.Children.Add(r);
                }
                var files = Stack(Label("Biggest files"));
                foreach (var (p, b) in _scan.Files.Take(15))
                {
                    var r = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                    var del = Btn("Recycle", () => { if (Confirm($"Move {Path.GetFileName(p)} ({Hw.Size(b)}) to the Recycle Bin?")) { Toast(Cleaner.RecycleOne(p) ? "Moved to the Recycle Bin. Restore it from there if that was wrong." : "It's in use or protected, so it was left alone."); _scan.Files.RemoveAll(x => x.path == p); Render(); } }, false, true);
                    DockPanel.SetDock(del, Dock.Right); r.Children.Add(del);
                    var v = Mono(Hw.Size(b), 12, "Accent"); v.Width = 80; DockPanel.SetDock(v, Dock.Right); r.Children.Add(v);
                    var name = T(p, 12.5); name.TextTrimming = TextTrimming.CharacterEllipsis; name.TextWrapping = TextWrapping.NoWrap; r.Children.Add(name);
                    files.Children.Add(r);
                }
                var types = Stack(Label("What takes the space"), Wrap(_scan.Types.Select(t => (UIElement)Chip($"{t.ext} · {Hw.Size(t.bytes)} · {t.count:N0}")).ToArray()));
                Add(Card(Stack(folders, new Border { Height = 12 }, files, new Border { Height = 12 }, types)));
            }
            else Add(Card(Stack(H2("Pick a drive and scan it"), Sub("The scan only reads. It lists the biggest folders, the biggest files and which file types take the space, so cleaning is a decision instead of a guess."))));

            // safe cleanup
            var head2 = new DockPanel(); var refresh = Btn("Measure sizes", () => { _junk = Cleaner.Find(); Render(); }, false, true); DockPanel.SetDock(refresh, Dock.Right); head2.Children.Add(refresh);
            head2.Children.Add(T("SAFE CLEANUP  ·  RECYCLE BIN, ALWAYS", 11.5, "Muted", FontWeights.Bold, new Thickness(0, 6, 0, 0)));
            Add(head2); Add(new Border { Height = 8 });
            _junk ??= Cleaner.Find();
            foreach (var j in _junk)
            {
                var d = new DockPanel();
                var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                bool can = j.Bytes > 0 && (!j.Admin || Native.IsAdmin);
                if (can) acts.Children.Add(Btn("Clean", async () => { long f = await Task.Run(() => Cleaner.Clean(new[] { j })); Toast($"{j.Label}: moved {Cleaner.Pretty(f)} to the Recycle Bin. Files in use were left alone."); _junk = null; Render(); }, false, true));
                else if (j.Admin && !Native.IsAdmin && j.Bytes > 0) acts.Children.Add(T("ADMIN", 11, "Warn", FontWeights.Bold, new Thickness(0, 4, 8, 0)));
                acts.Children.Add(Btn("Show", () => Open(j.Path), false, true));
                DockPanel.SetDock(acts, Dock.Right); d.Children.Add(acts);
                var title = new WrapPanel(); title.Children.Add(T(j.Label, 14, "Text", FontWeights.SemiBold)); title.Children.Add(Tag(Cleaner.Pretty(j.Bytes), j.Bytes > 500L << 20 ? "Warn" : "Muted"));
                d.Children.Add(Stack(title, Sub(j.Why), Mono(j.Path, 10.5, "Muted")));
                Add(Card(d, new Thickness(0, 0, 0, 6), 12));
            }

            // duplicates and stale
            var finds = Stack(H2("Find space in your own folders"), Sub("Looks through your user folders (Documents, Downloads, Videos, Desktop and so on) for big copies and big files nobody has touched in a year."),
                Row(Btn("Find copies over 50 MB", () => RunFind(true), false, true), Btn("Find untouched files over 100 MB", () => RunFind(false), false, true)));
            if (_dupes != null)
            {
                finds.Children.Add(Label($"Duplicates · {_dupes.Count} sets · {Hw.Size(_dupes.Sum(g => g[0].bytes * (g.Count - 1)))} to win back"));
                foreach (var g in _dupes.Take(20))
                {
                    var st = Stack(T($"{Path.GetFileName(g[0].path)} · {Hw.Size(g[0].bytes)} × {g.Count}", 13, "Text", FontWeights.SemiBold));
                    foreach (var (p, b) in g.Skip(1)) { var r = new DockPanel(); var x = Btn("Recycle this copy", () => { if (Cleaner.RecycleOne(p)) { g.RemoveAll(y => y.path == p); Toast("Copy moved to the Recycle Bin."); Render(); } }, false, true); DockPanel.SetDock(x, Dock.Right); r.Children.Add(x); r.Children.Add(Mono(p, 11, "Muted")); st.Children.Add(r); }
                    st.Children.Insert(1, Mono("keeping " + g[0].path, 11, "Good"));
                    finds.Children.Add(Card(st, new Thickness(0, 6, 0, 0), 10));
                }
            }
            if (_stale != null)
            {
                finds.Children.Add(Label($"Untouched for a year · {_stale.Count} files · {Hw.Size(_stale.Sum(x => x.bytes))}"));
                foreach (var (p, b, t) in _stale.Take(30))
                {
                    var r = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                    var x = Btn("Recycle", () => { if (Cleaner.RecycleOne(p)) { _stale.RemoveAll(y => y.path == p); Render(); } }, false, true); DockPanel.SetDock(x, Dock.Right); r.Children.Add(x);
                    var v = Mono($"{Hw.Size(b)} · {t:MMM yyyy}", 11.5, "Accent"); v.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(v, Dock.Right); r.Children.Add(v);
                    r.Children.Add(Mono(p, 11, "Text"));
                    finds.Children.Add(r);
                }
            }
            Add(Card(finds, new Thickness(0, 10, 0, 14)));
            Add(Sub("Everything here goes to the Recycle Bin through Windows itself. Lucado Booster never formats a drive, never deletes a system file, and skips anything that's in use."));
        }

        private void StartScan(string root)
        {
            _scanCts?.Cancel(); _scanCts = new CancellationTokenSource(); var ct = _scanCts.Token;
            _scanStatus = $"Reading {root}…"; Render();
            Task.Run(() => Storage.Drive(root, m => Dispatcher.BeginInvoke(() => { _scanStatus = m; if (_page == "storage" && Page.Children.Count > 1 && Page.Children[1] is Border b && b.Child is StackPanel sp && sp.Children[0] is TextBlock tb) tb.Text = m; }), ct))
                .ContinueWith(t => Dispatcher.BeginInvoke(() => { _scan = t.Result; _scanCts = null; _scanStatus = ""; if (_page == "storage") Render(); }));
        }

        private void RunFind(bool dupes)
        {
            _scanCts?.Cancel(); _scanCts = new CancellationTokenSource(); var ct = _scanCts.Token;
            _scanStatus = dupes ? "Looking for copies (this hashes big files, it can take a minute)…" : "Walking your folders…"; Render();
            Task.Run(() => { if (dupes) _dupes = Storage.Duplicates(null, ct); else _stale = Storage.Stale(null, ct); })
                .ContinueWith(_ => Dispatcher.BeginInvoke(() => { _scanCts = null; _scanStatus = ""; if (_page == "storage") Render(); }));
        }

        private bool Confirm(string q) => MessageBox.Show(this, q, "Lucado Booster", MessageBoxButton.YesNo) == MessageBoxResult.Yes;

        // =============== Changes (journal) ===============
        private void JournalPage()
        {
            var all = Store.State.Journal;
            int live = all.Count(c => !c.Reverted);
            var top = new DockPanel();
            var undo = Btn("Revert everything", () =>
            {
                if (!Confirm($"Put back all {live} change(s)? Tweaks go back to how Windows had them before Lucado Booster changed them.")) return;
                foreach (var c in all.Where(c => !c.Reverted).Reverse().ToList()) { try { Tweaks.Undo(c); } catch { } c.Reverted = true; }
                Booster.UndoAll(); Store.Save(); Toast("Everything is back the way it was."); Render();
            }, true);
            undo.IsEnabled = live > 0; DockPanel.SetDock(undo, Dock.Right); top.Children.Add(undo);
            top.Children.Add(Stack(Label("Every change, and the way back"), T(live == 0 ? "Nothing changed right now" : $"{live} change(s) in effect", 22, "Text", FontWeights.Bold),
                Sub("Lucado Booster writes down the old value before it changes anything and keeps it until you undo it. This list survives restarts and updates.")));
            Add(Card(top));
            if (all.Count == 0) { Add(Card(Sub("Nothing recorded. When Lucado Booster changes something, the value it replaced shows up here."))); return; }
            foreach (var c in Enumerable.Reverse(all).Take(150))
            {
                var d = new DockPanel();
                if (!c.Reverted && c.Kind is "reg" or "powerplan" or "cmd" or "fsutil" or "gpupref")
                {
                    var b = Btn("Revert", () => { try { if (c.Kind == "gpupref") Booster.UndoAll(); else Tweaks.Undo(c); c.Reverted = true; Store.Save(); Toast($"Reverted: {c.Label}"); } catch (Exception e) { Toast(e.Message); } Render(); }, false, true);
                    DockPanel.SetDock(b, Dock.Right); b.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(b);
                }
                var title = new WrapPanel(); title.Children.Add(T(c.Label, 13.5, c.Reverted ? "Muted" : "Text", FontWeights.SemiBold)); title.Children.Add(Tag(c.Reverted ? "reverted" : "in effect", c.Reverted ? "Muted" : "Good"));
                if (string.IsNullOrEmpty(c.Group)) title.Children.Add(Tag("game session", "Purple"));
                d.Children.Add(Stack(title, Mono($"{c.At:MMM d, h:mm tt} · {c.Target}" + (string.IsNullOrEmpty(c.Before) ? "" : $" · was {c.Before}"), 10.5, "Muted")));
                Add(Card(d, new Thickness(0, 0, 0, 6), 11));
            }
        }

        // =============== System ===============
        private void SystemPage()
        {
            Head("System", "What this PC is made of, read from Windows. Nothing here is changed.");
            Add(Cols(2,
                Card(Stack(Label("Processor"), KV("Model", Hw.Cpu), KV("Cores", Hw.Hybrid ? $"{Hw.PCores} performance + {Hw.ECores} efficiency" : $"{Hw.Physical} physical"), KV("Threads", Hw.Logical.ToString()), KV("Rated clock", $"{Live.MaxMhz:0} MHz"), KV("Timer now", $"{Native.CurrentTimerMs():0.00} ms")), new Thickness(0, 0, 12, 12)),
                Card(Stack(Label("Graphics and display"), KV("GPU", Hw.Gpu), KV("Vendor", Hw.GpuVendor), KV("Driver", Hw.GpuDriver), KV("Display", Hw.Display), KV("Fastest refresh", $"{Hw.RefreshMax} Hz")), new Thickness(0, 0, 0, 12)),
                Card(Stack(Label("Memory"), KV("Installed", Hw.Memory), KV("Sticks", Hw.MemorySticks > 0 ? Hw.MemorySticks.ToString() : "?"), KV("Speed", Hw.MemorySpeed > 0 ? $"{Hw.MemorySpeed} MT/s" : "?"), KV("In use now", $"{Live.RamUsedGb:0.0} of {Live.RamTotalGb:0.0} GB")), new Thickness(0, 0, 12, 12)),
                Card(Stack(Label("Windows"), KV("Version", Hw.Windows), KV("Rights", Native.IsAdmin ? "Administrator" : "Standard user"), KV("Power", SystemInformation.OnBattery ? $"Battery {SystemInformation.BatteryPercent}%" : Hw.HasBattery ? "Plugged in" : "Mains"), KV("Network", Net.Adapter())), new Thickness(0, 0, 0, 12))));
            Add(Card(Stack(Label("Drives"), Stack(DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => (UIElement)KV($"{d.Name} {d.VolumeLabel} ({d.DriveFormat})", $"{Hw.Size(d.AvailableFreeSpace)} free of {Hw.Size(d.TotalSize)}")).ToArray()))));
            Add(Row(Btn("Re-read the machine", () => { Hw.Read(); Render(); }), Btn("Copy a report", () => { Clipboard.SetText(Report()); Toast("System report copied. Paste it wherever you need it."); }), Btn("Open the data folder", () => Open(Store.Dir))));
        }

        private static string Report() => string.Join(Environment.NewLine, new[]
        {
            $"Lucado Booster {Updater.CurrentText} system report ({DateTime.Now:yyyy-MM-dd HH:mm})", $"CPU: {Hw.Cpu} ({(Hw.Hybrid ? $"{Hw.PCores}P+{Hw.ECores}E" : $"{Hw.Physical}C")}/{Hw.Logical}T)", $"GPU: {Hw.Gpu} driver {Hw.GpuDriver}",
            $"Memory: {Hw.Memory}", $"Display: {Hw.Display}", $"Windows: {Hw.Windows}", $"System disk: {Hw.SystemDisk}",
            $"Tweaks on: {string.Join(", ", Tweaks.All.Where(t => t.Fits() && t.Applied).Select(t => t.Name))}"
        });

        // =============== Settings ===============
        private void SettingsPage()
        {
            var s = Store.State;
            Head("Settings", "");
            Add(Card(Stack(
                Switch("Start with Windows", "Sits quietly in the tray so autopilot is always on.", s.StartWithWindows, v => { s.StartWithWindows = v; WinStartup.Apply(v); Store.Save(); }),
                Switch("Update automatically", "Downloads new versions in the background and installs them when you're not playing.", s.AutoUpdate, v => { s.AutoUpdate = v; Store.Save(); }),
                Switch("Clean up once a week", "Clears the safe items on the Storage page while you're not playing.", s.AutoCleanWeekly, v => { s.AutoCleanWeekly = v; Store.Save(); }))));
            bool task = Elevation.HasLogonTask();
            Add(Card(Stack(H2("Administrator rights"),
                Sub(Native.IsAdmin ? "Running as administrator: every tweak is unlocked." : "Running as a standard user. Per-user tweaks work; machine-wide ones (power settings, scheduling, network) need administrator rights."),
                Row(Native.IsAdmin ? null : Btn("Restart as administrator", Elevation.Restart, true),
                    Native.IsAdmin ? Btn(task ? "Stop starting as admin at sign-in" : "Start as admin at sign-in", () => { string e = Elevation.SetLogonTask(!task); Toast(e ?? (task ? "Removed the sign-in task." : "Done: Lucado Booster starts with administrator rights when you sign in, without a prompt.")); Render(); }) : null),
                task ? Sub("A sign-in task starts Lucado Booster with administrator rights, so the autopilot can use every tweak.") : null)));
            var upd = Sub(Updater.LastMessage);
            Action<string> onStatus = m => Dispatcher.BeginInvoke(() => upd.Text = m);
            Updater.Status += onStatus; upd.Unloaded += (_, _) => Updater.Status -= onStatus;
            Add(Card(Stack(H2("About"), Sub($"Lucado Booster {Updater.CurrentText} · made by Jacob Lucado"), upd,
                Row(Btn("Check for updates", async () => await Updater.CheckNow()), Btn("Follow @twit_user69 on X", () => Open("https://x.com/intent/follow?screen_name=twit_user69")), Btn("steamvaluechecker.com", () => Open("https://steamvaluechecker.com"))))));
            Add(Sub("Keyboard: Ctrl+K opens every action in one list. Ctrl+1 to Ctrl+9 jump straight to a page."));
        }
    }
}
