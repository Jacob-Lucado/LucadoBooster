using LucadoBooster.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static LucadoBooster.Ui;

namespace LucadoBooster
{
    public partial class MainWindow
    {
        // ---------- play time ----------
        private int _playDays = 7;
        private void PlayPage()
        {
            var s = Store.State;
            Head("Play time", "How long you've played, day by day. It counts games in your library while autopilot is on, and it all stays on this PC.");
            double today = PlayTime.Minutes(DateTime.Today), week = Enumerable.Range(0, 7).Sum(i => PlayTime.Minutes(DateTime.Today.AddDays(-i))), before = Enumerable.Range(7, 7).Sum(i => PlayTime.Minutes(DateTime.Today.AddDays(-i)));
            Add(Cols(3, Stat(PlayTime.Text(today), "Today", s.DailyLimit > 0 ? $"of the {PlayTime.Text(s.DailyLimit)} you allow yourself" : null), Stat(PlayTime.Text(week), "Last 7 days", before > 0 ? $"{PlayTime.Text(before)} the 7 days before" : null),
                Stat(PlayTime.Text(week / 7), "A day, on average")));

            // one bar per day; the two-week view fits any window
            var chart = new Grid { Height = 150 }; double top = Math.Max(60, Enumerable.Range(0, 14).Max(i => PlayTime.Minutes(DateTime.Today.AddDays(-i))));
            for (int i = 0; i < 14; i++)
            {
                chart.ColumnDefinitions.Add(new ColumnDefinition());
                var day = DateTime.Today.AddDays(i - 13); double m = PlayTime.Minutes(day);
                var col = new DockPanel { Margin = new Thickness(3, 0, 3, 0), ToolTip = $"{day:dddd, MMMM d}: {PlayTime.Text(m)}" };
                var lab = T(day.ToString("ddd")[..2], 11, day == DateTime.Today ? "Text" : "Muted"); lab.HorizontalAlignment = HorizontalAlignment.Center; lab.TextWrapping = TextWrapping.NoWrap; DockPanel.SetDock(lab, Dock.Bottom);
                col.Children.Add(lab);
                col.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Bottom, Height = m < 1 ? 2 : Math.Max(4, 122 * m / top), Background = B(s.DailyLimit > 0 && m > s.DailyLimit ? "Warn" : m < 1 ? "Track" : "Accent"), CornerRadius = new CornerRadius(4, 4, 0, 0) });
                Grid.SetColumn(col, i); chart.Children.Add(col);
            }
            Add(Card(Stack(H2("Last two weeks"), chart)));

            var games = PlayTime.Games(_playDays);
            var list = Stack(H2("By game"), Seg(new[] { ("7", "7 days"), ("30", "30 days"), ("365", "A year") }, _playDays.ToString(), v => { _playDays = int.Parse(v); Render(); }));
            if (games.Count == 0) { var none = Sub("Nothing yet. Play something from your library with autopilot on."); none.Margin = new Thickness(0, 12, 0, 0); list.Children.Add(none); }
            foreach (var (game, minutes) in games.Take(12)) { list.Children.Add(KV(game, PlayTime.Text(minutes))); list.Children.Add(Bar(minutes / games[0].minutes, 0, "Accent", 5)); }
            Add(Card(list));

            Add(Card(Stack(H2("Speak up when"), Sub("A small card at the top of the screen for a few seconds. Clicks go through it. Games in exclusive full screen can hide it, borderless ones don't."),
                Pick("I should take a break", s.BreakEvery, new[] { (0, "Never"), (45, "45 min"), (60, "1 hour"), (90, "1.5 hours"), (120, "2 hours") }, v => s.BreakEvery = v),
                Pick("I've played enough for one day", s.DailyLimit, new[] { (0, "No limit"), (60, "1 hour"), (120, "2 hours"), (180, "3 hours"), (300, "5 hours") }, v => s.DailyLimit = v),
                Gpu.Has ? Pick("My graphics card stays hotter than", s.HeatAlert, new[] { (0, "Never"), (80, "80 °C"), (84, "84 °C"), (88, "88 °C") }, v => s.HeatAlert = v) : null,
                new Border { Height = 10 },
                Switch("My Windows drive is almost full", "Once a day when less than 10 GB is left.", s.DiskAlert, v => { s.DiskAlert = v; Store.Save(); }),
                Row(Btn("Show me one", () => PlayTime.Show("This is what it looks like", "It goes away by itself."))))));
        }
        private StackPanel Pick(string title, int now, (int v, string text)[] opts, Action<int> set)
        {
            var t = T(title, 14, "Text", FontWeights.SemiBold, new Thickness(0, 14, 0, 6));
            return Stack(t, Seg(opts.Select(o => (o.v.ToString(), o.text)), now.ToString(), v => { set(int.Parse(v)); Store.Save(); }));
        }

        // ---------- help ----------
        private string _hKind = "bug", _hSubject = "", _hBody = "", _hName = "", _hSaid = ""; private bool _hDetails = true, _hHooked; private long _hOpen; private HelpDesk.Details _hWhat;
        private readonly Dictionary<long, string> _hReply = new();

        /// <summary>After a crash: the report form, started for them.</summary>
        public void ReportCrash(string what) { _hKind = "bug"; _hSubject = "Lucado Booster closed by itself"; _hBody = $"It said: {what}\n\nWhat I was doing: "; Go("help"); }

        private void HelpPage()
        {
            if (!_hHooked)
            {
                _hHooked = true;
                // only the part with the answers is redrawn, so nobody loses the box they're typing in
                HelpDesk.Changed += () => Dispatcher.BeginInvoke(() => { if (_page == "help" && _hAnswers != null) DrawAnswers(); });
            }
            _hWhat = HelpDesk.Collect();
            Head("Help", "Report a problem, ask a question or send an idea. The answer comes back right here. You don't need an account.");
            if (_hSaid.Length > 0) { Add(Card(T(_hSaid, 14, "Good", FontWeights.SemiBold))); _hSaid = ""; }

            TextBox subject = new() { Text = _hSubject, MaxLength = 100 }, body = new() { Text = _hBody, MaxLength = 1500, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top }, name = new() { Text = _hName, MaxLength = 40 };
            AutomationProperties.SetName(subject, "Subject"); AutomationProperties.SetName(body, "Tell us about it"); AutomationProperties.SetName(name, "Your name");
            subject.TextChanged += (_, _) => _hSubject = subject.Text; body.TextChanged += (_, _) => _hBody = body.Text; name.TextChanged += (_, _) => _hName = name.Text;
            var what = Mono(_hWhat.Text, 11.5, "Muted"); var box = new ScrollViewer { Content = what, MaxHeight = 200, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
            var note = Sub(""); note.Margin = new Thickness(0, 8, 0, 0);
            Button send = null, see = null;
            send = Btn("Send", async () =>
            {
                if (_hSubject.Trim().Length == 0) { note.Text = "Give it a short subject first."; subject.Focus(); return; }
                if (_hBody.Trim().Length == 0) { note.Text = "Write a line or two about it first."; body.Focus(); return; }
                send.IsEnabled = false; note.Text = "Sending…";
                try { await HelpDesk.Send(_hKind, _hSubject.Trim(), _hBody.Trim(), _hName.Trim(), _hDetails ? _hWhat : null); _hSubject = _hBody = ""; _hSaid = "Sent. The answer shows up on this page, and the tray tells you when it's in."; if (_page == "help") { Render(); Scroller.ScrollToTop(); } }
                catch (Exception e) { note.Text = HelpDesk.Why(e); send.IsEnabled = true; }
            }, true);
            see = Btn("See exactly what gets sent", () => { bool on = box.Visibility != Visibility.Visible; box.Visibility = on ? Visibility.Visible : Visibility.Collapsed; see.Content = on ? "Hide it" : "See exactly what gets sent"; }, small: true);
            Add(Card(Stack(Seg(new[] { ("bug", "Something's broken"), ("help", "I have a question"), ("idea", "I have an idea") }, _hKind, v => _hKind = v),
                Gap(Label("Subject")), subject, Gap(Label("Tell us about it")), body, Gap(Label("Your name (you don't have to)")), name, new Border { Height = 14 },
                Switch("Send the app's details too", "They make most problems much quicker to fix. Email addresses, network addresses and your Windows name are taken out first.", _hDetails, v => { _hDetails = v; see.Visibility = v ? Visibility.Visible : Visibility.Collapsed; if (!v) box.Visibility = Visibility.Collapsed; }),
                Row(see), box, Row(send), note)));

            _hAnswers = Stack(); Add(_hAnswers); DrawAnswers();
            if (Store.State.HelpUsed) _ = Quietly(HelpDesk.Refresh);
        }
        private static UIElement Gap(FrameworkElement e) { e.Margin = new Thickness(0, 14, 0, 4); return e; }
        private static async Task Quietly(Func<Task> t) { try { await t(); } catch { } }
        private StackPanel _hAnswers;

        private void DrawAnswers()
        {
            if (_hAnswers.IsKeyboardFocusWithin && _hReply.GetValueOrDefault(_hOpen, "").Length > 0) return; // someone's writing back
            _hAnswers.Children.Clear();
            if (HelpDesk.Tickets.Count == 0) return;
            var h = H2("What you sent"); h.Margin = new Thickness(0, 6, 0, 8); _hAnswers.Children.Add(h);
            foreach (var t in HelpDesk.Tickets)
            {
                bool open = t.Id == _hOpen;
                var d = new DockPanel(); var b = Btn(open ? "Close" : "Open", () => { _hOpen = open ? 0 : t.Id; DrawAnswers(); }, small: true); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b);
                d.Children.Add(Stack(T(t.Subject, 14, "Text", FontWeights.SemiBold), Sub($"{t.State}, {When(t.UpdatedAt)}")));
                var card = Stack(d);
                if (open)
                {
                    foreach (var m in t.Messages)
                        card.Children.Add(new Border { Background = B(m.Staff ? "Panel2" : "Bg"), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(m.Staff ? 0 : 60, 12, m.Staff ? 60 : 0, 0), Child = Stack(Sub($"{(m.Staff ? "Support" : "You")}, {When(m.At)}"), T(m.Body, 14)) });
                    if (t.Status != "closed")
                    {
                        var box = new TextBox { Text = _hReply.GetValueOrDefault(t.Id, ""), MaxLength = 1500, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 70, Margin = new Thickness(0, 14, 0, 0), VerticalContentAlignment = VerticalAlignment.Top };
                        AutomationProperties.SetName(box, "Write back"); box.TextChanged += (_, _) => _hReply[t.Id] = box.Text;
                        var note = Sub("");
                        async Task Do(Func<Task> f) { try { await f(); } catch (Exception e) { note.Text = HelpDesk.Why(e); } }
                        card.Children.Add(box);
                        card.Children.Add(Row(Btn("Send", async () => { string s = box.Text.Trim(); if (s.Length > 0) await Do(async () => { await HelpDesk.Reply(t.Id, s); _hReply.Remove(t.Id); DrawAnswers(); }); }, true), Btn("It's solved", async () => await Do(() => HelpDesk.Close(t.Id)))));
                        card.Children.Add(note);
                    }
                }
                _hAnswers.Children.Add(Card(card, new Thickness(0, 0, 0, 8)));
            }
        }
        private static string When(long ms) { var d = DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime; return d.Date == DateTime.Today ? $"today at {d:h:mm tt}" : d.ToString("MMM d, h:mm tt"); }
    }
}
