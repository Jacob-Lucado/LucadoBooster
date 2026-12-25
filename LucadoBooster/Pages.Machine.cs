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
        private List<Junk> _junk; private bool _junkBusy;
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
            Add(HealthCard());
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
            var head2 = new DockPanel(); var refresh = Btn("Measure sizes", () => { _junk = null; Render(); }, false, true); DockPanel.SetDock(refresh, Dock.Right);
            long bin = Cleaner.BinSize();
            if (bin > 0)
            {
                var empty = Btn($"Empty Recycle Bin ({Cleaner.Pretty(bin)})", () => { if (Confirm($"Delete everything in the Recycle Bin for good? That's {Cleaner.Pretty(bin)}, and it can't be undone.")) { Toast(Cleaner.EmptyBin() ? $"Recycle Bin emptied. {Cleaner.Pretty(bin)} is free again." : "Windows couldn't empty the Recycle Bin right now."); Render(); } }, false, true);
                empty.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(empty, Dock.Right); head2.Children.Add(refresh); head2.Children.Add(empty);
            }
            else head2.Children.Add(refresh);
            head2.Children.Add(T("Safe cleanup, always through the Recycle Bin", 14, "Text", FontWeights.Bold, new Thickness(0, 6, 0, 0)));
            Add(head2); Add(new Border { Height = 8 });
            if (_junk == null) // counting files takes a while on a full PC, so the page doesn't wait for it
            {
                Add(Card(Sub("Adding up what can be cleaned…")));
                if (!_junkBusy) { _junkBusy = true; Task.Run(Cleaner.Find).ContinueWith(t => Dispatcher.BeginInvoke(() => { _junkBusy = false; _junk = t.IsFaulted ? new() : t.Result; if (_page == "storage") Render(); })); }
            }
            foreach (var j in _junk ?? new())
            {
                var d = new DockPanel();
                var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                bool can = j.Bytes > 0 && (!j.Admin || Native.IsAdmin);
                if (can) acts.Children.Add(Btn("Clean", async () => { long f = await Task.Run(() => Cleaner.Clean(new[] { j })); Toast($"{j.Label}: moved {Cleaner.Pretty(f)} to the Recycle Bin. Files in use were left alone."); _junk = null; Render(); }, false, true));
                else if (j.Admin && !Native.IsAdmin && j.Bytes > 0) acts.Children.Add(T("Needs administrator", 12, "Warn", FontWeights.Bold, new Thickness(0, 4, 8, 0)));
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
            Task.Run(() => Storage.Drive(root, m => Dispatcher.BeginInvoke(() => { if (ct.IsCancellationRequested) return; _scanStatus = m; if (_page == "storage" && Page.Children.Count > 1 && Page.Children[1] is Border b && b.Child is StackPanel sp && sp.Children[0] is TextBlock tb) tb.Text = m; }), ct))
                .ContinueWith(t => Dispatcher.BeginInvoke(() => { if (ct.IsCancellationRequested) return; /* another scan took over */ if (t.IsFaulted) Toast("That drive couldn't be read."); else _scan = t.Result; _scanCts = null; _scanStatus = ""; if (_page == "storage") Render(); }));
        }

        private void RunFind(bool dupes)
        {
            _scanCts?.Cancel(); _scanCts = new CancellationTokenSource(); var ct = _scanCts.Token;
            _scanStatus = dupes ? "Looking for copies (this hashes big files, it can take a minute)…" : "Walking your folders…"; Render();
            Task.Run(() => { if (dupes) _dupes = Storage.Duplicates(null, ct); else _stale = Storage.Stale(null, ct); })
                .ContinueWith(_ => Dispatcher.BeginInvoke(() => { if (ct.IsCancellationRequested) return; _scanCts = null; _scanStatus = ""; if (_page == "storage") Render(); }));
        }

        private bool Confirm(string q) => MessageBox.Show(this, q, "Lucado Booster", MessageBoxButton.YesNo) == MessageBoxResult.Yes;

        // =============== Drivers ===============
        private bool _drvBusy, _drvReading;
        private string _drvStatus = "";
        private List<InstalledDriver> _drvInstalled;
        private readonly HashSet<string> _drvPicked = new();

        private void DriversPage()
        {
            Head("Drivers", "Driver updates from Windows Update, where NVIDIA, AMD, Intel, Realtek and device makers publish their signed drivers. Gaming drivers (graphics, audio, network, controllers and chipset) are listed first.");

            // graphics card
            if (_drvInstalled == null)
            {
                Add(Card(Sub("Reading which drivers are installed…")));
                if (!_drvReading) { _drvReading = true; Task.Run(Drivers.Installed).ContinueWith(t => Dispatcher.BeginInvoke(() => { _drvReading = false; _drvInstalled = t.IsFaulted ? new() : t.Result; if (_page == "drivers") Render(); })); }
                return;
            }
            var gpu = _drvInstalled.FirstOrDefault(d => d.Class == "DISPLAY" && !d.Device.Contains("Basic"));
            var (appName, appPath) = Drivers.VendorApp();
            var g = new DockPanel();
            var gAct = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (appPath != null) gAct.Children.Add(Btn($"Open {appName}", () => Open(appPath)));
            else if (Hw.GpuVendor is "NVIDIA" or "AMD" or "Intel") gAct.Children.Add(Btn(Hw.GpuVendor == "NVIDIA" ? "Get the NVIDIA App" : Hw.GpuVendor == "AMD" ? "Get AMD Software" : "Get Intel's driver assistant", () => Open(Drivers.VendorDownloadPage())));
            DockPanel.SetDock(gAct, Dock.Right); g.Children.Add(gAct);
            string ver = gpu == null ? "?" : Hw.GpuVendor == "NVIDIA" ? $"{Drivers.NvidiaVersion(gpu.Version)} ({gpu.Version})" : gpu.Version;
            int age = gpu?.AgeDays ?? -1;
            g.Children.Add(Stack(Label("Graphics driver"), T(Hw.Gpu, 16, "Text", FontWeights.Bold), Mono($"Version {ver}" + (gpu != null && gpu.Date != DateTime.MinValue ? $" · {gpu.Date:MMM d, yyyy}" : ""), 12, age > 120 ? "Warn" : "Muted"),
                Sub(age < 0 ? "" : gpu.Date.Year < 2010 ? "This is the plain driver that comes with Windows. Your graphics card's own driver is usually a lot faster in games." : age > 120 ? $"This driver is about {age / 30} months old. New ones usually bring fixes and speed for recent games." : age > 45 ? "A few weeks old. Game Ready and Adrenalin drivers come out every few weeks, so it's worth a check." : "Recent. Nice."),
                Hw.GpuVendor is "NVIDIA" or "AMD" ? Sub($"The very newest {(Hw.GpuVendor == "NVIDIA" ? "Game Ready" : "Adrenalin")} drivers reach {(appName ?? (Hw.GpuVendor == "NVIDIA" ? "the NVIDIA App" : "AMD Software"))} a few weeks before Windows Update, so check there too.") : null));
            Add(Card(g));

            // updates
            var head = new DockPanel();
            Button check = null;
            check = Btn(_drvBusy ? "Working…" : "Check for driver updates", async () =>
            {
                _drvBusy = true; _drvStatus = "Asking Windows Update. This can take up to a minute…"; Render();
                try { await Task.Run(() => Drivers.Check()); _drvStatus = ""; foreach (var d in Drivers.Available.Where(d => d.Gaming)) _drvPicked.Add(d.Title); }
                catch (Exception e) { _drvStatus = "Windows Update didn't answer: " + e.Message; }
                _drvBusy = false; Render();
            }, true);
            check.IsEnabled = !_drvBusy; check.VerticalAlignment = VerticalAlignment.Center; check.Margin = new Thickness(16, 0, 0, 0);
            DockPanel.SetDock(check, Dock.Right); head.Children.Add(check);
            head.Children.Add(Stack(H2("Updates"), Sub(Drivers.LastCheck == DateTime.MinValue ? "Not checked yet." : $"Last checked {Drivers.LastCheck:MMM d, h:mm tt}." + (Store.State.DriverAutoCheck ? " Checks again by itself every week." : ""))));
            var box = Stack(head);
            if (_drvStatus.Length > 0) box.Children.Add(T(_drvStatus, 13, "Accent", null, new Thickness(0, 8, 0, 0)));
            var avail = Drivers.Available;
            if (avail != null)
            {
                if (avail.Count == 0) box.Children.Add(T("✓ Every driver Windows Update knows about is installed.", 13.5, "Good", FontWeights.SemiBold, new Thickness(0, 10, 0, 0)));
                foreach (var d in avail)
                {
                    var r = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                    var cb = new CheckBox { Style = S("Switch"), IsChecked = _drvPicked.Contains(d.Title), VerticalAlignment = VerticalAlignment.Center };
                    cb.Click += (_, _) => { if (cb.IsChecked == true) _drvPicked.Add(d.Title); else _drvPicked.Remove(d.Title); };
                    DockPanel.SetDock(cb, Dock.Right); r.Children.Add(cb);
                    var title = new WrapPanel(); title.Children.Add(T(d.Title, 13.5, "Text", FontWeights.SemiBold)); title.Children.Add(Tag(Drivers.Friendly(d.Class), d.Gaming ? "Good" : "Muted"));
                    r.Children.Add(Stack(title, Mono($"{d.Maker}{(d.Date != DateTime.MinValue ? $" · {d.Date:MMM d, yyyy}" : "")}{(d.Bytes > 0 ? $" · {Hw.Size(d.Bytes)}" : "")}", 11, "Muted")));
                    box.Children.Add(r);
                }
                if (avail.Count > 0)
                {
                    Button install = null;
                    install = Btn("Install selected", async () =>
                    {
                        var picks = avail.Where(x => _drvPicked.Contains(x.Title)).ToList();
                        if (picks.Count == 0) { Toast("Pick at least one driver."); return; }
                        if (!Confirm($"Install {picks.Count} driver update{(picks.Count == 1 ? "" : "s")}? {(Store.State.DriverRestorePoint ? "A restore point is made first. " : "")}Your screen may go black for a moment while a graphics driver installs.")) return;
                        _drvBusy = true; Render();
                        string msg = await Task.Run(() => { try { return Drivers.Install(picks, m => Dispatcher.BeginInvoke(() => { _drvStatus = m; if (_page == "drivers") Render(); })); } catch (Exception e) { return "Windows Update couldn't install them: " + e.Message; } });
                        _drvBusy = false; _drvStatus = msg; _drvInstalled = null; Render();
                    }, true);
                    install.IsEnabled = !_drvBusy && Native.IsAdmin;
                    box.Children.Add(Row(install, Native.IsAdmin ? null : Btn("Restart as administrator to install", Elevation.Restart)));
                }
            }
            Add(Card(box));

            Add(Card(Stack(H2("Automatic"),
                Switch("Check every week", "Looks for driver updates in the background while you're not playing and lets you know from the tray.", Store.State.DriverAutoCheck, v => { Store.State.DriverAutoCheck = v; Store.Save(); }),
                Switch("Install gaming driver updates by themselves", Native.IsAdmin ? "Graphics, audio, network and controller updates go in while you're not playing." : "Needs Lucado Booster to start as administrator (Settings, Start as admin at sign-in).", Store.State.DriverAutoInstall, v => { Store.State.DriverAutoInstall = v; Store.Save(); }),
                Switch("Make a restore point before installing", "If a driver causes trouble, System Restore can roll it back.", Store.State.DriverRestorePoint, v => { Store.State.DriverRestorePoint = v; Store.Save(); }))));

            // what's installed
            var inst = Stack(H2("Your gaming drivers"));
            foreach (var d in _drvInstalled)
            {
                var r = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var v = Mono(d.Version + (d.Date != DateTime.MinValue ? $" · {d.Date:yyyy-MM-dd}" : ""), 11.5, d.AgeDays > 365 * 2 ? "Warn" : "Muted"); DockPanel.SetDock(v, Dock.Right); r.Children.Add(v);
                r.Children.Add(Stack(T(d.Device, 13), Mono(d.Maker + " · " + Drivers.Friendly(d.Class switch { "DISPLAY" => "Display", "MEDIA" => "Media", "NET" => "Net", "BLUETOOTH" => "Bluetooth", "XNACOMPOSITE" => "XnaComposite", _ => "HIDClass" }), 10.5, "Muted")));
                inst.Children.Add(r);
            }
            inst.Children.Add(Row(Btn("Open Windows Update's optional updates", () => Open("ms-settings:windowsupdate-optionalupdates"), false, true), Btn("Open Device Manager", () => Open("devmgmt.msc"), false, true)));
            Add(Card(inst));
        }

        // =============== Changes (journal) ===============
        private void JournalPage()
        {
            var all = Store.State.Journal;
            int live = all.Count(c => !c.Reverted);
            var top = new DockPanel();
            var undo = Btn("Revert everything", () =>
            {
                if (!Confirm($"Put back all {live} change(s)? Tweaks go back to how Windows had them before Lucado Booster changed them.")) return;
                int stuck = 0;
                // a change that couldn't be put back stays on the list with its old value, so it can be tried again
                foreach (var c in all.Where(c => !c.Reverted).Reverse().ToList()) { try { Tweaks.Undo(c); c.Reverted = true; } catch { stuck++; } }
                Store.Save(); Render();
                Toast(stuck == 0 ? "Everything is back the way it was." : $"{stuck} change(s) need administrator rights to put back. Restart as administrator and try again.");
            }, true);
            undo.IsEnabled = live > 0; undo.VerticalAlignment = VerticalAlignment.Center; undo.Margin = new Thickness(16, 0, 0, 0); DockPanel.SetDock(undo, Dock.Right); top.Children.Add(undo);
            top.Children.Add(Stack(Label("Every change, and the way back"), T(live == 0 ? "Nothing changed right now" : $"{live} change(s) in effect", 22, "Text", FontWeights.Bold),
                Sub("Lucado Booster writes down the old value before it changes anything and keeps it until you undo it. This list survives restarts and updates.")));
            Add(Card(top));
            if (all.Count == 0) { Add(Card(Sub("Nothing recorded. When Lucado Booster changes something, the value it replaced shows up here."))); return; }
            foreach (var c in Enumerable.Reverse(all).Take(150))
            {
                var d = new DockPanel();
                if (!c.Reverted && c.Kind is "reg" or "powerplan" or "cmd" or "fsutil" or "gpupref" or "service" or "planadd")
                {
                    var b = Btn("Revert", () => { try { Tweaks.Undo(c); c.Reverted = true; Store.Save(); Toast($"Reverted: {c.Label}"); } catch (Exception e) { Toast(e.Message); } Render(); }, false, true);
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
            Add(Row(Btn("Copy my PC's details", () => { Clipboard.SetText(PcReport()); Toast("Copied. Paste it into a forum post or a message."); })));
            Add(new Border { Height = 12 });
            Add(Cols(2,
                Card(Stack(Label("Processor"), KV("Model", Hw.Cpu), KV("Cores", Hw.Hybrid ? $"{Hw.PCores} performance + {Hw.ECores} efficiency" : $"{Hw.Physical} physical"), KV("Threads", Hw.Logical.ToString()), KV("Rated clock", $"{Live.MaxMhz:0} MHz"), KV("Timer now", $"{Native.CurrentTimerMs():0.00} ms")), new Thickness(0, 0, 12, 12)),
                Card(Stack(Label("Graphics and display"), KV("GPU", Hw.Gpu), KV("Vendor", Hw.GpuVendor), KV("Driver", Hw.GpuDriver), KV("Display", Hw.Display), KV("Fastest refresh", $"{Hw.RefreshMax} Hz")), new Thickness(0, 0, 0, 12)),
                Card(Stack(Label("Memory"), KV("Installed", Hw.Memory), KV("Sticks", Hw.MemorySticks > 0 ? Hw.MemorySticks.ToString() : "?"), KV("Speed", Hw.MemorySpeed > 0 ? $"{Hw.MemorySpeed} MT/s" : "?"), KV("In use now", $"{Live.RamUsedGb:0.0} of {Live.RamTotalGb:0.0} GB")), new Thickness(0, 0, 12, 12)),
                Card(Stack(Label("Windows"), KV("Version", Hw.Windows), KV("Rights", Native.IsAdmin ? "Administrator" : "Standard user"), KV("Power", SystemInformation.OnBattery ? $"Battery {SystemInformation.BatteryPercent}%" : Hw.HasBattery ? "Plugged in" : "Mains"), KV("Network", Net.Adapter())), new Thickness(0, 0, 0, 12))));
            Add(Card(Stack(Label("Drives"), Stack(DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => (UIElement)KV($"{d.Name} {d.VolumeLabel} ({d.DriveFormat})", $"{Hw.Size(d.AvailableFreeSpace)} free of {Hw.Size(d.TotalSize)}")).ToArray()))));
            Add(Row(Btn("Re-read the machine", () => { Hw.Read(); Render(); }), Btn("Open the data folder", () => Open(Store.Dir))));
        }

        // =============== Settings ===============
        private void SettingsPage()
        {
            var s = Store.State;
            Head("Settings", "");
            Add(Card(Stack(
                Switch("Start with Windows", "Sits quietly in the tray so autopilot is always on.", s.StartWithWindows, v => { s.StartWithWindows = v; WinStartup.Apply(v); Store.Save(); }),
                Switch("Update automatically", "Downloads new versions in the background and installs them when you're not playing.", s.AutoUpdate, v => { s.AutoUpdate = v; Store.Save(); }),
                Switch("Clean up once a week", "Clears the safe items on the Storage page while you're not playing.", s.AutoCleanWeekly, v => { s.AutoCleanWeekly = v; Store.Save(); }),
                Switch("Show free games", "Games you can claim and keep, on your Pit board. The list comes from Steam Value Checker.", s.ShowFree, v => { s.ShowFree = v; Store.Save(); }))));
            Add(Card(Stack(H2("Look"), Sub($"{Looks.Current.Name} is on. Pick another theme, mix them or make your own."), Row(Btn("Open Themes", () => Go("looks"), true)))));
            bool task = Elevation.HasLogonTask();
            Add(Card(Stack(H2("Administrator rights"),
                Sub(Native.IsAdmin ? "Running as administrator: every tweak is unlocked." : "Running as a standard user. Per-user tweaks work; machine-wide ones (power settings, scheduling, network) need administrator rights."),
                Row(Native.IsAdmin ? null : Btn("Restart as administrator", Elevation.Restart, true),
                    Native.IsAdmin ? Btn(task ? "Stop starting as admin at sign-in" : "Start as admin at sign-in", () => { string e = Elevation.SetLogonTask(!task); Toast(e ?? (task ? "Removed the sign-in task." : "Done: Lucado Booster starts with administrator rights when you sign in, without a prompt.")); Render(); }) : null),
                task ? Sub("A sign-in task starts Lucado Booster with administrator rights, so the autopilot can use every tweak.") : null)));
            Add(Card(Stack(H2("Back up your settings"), Sub("Your settings, game profiles, rules, overlay and crosshair in one file, for a new PC or a friend. Play history and undo points stay here."),
                Row(Btn("Save to a file", () => { var d = new Microsoft.Win32.SaveFileDialog { FileName = "Lucado Booster settings.json", Filter = "Settings|*.json" }; if (d.ShowDialog(this) == true) try { Store.Export(d.FileName); Toast("Saved."); } catch (Exception e) { Toast(e.Message); } }),
                    Btn("Load from a file", () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "Settings|*.json" }; if (d.ShowDialog(this) != true || !Confirm("Replace your settings with the ones in this file? Your play history stays.")) return; string e = Store.Import(d.FileName); Toast(e ?? "Settings loaded."); if (e == null) { Looks.Apply(); WinStartup.Apply(Store.State.StartWithWindows); Keep(); UpdateChrome(); } Render(); })))));
            var upd = Sub(Updater.LastMessage);
            Action<string> onStatus = m => Dispatcher.BeginInvoke(() => upd.Text = m);
            Updater.Status += onStatus; upd.Unloaded += (_, _) => Updater.Status -= onStatus;
            Add(Card(Stack(H2("About"), Sub($"Lucado Booster {Updater.CurrentText} · made by Jacob Lucado"), upd,
                Row(Btn("Check for updates", async () => await Updater.CheckNow()), Btn("Follow @twit_user69 on X", () => Open("https://x.com/intent/follow?screen_name=twit_user69")), Btn("steamvaluechecker.com", () => Open("https://steamvaluechecker.com"))))));
            Add(Sub("Keyboard: Ctrl+K opens every action in one list. Ctrl+1 to Ctrl+9 jump straight to a page."));
        }
    }
}
