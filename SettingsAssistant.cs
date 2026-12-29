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
                if (p.Id == "claude" || p.Id == "codex" || p.Id == "anthropic")
                {
                    string[] efforts = { "quick", "normal", "thorough" };
                    Row(card, "Thinking", "Quick answers sooner and costs less. Thorough is for hard problems.",
                        Choice("Thinking", new[] { "Quick", "Normal", "Thorough" }, Array.IndexOf(efforts, o().effort), i => { o().effort = efforts[i]; owner.SaveSoon(); }));
                }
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

            InstructionsRow(card);

            card = Section(body, "Hotkeys");
            const string any = " Any keys, also one alone, or a mouse button.";
            HotkeyRow(card, "Chat keys", "Open the chat over any program, and close it again." + any, () => o().chatKeys, names => { o().chatKeys = names; KeysChosen(); }, () => owner.ChatKeysNote);
            HotkeyRow(card, "Voice keys", "Talk to it without the chat. Press again to stop listening, or to say something new while it works or talks. Esc twice stops everything." + any,
                () => o().voiceKeys, names => { o().voiceKeys = names; KeysChosen(); }, () => owner.VoiceKeysNote);

            card = Section(body, "Voice");
            Switch(card, "Read answers aloud", "Only when you asked by voice.", () => o().speakAnswers, on => o().speakAnswers = on);
            VoiceRows(card);
            Switch(card, "Keep listening", "After an answer it listens again, so that you can go on talking. Off: only when it asks you something.", () => o().keepListening, on => o().keepListening = on);
            Switch(card, "Send what I say", "In the chat, sends it when you stop talking. Off: it waits in the box until you press Enter.", () => o().sendSpoken, on => o().sendSpoken = on);
            Switch(card, "Glow around the screen", "While it listens, and in violet while it talks.", () => o().glow, on => o().glow = on);

            card = Section(body, "What you say");
            SpeechRows(card);

            card = Section(body, "Small text while you talk");
            CaptionRows(card);

            card = Section(body, "Chat");
            Row(card, "Chat window", "A small box to ask in. Click it for the whole chat. Also in the menu of the icon by the clock.", Button("Open the assistant", "Open", () => owner.OpenAssistant()));
            Row(card, "Background", "Behind the small box and the whole chat. Clear and blurred show what is behind them.",
                Choice("Chat background", new[] { "Solid", "Clear", "Blurred" }, Array.IndexOf(AssistantOptions.Windows, o().window),
                    i => { o().window = AssistantOptions.Windows[i]; owner.RestyleAssistant(); owner.SaveSoon(); AssistantWindow.Example(owner); }));
            PopupRows(card);
            Button add = Button("Add assistant widget", "Add widget", null);
            add.Click += delegate
            {
                owner.Widgets.Add(WidgetCatalog.Named("AI assistant"));
                add.Content = "Added";
                add.IsEnabled = false;
            };
            Row(card, "Widget", "The same chat on the desktop.", add);
        }

        void KeysChosen()
        {
            owner.ApplyAssistant();
            owner.SaveSoon();
            Build();
        }

        void Switch(StackPanel card, string name, string explain, Func<bool> now, Action<bool> set)
        {
            CheckBox box = Toggle(name, now());
            RoutedEventHandler changed = delegate { set(box.IsChecked == true); owner.SaveSoon(); };
            box.Checked += changed;
            box.Unchecked += changed;
            Row(card, name, explain, box);
        }

        // ---- How it behaves

        void InstructionsRow(StackPanel card)
        {
            bool own = Instructions.Own;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock note = Faint("");
            note.Visibility = Visibility.Collapsed;
            Action<string> tell = text => { note.Text = text; note.Visibility = Visibility.Visible; };
            Button edit = Button("Edit the instructions", "Edit", () =>
            {
                try { Process.Start(new ProcessStartInfo("notepad.exe", "\"" + Instructions.ToEdit() + "\"")); tell("Save it there. It counts from the next new chat."); }
                catch (Exception ex) { tell("Not opened: " + ex.Message); }
            });
            buttons.Children.Add(edit);
            if (own)
            {
                Button back = Button("Use the standard instructions", "Standard", () =>
                {
                    try { Instructions.Reset(); Build(); }
                    catch (Exception ex) { tell("Not changed: " + ex.Message); }
                });
                back.Margin = new Thickness(8, 0, 0, 0);
                buttons.Children.Add(back);
            }
            var row = (StackPanel)Row(card, "Instructions", (own ? "Your own. " : "") + "How it answers and what it asks first, in a text file (AGENTS.md). As it comes: short answers, simple things at once.", buttons);
            note.Margin = new Thickness(0, 6, 0, 0);
            row.Children.Add(note);
        }

        // ---- The voice

        void VoiceRows(StackPanel card)
        {
            Func<AssistantOptions> o = () => owner.Config.assistant;
            // Who speaks Norwegian is answered in it, so then only voices that can do that are here.
            if (o().speech != "norwegian") VoiceRow(card);
            NorwegianRows(card);
            Row(card, "Speed", "", Slider("Voice speed", 70, 160, 5, o().voiceSpeed * 100, v => v.ToString("0") + " %", v => { o().voiceSpeed = v / 100; owner.SaveSoon(); }));
            Row(card, "Volume", "", Slider("Voice volume", 5, 100, 5, o().voiceVolume, v => v.ToString("0") + " %", v => { o().voiceVolume = (int)Math.Round(v); owner.SaveSoon(); }));
        }

        void VoiceRow(StackPanel card)
        {
            Func<AssistantOptions> o = () => owner.Config.assistant;
            NaturalVoice natural = NaturalVoice.All.FirstOrDefault(v => v.Id == o().voice);
            Button which = Button("Voice", natural != null ? natural.Name : o().voice.Length == 0 ? "Windows" : "...", null);
            which.MinWidth = 160;
            const string usual = "Windows, in the language you speak";
            if (natural == null && o().voice.Length > 0)
                Later(() => Voice.WindowsVoices().Where(v => v.Id == o().voice).Select(v => v.DisplayName).FirstOrDefault(), (name, problem) => which.Content = name ?? "Windows");
            which.Click += delegate
            {
                Later(() => Voice.WindowsVoices().Select(v => new KeyValuePair<string, string>(v.Id, v.DisplayName + "  (" + v.Language + ")")).ToList(), (windows, problem) =>
                {
                    var all = VoicePack.Files.Installed ? NaturalVoice.All.Select(v => new KeyValuePair<string, string>(v.Id, v.Name)).ToList() : new List<KeyValuePair<string, string>>();
                    all.Add(new KeyValuePair<string, string>("", usual));
                    all.AddRange(windows ?? new List<KeyValuePair<string, string>>());
                    ShowMenu(which, all.Select(v => v.Value), all.Where(v => v.Key == o().voice).Select(v => v.Value).FirstOrDefault(), name =>
                    {
                        o().voice = all.First(v => v.Value == name).Key;
                        which.Content = name == usual ? "Windows" : name;
                        owner.SaveSoon();
                        owner.Voice.Try();
                    });
                });
            };
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(which);
            Button play = Button("Hear the voice", "Listen", () => owner.Voice.Try());
            play.Margin = new Thickness(8, 0, 0, 0);
            both.Children.Add(play);
            Row(card, "Voice", "Choosing one lets you hear it. If a voice does not speak your language, one of Windows does it.", both);
            PackRow(card, VoicePack.Files, "Natural voices", "Ten that sound like people, in 31 languages. Made on this PC by the free Supertonic 3, so nothing you hear is sent anywhere.",
                Button("Licence of the natural voices", "Licence", () => Start(VoicePack.Licence)), () => "Downloaded. Choose one above.", () => "",
                () =>
                {
                    // Who downloads them wants one of them.
                    if (o().voice.Length > 0) return;
                    o().voice = NaturalVoice.All[0].Id;
                    if (IsLoaded) owner.Voice.Try();
                },
                () =>
                {
                    if (NaturalVoice.All.Any(v => v.Id == o().voice)) o().voice = "";
                    owner.Voice.Release();
                });
        }

        // The natural voices do not speak it.
        void NorwegianRows(StackPanel card)
        {
            Func<AssistantOptions> o = () => owner.Config.assistant;
            Func<string> now = () => o().norwegianVoice.Length == 0 ? "Windows" : NorwegianVoice.Of(o().norwegianVoice).Name;
            Button which = Button("Norwegian voice", now(), null);
            which.MinWidth = 160;
            which.Click += delegate
            {
                NorwegianVoice[] here = NorwegianVoice.All.Where(v => v.Pack.Installed).ToArray();
                ShowMenu(which, here.Select(v => v.Name).Concat(new[] { "Windows" }), now(), name =>
                {
                    o().norwegianVoice = name == "Windows" ? "" : here.First(v => v.Name == name).Id;
                    which.Content = name;
                    owner.SaveSoon();
                    owner.Voice.Try(true);
                });
            };
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(which);
            Button play = Button("Hear the Norwegian voice", "Listen", () => owner.Voice.Try(true));
            play.Margin = new Thickness(8, 0, 0, 0);
            both.Children.Add(play);
            Row(card, "Norwegian voice", "Reads the answer when you spoke Norwegian. More to choose from after a download below.", both);
            NorwegianPack(card, NorwegianVoice.Large, "Norwegian voices", "Four women and four men, made on this PC by the free Chatterbox. Needs a graphics card with about 3 GB free, and a few seconds before the first word.",
                NorwegianVoice.AboutLarge);
            NorwegianPack(card, NorwegianVoice.Small, "Small Norwegian voices", "Two men, made on this PC by the free Piper. At once and on any PC. Also used when the graphics card has no room for the others.", NorwegianVoice.AboutSmall);
        }

        void NorwegianPack(StackPanel card, Pack pack, string name, string explain, string about)
        {
            Func<AssistantOptions> o = () => owner.Config.assistant;
            PackRow(card, pack, name, explain, Button("About the " + name, "About", () => Start(about)), () => "Downloaded. Choose one above.", () => "",
                () =>
                {
                    // Who downloads them wants one of them.
                    if (o().norwegianVoice.Length > 0) return;
                    o().norwegianVoice = NorwegianVoice.All.First(v => v.Pack == pack).Id;
                    if (IsLoaded) owner.Voice.Try(true);
                },
                () =>
                {
                    if (o().norwegianVoice.Length > 0 && NorwegianVoice.Of(o().norwegianVoice).Pack == pack) o().norwegianVoice = "";
                    owner.Voice.Release();
                });
        }

        void SpeechRows(StackPanel card)
        {
            string[] choices = { "", "english", "norwegian" };
            Func<AssistantOptions> o = () => owner.Config.assistant;
            Row(card, "Speech recognition", "Who writes down what you say. English and Norwegian understand far more than Windows, but only that language.",
                Choice("Speech recognition", new[] { "Windows", "English", "Norwegian" }, Array.IndexOf(choices, o().speech), i =>
                {
                    o().speech = choices[i];
                    owner.SaveSoon();
                    if (i > 0 && SpeechPack.Of(choices[i]).Installed) SpeechEngine.Shared.Prepare(choices[i]);   // the first time takes longer
                    Build();
                }));
            if (o().speech.Length == 0)
                Row(card, "Languages of Windows", "Turn on online speech recognition there for the best result and more languages.",
                    Button("Speech settings", "Windows settings", () => Start("ms-settings:privacy-speech")));
            SpeechPackRow(card, "english", "English", "Whisper large turbo, which OpenAI gave away. A smaller one is used without a good graphics card.", SpeechPack.AboutEnglish);
            SpeechPackRow(card, "norwegian", "Norwegian", "Whisper, as the National Library of Norway trained it. Quickest with a graphics card.", SpeechPack.AboutNorwegian);
        }

        void SpeechPackRow(StackPanel card, string speech, string name, string explain, string about)
        {
            Func<AssistantOptions> o = () => owner.Config.assistant;
            Func<bool> chosen = () => o().speech == speech;
            PackRow(card, SpeechPack.Of(speech), name, explain + " It runs on this PC, so nothing you say is sent to anyone but your AI, as text.",
                Button("About the " + name + " speech recognition", "About", () => Start(about)),
                () => chosen() ? "Downloaded and in use." : "Downloaded. Choose it above.",
                () => chosen() ? "Not downloaded yet, so it cannot listen." : "",
                () =>
                {
                    o().speech = speech;
                    SpeechEngine.Shared.Prepare(speech);
                },
                () =>
                {
                    if (chosen()) o().speech = "";
                    SpeechEngine.Shared.Close();
                });
        }

        // What can be downloaded, with a button that also cancels and removes. Gotten: also when this page is gone by then.
        void PackRow(StackPanel card, Pack pack, string name, string explain, Button about, Func<string> ready, Func<string> missing, Action gotten, Action leave)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            Button act = Button(name, "", null);
            act.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(about);
            buttons.Children.Add(act);
            var row = (StackPanel)Row(card, name, explain, buttons);
            TextBlock note = Faint("");
            note.Margin = new Thickness(0, 6, 0, 0);
            AutomationProperties.SetAutomationId(note, name.ToLowerInvariant() + " state");
            row.Children.Add(note);
            Action show = () =>
            {
                bool here = !pack.Busy && pack.Installed;
                act.Content = pack.Busy ? "Cancel" : here ? "Remove" : "Download (" + pack.Megabytes + " MB)";
                note.Text = pack.Busy ? "Downloading: " + pack.Percent + " %" : pack.Problem ?? (here ? ready() : missing());
                note.Visibility = note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            };
            show();
            int mine = built;
            bool was = pack.Busy;
            Action changed = null;
            changed = () =>
            {
                if (mine != built || !IsLoaded) { pack.Changed -= changed; return; }
                show();
                // Later: first Gotten changes the settings.
                if (was && !pack.Busy && pack.Installed) Dispatcher.BeginInvoke(new Action(() => { if (mine == built) Build(); }));
                was = pack.Busy;
            };
            pack.Changed += changed;
            act.Click += delegate
            {
                if (pack.Busy) { pack.Cancel(); return; }
                if (!pack.Installed)
                {
                    was = true;
                    Action done = null;
                    done = () =>
                    {
                        if (pack.Busy) return;
                        pack.Changed -= done;
                        if (!pack.Installed) return;
                        gotten();
                        owner.SaveSoon();
                    };
                    pack.Changed += done;
                    pack.Download();
                    return;
                }
                leave();
                owner.SaveSoon();
                act.IsEnabled = false;
                Later(() => { pack.Remove(); return true; }, (ok, problem) =>
                {
                    if (problem == null) { Build(); return; }
                    act.IsEnabled = true;
                    note.Text = "Not removed: " + problem;
                    note.Visibility = Visibility.Visible;
                });
            };
        }

        // ---- The small text

        // The small box that the chat opens as.
        void PopupRows(StackPanel card)
        {
            Func<PopupOptions> p = () => owner.Config.assistant.popup;
            Action changed = () => { owner.RestyleAssistant(); owner.SaveSoon(); AssistantWindow.Example(owner); };
            Button place = Button("Place of the small box", Capital(p().place), null);
            place.MinWidth = 130;
            place.Click += delegate
            {
                ShowMenu(place, PopupOptions.Places.Select(x => Capital(x)), Capital(p().place), name =>
                {
                    p().place = name.ToLowerInvariant();
                    place.Content = name;
                    changed();
                });
            };
            Row(card, "Place of the small box", "On the monitor with the mouse. Each change here shows it for a moment.", place);
            Row(card, "Width of the small box", "", Slider("Width of the small box", 320, 1000, 20, p().width, v => v.ToString("0"), v => { p().width = (int)Math.Round(v); changed(); }));
            Row(card, "Text size of the small box", "The box grows with it.", Slider("Text size of the small box", 10, 28, 1, p().font, v => v.ToString("0"), v => { p().font = Math.Round(v); changed(); }));
        }

        void CaptionRows(StackPanel card)
        {
            Func<CaptionOptions> c = () => owner.Config.assistant.captions;
            Action changed = () => { owner.SaveSoon(); owner.Talk.Example(); };
            CheckBox on = Toggle("Show the newest messages", c().on);
            RoutedEventHandler set = delegate { c().on = on.IsChecked == true; changed(); };
            on.Checked += set;
            on.Unchecked += set;
            Row(card, "Show the newest messages", "A small window over other programs while you talk without the chat. Clicks go through it. Each change here shows it for a moment.", on);
            Button place = Button("Place of the text", Capital(c().place), null);
            place.MinWidth = 130;
            place.Click += delegate
            {
                ShowMenu(place, CaptionOptions.Places.Select(p => Capital(p)), Capital(c().place), name =>
                {
                    c().place = name.ToLowerInvariant();
                    place.Content = name;
                    changed();
                });
            };
            Row(card, "Place", "On the monitor with the mouse, or on another one while a game in full screen hides it there.", place);
            Row(card, "Messages", "How many of the newest.", Slider("Messages shown", 1, 8, 1, c().messages, v => v.ToString("0"), v => { c().messages = (int)Math.Round(v); changed(); }));
            Row(card, "Text size", "", Slider("Size of the small text", 10, 28, 1, c().font, v => v.ToString("0"), v => { c().font = Math.Round(v); changed(); }));
            Row(card, "Width", "", Slider("Width of the small text", 200, 800, 20, c().width, v => v.ToString("0"), v => { c().width = (int)Math.Round(v); changed(); }));
            Row(card, "Background", "0 % shows only the words.", Slider("Background of the small text", 0, 100, 5, c().opacity, v => v.ToString("0") + " %", v => { c().opacity = (int)Math.Round(v); changed(); }));
            Row(card, "Stays for", "After the last word.", Slider("The small text stays for", 2, 60, 1, c().stay, v => v.ToString("0") + " s", v => { c().stay = (int)Math.Round(v); changed(); }));
        }

        static string Capital(string s) { return char.ToUpperInvariant(s[0]) + s.Substring(1); }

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
