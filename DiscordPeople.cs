// The list of Discord people in the settings and in the guide: a row for each, and a place under it to paste
// a message link. Whoever was added once stays in a library, to add again with one click. It is saved as the text "Alex = link, Sam = link", which Discord.Chosen reads.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace NeatWindows
{
    class DiscordPeople : StackPanel
    {
        const int Most = 10;   // Discord allows an application like the user's no more
        static readonly string[] Colours = { "#5865F2", "#2D7D46", "#C03A3E", "#A3557B", "#9A6200", "#2F7F8F", "#7A5AC8" };

        readonly Controller owner;
        readonly Func<string> get;
        readonly Action<string> set;
        readonly List<Action> commits;
        readonly StackPanel rows = new StackPanel(), library = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        readonly DockPanel undo = new DockPanel { Margin = new Thickness(0, 4, 0, 4), Visibility = Visibility.Collapsed };
        readonly TextBlock count = Faint(""), undoText = Faint(""), verdict = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        readonly TextBox link = Box("Message link"), name = Box("Person's name");
        readonly Button add;
        string drawn, drawnLibrary;     // the texts the rows and the library were made from
        Action undone;                  // what Undo does
        Action rename;                  // saves the name being typed in a row

        // Told after every change here, also of what is typed.
        public Action Changed;

        // commits: the settings window's fields that are saved when the page is left, or null.
        public DiscordPeople(Controller owner, Func<string> get, Action<string> set, List<Action> commits, bool help)
        {
            this.owner = owner;
            this.get = get;
            this.set = set;
            this.commits = commits;
            if (commits != null) commits.Add(Commit);

            Children.Add(rows);
            Button back = Make("Undo remove", "Undo");
            back.Click += delegate { if (undone != null) undone(); };
            DockPanel.SetDock(back, Dock.Right);
            undo.Children.Add(back);
            undoText.VerticalAlignment = VerticalAlignment.Center;
            undo.Children.Add(undoText);
            Children.Add(undo);
            Children.Add(library);

            var head = new DockPanel { Margin = new Thickness(0, 12, 0, 6) };
            DockPanel.SetDock(count, Dock.Right);
            head.Children.Add(count);
            head.Children.Add(new TextBlock { Text = "Add someone", FontWeight = FontWeights.SemiBold });
            Children.Add(head);

            Button paste = Make("Paste link", "Paste");
            paste.Click += delegate { Paste(); };
            Children.Add(Line(Hinted(link, "Message link"), paste));
            add = Make("Add person", "Add");
            add.SetResourceReference(StyleProperty, "Primary");
            add.Click += delegate { if (AddTyped()) link.Focus(); };
            FrameworkElement second = Line(Hinted(name, "Name (optional)"), add);
            second.Margin = new Thickness(0, 8, 0, 0);
            Children.Add(second);
            Children.Add(verdict);
            if (help) Children.Add(Help());

            link.TextChanged += delegate { Check(); };
            KeyEventHandler enter = (o, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (AddTyped()) link.Focus();
            };
            link.KeyDown += enter;
            name.KeyDown += enter;
            Refresh();
        }

        // Whether the guide can go on: someone is chosen or about to be, and no wrong link is left standing.
        public bool Ready
        {
            get
            {
                string wrong = Problem();
                return wrong == null || wrong.Length == 0 && Discord.Chosen(get()).Count > 0;
            }
        }

        // Saves what was typed but not yet confirmed.
        public void Commit()
        {
            if (rename != null) rename();
            AddTyped();
        }

        // Shows the list again if it was changed elsewhere.
        public void Refresh()
        {
            if (drawn != (get() ?? "") || drawnLibrary != owner.Config.discordPeople) Show();
            Check();
        }

        // ---- The list, as text

        List<string> Items()
        {
            return (get() ?? "").Split(',', ';', '\n').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        }

        static string Clean(string typed) { return Regex.Replace(typed, "[,;=\r\n]", " ").Trim(); }

        // Everyone goes into the library, also who was only in the list, such as by hand in the file.
        void Store(string list)
        {
            owner.Config.discordPeople = Discord.Remember(owner.Config.discordPeople, get(), true);
            set(list);
            owner.Config.discordPeople = Discord.Remember(owner.Config.discordPeople, get(), true);
            Discord.Keep(owner.Config.DiscordChannels());
            owner.SaveSoon();
        }

        void Save(string list)
        {
            Store(list);
            Show();
            Check();
        }

        void Remove(string item, string who)
        {
            // The name may have been changed since the row was made, so a person is found by the channel.
            var chosen = Discord.Chosen(item);
            string was = get() ?? "";
            string left = string.Join(", ", Items().Where(i =>
            {
                var c = Discord.Chosen(i);
                return chosen.Count > 0 ? c.Count == 0 || c[0].Key != chosen[0].Key : i != item;
            }).ToArray());
            Save(left);
            // An emptied list can give way to that of a widget. Undo would overwrite that one.
            if ((get() ?? "") != left) return;
            OfferUndo("Removed " + who + ".", () => Save(was));
        }

        void OfferUndo(string words, Action how)
        {
            undone = how;
            undoText.Text = words;
            undo.Visibility = Visibility.Visible;
        }

        // ---- The rows

        void Show()
        {
            drawn = get() ?? "";
            rename = null;
            undone = null;
            undo.Visibility = Visibility.Collapsed;
            rows.Children.Clear();
            List<string> items = Items();
            foreach (string item in items)
            {
                var chosen = Discord.Chosen(item);
                rows.Children.Add(chosen.Count > 0 ? Person(item, chosen[0].Key, chosen[0].Value) : Unreadable(item));
            }
            if (items.Count == 0) rows.Children.Add(Faint("Nobody yet. Paste a message link below to add the first person."));
            count.Text = Discord.Chosen(drawn).Count + " of " + Most;
            ShowLibrary();
        }

        // Everyone who was added before and is not in this list.
        void ShowLibrary()
        {
            drawnLibrary = owner.Config.discordPeople;
            library.Children.Clear();
            var here = Discord.Chosen(drawn);
            var others = Discord.Chosen(drawnLibrary).Where(p => here.All(h => h.Key != p.Key))
                .OrderBy(p => p.Value.Length == 0).ThenBy(p => p.Value, StringComparer.CurrentCultureIgnoreCase).ToList();
            library.Visibility = others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (others.Count == 0) return;
            library.Children.Add(new TextBlock { Text = "Your library", FontWeight = FontWeights.SemiBold });
            TextBlock how = Faint(here.Count < Most ? "People you added before. Click one to add them again." : "People you added before. Discord allows ten at most, so remove someone first.");
            how.Margin = new Thickness(0, 2, 0, 6);
            library.Children.Add(how);
            HashSet<string> used = owner.Config.DiscordChannels();
            var all = new WrapPanel();
            foreach (var p in others) all.Children.Add(Known(p.Key, p.Value, here.Count < Most, !used.Contains(p.Key)));
            library.Children.Add(all);
        }

        UIElement Known(string channel, string who, bool room, bool forgettable)
        {
            string shown = who.Length > 0 ? who : "direct message " + channel;
            var pair = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 6) };
            Button put = Make("Add " + shown + " from library", "");
            put.Content = new TextBlock { Text = "+  " + shown, MaxWidth = 200, TextTrimming = TextTrimming.CharacterEllipsis };
            put.ToolTip = "Add " + shown;
            put.IsEnabled = room;
            put.Click += delegate { Save(string.Join(", ", Items().Concat(new[] { Discord.Entry(channel, who) }).ToArray())); };
            pair.Children.Add(put);
            if (!forgettable) return pair;   // another list still has this person
            Button forget = Cross("Forget " + shown);
            forget.Margin = new Thickness(2, 0, 0, 0);
            forget.Click += delegate
            {
                string was = owner.Config.discordPeople;
                SetLibrary(string.Join(", ", Discord.Chosen(was).Where(c => c.Key != channel).Select(c => Discord.Entry(c.Key, c.Value)).ToArray()));
                OfferUndo("Forgot " + shown + ".", () => SetLibrary(Discord.Remember(was, owner.Config.discordPeople, true)));
            };
            pair.Children.Add(forget);
            return pair;
        }

        void SetLibrary(string people)
        {
            owner.Config.discordPeople = people;
            owner.SaveSoon();
            Show();
            Check();
        }

        static Button Cross(string name)
        {
            Button b = Make(name, "\uE711");
            b.FontFamily = new FontFamily("Segoe MDL2 Assets");
            b.FontSize = 11;
            b.Padding = new Thickness(9, 7, 9, 7);
            b.ToolTip = name;
            return b;
        }

        UIElement Person(string item, string channel, string who)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var letter = new TextBlock { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var round = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 10, 0), Child = letter,
                Background = Theme.Frozen((Color)ColorConverter.ConvertFromString(Colours[channel.Sum(c => c - '0') % Colours.Length]))
            };
            DockPanel.SetDock(round, Dock.Left);
            row.Children.Add(round);

            Button remove = Cross("");
            remove.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);

            TextBox box = Box("");
            box.Text = who;
            row.Children.Add(Hinted(box, "Give a name"));

            Action label = () =>
            {
                string shown = who.Length > 0 ? who : "direct message " + channel;
                letter.Text = who.Length > 0 ? System.Globalization.StringInfo.GetNextTextElement(who).ToUpper() : "?";
                AutomationProperties.SetName(box, "Name of " + shown);
                AutomationProperties.SetName(remove, "Remove " + shown);
                remove.ToolTip = "Remove " + shown;
            };
            label();
            // The row stays while its name is saved: a new one would lose the click that ended the typing.
            Action keep = () =>
            {
                string now = Clean(box.Text);
                if (now == who) return;
                who = now;
                List<string> items = Items();
                int at = items.FindIndex(i => { var c = Discord.Chosen(i); return c.Count > 0 && c[0].Key == channel; });
                if (at < 0) return;
                items[at] = Discord.Entry(channel, who);
                Store(string.Join(", ", items.ToArray()));
                drawn = get() ?? "";
                drawnLibrary = owner.Config.discordPeople;
                undone = null;
                undo.Visibility = Visibility.Collapsed;
                label();
            };
            box.GotKeyboardFocus += delegate { rename = keep; };
            box.LostKeyboardFocus += delegate
            {
                // A page that was made again has dropped what was typed.
                if (rename == keep && (commits == null || commits.Contains(Commit))) keep();
                if (rename == keep) rename = null;
            };
            box.KeyDown += (o, e) => { if (e.Key == Key.Enter) { e.Handled = true; keep(); } };
            remove.Click += delegate { Remove(item, who.Length > 0 ? who : "the direct message"); };
            return row;
        }

        // Written by hand, and not understood. Shown, or it would be lost without a word.
        UIElement Unreadable(string item)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            Button remove = Make("Remove " + item, "Remove");
            remove.Margin = new Thickness(8, 0, 0, 0);
            remove.Click += delegate { Remove(item, "it"); };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            var words = new TextBlock { Text = "Not a link to a direct message: " + item, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = item };
            words.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
            row.Children.Add(words);
            return row;
        }

        // ---- Adding

        // What is wrong with the typed link: empty if there is none, null if it is good.
        string Problem()
        {
            string text = link.Text.Trim();
            if (text.Length == 0) return "";
            var found = Discord.Chosen("x = " + text);
            if (found.Count == 0)
                return text.Contains("/channels/") ? "That link is from a server. Copy it from a direct message."
                    : "That is not a message link. It starts with https://discord.com/channels/@me/";
            var chosen = Discord.Chosen(get());
            if (chosen.Any(c => c.Key == found[0].Key)) return "This person is already in the list.";
            return chosen.Count >= Most ? "Discord allows ten at most. Remove one first." : null;
        }

        void Check()
        {
            string wrong = Problem();
            add.IsEnabled = wrong == null;
            Say(wrong ?? "That link works. Give a name if you like, then click Add.", wrong == null);
            if (Changed != null) Changed();
        }

        void Say(string words, bool good)
        {
            verdict.Text = words;
            verdict.Visibility = words.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            verdict.SetResourceReference(TextBlock.ForegroundProperty, good ? "Accent" : "Warn");
        }

        void Paste()
        {
            string text;
            try { text = Clipboard.GetText().Trim(); }
            catch (ExternalException) { Say("The clipboard is in use. Try again.", false); return; }
            // Anything else that was copied is not put on the screen.
            if (!text.Contains("/channels/") && Discord.Chosen("x = " + text).Count == 0)
            {
                Say("No message link was copied. Right-click a message in Discord and choose Copy Message Link.", false);
                return;
            }
            link.Text = text;
            if (Problem() == null) name.Focus(); else link.Focus();
        }

        bool AddTyped()
        {
            if (Problem() != null) return false;
            List<string> items = Items();
            string channel = Discord.Chosen("x = " + link.Text.Trim())[0].Key, who = Clean(name.Text);
            // Somebody from the library, whose name is known.
            if (who.Length == 0) who = Discord.Chosen(owner.Config.discordPeople).Where(c => c.Key == channel).Select(c => c.Value).FirstOrDefault() ?? "";
            items.Add(Discord.Entry(channel, who));
            link.Text = name.Text = "";
            Save(string.Join(", ", items.ToArray()));
            return true;
        }

        UIElement Help()
        {
            var all = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            var steps = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
            foreach (string s in new[]
            {
                "1.  In the Discord app, open a direct message with the person.",
                "2.  Right-click any message in it and choose Copy Message Link.",
                "3.  Come back here and click Paste."
            }) steps.Children.Add(new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
            steps.Children.Add(DiscordSetup.Shot("message-menu"));
            TextBlock tip = Faint("No Copy Message Link in the menu? In Discord, open User Settings, Developer, and turn on Developer Mode.");
            tip.Margin = new Thickness(0, 8, 0, 0);
            steps.Children.Add(tip);
            Button how = Make("How do I get the link?", "How do I get the link?");
            how.HorizontalAlignment = HorizontalAlignment.Left;
            how.Click += delegate
            {
                bool open = steps.Visibility != Visibility.Visible;
                steps.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                how.Content = open ? "Hide the steps" : "How do I get the link?";
            };
            all.Children.Add(how);
            all.Children.Add(steps);
            return all;
        }

        // ---- Building blocks

        static TextBlock Faint(string words)
        {
            var t = new TextBlock { Text = words, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            return t;
        }

        static Button Make(string name, string text)
        {
            var b = new Button { Content = text };
            AutomationProperties.SetName(b, name);
            return b;
        }

        static TextBox Box(string name)
        {
            var box = new TextBox { VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(box, name);
            return box;
        }

        // Faint words in the field for as long as it is empty.
        static FrameworkElement Hinted(TextBox box, string words)
        {
            TextBlock hint = Faint(words);
            hint.TextWrapping = TextWrapping.NoWrap;
            hint.IsHitTestVisible = false;
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.Margin = new Thickness(10, 0, 0, 0);
            Action show = () => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += delegate { show(); };
            show();
            var both = new Grid { VerticalAlignment = VerticalAlignment.Center };
            both.Children.Add(box);
            both.Children.Add(hint);
            return both;
        }

        static FrameworkElement Line(FrameworkElement field, Button button)
        {
            var line = new DockPanel();
            button.MinWidth = 76;
            button.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(button, Dock.Right);
            line.Children.Add(button);
            line.Children.Add(field);
            return line;
        }
    }
}
