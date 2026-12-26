using LucadoBooster.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static LucadoBooster.Ui;

namespace LucadoBooster
{
    public partial class MainWindow
    {
        /// <summary>A slider with its name and value above it.</summary>
        private static FrameworkElement Slide(string name, double min, double max, double value, double step, Func<double, string> show, Action<double> set)
        {
            var val = Mono(show(value), 12, "Accent");
            var top = new DockPanel(); DockPanel.SetDock(val, Dock.Right); top.Children.Add(val); top.Children.Add(Sub(name));
            var s = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = step, IsSnapToTickEnabled = true, Margin = new Thickness(0, 4, 0, 0) };
            s.ValueChanged += (_, e) => { val.Text = show(e.NewValue); set(e.NewValue); };
            var box = Stack(top, s); box.Width = 230; box.Margin = new Thickness(0, 6, 24, 6);
            return box;
        }

        private static FrameworkElement Named(string name, FrameworkElement control) { var s = Stack(Sub(name), control); s.Margin = new Thickness(0, 6, 24, 6); return s; }

        private static void Keep() { Store.Save(); Overlays.Sync(); }

        // =============== Overlay ===============
        private void OverlayPage()
        {
            Head("Overlay", "Numbers and a crosshair on top of your game. Clicks go straight through, and nothing is injected into the game. Works in borderless and windowed mode; a game in true exclusive fullscreen covers it.");
            var h = Store.State.Hud; var c = Store.State.Crosshair;

            var parts = new WrapPanel();
            void Part(string name, bool on, Action<bool> set) { var cb = Switch(name, "", on, v => { set(v); Keep(); }); cb.Margin = new Thickness(0, 4, 26, 4); parts.Children.Add(cb); }
            Part("Frame rate", h.Fps, v => h.Fps = v); Part("Frame graph", h.Graph, v => h.Graph = v); Part("CPU", h.Cpu, v => h.Cpu = v); Part("GPU", h.Gpu, v => h.Gpu = v); Part("Memory", h.Ram, v => h.Ram = v); Part("Ping", h.Ping, v => h.Ping = v); Part("Clock", h.Clock, v => h.Clock = v); Part("Song from Streamify", h.Song, v => h.Song = v);
            var hud = Stack(
                Switch("Show the numbers", "Frame rate with the slowest 1%, load, temperature and ping.", h.On, v => { h.On = v; Keep(); }),
                Switch("Only while a game is running", "They always show while this page is open, so you can set them up.", h.OnlyInGame, v => { h.OnlyInGame = v; Keep(); }),
                parts,
                Wrap(Named("Corner", Seg(new[] { ("TopLeft", "Top left"), ("TopRight", "Top right"), ("BottomLeft", "Bottom left"), ("BottomRight", "Bottom right") }, h.Corner, v => { h.Corner = v; Keep(); })),
                    Named("Layout", Seg(new[] { ("Column", "Column"), ("Bar", "One line") }, h.Layout, v => { h.Layout = v; Keep(); }))),
                Wrap(Slide("Size", 0.7, 2, h.Scale, 0.05, v => $"{v * 100:0}%", v => { h.Scale = v; Keep(); }), Slide("Background", 0, 1, h.Back, 0.05, v => $"{v * 100:0}%", v => { h.Back = v; Keep(); })));
            if (!Native.IsAdmin) hud.Children.Add(Row(Sub("Windows only shares frame timings with administrators, so the frame rate needs the booster to run as one.  "), Btn("Restart as administrator", Elevation.Restart, false, true)));
            else if (Frames.Problem.Length > 0) hud.Children.Add(Sub(Frames.Problem));
            if (!Core.Gpu.Has) hud.Children.Add(Sub("Graphics card temperature and power show on NVIDIA cards. AMD and Intel don't share theirs with Windows."));
            Add(Card(Stack(H2("Numbers"), hud)));

            // ---- crosshair, with a live preview on a bright and a dark half ----
            var stage = new Grid { Width = 200, Height = 150, ClipToBounds = true };
            void Preview()
            {
                stage.Children.Clear();
                stage.ColumnDefinitions.Clear(); stage.ColumnDefinitions.Add(new ColumnDefinition()); stage.ColumnDefinitions.Add(new ColumnDefinition());
                var a = new Border { Background = new SolidColorBrush(Color.FromRgb(190, 205, 215)) }; var b = new Border { Background = new SolidColorBrush(Color.FromRgb(24, 32, 40)) }; Grid.SetColumn(b, 1);
                stage.Children.Add(a); stage.Children.Add(b);
                var x = CrosshairWindow.Draw(c, 150); x.HorizontalAlignment = HorizontalAlignment.Center; Grid.SetColumnSpan(x, 2); stage.Children.Add(x);
            }
            void Set() { Keep(); Preview(); }
            Preview();
            var colors = new WrapPanel();
            foreach (string hex in new[] { "#4ADE80", "#22D3EE", "#F87171", "#FBBF24", "#F472B6", "#FFFFFF", "#A78BFA", "#111111" })
            {
                var sw = new Button { Width = 30, Height = 30, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 6), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)), ToolTip = hex };
                sw.Click += (_, _) => { c.Color = hex; Set(); }; colors.Children.Add(sw);
            }
            var own = new TextBox { Text = c.Color, Width = 116 };
            own.LostFocus += (_, _) => { try { ColorConverter.ConvertFromString(own.Text); c.Color = own.Text; Set(); } catch { own.Text = c.Color; Toast("Type a color like #4ADE80."); } };
            colors.Children.Add(own);
            var frame = new Border { Child = stage, CornerRadius = new CornerRadius(10), BorderBrush = B("Line"), BorderThickness = new Thickness(1), Margin = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            var body = new DockPanel(); DockPanel.SetDock(frame, Dock.Right); body.Children.Add(frame);
            body.Children.Add(Stack(
                Switch("Show a crosshair", "Handy for games without one. Some competitive games don't allow it, so check their rules first.", c.On, v => { c.On = v; Set(); }),
                Switch("Only while a game is running", "", c.OnlyInGame, v => { c.OnlyInGame = v; Set(); }),
                Named("Shape", Seg(new[] { ("Cross", "Cross"), ("CrossDot", "Cross and dot"), ("Dot", "Dot"), ("Circle", "Circle"), ("T", "T"), ("X", "X") }, c.Shape, v => { c.Shape = v; Set(); })),
                Named("Color", colors),
                Wrap(Slide("Length", 2, 40, c.Size, 1, v => $"{v:0}", v => { c.Size = v; Set(); }), Slide("Thickness", 1, 8, c.Thickness, 0.5, v => $"{v:0.0}", v => { c.Thickness = v; Set(); }),
                    Slide("Gap", 0, 30, c.Gap, 1, v => $"{v:0}", v => { c.Gap = v; Set(); }), Slide("Opacity", 0.1, 1, c.Opacity, 0.05, v => $"{v * 100:0}%", v => { c.Opacity = v; Set(); }),
                    Slide("Move left or right", -60, 60, c.X, 1, v => $"{v:0}", v => { c.X = (int)v; Set(); }), Slide("Move up or down", -60, 60, c.Y, 1, v => $"{v:0}", v => { c.Y = (int)v; Set(); })),
                Switch("Black outline", "Keeps it visible on any background.", c.Outline, v => { c.Outline = v; Set(); })));
            Fold(body, frame, 620, new Thickness(0, 12, 0, 0)); Add(Card(Stack(H2("Crosshair"), body)));

            // ---- shortcut keys ----
            var keys = Stack(H2("Shortcut keys"), Sub("They work anywhere, in a game too. Click a box and press the keys you want. Backspace clears it."));
            foreach (var (id, name) in Overlays.Actions)
            {
                var box = new TextBox { Text = Store.State.Hotkeys.GetValueOrDefault(id, ""), Width = 170, IsReadOnly = true, TextAlignment = TextAlignment.Center };
                var note = Sub(Overlays.Taken.Contains(id) ? "Another program already uses this one" : ""); note.Foreground = B("Warn"); note.Margin = new Thickness(12, 0, 12, 0); note.VerticalAlignment = VerticalAlignment.Center;
                box.PreviewKeyDown += (_, e) =>
                {
                    e.Handled = true;
                    var k = e.Key == Key.System ? e.SystemKey : e.Key;
                    if (k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.Tab) return;
                    var m = Keyboard.Modifiers; string t = "";
                    if (k is not (Key.Back or Key.Delete or Key.Escape))
                    {
                        // a plain letter would be taken away from every program, so it needs Ctrl, Alt or an F key
                        if (m is ModifierKeys.None or ModifierKeys.Shift && !(k >= Key.F1 && k <= Key.F24)) { note.Text = "Add Ctrl or Alt, or use an F key"; return; }
                        t = string.Join("+", new[] { m.HasFlag(ModifierKeys.Control) ? "Ctrl" : null, m.HasFlag(ModifierKeys.Alt) ? "Alt" : null, m.HasFlag(ModifierKeys.Shift) ? "Shift" : null, k.ToString() }.Where(x => x != null));
                    }
                    Store.State.Hotkeys[id] = t; Store.Save(); Overlays.Bind(); box.Text = t;
                    note.Text = Overlays.Taken.Contains(id) ? "Another program already uses this one" : "";
                };
                var d = new DockPanel { Margin = new Thickness(0, 8, 0, 0) }; DockPanel.SetDock(box, Dock.Right); d.Children.Add(box); DockPanel.SetDock(note, Dock.Right); d.Children.Add(note);
                var nm = T(name, 14); nm.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(nm); keys.Children.Add(d);
            }
            Add(Card(keys));
        }

        // ---------- the "make room" half of the Autopilot page ----------
        private void MakeRoom()
        {
            var s = Store.State;
            // programs to close
            var close = Stack(H2("Close these before a game"), Sub("They're asked to close the normal way, so anything unsaved gets its own prompt, and they open again when you're done."));
            var chips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (string n in s.CloseList.ToList()) chips.Children.Add(Btn($"{n}  ✕", () => { s.CloseList.Remove(n); Store.Save(); Render(); }, false, true));
            foreach (UIElement e in chips.Children) if (e is Button b) b.Margin = new Thickness(0, 0, 8, 6);
            if (s.CloseList.Count > 0) close.Children.Add(chips);
            var running = new List<string>();
            foreach (var p in Process.GetProcesses()) { try { if (p.MainWindowHandle != IntPtr.Zero && !Booster.Protected.Contains(p.ProcessName) && p.Id != Environment.ProcessId && !s.CloseList.Contains(p.ProcessName)) running.Add(p.ProcessName); } catch { } finally { p.Dispose(); } }
            var pick = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (string n in running.Distinct().OrderBy(x => x).Take(24)) { var b = Btn("+ " + n, () => { s.CloseList.Add(n); Store.Save(); Render(); }, false, true); b.Margin = new Thickness(0, 0, 8, 6); pick.Children.Add(b); }
            if (pick.Children.Count > 0) { var l = Label("Open right now"); l.Margin = new Thickness(0, 12, 0, 0); close.Children.Add(l); close.Children.Add(pick); }
            close.Children.Add(Switch("Open them again afterwards", "", s.ReopenAfter, v => { s.ReopenAfter = v; Store.Save(); }));
            Add(Card(close));

            // services
            var svc = Stack(H2("Pause Windows services while playing"),
                Switch("Pause the ones picked below", Native.IsAdmin ? "Stopped when a game starts, started again when it closes. If the PC loses power mid-game, Windows starts them itself at the next boot." : "Needs administrator rights.", s.PauseServices, v => { s.PauseServices = v; Store.Save(); }));
            foreach (var (id, name, why, _) in Services.All)
                svc.Children.Add(Switch(name, why, s.PausedServices.Contains(id), v => { s.PausedServices.Remove(id); if (v) s.PausedServices.Add(id); Store.Save(); }));
            Add(Card(svc));

            // memory
            var m = Standby.Read();
            var mem = Stack(H2("Memory"),
                Sub(m == null ? "Windows keeps recently used files in spare memory (standby). Clearing it needs administrator rights." : $"{m.Value.free / 1024:0.0} GB is completely free and {m.Value.standby / 1024:0.0} GB is holding recently used files (standby)."),
                Switch("Clear cached files when free memory runs low in a game", "Helps games that stutter when Windows has to make room. Checked every few seconds, cleared at most once a minute.", s.AutoStandby, v => { s.AutoStandby = v; Store.Save(); }),
                Row(T("When less than", 13, "Muted", null, new Thickness(0, 4, 10, 0)), Seg(new[] { ("512", "512 MB"), ("1024", "1 GB"), ("2048", "2 GB"), ("4096", "4 GB") }, s.StandbyBelowMb.ToString(), v => { s.StandbyBelowMb = int.Parse(v); Store.Save(); }), T("is free", 13, "Muted", null, new Thickness(10, 4, 0, 0))),
                Row(Btn("Clear it now", () => { double mb = Standby.Clear(); Render(); Toast(mb < 0 ? "Clearing cached files needs administrator rights." : $"Cleared {mb / 1024:0.0} GB of cached files."); }), Btn("Free unused memory", () => Toast($"Freed {Hw.Size(Math.Max(0, Memory.TrimAll()))} of memory."))));
            Add(Card(mem));
        }

        // ---------- live ping on the Network page ----------
        private void LivePingCard()
        {
            var s = Store.State;
            var big = T("-", 30, "Accent", FontWeights.Bold); var sub = Sub("");
            var chart = new Spark { Source = () => { lock (LivePing.Hist) return LivePing.Hist.ToList(); }, AutoMax = true, Height = 90, Margin = new Thickness(0, 10, 0, 6) };
            void Paint()
            {
                LivePing.Want(); chart.InvalidateVisual();
                big.Text = LivePing.Now > 0 ? $"{LivePing.Now:0} ms" : LivePing.Hist.Count < 3 ? "Asking…" : "No answer"; sub.Text = LivePing.Hist.Count < 3 ? "The first few pings are on their way." : $"±{LivePing.Jitter:0.0} ms jitter, {LivePing.Loss:0.0}% lost over the last {LivePing.Hist.Count} seconds";
            }
            var box = new TextBox { Text = s.PingHost, Width = 200 };
            void Use(string host) { host = host.Trim(); if (host.Length == 0 || Uri.CheckHostName(host) == UriHostNameType.Unknown) { Toast("Type a server name or address, like 1.1.1.1."); return; } s.PingHost = host; box.Text = host; Store.Save(); }
            var row = Row(box, Btn("Watch", () => Use(box.Text), false, true), Btn("Cloudflare", () => Use("1.1.1.1"), false, true), Btn("Google", () => Use("8.8.8.8"), false, true), Btn("My router", () => Use(Gateway() ?? s.PingHost), false, true));
            Add(Card(Stack(H2("Live ping"), Sub("One ping a second. Watch your router and a server in turn: if the router is steady and the server isn't, the trouble is past your house."), big, sub, chart, row)));
            _live.Add(Paint); Paint();
        }

        private static string Gateway()
        {
            try
            {
                return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                    .SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && a.ToString() != "0.0.0.0")?.ToString();
            }
            catch { return null; }
        }

        // ---------- the whole PC as text, for a forum post or a friend who's helping ----------
        private static string PcReport()
        {
            var l = new List<string>
            {
                "My PC (from Lucado Booster " + Updater.CurrentText + ")", "",
                "CPU: " + Hw.Cpu + (Hw.Hybrid ? $" ({Hw.PCores}P + {Hw.ECores}E)" : $" ({Hw.Physical} cores, {Hw.Logical} threads)"), "GPU: " + Hw.Gpu + (Hw.GpuDriver.Length > 0 ? $", driver {Hw.GpuDriver}" : ""),
                "Memory: " + Hw.Memory, "Display: " + Hw.Display, "Board: " + Hw.Board, "System drive: " + Hw.SystemDisk, "Windows: " + Hw.Windows, "Connection: " + Net.Adapter()
            };
            var b = Store.State.Benchmarks.LastOrDefault(); if (b != null) l.Add($"Benchmark: {b.CpuSingle:0} single, {b.CpuMulti:0} all cores, {b.MemoryGBs:0.0} GB/s memory");
            var sp = Store.State.SpeedRuns.LastOrDefault(); if (sp != null) l.Add($"Internet: {sp.DownMbps:0} down, {sp.UpMbps:0} up, {sp.IdleMs:0} ms ping, bufferbloat {sp.Grade}");
            var on = Tweaks.All.Where(t => t.Fits() && t.Applied).Select(t => t.Name).ToList(); l.Add($"Tweaks on ({on.Count}): " + string.Join(", ", on));
            foreach (var g in Store.State.Sessions.Where(x => x.AvgFps > 0).GroupBy(x => x.Game).Take(8)) l.Add($"{g.Key}: {g.Average(x => x.AvgFps):0} FPS average, {g.Average(x => x.Low1):0} FPS 1% low");
            return string.Join(Environment.NewLine, l);
        }
    }
}
