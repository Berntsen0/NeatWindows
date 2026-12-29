// The settings page "AI assistant": which AI, its model, what it may do, and the keys that open it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace NeatWindows
{
    partial class SettingsWindow
    {
        static readonly string[] HotkeyDoes = { "off", "chat", "listen" };

        void AssistantSettings(StackPanel body)
        {
            Func<AssistantOptions> o = () => owner.Config.assistant;
            Provider p = Provider.Of(o().provider);

            StackPanel card = Section(body, "Your AI");
            Button which = Button("AI", p == null ? "Choose" : p.Name, null);
            which.MinWidth = 160;
            which.Click += delegate
            {
                ShowMenu(which, Provider.All.Select(x => x.Name), p == null ? null : p.Name, name =>
                {
                    o().provider = Provider.All.First(x => x.Name == name).Id;
                    owner.SaveSoon();
                    Build();
                });
            };
            Row(card, "AI", "Your own. The first four are programs that use your subscription, the others need a key from their website.", which);
            if (p != null)
            {
                if (p.Program != null) ProgramRows(card, p); else ApiRows(card, p);
                ModelRow(card, p);
                TestRow(card);
            }

            card = Section(body, "What it may do");
            CheckBox full = Toggle("Full access", o().fullAccess);
            var row = (StackPanel)Row(card, "Full access", "Off: it looks things up and reads files. On: it can also run commands, download, install, update and change files, with your rights.", full);
            var ask = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
            ask.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Windows does not ask you before each step then. The AI is told to ask before it deletes something, but it can make mistakes, and a web page or file it reads can try to mislead it. Keep a backup of what matters." });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            Action<bool> set = on =>
            {
                o().fullAccess = on;
                owner.SaveSoon();
                ask.Visibility = Visibility.Collapsed;
                quiet = true;
                full.IsChecked = on;
                quiet = false;
            };
            Button yes = Button("Confirm: Full access", "Give full access", () => set(true)), no = Button("Cancel: Full access", "Cancel", () => set(false));
            yes.Style = Res("Primary");
            no.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(yes);
            buttons.Children.Add(no);
            ask.Children.Add(buttons);
            row.Children.Add(ask);
            full.Unchecked += delegate { if (!quiet) set(false); };
            full.Checked += delegate
            {
                if (quiet) return;
                set(false);   // until it is confirmed
                ask.Visibility = Visibility.Visible;
                ask.UpdateLayout();
                ask.BringIntoView();
            };

            card = Section(body, "Opening it");
            Row(card, "Hotkey", "Opens the chat over any program, or also starts to listen. Press it again to close it, or to stop listening.",
                Choice("Assistant hotkey does", new[] { "Off", "Open chat", "Listen" }, Array.IndexOf(HotkeyDoes, o().hotkeyDoes), i =>
                {
                    o().hotkeyDoes = HotkeyDoes[i];
                    owner.ApplyAssistant();
                    owner.SaveSoon();
                    ShowHotkey();
                }));
            HotkeyRow(card, "Assistant keys", "One key together with Ctrl, Alt or Win. On many keyboards Ctrl + Alt is the same as Alt Gr, and then types a sign.", () => o().hotkey, names =>
            {
                o().hotkey = names;
                if (o().hotkeyDoes == "off") o().hotkeyDoes = "chat";
                owner.ApplyAssistant();
                owner.SaveSoon();
                string problem = owner.AssistantKeysProblem;
                Build();
                if (problem != null) Note(problem, true);
            });
            CheckBox spoken = Toggle("Send what I say", o().sendSpoken);
            RoutedEventHandler said = delegate { o().sendSpoken = spoken.IsChecked == true; owner.SaveSoon(); };
            spoken.Checked += said;
            spoken.Unchecked += said;
            Row(card, "Send what I say", "Sends it when you stop talking. Off: it waits in the box until you press Enter.", spoken);
            CheckBox aloud = Toggle("Read answers aloud", o().speakAnswers), light = Toggle("Glow around the screen", o().glow);
            RoutedEventHandler voice = delegate { o().speakAnswers = aloud.IsChecked == true; o().glow = light.IsChecked == true; owner.SaveSoon(); };
            foreach (CheckBox each in new[] { aloud, light }) { each.Checked += voice; each.Unchecked += voice; }
            Row(card, "Read answers aloud", "Only when you asked by voice. Press the keys or the microphone button to interrupt it.", aloud);
            Row(card, "Glow around the screen", "While it listens, and in violet while it talks.", light);
            Row(card, "Speech", "Windows writes down what you say. Turn on online speech recognition there for the best result and more languages.",
                Button("Speech settings", "Windows settings", () => Start("ms-settings:privacy-speech")));
            Row(card, "Chat window", "Also in the menu of the icon by the clock.", Button("Open the assistant", "Open", () => owner.OpenAssistant()));
            Button add = Button("Add assistant widget", "Add widget", null);
            add.Click += delegate
            {
                owner.Widgets.Add(WidgetCatalog.Named("AI assistant"));
                add.Content = "Added";
                add.IsEnabled = false;
            };
            Row(card, "Widget", "The same chat on the desktop.", add);
        }

        static void Start(string what)
        {
            try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { }
        }

        static void ShowMenu(Button under, IEnumerable<string> names, string now, Action<string> chosen)
        {
            var menu = new ContextMenu { PlacementTarget = under, Placement = PlacementMode.Bottom, MaxHeight = 420 };
            foreach (string each in names)
            {
                string name = each;
                var item = new MenuItem { Header = name.Replace("_", "__"), IsChecked = name == now };
                AutomationProperties.SetName(item, name);
                item.Click += delegate { chosen(name); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        // Does something slow elsewhere, and then something with the result here, unless the page was made again meanwhile.
        void Later<T>(Func<T> slow, Action<T, string> then)
        {
            int mine = built;
            ThreadPool.QueueUserWorkItem(delegate
            {
                T got = default(T);
                string problem = null;
                try { got = slow(); }
                catch (Exception ex) { problem = ex.Message; }
                Dispatcher.BeginInvoke(new Action(() => { if (mine == built) then(got, problem); }));
            });
        }

        void ProgramRows(StackPanel card, Provider p)
        {
            string given;
            owner.Config.assistant.paths.TryGetValue(p.Id, out given);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            Button get = Button("Get " + p.Name, "Get it", () => Start(p.Site)), sign = Button("Sign in to " + p.Name, "Sign in", null);
            get.Visibility = sign.Visibility = Visibility.Collapsed;
            buttons.Children.Add(get);
            buttons.Children.Add(sign);
            var row = (StackPanel)Row(card, "Program", "It has to be installed and signed in on this PC.", buttons);
            TextBlock where = Faint("Looking for it...");
            where.Margin = new Thickness(0, 6, 0, 0);
            AutomationProperties.SetAutomationId(where, "assistant program");
            row.Children.Add(where);
            Action<string> tell = path =>
            {
                where.Text = path != null ? "Found: " + path : "Not found. Install it, or give its place below.";
                get.Visibility = path == null ? Visibility.Visible : Visibility.Collapsed;
                sign.Visibility = path != null ? Visibility.Visible : Visibility.Collapsed;
                sign.Tag = path;
            };
            int looks = 0;
            Action look = () =>
            {
                int mine = ++looks;
                string at = given;
                Later(() => ProgramTalker.Find(p, at), (path, problem) => { if (mine == looks) tell(path); });
            };
            sign.Click += delegate
            {
                // In a window of its own: it asks things there and opens the browser.
                try { Process.Start(new ProcessStartInfo("cmd.exe", "/k \"\"" + sign.Tag + "\" " + p.SignIn + "\"") { WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }); }
                catch (System.ComponentModel.Win32Exception) { }
            };
            look();
            TextBox place = Field("Place of the program", given ?? "", 260);
            place.TextChanged += delegate
            {
                given = place.Text.Trim();
                if (given.Length == 0) owner.Config.assistant.paths.Remove(p.Id); else owner.Config.assistant.paths[p.Id] = given;
                owner.SaveSoon();
                look();
            };
            Row(card, "Its place", "Only needed if it is not found by itself.", place);
        }

        void ApiRows(StackPanel card, Provider p)
        {
            if (p.Id == "other")
            {
                TextBox address = Field("API address", owner.Config.assistant.address, 300);
                address.TextChanged += delegate { owner.Config.assistant.address = address.Text.Trim(); owner.SaveSoon(); };
                Row(card, "Address", "Of an API that works like OpenAI's, up to and with /v1.", address);
            }
            if (p.Id == "ollama")
            {
                Row(card, "Ollama", "Has to run on this PC, with a model that can use tools. The AI itself is then on this PC too.", Button("Get Ollama", "Get it", () => Start(p.Site)));
                return;
            }
            var key = new PasswordBox { Width = 220, Padding = new Thickness(6, 4, 6, 4), BorderThickness = new Thickness(1) };
            key.SetResourceReference(Control.BackgroundProperty, "Raised");
            key.SetResourceReference(Control.ForegroundProperty, "Text");
            key.SetResourceReference(Control.BorderBrushProperty, "Line");
            key.SetResourceReference(PasswordBox.CaretBrushProperty, "Text");
            AutomationProperties.SetName(key, "API key");
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(key);
            Button save = Button("Save key", "Save", null);
            save.Margin = new Thickness(8, 0, 0, 0);
            both.Children.Add(save);
            if (p.Site != null)
            {
                Button get = Button("Get a key", "Get a key", () => Start(p.Site));
                get.Margin = new Thickness(8, 0, 0, 0);
                both.Children.Add(get);
            }
            var row = (StackPanel)Row(card, "Key", "Kept encrypted for your Windows account, not in the settings file.", both);
            TextBlock note = Faint(AssistantKeys.Get(p.Id).Length > 0 ? "A key is saved. Saving an empty one removes it." : "No key is saved.");
            note.Margin = new Thickness(0, 6, 0, 0);
            row.Children.Add(note);
            save.Click += delegate
            {
                try
                {
                    AssistantKeys.Set(p.Id, key.Password);
                    note.Text = key.Password.Trim().Length > 0 ? "Saved." : "Removed.";
                    key.Password = "";
                }
                catch (Exception ex) { note.Text = "Not saved: " + ex.Message; }
            };
        }

        void ModelRow(StackPanel card, Provider p)
        {
            string now;
            owner.Config.assistant.models.TryGetValue(p.Id, out now);
            TextBox name = Field("Chat model", now ?? "", 200);
            name.TextChanged += delegate { owner.Config.assistant.models[p.Id] = name.Text.Trim(); owner.SaveSoon(); };
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(name);
            var row = (StackPanel)Row(card, "Chat model", p.Program != null ? "Empty: the one that " + p.Name + " uses itself." : p.Usual.Length > 0 ? "Empty: " + p.Usual + "." : "Choose one, or type its name.", both);
            if (p.Program != null && p.Models.Length == 0) return;
            TextBlock note = Faint("");
            note.Visibility = Visibility.Collapsed;
            row.Children.Add(note);
            Button choose = Button("Choose a model", "Choose", null);
            choose.Margin = new Thickness(8, 0, 0, 0);
            both.Children.Add(choose);
            choose.Click += delegate
            {
                if (p.Program != null) { ShowMenu(choose, p.Models, name.Text, m => name.Text = m); return; }
                choose.IsEnabled = false;
                string address = p.Id == "other" ? owner.Config.assistant.address : p.Address;
                Later(() => ApiTalker.Models(p, address), (models, problem) =>
                {
                    choose.IsEnabled = true;
                    note.Text = problem ?? (models.Count == 0 ? "The server names no models. Type the name." : "");
                    note.Visibility = note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                    if (problem == null && models.Count > 0) ShowMenu(choose, models, name.Text, m => name.Text = m);
                });
            };
        }

        // Asks the AI something small, in a conversation of its own. Only on a click: it can cost something.
        void TestRow(StackPanel card)
        {
            Button test = Button("Test the assistant", "Test", null);
            var row = (StackPanel)Row(card, "Try it", "Asks for one word, with these settings.", test);
            TextBlock note = Faint("");
            note.Visibility = Visibility.Collapsed;
            AutomationProperties.SetAutomationId(note, "assistant test");
            row.Children.Add(note);
            test.Click += delegate
            {
                var chat = new Chat(() => owner.Config.assistant);
                note.Visibility = Visibility.Visible;
                note.Text = chat.Problem ?? "Waiting for the answer...";
                if (!chat.Send("Answer with only the word OK.")) return;
                test.IsEnabled = false;
                chat.Changed += delegate
                {
                    if (chat.Busy) return;
                    test.IsEnabled = true;
                    ChatLine last = chat.Lines.Last();
                    note.Text = last.Kind == ChatKind.Reply ? "It works: " + last.Text.Trim() + (chat.Model.Length > 0 ? "  (" + chat.Model + ")" : "") : last.Text;
                };
            };
        }
    }
}
