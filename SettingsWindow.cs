// The settings window. Changes take effect at once.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    partial class SettingsWindow : Window
    {
        const int GeneralPage = 0, AppearancePage = 1, FoldersPage = 2, WidgetsPage = 3, NotificationsPage = 4, AssistantPage = 5, AboutPage = 6;
        static readonly string[] Pages = { "General", "Appearance", "Folders", "Widgets", "Notifications", "AI assistant", "About" };

        readonly Controller owner;
        readonly Grid root = new Grid();
        readonly ListBox nav;
        readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        readonly DispatcherTimer watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        int page;
        int built;               // goes up each time a page is made
        bool quiet;              // set while the code itself changes a control

        // A row where a hotkey is chosen, by pressing it.
        class Recorder
        {
            public Button Button;
            public TextBlock Note;
            public Func<List<string>> Now;
            public Action<List<string>> Chosen;
            public Func<string> Problem;   // of the assistant's: what is to know about these keys. Null for the one that shows the folders
        }

        readonly List<Recorder> recorders = new List<Recorder>();   // on this page
        Recorder recording;                                         // the one that waits for keys, or null
        readonly List<int> pressed = new List<int>();
        readonly HashSet<int> down = new HashSet<int>();

        // Folders page.
        string selectedId;
        ListBox folderList;
        StackPanel detail;
        TextBox nameBox;
        string nameWas, shown;   // shown: what the page was built from

        public SettingsWindow(Controller owner)
        {
            this.owner = owner;
            Title = "NeatWindows settings";
            Icon = AppIcon.Window();
            Width = 900;
            Height = 640;
            MinWidth = 700;
            MinHeight = 460;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            root.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Styles));
            root.SetResourceReference(Panel.BackgroundProperty, "Bg");
            root.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text");
            System.Windows.Documents.TextElement.SetFontFamily(root, new FontFamily("Segoe UI"));
            System.Windows.Documents.TextElement.SetFontSize(root, 13);
            TextOptions.SetTextFormattingMode(root, TextFormattingMode.Display);
            root.UseLayoutRounding = true;
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(176) });
            root.ColumnDefinitions.Add(new ColumnDefinition());

            var side = new Border { Padding = new Thickness(10, 18, 10, 10), BorderThickness = new Thickness(0, 0, 1, 0) };
            side.SetResourceReference(Border.BackgroundProperty, "Side");
            side.SetResourceReference(Border.BorderBrushProperty, "Line");
            nav = new ListBox { Style = Res("Nav") };
            AutomationProperties.SetName(nav, "Pages");
            foreach (string p in Pages) nav.Items.Add(Option(p, new TextBlock { Text = p }));
            side.Child = nav;
            root.Children.Add(side);
            Grid.SetColumn(scroll, 1);
            root.Children.Add(scroll);
            Content = root;

            Paint();
            nav.SelectedIndex = GeneralPage;
            Build();
            nav.SelectionChanged += delegate
            {
                if (nav.SelectedIndex < 0 || nav.SelectedIndex == page) return;
                CommitName();
                page = nav.SelectedIndex;
                addedNote = null;
                Build();
                scroll.ScrollToTop();
            };

            PreviewKeyDown += RecordDown;
            PreviewKeyUp += RecordUp;
            PreviewMouseDown += RecordMouse;
            PreviewMouseUp += RecordMouse;
            Deactivated += delegate { StopRecording(); };
            SourceInitialized += delegate { PaintTitleBar(); };
            // Folders and widgets can change from the desktop while the window is open.
            watch.Tick += delegate
            {
                if (!(page == FoldersPage && Signature() != shown || page == WidgetsPage && WidgetSignature() != shown)) return;
                CommitName();
                Build();
            };
            watch.Start();
            Closing += delegate { CommitName(); };
            Activated += delegate { RefreshPeople(); };   // the guide may have changed them
            Action news = () => { if (page == AboutPage) Build(); };
            owner.Updater.Changed += news;
            Closed += delegate { watch.Stop(); owner.Updater.Changed -= news; };
        }

        // Shows the page of one folder, or leaves the window as it is for null.
        public void ShowFolder(Folder folder)
        {
            if (folder == null) return;
            CommitName();
            selectedId = folder.id;
            page = FoldersPage;
            nav.SelectedIndex = FoldersPage;
            Build();
            scroll.ScrollToTop();
        }

        public void ShowAssistant() { nav.SelectedIndex = AssistantPage; }

        public void ShowAbout() { nav.SelectedIndex = AboutPage; }

        // Reads everything again: the settings file was edited, or a folder was changed elsewhere.
        public void Reload()
        {
            nameBox = null;   // what was being typed is older than the file
            commits.Clear();
            Paint();
            Build();
        }

        void Build()
        {
            StopRecording();
            built++;
            recorders.Clear();
            nameBox = null;
            folderList = null;
            detail = null;
            commits.Clear();
            people = null;
            double offset = scroll.VerticalOffset;
            var body = new StackPanel { Margin = new Thickness(28, 20, 28, 28), MaxWidth = 660, HorizontalAlignment = HorizontalAlignment.Stretch };
            body.Children.Add(new TextBlock { Text = Pages[page], FontSize = 24, FontWeight = FontWeights.SemiBold });
            if (page == GeneralPage) General(body);
            else if (page == AppearancePage) Appearance(body);
            else if (page == FoldersPage) Folders(body);
            else if (page == WidgetsPage) WidgetsList(body);
            else if (page == NotificationsPage) Notifications(body);
            else if (page == AssistantPage) AssistantSettings(body);
            else About(body);
            scroll.Content = body;
            scroll.ScrollToVerticalOffset(offset);
        }

        // ---- General

        void General(StackPanel body)
        {
            StackPanel card = Section(body, "Showing the folders");

            HotkeyRow(card, "Hotkey", "Hold this at the desktop to show your folders.", () => owner.Config.hotkey, names =>
            {
                bool ok = owner.SetHotkey(names);
                ShowHotkeys();
                if (!ok) Note(recorders[0], "Those keys cannot be used. The hotkey was not changed.", true);
            }, null);

            Row(card, "Hold time", "How long to hold the hotkey before the folders show.",
                Slider("Hold time", 0, 1000, 50, owner.Config.holdMs, v => v.ToString("0") + " ms",
                    v => { owner.Config.holdMs = (int)Math.Round(v); owner.SaveSoon(); }));
            CheckBox twice = Toggle("Double-click the desktop", owner.Config.doubleClick);
            Row(card, "Double-click the desktop", "A double-click on an empty spot shows them too, next to the hotkey.", twice);
            twice.Checked += delegate { owner.Config.doubleClick = true; owner.SaveSoon(); };
            twice.Unchecked += delegate { owner.Config.doubleClick = false; owner.SaveSoon(); };
            CheckBox type = Toggle("Type to search", owner.Config.typeToSearch);
            Row(card, "Type to search", "While the folders show, typing at the desktop searches them and your apps.", type);
            type.Checked += delegate { owner.Config.typeToSearch = true; owner.SaveSoon(); };
            type.Unchecked += delegate { owner.Config.typeToSearch = false; owner.SaveSoon(); };
            Row(card, "Folders stay for", "How long they stay when you are not using them.",
                Slider("Folders stay for", 1, 30, 1, owner.Config.visibleSeconds, v => v.ToString("0.#") + " s",
                    v => { owner.Config.visibleSeconds = Math.Round(v); owner.SaveSoon(); }));

            card = Section(body, "Taskbar");
            TaskbarOptions bar = owner.Config.taskbar;
            Row(card, "Taskbar look", Platform.TaskbarProblem ?? "How the Windows taskbar looks while NeatWindows runs.",
                Choice("Taskbar look", new[] { "Normal", "Clear", "Blurred" }, Array.IndexOf(TaskbarOptions.Styles, bar.style),
                    i => { owner.Config.taskbar.style = TaskbarOptions.Styles[i]; owner.ApplyTaskbar(); owner.SaveSoon(); }));
            Row(card, "Start menu", "Normal is Windows' own. The others open a menu of ours for the Windows key and the Start button.",
                Choice("Start menu", new[] { "Normal", "Clear", "Blurred", "Liquid glass" }, Array.IndexOf(StartMenu.Styles, bar.start),
                    i => { owner.Config.taskbar.start = StartMenu.Styles[i]; owner.ApplyTaskbar(); owner.SaveSoon(); }));
            CheckBox quick = Toggle("Quick panel", bar.panel);
            Row(card, "Quick panel", "An icon by the clock for weather, volume, network and keyboard.", quick);
            quick.Checked += delegate { owner.Config.taskbar.panel = true; owner.ApplyTaskbar(); owner.SaveSoon(); };
            quick.Unchecked += delegate { owner.Config.taskbar.panel = false; owner.ApplyTaskbar(); owner.SaveSoon(); };
            TextBox city = Field("Weather city", bar.city, 160);
            city.TextChanged += delegate { owner.Config.taskbar.city = city.Text.Trim(); owner.SaveSoon(); };
            Row(card, "Weather city", "The name is sent to open-meteo.com. Leave empty for no weather.", city);

            card = Section(body, "Windows");
            bool auto = false;
            string problem = null;
            try { auto = Autostart.On; }
            catch (Exception ex) { problem = ex.Message; }
            CheckBox start = Toggle("Start with Windows", auto);
            var startRow = (StackPanel)Row(card, "Start with Windows", "Start NeatWindows when you sign in.", start);
            TextBlock error = Faint(problem ?? "");
            error.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
            startRow.Children.Add(error);
            RoutedEventHandler set = delegate
            {
                if (quiet) return;
                try
                {
                    Autostart.On = start.IsChecked == true;
                    error.Visibility = Visibility.Collapsed;
                }
                catch (Exception ex)
                {
                    error.Text = "Not changed: " + ex.Message;
                    error.Visibility = Visibility.Visible;
                    quiet = true;
                    start.IsChecked = start.IsChecked != true;
                    quiet = false;
                }
            };
            start.Checked += set;
            start.Unchecked += set;

            CheckBox keep = Toggle("Keep folder shortcuts after exit", owner.Config.realIcons);
            Row(card, "Keep folder shortcuts after exit",
                "Shortcuts on the desktop are a way back in when NeatWindows is not running.", keep);
            keep.Checked += delegate { owner.SetRealIcons(true); };
            keep.Unchecked += delegate { owner.SetRealIcons(false); };
        }

        // ---- Notifications

        void Notifications(StackPanel body)
        {
            NotificationOptions o = owner.Config.notifications;
            StackPanel card = Section(body, "Neat notifications");
            Switch(card, "Neat notifications", "Small dots near the top right corner, over all windows. Click one to open it and take it away.",
                o.on, on => owner.Config.notifications.on = on);
            var notice = Faint("Notifications cannot be shown over exclusive fullscreen. Set a game to borderless to see the dots over it.");
            notice.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
            notice.TextWrapping = TextWrapping.Wrap;
            NewRow(card).Children.Add(notice);
            Row(card, "Try it", "Shows one of each dot for eight seconds.", Button("Show examples", "Show examples", () => owner.Notifier.Examples()));

            card = Section(body, "Sounds");
            Switch(card, "Sounds", "A short tune, different for each kind, when a dot comes or its number grows.",
                o.sound, on => owner.Config.notifications.sound = on);
            Switch(card, "Turn off Windows notification sounds",
                "For all programs that notify through Windows. The tunes of the dots, and sounds that programs play themselves, are still heard. Put back when NeatWindows exits.",
                o.muteWindows, on => owner.Config.notifications.muteWindows = on);
            Row(card, "Pause between sounds", "The same tune is not played again sooner than this.",
                Slider("Pause between sounds", 3, 60, 1, o.soundPause, v => v.ToString("0") + " s",
                    v => { owner.Config.notifications.soundPause = (int)Math.Round(v); owner.SaveSoon(); }));
            string[] kinds = { "Discord call", "Claude or Codex needs you", "Discord message", "Claude or Codex has finished", "Other programs" };
            for (int i = 0; i < kinds.Length; i++) SoundRow(card, kinds[i], (Chime)i);

            card = Section(body, "Screens");
            var screens = System.Windows.Forms.Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                string device = screens[i].DeviceName;
                Switch(card, "Screen " + (i + 1) + (screens[i].Primary ? " (main)" : ""),
                    screens[i].Bounds.Width + " \u00D7 " + screens[i].Bounds.Height + (screens[i].Primary ? "" : screens[i].Bounds.X < 0 ? ", left of the main one"
                        : screens[i].Bounds.X > 0 ? ", right of the main one" : ", above or below the main one"),
                    !o.screensOff.Contains(device), on =>
                    {
                        List<string> off = owner.Config.notifications.screensOff;
                        off.Remove(device);
                        if (!on) off.Add(device);
                    });
            }

            card = Section(body, "What gets a dot");
            Switch(card, "Claude Code", "Blue when it has finished, pulsing amber when it needs you. Needs its hooks: see NOTIFICATIONS.md.",
                o.claude, on => owner.Config.notifications.claude = on);
            Switch(card, "Codex", "The same, read from Codex's session logs. Requests for approval are not in them.",
                o.codex, on => owner.Config.notifications.codex = on);
            Switch(card, "Other programs", "A grey dot that counts Windows notifications.", o.others, on => owner.Config.notifications.others = on);
            var banners = Switch(card, "Hide Windows' banners", "Only the dots show. The notifications stay in the action centre. Put back when NeatWindows exits.",
                o.hideBanners, on => owner.Config.notifications.hideBanners = on);
            if (owner.Notifier.Problem != null) banners.Children.Add(Faint(owner.Notifier.Problem));

            card = Section(body, "Discord");
            DiscordGuide(card, () => owner.Notifier.DiscordApp, v => { owner.Config.notifications.app = v; owner.SaveSoon(); },
                () => owner.Notifier.DiscordPeople, owner.Notifier.SetPeople);
            TextBox app = Field("Application ID", owner.Notifier.DiscordApp, 200);
            app.TextChanged += delegate { owner.Config.notifications.app = app.Text.Trim(); owner.SaveSoon(); };
            Row(card, "Application ID", "Of your own application. Taken from the Discord widget until you change it.", app);
            bool shared = owner.Notifier.PeopleShared;
            Wide(card, "People", "Only these show. " + (shared ? "This is the list of the Discord widget: a change here changes it there too."
                : owner.Notifier.WidgetHasPeople ? "This list is only for the dots. Remove everyone to use the Discord widget's list again." : ""),
                people = new DiscordPeople(owner, () => owner.Notifier.DiscordPeople, v =>
                {
                    owner.Notifier.SetPeople(v);
                    // Emptying a list of its own brings back the widget's, and then the words above are wrong.
                    if (owner.Notifier.PeopleShared != shared) Dispatcher.BeginInvoke(new Action(() => { if (page == NotificationsPage) Build(); }));
                }, commits, true));
            if (shared && owner.Notifier.WidgetHasPeople)
                Row(card, "Other people for the dots", "Starts a list of its own, with the same people in it.", Button("Use a separate list", "Separate list", () =>
                {
                    CommitName();
                    owner.Config.notifications.people = owner.Notifier.DiscordPeople;
                    owner.SaveSoon();
                    Build();
                }));
            DiscordState state = Discord.State;
            Row(card, "Connection", state == DiscordState.Connected ? "Connected." : state == DiscordState.NoDiscord ? "Discord is not running."
                : state == DiscordState.Failed ? "Could not connect: " + Discord.Failure : state == DiscordState.SigningIn ? "Approve the request in Discord."
                : state == DiscordState.NeedsSignIn ? "Sign in to allow it." : "Connecting.",
                Button("Sign in", "Sign in", () => Discord.SignIn()));
        }

        // The tune, from a menu, and the volume of one kind of dot. Choosing a tune plays it.
        void SoundRow(StackPanel card, string name, Chime kind)
        {
            Func<NotificationOptions> o = () => owner.Config.notifications;
            Action play = () => Sounds.Play(kind, o().TuneOf(kind), o().VolumeOf(kind));
            Button tune = Button("Sound: " + name, o().TuneOf(kind), null);
            tune.MinWidth = 110;
            tune.Click += delegate
            {
                var menu = new ContextMenu { PlacementTarget = tune, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                foreach (string each in Sounds.Names)
                {
                    string chosen = each;
                    var item = new MenuItem { Header = chosen, IsChecked = chosen == o().TuneOf(kind) };
                    item.Click += delegate
                    {
                        o().tunes[kind.ToString()] = chosen;
                        tune.Content = chosen;
                        owner.SaveSoon();
                        play();
                    };
                    menu.Items.Add(item);
                }
                menu.IsOpen = true;
            };
            var all = new StackPanel { Orientation = Orientation.Horizontal };
            all.Children.Add(tune);
            FrameworkElement volume = Slider("Volume: " + name, 0, 100, 5, o().VolumeOf(kind), v => v.ToString("0") + " %",
                v => { o().volumes[kind.ToString()] = (int)Math.Round(v); owner.SaveSoon(); });
            volume.Margin = new Thickness(12, 0, 12, 0);
            volume.VerticalAlignment = VerticalAlignment.Center;
            all.Children.Add(volume);
            all.Children.Add(Button("Play: " + name, "Play", play));
            Wide(card, name, "", all);
        }

        StackPanel Switch(StackPanel card, string name, string explain, bool value, Action<bool> set)
        {
            CheckBox box = Toggle(name, value);
            var row = (StackPanel)Row(card, name, explain, box);
            RoutedEventHandler changed = delegate
            {
                set(box.IsChecked == true);
                owner.Notifier.Apply();
                owner.SaveSoon();
            };
            box.Checked += changed;
            box.Unchecked += changed;
            return row;
        }

        void HotkeyRow(StackPanel card, string name, string explain, Func<List<string>> now, Action<List<string>> chosen, Func<string> problem)
        {
            var r = new Recorder { Button = Button(name, "", null), Now = now, Chosen = chosen, Problem = problem, Note = Faint("") };
            r.Button.MinWidth = 160;
            r.Button.Click += delegate
            {
                if (recording != null) return;
                recording = r;
                owner.ApplyAssistant(false);   // else its keys do not come here
                pressed.Clear();
                down.Clear();
                r.Button.Content = "Press the keys...";
                Note(r, "Hold the keys together, then let go. Esc cancels." + (problem == null ? "" : " A middle or side button of the mouse works too."), false);
                r.Button.Focus();
            };
            r.Button.LostKeyboardFocus += delegate { if (recording == r) StopRecording(); };
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(r.Button);
            if (problem != null)
            {
                Button none = Button("No " + name.ToLowerInvariant(), "Remove", () => chosen(new List<string>()));
                none.Margin = new Thickness(8, 0, 0, 0);
                none.Visibility = now().Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                both.Children.Add(none);
            }
            var row = (StackPanel)Row(card, name, explain, both);
            r.Note.Margin = new Thickness(0, 6, 0, 0);
            row.Children.Add(r.Note);
            recorders.Add(r);
            ShowHotkey(r);
        }

        void ShowHotkeys() { foreach (Recorder r in recorders) ShowHotkey(r); }

        static void ShowHotkey(Recorder r)
        {
            List<string> names = r.Now();
            int[] codes = Config.KeyCodes(names);
            r.Button.Content = names.Count == 0 ? "Choose keys" : codes == null ? string.Join(" + ", names.ToArray())
                : string.Join(" + ", codes.Select(c => KeyName(c)).ToArray());
            if (r.Problem != null) Note(r, r.Problem(), true);
            else if (codes == null) Note(r, "This hotkey is not usable, so Ctrl + Shift + Space is used.", true);
            else if (codes.Length == 1 && Risky(codes[0]))
                Note(r, "You may set off a single key like this by accident. Two or more keys are safer.", true);
            else Note(r, "", false);
        }

        static void Note(Recorder r, string text, bool warning)
        {
            r.Note.Text = text;
            r.Note.SetResourceReference(TextBlock.ForegroundProperty, warning ? "Warn" : "Faint");
            r.Note.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        static bool IsModifier(int c) { return (c >= 0x10 && c <= 0x12) || c == 0x5B || c == 0x5C || (c >= 0xA0 && c <= 0xA5); }

        static bool Risky(int c) { return IsModifier(c) || (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 0x60 && c <= 0x69); }

        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);

        static string KeyName(int c)
        {
            switch (c)
            {
                case 0x04: return "Middle mouse button";
                case 0x05: return "Mouse button 4";
                case 0x06: return "Mouse button 5";
                case 0x08: return "Backspace";
                case 0x0D: return "Enter";
                case 0x10: return "Shift";
                case 0x11: return "Ctrl";
                case 0x12: return "Alt";
                case 0x14: return "Caps Lock";
                case 0x21: return "Page Up";
                case 0x22: return "Page Down";
                case 0x2C: return "Print Screen";
                case 0x5B: return "Win";
                case 0x5C: return "Right Win";
                case 0xA0: return "Left Shift";
                case 0xA1: return "Right Shift";
                case 0xA2: return "Left Ctrl";
                case 0xA3: return "Right Ctrl";
                case 0xA4: return "Left Alt";
                case 0xA5: return "Right Alt";
            }
            if (c >= '0' && c <= '9') return ((char)c).ToString();
            if (c >= 0x60 && c <= 0x69) return "Num " + (c - 0x60);
            if (c >= 0xBA)   // punctuation: show what is printed on the key
            {
                char ch = (char)(MapVirtualKey((uint)c, 2) & 0xFFFF);
                if (ch > ' ') return ch.ToString();
            }
            return ((Forms.Keys)c).ToString();
        }

        static int CodeOf(KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey
                : e.Key == Key.ImeProcessed ? e.ImeProcessedKey
                : e.Key == Key.DeadCharProcessed ? e.DeadCharProcessedKey : e.Key;
            int c = KeyInterop.VirtualKeyFromKey(key);
            if (c == 0xA0 || c == 0xA1) return 0x10;
            if (c == 0xA2 || c == 0xA3) return 0x11;
            if (c == 0xA4 || c == 0xA5) return 0x12;
            return c == 0x5C ? 0x5B : c;
        }

        void RecordDown(object sender, KeyEventArgs e)
        {
            if (recording == null) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            int c = CodeOf(e);
            if (c == 0x1B) { StopRecording(); return; }
            RecordDown(c);
        }

        static int CodeOf(MouseButton b) { return b == MouseButton.Middle ? 4 : b == MouseButton.XButton1 ? 5 : b == MouseButton.XButton2 ? 6 : 0; }

        void RecordMouse(object sender, MouseButtonEventArgs e)
        {
            // The one that shows the folders works together with clicks on them.
            if (recording == null || recording.Problem == null || CodeOf(e.ChangedButton) == 0) return;
            e.Handled = true;
            if (e.ButtonState == MouseButtonState.Pressed) RecordDown(CodeOf(e.ChangedButton)); else RecordUp(CodeOf(e.ChangedButton));
        }

        void RecordDown(int c)
        {
            if (c == 0) return;
            down.Add(c);
            if (!pressed.Contains(c)) pressed.Add(c);
            recording.Button.Content = string.Join(" + ", Ordered().Select(k => KeyName(k)).ToArray());
        }

        void RecordUp(object sender, KeyEventArgs e)
        {
            if (recording == null) return;
            e.Handled = true;
            int c = CodeOf(e);
            if (c == 0x2C && !pressed.Contains(c)) pressed.Add(c);   // Print Screen only reports its release
            RecordUp(c);
        }

        void RecordUp(int c)
        {
            down.Remove(c);
            if (down.Count > 0 || pressed.Count == 0) return;   // also skips the release of the Enter that started this
            Recorder r = recording;
            recording = null;
            var names = Ordered().Select(k => k == 0x10 ? "ShiftKey" : k == 0x11 ? "ControlKey" : k == 0x12 ? "Menu"
                : k == 0x5B ? "LWin" : ((Forms.Keys)k).ToString()).ToList();
            owner.ApplyAssistant();
            r.Chosen(names);
        }

        // Ctrl, Alt, Shift, Win, then the rest in the order pressed.
        IEnumerable<int> Ordered()
        {
            return pressed.OrderBy(k => k == 0x11 ? 0 : k == 0x12 ? 1 : k == 0x10 ? 2 : k == 0x5B ? 3 : 4);
        }

        void StopRecording()
        {
            if (recording == null) return;
            recording = null;
            owner.ApplyAssistant();
            ShowHotkeys();
        }

        // ---- Appearance

        // A closed folder as it will look on the desktop.
        static FrameworkElement Preview(Folder folder, Look look, double size)
        {
            var all = new StackPanel();
            all.Children.Add(TileArt.Make(folder, look, size));
            if (look.labels == true)
                all.Children.Add(new Border
                {
                    Background = Theme.Plate, CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 2),
                    Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new TextBlock { Text = folder.name, Foreground = Brushes.White, MaxWidth = 120, TextTrimming = TextTrimming.CharacterEllipsis }
                });
            return all;
        }

        void Appearance(StackPanel body)
        {
            var styles = new ListBox { Style = Res("Tiles") };
            AutomationProperties.SetName(styles, "Closed folder style");
            var holders = new List<Border>();
            Action previews = () =>
            {
                Look now = owner.Config.look;
                Folder sample = owner.Config.folders.FirstOrDefault(f => f.apps.Count > 0) ?? new Folder { name = "Folder", apps = new List<string>() };
                for (int i = 0; i < holders.Count; i++)
                {
                    var js = new JavaScriptSerializer();
                    Look copy = js.Deserialize<Look>(js.Serialize(now));
                    copy.tileStyle = Look.TileStyles[i];
                    holders[i].Child = Preview(sample, copy, copy.tileSize);
                    ((FrameworkElement)holders[i].Child).VerticalAlignment = VerticalAlignment.Center;
                    ((FrameworkElement)holders[i].Child).HorizontalAlignment = HorizontalAlignment.Center;
                }
            };
            // After any change of the look.
            Action apply = () =>
            {
                owner.ApplyLook();
                Paint();
                previews();
            };

            StackPanel card = Section(body, "Colours");
            Row(card, "Theme", "System follows the Windows app setting.",
                Choice("Theme", new[] { "System", "Dark", "Light" }, Array.IndexOf(Look.Themes, owner.Config.look.theme),
                    i => { owner.Config.look.theme = Look.Themes[i]; apply(); }));
            Wide(card, "Accent colour", "For folders without a colour of their own.",
                ColourPicker("Accent colour", owner.Config.look.accent, false,
                    c => { owner.Config.look.accent = c; apply(); }));

            card = Section(body, "Closed folders");
            for (int i = 0; i < Look.TileStyles.Length; i++)
            {
                string name = char.ToUpper(Look.TileStyles[i][0]) + Look.TileStyles[i].Substring(1);
                // A dark backdrop stands in for the wallpaper.
                var holder = new Border { Width = 132, Height = 156, CornerRadius = new CornerRadius(6), Background = Theme.Frozen(Color.FromRgb(52, 72, 96)) };
                holders.Add(holder);
                var item = new StackPanel();
                item.Children.Add(holder);
                item.Children.Add(new TextBlock { Text = name, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
                styles.Items.Add(Option(name, item));
            }
            styles.SelectedIndex = Array.IndexOf(Look.TileStyles, owner.Config.look.tileStyle);
            styles.SelectionChanged += delegate
            {
                if (styles.SelectedIndex < 0) return;
                owner.Config.look.tileStyle = Look.TileStyles[styles.SelectedIndex];
                apply();
            };
            Wide(card, "Closed folder style", "How a folder looks on the desktop.", styles);
            Row(card, "Size", "Of the closed folders.",
                Slider("Size", 48, 112, 1, owner.Config.look.tileSize, v => v.ToString("0") + " px",
                    v => { owner.Config.look.tileSize = (int)Math.Round(v); apply(); }));
            CheckBox labels = Toggle("Labels", owner.Config.look.labels == true);
            Row(card, "Labels", "Show names under the closed folders.", labels);
            labels.Checked += delegate { owner.Config.look.labels = true; apply(); };
            labels.Unchecked += delegate { owner.Config.look.labels = false; apply(); };
            previews();

            card = Section(body, "Opened folders");
            Row(card, "Opacity", "Lower lets more of the wallpaper through.",
                Slider("Opacity", 40, 100, 1, owner.Config.look.opacity, v => v.ToString("0") + " %",
                    v => { owner.Config.look.opacity = (int)Math.Round(v); apply(); }));
            Row(card, "Corner rounding", "0 gives square corners.",
                Slider("Corner rounding", 0, 24, 1, owner.Config.look.corner, v => v.ToString("0") + " px",
                    v => { owner.Config.look.corner = (int)Math.Round(v); apply(); }));
            Row(card, "Icon size", "Of the icons inside.",
                Choice("Icon size", new[] { "Small", "Medium", "Large" }, Array.IndexOf(Look.IconSizes, owner.Config.look.iconSize),
                    i => { owner.Config.look.iconSize = Look.IconSizes[i]; apply(); }));
            Row(card, "View", "How the icons are laid out.",
                Choice("View", new[] { "Grid", "List" }, Array.IndexOf(Look.Views, owner.Config.look.view),
                    i => { owner.Config.look.view = Look.Views[i]; apply(); }));
            Row(card, "Opens", "Where a folder appears when you open it.",
                Choice("Opens", new[] { "Beside the icon", "In the middle" }, Array.IndexOf(Look.Places, owner.Config.look.openAt),
                    i => { owner.Config.look.openAt = Look.Places[i]; apply(); }));

            card = Section(body, "Motion and reset");
            Row(card, "Fade time", "How fast folders appear and disappear.",
                Slider("Fade time", 0, 600, 20, owner.Config.look.fadeMs, v => v < 1 ? "Off" : v.ToString("0") + " ms",
                    v => { owner.Config.look.fadeMs = (int)Math.Round(v); apply(); }));
            Confirm(card, "Reset appearance", "Put every choice on this page back to how it started.",
                "Reset", "Reset the whole appearance?", () =>
                {
                    owner.Config.look = new Look().Check();
                    owner.ApplyLook();
                    Paint();
                    Build();
                });
        }

        // ---- Folders

        Folder Selected() { return owner.Config.folders.FirstOrDefault(f => f.id == selectedId); }

        string Signature()
        {
            return string.Join("\n", owner.Config.folders.Select(f => string.Join("|", new object[]
                { f.id, f.name, f.apps.Count, f.color, f.view, f.sort, f.width > 0 || f.height > 0 })).ToArray());
        }

        void Folders(StackPanel body)
        {
            if (Selected() == null && owner.Config.folders.Count > 0) selectedId = owner.Config.folders[0].id;
            shown = Signature();
            StackPanel card = Section(body, "Your folders");
            folderList = new ListBox { Style = Res("List"), MaxHeight = 210 };
            AutomationProperties.SetName(folderList, "Folders");
            foreach (Folder f in owner.Config.folders)
            {
                ListBoxItem item = Option(f.name, FolderLine(f));
                item.Tag = f.id;
                folderList.Items.Add(item);
                if (f.id == selectedId) folderList.SelectedItem = item;
            }
            if (folderList.SelectedItem != null)
            {
                ListBox scrolled = folderList;
                Dispatcher.BeginInvoke(new Action(() => scrolled.ScrollIntoView(scrolled.SelectedItem)), DispatcherPriority.Loaded);
            }
            // A short list must not swallow the mouse wheel.
            ListBox list = folderList;
            list.PreviewMouseWheel += (s, e) =>
            {
                var inner = VisualTreeHelper.GetChild(list, 0) as ScrollViewer;
                if (inner == null || inner.ScrollableHeight > 0) return;
                e.Handled = true;
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta * 0.4);
            };
            if (folderList.Items.Count > 0) card.Children.Add(folderList);
            Button add = Button("New folder", "New folder", () =>
            {
                CommitName();
                var before = new HashSet<string>(owner.Config.folders.Select(f => f.id));
                owner.AddFolder();
                Folder made = owner.Config.folders.FirstOrDefault(f => !before.Contains(f.id));
                if (made != null) selectedId = made.id;
                Build();
            });
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 10, 0, 10);
            card.Children.Add(add);

            detail = new StackPanel();
            body.Children.Add(detail);
            folderList.SelectionChanged += delegate
            {
                var item = folderList.SelectedItem as ListBoxItem;
                if (item == null || (string)item.Tag == selectedId) return;
                CommitName();
                selectedId = (string)item.Tag;
                Detail();
            };
            Detail();
        }

        UIElement FolderLine(Folder f)
        {
            var line = new DockPanel();
            var dot = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = Theme.Accent(f), Margin = new Thickness(0, 0, 10, 0) };
            line.Children.Add(dot);
            TextBlock count = Faint(f.apps.Count == 1 ? "1 item" : f.apps.Count + " items");
            DockPanel.SetDock(count, Dock.Right);
            count.Margin = new Thickness(10, 0, 0, 0);
            line.Children.Add(count);
            line.Children.Add(new TextBlock { Text = f.name, TextTrimming = TextTrimming.CharacterEllipsis });
            return line;
        }

        // Redraws the list row of the selected folder, without rebuilding the list.
        void RefreshLine()
        {
            Folder f = Selected();
            // By id: the list may already have another row selected.
            var item = folderList == null ? null : folderList.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == selectedId);
            if (f == null || item == null) return;
            item.Content = FolderLine(f);
            AutomationProperties.SetName(item, f.name);
            shown = Signature();
        }

        void Detail()
        {
            nameBox = null;
            detail.Children.Clear();
            Folder folder = Selected();
            if (folder == null)
            {
                TextBlock hint = Faint(owner.Config.folders.Count == 0 ? "You have no folders yet." : "Select a folder to change it.");
                hint.Margin = new Thickness(0, 12, 0, 0);
                detail.Children.Add(hint);
                return;
            }
            string id = folder.id;
            // The folder may be gone, or replaced by a newer object, by the time something is clicked.
            Action<Action<Folder>> change = act =>
            {
                Folder f = owner.Config.folders.FirstOrDefault(x => x.id == id);
                if (f == null) { Build(); return; }
                act(f);
                owner.ApplyLook();
                RefreshLine();
            };

            StackPanel card = Section(detail, "Selected folder");
            var box = Field("Name", folder.name, 220);
            nameBox = box;
            nameWas = folder.name;
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) CommitName(); };
            box.LostKeyboardFocus += delegate
            {
                if (box != nameBox) return;
                CommitName();
                box.Text = nameWas;
            };
            Row(card, "Name", "Press Enter to rename.", box);
            Wide(card, "Colour", "Of this folder.",
                ColourPicker("Colour", folder.color, true, c => change(f => f.color = c)));
            string[] views = { null, "grid", "list" };
            Row(card, "Folder view", "When it is open.",
                Choice("Folder view", new[] { "General", "Grid", "List" },
                    folder.view == null ? 0 : Math.Max(0, Array.IndexOf(views, Look.OneOf(Look.Views, folder.view))),
                    i => change(f => f.view = views[i])));
            Row(card, "Sorting", "Manual keeps the order you drag them into.",
                Choice("Sorting", new[] { "Manual", "Name", "Type" }, Array.IndexOf(Look.Sorts, Look.OneOf(Look.Sorts, folder.sort)),
                    i => change(f => f.sort = i == 0 ? null : Look.Sorts[i])));
            if (folder.width > 0 || folder.height > 0)
                Row(card, "Reset size", "You resized this folder. Go back to the automatic size.",
                    Button("Reset size", "Reset size", () =>
                    {
                        change(f => f.width = f.height = 0);
                        Detail();
                    }));
            Confirm(card, "Remove folder", "Its icons return to the desktop. Nothing is deleted.",
                "Remove", "Remove this folder? Its icons return to the desktop and nothing is deleted.", () =>
                {
                    Folder f = Selected();
                    nameBox = null;
                    if (f != null) owner.RemoveFolder(f);
                    selectedId = null;
                    Build();
                });
        }

        // Saves what has been typed in any field of the page.
        void CommitName()
        {
            foreach (Action commit in commits.ToList()) commit();
            if (nameBox == null || nameBox.Text == nameWas) return;
            Folder f = Selected();
            string name = nameBox.Text.Trim();
            if (f == null || name.Length == 0) return;
            nameWas = nameBox.Text;   // first, so that it cannot run twice
            owner.Rename(f, name);
            nameWas = f.name;
            RefreshLine();
        }

        // ---- About

        void About(StackPanel body)
        {
            StackPanel card = Section(body, "NeatWindows");
            string[] how =
            {
                "Hold the hotkey at the desktop to show your folders, or double-click an empty spot.",
                "Double-click a folder to open it.",
                "Drop icons on a folder to put them away.",
                "Drag an icon out of a folder to take it back.",
                "Right-click a folder for more choices.",
                "Add clocks, notes and other widgets on the Widgets page.",
                "Right-click the empty desktop to make a new folder."
            };
            var lines = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
            foreach (string s in how) lines.Children.Add(new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
            card.Children.Add(lines);
            Updater updater = owner.Updater;
            Button act = updater.Found == null ? Button("Check for updates", "Check now", () => updater.Look(true))
                : Button("Update now", Installer.IsInstalled ? "Update now" : "Open the download page", updater.Install);
            if (updater.Found != null) act.Style = Res("Primary");
            act.IsEnabled = !updater.Busy;
            Row(card, "Version " + Updater.Running, updater.Status ?? "Updating keeps your settings, folders and widgets.", act);
            CheckBox look = Toggle("Look for updates", owner.Config.updates);
            look.Click += delegate { owner.Config.updates = look.IsChecked == true; owner.SaveSoon(); };
            Row(card, "Look for updates", "Asks github.com once a day. Nothing is installed without a click.", look);

            card = Section(body, "Help");
            Row(card, "Settings file", "Changes you save in it are picked up at once.",
                Button("Settings file", "Open in Notepad", () =>
                {
                    owner.Save();
                    Process.Start("notepad.exe", "\"" + Shortcuts.ConfigPath + "\"");
                }));
            Confirm(card, "Restore all desktop icons", "Show every file that NeatWindows has hidden.",
                "Restore", "Show all hidden files on the desktop again? Your folders stay as they are.",
                () => owner.RestoreAll());

            List<string> backups = owner.Backups().Take(6).ToList();
            if (backups.Count == 0) return;
            card = Section(body, "Earlier settings");
            foreach (string b in backups)
            {
                string file = b, what;
                try
                {
                    Config c = Config.Load(file);
                    what = c.folders.Count + (c.folders.Count == 1 ? " folder" : " folders") + " with "
                        + c.folders.Sum(f => f.apps.Count) + " icons in total, and "
                        + c.widgets.Count + (c.widgets.Count == 1 ? " widget." : " widgets.");
                }
                catch (Exception) { continue; }   // damaged: nothing to go back to
                string name = file.EndsWith("-before-restore.json") ? "Before you last went back"
                    : file.EndsWith("-before-restore-2.json") ? "Before the time before that"
                    : File.GetLastWriteTime(file).ToString("d MMMM yyyy, HH:mm");
                Confirm(card, name, what, "Go back",
                    "Go back to these folders, widgets and settings? Files that were not in a folder then return to the desktop, and no files are deleted. "
                    + "Widgets and saved presets made since then go away, with what was written in them. They are kept under \"Before you last went back\".",
                    () => owner.RestoreBackup(file));
            }
        }

        // ---- Building blocks

        Style Res(string key) { return (Style)root.Resources.MergedDictionaries[0][key]; }

        static TextBlock Faint(string text)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            return t;
        }

        static StackPanel Section(StackPanel body, string heading)
        {
            body.Children.Add(new TextBlock { Text = heading, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 20, 0, 8) });
            var rows = new StackPanel();
            var card = new Border { Child = rows, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(16, 0, 16, 0) };
            card.SetResourceReference(Border.BackgroundProperty, "Card");
            card.SetResourceReference(Border.BorderBrushProperty, "Line");
            body.Children.Add(card);
            return rows;
        }

        static StackPanel NewRow(StackPanel card)
        {
            var row = new StackPanel();
            var line = new Border { Child = row, Padding = new Thickness(0, 11, 0, 11), BorderThickness = new Thickness(0, card.Children.Count == 0 ? 0 : 1, 0, 0) };
            line.SetResourceReference(Border.BorderBrushProperty, "Line");
            card.Children.Add(line);
            return row;
        }

        static StackPanel Words(string name, string explain)
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap });
            TextBlock t = Faint(explain);
            t.FontSize = 12;
            words.Children.Add(t);
            return words;
        }

        // Name and explanation on the left, control on the right. Returns the row, to add notes under it.
        static Panel Row(StackPanel card, string name, string explain, FrameworkElement control)
        {
            StackPanel row = NewRow(card);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel words = Words(name, explain);
            words.Margin = new Thickness(0, 0, 16, 0);
            grid.Children.Add(words);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            row.Children.Add(grid);
            return row;
        }

        // For controls that need the whole width.
        static void Wide(StackPanel card, string name, string explain, FrameworkElement control)
        {
            StackPanel row = NewRow(card);
            row.Children.Add(Words(name, explain));
            control.Margin = new Thickness(0, 8, 0, 0);
            row.Children.Add(control);
        }

        // A button that asks first, inside the page.
        void Confirm(StackPanel card, string name, string explain, string verb, string question, Action yes)
        {
            Button first = Button(name, verb, null);
            var row = (StackPanel)Row(card, name, explain, first);
            var ask = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
            ask.Children.Add(new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            Button ok = null, no = null;
            Action done = () =>
            {
                ask.Visibility = Visibility.Collapsed;
                first.IsEnabled = true;
                first.Focus();
            };
            ok = Button("Confirm: " + name, verb, () => { done(); yes(); });
            ok.Style = Res("Primary");
            no = Button("Cancel: " + name, "Cancel", done);
            no.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(ok);
            buttons.Children.Add(no);
            ask.Children.Add(buttons);
            row.Children.Add(ask);
            first.Click += delegate
            {
                ask.Visibility = Visibility.Visible;
                first.IsEnabled = false;
                ask.UpdateLayout();
                no.Focus();
                ask.BringIntoView();
            };
        }

        static Button Button(string name, string text, Action click)
        {
            var b = new Button { Content = text };
            AutomationProperties.SetName(b, name);
            if (click != null) b.Click += delegate { click(); };
            return b;
        }

        static CheckBox Toggle(string name, bool on)
        {
            var c = new CheckBox { IsChecked = on };
            AutomationProperties.SetName(c, name);
            return c;
        }

        TextBox Field(string name, string text, double width)
        {
            var box = new TextBox { Text = text, Width = width };
            AutomationProperties.SetName(box, name);
            return box;
        }

        static ListBoxItem Option(string name, object content)
        {
            var item = new ListBoxItem { Content = content };
            AutomationProperties.SetName(item, name);
            return item;
        }

        ListBox Choice(string name, string[] options, int selected, Action<int> set)
        {
            var list = new ListBox { Style = Res("Segmented") };
            AutomationProperties.SetName(list, name);
            foreach (string o in options) list.Items.Add(Option(o, o));
            list.SelectedIndex = selected;
            list.SelectionChanged += delegate { if (list.SelectedIndex >= 0) set(list.SelectedIndex); };
            return list;
        }

        // The slider is filled before it is watched, so a value outside its range is not written back.
        static FrameworkElement Slider(string name, double min, double max, double step, double value,
            Func<double, string> show, Action<double> set)
        {
            var slider = new Slider
            {
                Minimum = min, Maximum = max, Value = value, Width = 160, TickFrequency = step, IsSnapToTickEnabled = true,
                SmallChange = step, LargeChange = step * 5, IsMoveToPointEnabled = true
            };
            AutomationProperties.SetName(slider, name);
            var text = new TextBlock { Text = show(value), Width = 56, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            slider.ValueChanged += delegate
            {
                text.Text = show(slider.Value);
                set(slider.Value);
            };
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(slider);
            both.Children.Add(text);
            return both;
        }

        // Swatches and a #RRGGBB field. With same, null means "Same as general".
        FrameworkElement ColourPicker(string name, string current, bool same, Action<string> set)
        {
            var list = new ListBox { Style = Res("Swatches") };
            AutomationProperties.SetName(list, name + " swatches");
            if (same)
            {
                ListBoxItem general = Option("Same as general", "Same as general");
                general.Style = Res("Segment");
                general.SetResourceReference(Control.BackgroundProperty, "Raised");
                general.Margin = new Thickness(0, 0, 8, 6);
                list.Items.Add(general);
            }
            foreach (string c in Theme.Swatches)
            {
                ListBoxItem item = Option(c, new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Theme.Frozen(Theme.Parse(c).Value) });
                item.Style = Res("Swatch");
                list.Items.Add(item);
            }
            int first = same ? 1 : 0;
            Func<string, int> find = c =>
            {
                if (c == null) return same ? 0 : -1;
                int i = Array.FindIndex(Theme.Swatches, s => s.Equals(c.Trim(), StringComparison.OrdinalIgnoreCase));
                return i < 0 ? -1 : i + first;
            };
            TextBox hex = Field(name, current ?? "", 90);
            hex.MaxLength = 7;
            hex.VerticalAlignment = VerticalAlignment.Top;
            string value = current;
            list.SelectedIndex = find(current);
            list.SelectionChanged += delegate
            {
                if (quiet || list.SelectedIndex < 0) return;
                value = same && list.SelectedIndex == 0 ? null : Theme.Swatches[list.SelectedIndex - first];
                quiet = true;
                hex.Text = value ?? "";
                quiet = false;
                set(value);
            };
            hex.TextChanged += delegate
            {
                if (quiet || Theme.Parse(hex.Text) == null) return;
                value = hex.Text.Trim().ToUpperInvariant();
                quiet = true;
                list.SelectedIndex = find(value);
                quiet = false;
                set(value);
            };
            hex.LostKeyboardFocus += delegate
            {
                quiet = true;
                hex.Text = value ?? "";
                quiet = false;
            };
            var all = new WrapPanel();
            all.Children.Add(list);
            var label = Faint("Hex");
            label.Margin = new Thickness(8, 6, 6, 0);
            var field = new StackPanel { Orientation = Orientation.Horizontal };   // so they wrap together
            field.Children.Add(label);
            field.Children.Add(hex);
            all.Children.Add(field);
            return all;
        }

        // ---- Colours

        [DllImport("dwmapi.dll")] internal static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        // Puts the theme's colours in the window's resources; everything drawn follows.
        void Paint()
        {
            var r = root.Resources;
            Color solid = ((SolidColorBrush)Theme.Solid).Color, accent = Theme.AccentOf(null);
            r["Bg"] = Theme.Solid;
            r["Side"] = Theme.Frozen(Theme.Mix(solid, Colors.Black, Theme.Dark ? 0.18 : 0.04));
            r["Card"] = Theme.Frozen(Theme.Mix(solid, Colors.White, Theme.Dark ? 0.035 : 0.7));
            r["Raised"] = Theme.Raised;
            r["Hover"] = Theme.Hover;
            r["Line"] = Theme.Line;
            r["Text"] = Theme.Text;
            r["Faint"] = Theme.Faint;
            r["Accent"] = Theme.Frozen(accent);
            r["OnAccent"] = accent.R * 0.299 + accent.G * 0.587 + accent.B * 0.114 > 150 ? Brushes.Black : Brushes.White;
            r["Picked"] = Theme.Selected(null);
            r["Warn"] = Theme.Frozen(Theme.Dark ? Color.FromRgb(240, 180, 90) : Color.FromRgb(150, 85, 0));
            PaintTitleBar();
        }

        void PaintTitleBar() { PaintTitleBar(this); }

        internal static void PaintTitleBar(Window window)
        {
            IntPtr h = new WindowInteropHelper(window).Handle;
            if (h == IntPtr.Zero) return;
            int dark = Theme.Dark ? 1 : 0;
            try
            {
                if (DwmSetWindowAttribute(h, 20, ref dark, 4) != 0) DwmSetWindowAttribute(h, 19, ref dark, 4);   // 19 on older Windows 10
            }
            catch (DllNotFoundException) { }
        }

        const string Styles = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Focus'>
    <Setter Property='Control.Template'><Setter.Value><ControlTemplate>
      <Rectangle Margin='-3' RadiusX='7' RadiusY='7' StrokeThickness='2' Stroke='{DynamicResource Text}'/>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style TargetType='Button'>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Background' Value='{DynamicResource Raised}'/>
    <Setter Property='Padding' Value='14,5'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Grid>
        <Border CornerRadius='5' Background='{TemplateBinding Background}' BorderBrush='{DynamicResource Line}' BorderThickness='1'/>
        <Border x:Name='over' CornerRadius='5' Background='{DynamicResource Hover}' Opacity='0'/>
        <ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='Center' VerticalAlignment='Center'/>
      </Grid>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='over' Property='Opacity' Value='1'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Primary' TargetType='Button' BasedOn='{StaticResource {x:Type Button}}'>
    <Setter Property='Background' Value='{DynamicResource Accent}'/>
    <Setter Property='Foreground' Value='{DynamicResource OnAccent}'/>
  </Style>

  <Style TargetType='CheckBox'>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
      <Grid Width='42' Height='22' Background='Transparent'>
        <Border x:Name='track' CornerRadius='11' Background='{DynamicResource Raised}' BorderBrush='{DynamicResource Faint}' BorderThickness='1'/>
        <Ellipse x:Name='knob' Width='14' Height='14' Margin='4,0' HorizontalAlignment='Left' Fill='{DynamicResource Faint}'/>
      </Grid>
      <ControlTemplate.Triggers>
        <Trigger Property='IsChecked' Value='True'>
          <Setter TargetName='track' Property='Background' Value='{DynamicResource Accent}'/>
          <Setter TargetName='track' Property='BorderBrush' Value='{DynamicResource Accent}'/>
          <Setter TargetName='knob' Property='Fill' Value='{DynamicResource OnAccent}'/>
          <Setter TargetName='knob' Property='HorizontalAlignment' Value='Right'/>
        </Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style x:Key='Clear' TargetType='RepeatButton'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'>
      <Border Background='Transparent'><Border Height='4' CornerRadius='2' Background='{TemplateBinding Background}'/></Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='Slider'>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Slider'>
      <Track x:Name='PART_Track' Height='22'>
        <Track.DecreaseRepeatButton>
          <RepeatButton Style='{StaticResource Clear}' Command='Slider.DecreaseLarge' Background='{DynamicResource Accent}'/>
        </Track.DecreaseRepeatButton>
        <Track.IncreaseRepeatButton>
          <RepeatButton Style='{StaticResource Clear}' Command='Slider.IncreaseLarge' Background='{DynamicResource Line}'/>
        </Track.IncreaseRepeatButton>
        <Track.Thumb>
          <Thumb Width='16' Height='16'><Thumb.Template><ControlTemplate TargetType='Thumb'>
            <Ellipse Fill='{DynamicResource Accent}' Stroke='{DynamicResource Text}' StrokeThickness='1'/>
          </ControlTemplate></Thumb.Template></Thumb>
        </Track.Thumb>
      </Track>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style TargetType='TextBox'>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='CaretBrush' Value='{DynamicResource Text}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
      <Border x:Name='edge' CornerRadius='5' Background='{DynamicResource Raised}' BorderBrush='{DynamicResource Line}' BorderThickness='1' Padding='6,4'>
        <ScrollViewer x:Name='PART_ContentHost'/>
      </Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='edge' Property='BorderBrush' Value='{DynamicResource Text}'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <!-- One choice: in the page list, the folder list, segmented buttons and style pictures. -->
  <Style x:Key='Segment' TargetType='ListBoxItem'>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Padding' Value='11,4'/>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
      <Border x:Name='back' CornerRadius='5' Background='{TemplateBinding Background}' BorderBrush='Transparent' BorderThickness='1' Padding='{TemplateBinding Padding}'>
        <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/>
      </Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='back' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
        <Trigger Property='IsSelected' Value='True'>
          <Setter TargetName='back' Property='Background' Value='{DynamicResource Picked}'/>
          <Setter TargetName='back' Property='BorderBrush' Value='{DynamicResource Accent}'/>
        </Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Swatch' TargetType='ListBoxItem'>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Margin' Value='0,0,2,6'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
      <Border x:Name='ring' CornerRadius='14' Background='Transparent' BorderBrush='Transparent' BorderThickness='2' Padding='2'>
        <ContentPresenter/>
      </Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsSelected' Value='True'><Setter TargetName='ring' Property='BorderBrush' Value='{DynamicResource Text}'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style x:Key='Segmented' TargetType='ListBox'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='ItemContainerStyle' Value='{StaticResource Segment}'/>
    <Setter Property='ItemsPanel'><Setter.Value><ItemsPanelTemplate><StackPanel Orientation='Horizontal'/></ItemsPanelTemplate></Setter.Value></Setter>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBox'>
      <Border CornerRadius='7' Background='{DynamicResource Raised}' Padding='2'><ItemsPresenter/></Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Swatches' TargetType='ListBox'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='ItemsPanel'><Setter.Value><ItemsPanelTemplate><WrapPanel/></ItemsPanelTemplate></Setter.Value></Setter>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBox'><ItemsPresenter/></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Tiles' TargetType='ListBox' BasedOn='{StaticResource Swatches}'>
    <Setter Property='ItemContainerStyle'><Setter.Value>
      <Style TargetType='ListBoxItem' BasedOn='{StaticResource Segment}'>
        <Setter Property='Padding' Value='4'/>
        <Setter Property='Margin' Value='0,0,4,4'/>
      </Style>
    </Setter.Value></Setter>
  </Style>
  <Style x:Key='Nav' TargetType='ListBox' BasedOn='{StaticResource Swatches}'>
    <Setter Property='ItemsPanel'><Setter.Value><ItemsPanelTemplate><StackPanel/></ItemsPanelTemplate></Setter.Value></Setter>
    <Setter Property='ItemContainerStyle'><Setter.Value>
      <Style TargetType='ListBoxItem' BasedOn='{StaticResource Segment}'>
        <Setter Property='Padding' Value='12,7'/>
        <Setter Property='Margin' Value='0,0,0,3'/>
      </Style>
    </Setter.Value></Setter>
  </Style>
  <!-- Scrolls by itself when there are many folders. -->
  <Style x:Key='List' TargetType='ListBox'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Margin' Value='-8,8,-8,0'/>
    <Setter Property='ScrollViewer.HorizontalScrollBarVisibility' Value='Disabled'/>
    <Setter Property='ItemsPanel'><Setter.Value><ItemsPanelTemplate><StackPanel/></ItemsPanelTemplate></Setter.Value></Setter>
    <Setter Property='ItemContainerStyle'><Setter.Value>
      <Style TargetType='ListBoxItem' BasedOn='{StaticResource Segment}'>
        <Setter Property='Padding' Value='8,6'/>
        <Setter Property='Margin' Value='3,1'/>
        <Setter Property='HorizontalContentAlignment' Value='Stretch'/>
      </Style>
    </Setter.Value></Setter>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBox'>
      <ScrollViewer Focusable='False' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'><ItemsPresenter/></ScrollViewer>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='10'/>
    <Setter Property='MinWidth' Value='10'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
      <Track x:Name='PART_Track' IsDirectionReversed='True' Margin='2'>
        <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/></Track.DecreaseRepeatButton>
        <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>
        <Track.Thumb>
          <Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
            <Border CornerRadius='3' Background='{DynamicResource Line}'/>
          </ControlTemplate></Thumb.Template></Thumb>
        </Track.Thumb>
      </Track>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }
}
