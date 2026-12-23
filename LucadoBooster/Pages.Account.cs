using LucadoBooster.Core;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static LucadoBooster.Ui;

namespace LucadoBooster
{
    public partial class MainWindow
    {
        private bool _acHooked;
        // =============== Game Junkies ===============
        private void AccountPage()
        {
            var s = Store.State;
            if (!_acHooked) { _acHooked = true; Account.Changed += () => Dispatcher.BeginInvoke(() => { if (_page == "account") Render(); }); }
            Head("Game Junkies", "Your page there can show the game you're in, how your last session ran and what's in your PC. You don't type any of it.");
            if (!Account.SignedIn)
            {
                var code = Mono(Account.Code, 34, "Accent"); code.FontWeight = FontWeights.Bold; code.Margin = new Thickness(0, 8, 0, 4);
                Add(Card(Stack(H2(Account.Code.Length > 0 ? "Is this the code in your browser?" : "Sign in"),
                    Sub(Account.Said.Length > 0 ? Account.Said : "Your browser opens and asks if this is you. It works with the account you use on Steam Value Checker, Game Junkies and Streamify."),
                    Account.Code.Length > 0 ? code : null,
                    Account.Code.Length > 0 ? Row(Btn("Open the page again", () => Account.Open(Account.LoginUrl)), Btn("Cancel", Account.Cancel)) : Row(Btn("Sign in", () => _ = Account.SignIn(), true), Btn("See Game Junkies", Account.OpenPage)))));
                Add(Card(Stack(H2("What you get"), Stack(T("Right now", 14, "Text", FontWeights.SemiBold, new Thickness(0, 8, 0, 0)), Sub("Your page shows the game you're in, from any launcher.")), Stack(T("Last session", 14, "Text", FontWeights.SemiBold, new Thickness(0, 8, 0, 0)), Sub("How long you played and your average FPS.")), Stack(T("Your PC", 14, "Text", FontWeights.SemiBold, new Thickness(0, 8, 0, 0)), Sub("Graphics card, processor, memory and screen.")), Stack(T("Can I run it", 14, "Text", FontWeights.SemiBold, new Thickness(0, 8, 0, 0)), Sub("Checks games against this PC without typing its parts.")))));
                return;
            }
            Add(Card(Stack(H2(Account.Name.Length > 0 ? $"Signed in as {Account.Name}" : "Signed in"), Sub(Account.Page.Length > 0 ? "Your page updates while you play." : "You don't have a Game Junkies page yet. Pick a name there and it fills itself in."),
                Row(Btn(Account.Page.Length > 0 ? "Open my page" : "Make my page", Account.OpenPage, true), Btn("Sign out", () => _ = Account.SignOut())))));
            Add(Card(Stack(H2("What it shows"),
                Switch("The game I'm in", "Sent when a game from your library starts, with your FPS, and taken down when it closes. Your last session shows too.", s.ShareGame, v => { s.ShareGame = v; Store.Save(); }),
                new Border { Height = 10 },
                Switch("What's in my PC", "Graphics card, processor, memory and screen. Nothing else about your PC is sent.", s.ShareRig, v => { s.ShareRig = v; Store.Save(); _ = Account.Rig(); }))));
            var sq = Stack(H2("Your squads"));
            if (Account.Squads.Count == 0) sq.Children.Add(Sub("You're not in one. Join or start one on Game Junkies and Booster reminds you ten minutes before it starts, even over a game."));
            foreach (var q in Account.Squads)
            {
                var d = new DockPanel { Margin = new Thickness(0, 6, 0, 6) }; var go = Btn(q.Voice.Length > 0 ? "Join voice" : q.CanOpen ? "Open voice" : "See it", () => Account.OpenSquad(q), q.Voice.Length > 0, true); go.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(go, Dock.Right); d.Children.Add(go);
                bool today = q.Starts.Date == DateTime.Today; string when = q.Starts <= DateTime.Now ? "On now" : today ? $"Today at {q.Starts:h:mm tt}" : $"{q.Starts:dddd} at {q.Starts:h:mm tt}";
                d.Children.Add(Stack(T(q.Title, 14, "Text", FontWeights.SemiBold), Sub($"{when}, {q.People.Count} of {q.Size} in"), Sub(string.Join(", ", q.People)))); sq.Children.Add(d);
            }
            sq.Children.Add(Row(Btn("Find a squad", () => Account.Open("https://steamvaluechecker.com/junkies/squads")))); Add(Card(sq));

            var live = Stack(H2("For your stream"), Sub("A card for OBS with the game you're in, how long you've been playing, your FPS and your graphics card's temperature. Between games it shows your PC."));
            if (Account.Card.Length == 0) live.Children.Add(Row(Btn("Get my game card", () => _ = Account.GetCard(), true)));
            else
            {
                live.Children.Add(Row(Btn("Copy the link", () => { Clipboard.SetText(Account.Card); Toast("Copied. Add it to OBS as a browser source, 800 x 220."); }, true), Btn("Copy the slim one", () => { Clipboard.SetText(Account.Card + "&style=bar"); Toast("Copied. Add it to OBS as a browser source, 800 x 110."); }), Btn("See it", () => Account.Open(Account.Card)), Btn("Change the link", () => { _ = Account.GetCard(true); Toast("The old link stopped working."); })));
                live.Children.Add(Sub("Want another color, or some parts left out? Set it up in the overlay studio.")); live.Children.Add(Row(Btn("Open the overlay studio", () => Account.Open("https://steamvaluechecker.com/overlays?show=gamecard"))));
            }
            if (Account.Said.Length > 0) live.Children.Add(Sub(Account.Said));
            live.Children.Add(new Border { Height = 10 });
            live.Children.Add(Switch("Answer !specs and !game in my Twitch chat", !Account.ChatReady ? "The chat bot is resting right now. You can still turn this on for later." : Account.Channel.Length > 0 ? $"In twitch.tv/{Account.Channel}, while Booster is open." : "Link your Twitch on Steam Value Checker first.", Account.ChatOn, v => _ = Account.Chat(v)));
            Add(Card(live));

            var list = Stack(H2("Right now"));
            if (Account.Friends.Count == 0) list.Children.Add(Sub("Nobody's in a game at the moment. People you follow on Game Junkies show up here first."));
            foreach (var f in Account.Friends)
            {
                var d = new DockPanel { Margin = new Thickness(0, 6, 0, 6) }; var go = Btn("Open", () => Account.Open("https://steamvaluechecker.com/junkies/u/" + f.Slug), false, true); go.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(go, Dock.Right); d.Children.Add(go);
                d.Children.Add(Stack(T(f.Name, 14, "Text", FontWeights.SemiBold), f.Game.Length > 0 ? Sub("Playing " + f.Game) : null, f.Song.Length > 0 ? Sub("Listening to " + f.Song) : null)); list.Children.Add(d);
            }
            list.Children.Add(Row(Btn("Look again", () => _ = Account.Refresh()))); Add(Card(list));
        }
    }
}
