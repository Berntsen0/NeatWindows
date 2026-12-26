// The guide that connects the Discord app, one step at a time with a picture of each. What is typed
// is checked before going on, so a wrong ID or link is noticed at once. Each picture has the thing to
// click ringed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NeatWindows
{
    class DiscordSetup : Window
    {
        const string Portal = "https://discord.com/developers/applications";
        const string Redirect = "http://localhost";
        static readonly string[] Titles =
        {
            "Open the Developer Portal", "Make an application", "Add the redirect address", "Turn on Public Client",
            "Paste the Application ID", "Turn on Developer Mode", "Choose the people", "Sign in"
        };

        readonly Controller owner;
        readonly Func<string> app, people;
        readonly Action<string> setApp, setPeople;
        readonly StackPanel body = new StackPanel();
        readonly TextBlock count = new TextBlock(), title = new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        readonly StackPanel dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly Button back = Make("Back", "Back"), next = Make("Next", "Next");
        readonly DispatcherTimer watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        int step;

        public DiscordSetup(Controller owner, ResourceDictionary look, Func<string> app, Action<string> setApp,
            Func<string> people, Action<string> setPeople)
        {
            this.owner = owner;
            this.app = app; this.setApp = setApp;
            this.people = people; this.setPeople = setPeople;
            Title = "Connect Discord";
            Icon = AppIcon.Window();
            Width = 920;
            Height = 820;
            MinWidth = 600;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            SourceInitialized += delegate
            {
                int dark = Theme.Dark ? 1 : 0;
                IntPtr h = new WindowInteropHelper(this).Handle;
                if (SettingsWindow.DwmSetWindowAttribute(h, 20, ref dark, 4) != 0) SettingsWindow.DwmSetWindowAttribute(h, 19, ref dark, 4);
            };

            var root = new DockPanel();
            root.Resources.MergedDictionaries.Add(look);
            root.SetResourceReference(Panel.BackgroundProperty, "Bg");
            root.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text");
            System.Windows.Documents.TextElement.SetFontFamily(root, new FontFamily("Segoe UI"));
            System.Windows.Documents.TextElement.SetFontSize(root, 13);
            TextOptions.SetTextFormattingMode(root, TextFormattingMode.Display);

            var head = new StackPanel { Margin = new Thickness(24, 18, 24, 12) };
            count.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            head.Children.Add(count);
            head.Children.Add(title);
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var foot = new DockPanel { Margin = new Thickness(24, 12, 24, 18) };
            DockPanel.SetDock(next, Dock.Right);
            DockPanel.SetDock(back, Dock.Left);
            next.MinWidth = back.MinWidth = 100;
            foot.Children.Add(next);
            foot.Children.Add(back);
            dots.HorizontalAlignment = HorizontalAlignment.Center;
            foot.Children.Add(dots);
            DockPanel.SetDock(foot, Dock.Bottom);
            root.Children.Add(foot);

            body.Margin = new Thickness(24, 0, 24, 0);
            root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            Content = root;
            next.Style = (Style)root.FindResource("Primary");

            back.Click += delegate { step--; Draw(); };
            next.Click += delegate
            {
                if (step == Titles.Length - 1) { Close(); return; }
                step++;
                Draw();
            };
            // Someone who has done the first part is taken to where they got to.
            if (ValidId(app())) step = Items().Count > 0 ? 7 : 5;
            watch.Tick += delegate { if (status != null) status(); };
            watch.Start();
            Closed += delegate { watch.Stop(); };
            Draw();
        }

        Action status;   // what the last step looks at again and again

        static bool ValidId(string id) { return Regex.IsMatch((id ?? "").Trim(), @"^\d{15,22}$"); }

        static Button Make(string name, string text)
        {
            var b = new Button { Content = text };
            AutomationProperties.SetName(b, name);
            return b;
        }

        void Draw()
        {
            status = null;
            body.Children.Clear();
            count.Text = "Step " + (step + 1) + " of " + Titles.Length;
            title.Text = Titles[step];
            back.Visibility = step == 0 ? Visibility.Hidden : Visibility.Visible;
            next.Content = step == Titles.Length - 1 ? "Close" : "Next";
            next.IsEnabled = true;
            dots.Children.Clear();
            for (int i = 0; i < Titles.Length; i++)
            {
                var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(3, 0, 3, 0) };
                dot.SetResourceReference(Border.BackgroundProperty, i <= step ? "Accent" : "Line");
                dots.Children.Add(dot);
            }
            if (step == 0) OpenPortal();
            else if (step == 1) NewApplication();
            else if (step == 2) AddRedirect();
            else if (step == 3) PublicClient();
            else if (step == 4) ApplicationId();
            else if (step == 5) DeveloperMode();
            else if (step == 6) People();
            else SignIn();
        }

        // ---- The steps

        void OpenPortal()
        {
            Say("Click the button below. Your browser opens Discord's page for developers. Sign in with your own Discord account.");
            Button open = Make("Open Developer Portal", "Open Developer Portal");
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.Click += delegate
            {
                try { Process.Start(new ProcessStartInfo(Portal) { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception) { owner.Tell("The browser could not be opened. Go to " + Portal); }
            };
            Put(open);
            Shots("The page that opens. New Application is at the top right.", "new-application");
            Tip("This is only for signing in your own copy. It is free, and you do not need to know any programming.");
        }

        void NewApplication()
        {
            Say("Click New Application at the top right. Type any name, such as NeatWindows, tick the box to accept Discord's terms and click Create.");
            Shots("Tick the box (1), then click Create (2).", "create");
            Tip("Discord may ask if you are human first: tick that box. Make your own application, as one made by someone else may not let you sign in.");
        }

        void AddRedirect()
        {
            Say("In the menu on the left, click OAuth2. Under Redirects, click Add Redirect and paste this address:");
            var copy = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left };
            var field = new TextBox { Text = Redirect, IsReadOnly = true, Width = 190 };
            AutomationProperties.SetName(field, "Redirect to add");
            Button button = Make("Copy address", "Copy");
            button.Margin = new Thickness(8, 0, 0, 0);
            button.Click += delegate
            {
                try { Clipboard.SetText(Redirect); button.Content = "Copied"; }
                catch (ExternalException) { button.Content = "Select and copy it by hand"; }
            };
            copy.Children.Add(field);
            copy.Children.Add(button);
            Put(copy);
            Shots("Click OAuth2 (1), then Add Redirect (2), and paste the address in the new line (3).", "add-redirect", "redirect");
            Tip("Type it exactly: http, not https, and no slash at the end.");
        }

        void PublicClient()
        {
            Say("Stay on the OAuth2 page. Turn on Public Client, then click Save Changes in the bar that appears at the bottom.");
            Shots("Turn the switch on (1), then click Save Changes (2).", "public-client");
            Tip("If you forget to save, signing in fails at the last step. Come back here if that happens.");
        }

        void ApplicationId()
        {
            Say("In the menu on the left, click General Information. Under Application ID click Copy, then paste it in the box here.");
            Shots("Click General Information (1), then Copy under Application ID (2). Not the Public Key below it.", "application-id");
            var box = new TextBox { Text = app() };
            AutomationProperties.SetName(box, "Application ID");
            Put(box);
            TextBlock verdict = Put(new TextBlock { TextWrapping = TextWrapping.Wrap });
            Action check = () =>
            {
                string id = box.Text.Trim();
                bool good = ValidId(id);
                Verdict(verdict, good, good ? "That looks right."
                    : id.Length == 0 ? "Paste it with Ctrl + V."
                    : !id.All(char.IsDigit) ? "An Application ID has only digits. The Public Key and the Client Secret are something else."
                    : "That is too short or too long. Copy it again with the Copy button.");
                next.IsEnabled = good;
                if (good && id != app()) setApp(id);
            };
            box.TextChanged += delegate { check(); };
            check();
        }

        void DeveloperMode()
        {
            Say("This is in the Discord app, not the browser. Click the cogwheel at the bottom left, beside your name, to open User Settings.");
            Shots("The cogwheel (1).", "cogwheel");
            Say("Scroll to the bottom of the menu on the left and click Developer. Then turn on Developer Mode, and close the settings.");
            Shots("Developer (2), then the Developer Mode switch (3).", "developer-mode");
            Tip("Already on? Then just click Next.");
        }

        // What is under People now, one "name = link" each.
        List<string> Items()
        {
            return (people() ?? "").Split(new[] { ',', ';', '\n' }).Select(s => s.Trim()).Where(s => Discord.Chosen(s).Count > 0).ToList();
        }

        void People()
        {
            Say("In the Discord app, open a direct message with the person. Right-click any message in it and choose Copy Message Link. Then add them here.");
            Shots("The menu of a message, in the Discord app.", "message-menu");
            var name = new TextBox();
            AutomationProperties.SetName(name, "Person's name");
            var link = new TextBox();
            AutomationProperties.SetName(link, "Message link");
            Put(Faint("Name, as you want it shown"));
            Put(name);
            Put(Faint("Message link (Ctrl + V)"));
            Put(link);
            Button add = Make("Add person", "Add person");
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 8, 0, 0);
            Put(add);
            TextBlock verdict = Put(new TextBlock { TextWrapping = TextWrapping.Wrap });
            var list = Put(new StackPanel());

            Action<List<string>> save = null;
            Action show = () =>
            {
                List<string> items = Items();
                list.Children.Clear();
                foreach (string each in items)
                {
                    string item = each;
                    var chosen = Discord.Chosen(item)[0];
                    string who = chosen.Value.Length > 0 ? chosen.Value : "Direct message " + chosen.Key;
                    var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
                    Button remove = Make("Remove " + who, "Remove");
                    remove.Click += delegate { save(Items().Where(i => i != item).ToList()); };
                    DockPanel.SetDock(remove, Dock.Right);
                    row.Children.Add(remove);
                    row.Children.Add(new TextBlock { Text = "\u2713  " + who, VerticalAlignment = VerticalAlignment.Center });
                    list.Children.Add(row);
                }
                next.IsEnabled = items.Count > 0;
            };
            save = items => { setPeople(string.Join(", ", items.ToArray())); show(); };
            Func<string> problem = () =>
            {
                string text = link.Text.Trim();
                if (text.Length == 0) return "";
                var found = Discord.Chosen("x = " + text);
                if (found.Count == 0)
                    return text.Contains("/channels/") ? "That link is from a server. Copy it from a direct message."
                        : "That is not a message link. It starts with https://discord.com/channels/@me/";
                if (Items().Any(i => Discord.Chosen(i)[0].Key == found[0].Key)) return "This person is already in the list.";
                return Items().Count >= 10 ? "Discord allows ten at most. Remove one first." : null;
            };
            Action check = () =>
            {
                string wrong = problem();
                add.IsEnabled = wrong == null;
                Verdict(verdict, wrong == null, wrong ?? "That link works. Click Add person.");
                verdict.Visibility = wrong == "" ? Visibility.Collapsed : Visibility.Visible;
            };
            link.TextChanged += delegate { check(); };
            add.Click += delegate
            {
                string who = Regex.Replace(name.Text, "[,;=\r\n]", " ").Trim(), where = link.Text.Trim();
                List<string> items = Items();
                items.Add(who.Length > 0 ? who + " = " + where : where);
                name.Text = link.Text = "";
                save(items);
            };
            check();
            show();
            Tip("No Copy Message Link in your menu? Go back a step and turn on Developer Mode.");
        }

        void SignIn()
        {
            Say("Make sure the Discord app is open on this PC (not only in a browser). Click Sign in, then click Authorize in the window Discord shows.");
            Picture("Discord",
                Text("NeatWindows wants to access your account", 13, true),
                Text("\u2713 Read your messages    \u2713 See who is in a call", 12, false),
                AtRight(Ringed(Fake("Authorize", Blue))));
            Button sign = Make("Sign in", "Sign in");
            sign.HorizontalAlignment = HorizontalAlignment.Left;
            sign.Click += delegate { Discord.SignIn(); };
            Put(sign);
            TextBlock verdict = Put(new TextBlock { TextWrapping = TextWrapping.Wrap });
            status = () =>
            {
                var chosen = Discord.Chosen(people());
                string id = app().Trim();
                if (!ValidId(id) || chosen.Count == 0)
                {
                    sign.IsEnabled = false;
                    Verdict(verdict, false, "The Application ID or the people are missing. Go back.");
                    return;
                }
                Discord.Listen(id, chosen.Select(c => c.Key));
                DiscordState state = Discord.State;
                sign.IsEnabled = state == DiscordState.NeedsSignIn;
                Verdict(verdict, state == DiscordState.Connected,
                    state == DiscordState.Connected ? "Connected. You are done."
                    : state == DiscordState.NoDiscord ? "Discord is not running. Open the Discord app; this is tried again by itself."
                    : state == DiscordState.NeedsSignIn ? (Discord.Refused.Length == 0 ? "Ready. Click Sign in." : "Signing in did not work: " + Discord.Refused
                        + "\nCheck step 3 (the address) and step 4 (Public Client, saved), then click Sign in again.")
                    : state == DiscordState.SigningIn ? "Now click Authorize in Discord."
                    : state == DiscordState.Failed ? "Could not connect: " + Discord.Failure
                        + "\nCheck step 3 (the address), step 4 (Public Client, saved) and step 5 (the ID). This is tried again by itself."
                    : "Connecting to Discord...");
            };
            status();
        }

        // ---- Building the page

        T Put<T>(T element) where T : FrameworkElement
        {
            if (element.Margin == new Thickness()) element.Margin = new Thickness(0, 8, 0, 0);
            body.Children.Add(element);
            return element;
        }

        void Say(string words) { Put(new TextBlock { Text = words, TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 0, 0, 2) }); }

        static TextBlock Faint(string words)
        {
            var t = new TextBlock { Text = words, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            return t;
        }

        void Tip(string words) { Put(Faint(words)).Margin = new Thickness(0, 12, 0, 8); }

        static void Verdict(TextBlock t, bool good, string words)
        {
            t.Text = words;
            t.SetResourceReference(TextBlock.ForegroundProperty, good ? "Accent" : "Warn");
        }

        // ---- The pictures: cut from screenshots of Discord with nothing personal in them (pictures\),
        // and built into the program. The last step has no screenshot and is drawn.

        const string Blue = "#5865F2";

        static Brush Paint(string colour) { return Theme.Frozen((Color)ColorConverter.ConvertFromString(colour)); }

        static Image Shot(string name)
        {
            var picture = new BitmapImage();
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name + ".png"))
            {
                picture.BeginInit();
                picture.CacheOption = BitmapCacheOption.OnLoad;
                picture.StreamSource = stream;
                picture.EndInit();
            }
            // Never larger than it was taken, so that it stays sharp.
            return new Image
            {
                Source = picture, MaxWidth = picture.PixelWidth, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 8, 0, 0)
            };
        }

        void Shots(string about, params string[] names)
        {
            var inside = new StackPanel();
            foreach (string name in names) inside.Children.Add(Shot(name));
            Frame(about, inside);
        }

        void Picture(string heading, params UIElement[] parts)
        {
            var inside = new StackPanel();
            foreach (UIElement part in parts) inside.Children.Add(part);
            Frame(heading, inside);
        }

        void Frame(string heading, StackPanel inside)
        {
            TextBlock top = Text(heading, 12, false);
            top.Margin = new Thickness();
            top.Opacity = 0.7;
            inside.Children.Insert(0, top);
            var frame = new Border
            {
                Background = Paint("#313338"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 12),
                Child = inside, IsHitTestVisible = false, Focusable = false, Margin = new Thickness(0, 12, 0, 4)
            };
            AutomationProperties.SetName(frame, "Picture");
            Put(frame);
        }

        static TextBlock Text(string words, double size, bool bold)
        {
            return new TextBlock
            {
                Text = words, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.White, Margin = new Thickness(0, 5, 0, 0), VerticalAlignment = VerticalAlignment.Center
            };
        }

        static Border Fake(string words, string colour)
        {
            TextBlock t = Text(words, 12, true);
            t.Margin = new Thickness();
            return new Border { Background = Paint(colour), CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 5, 12, 5), Child = t };
        }

        // The thing to click: a yellow ring and an arrow beside it.
        static FrameworkElement Ringed(FrameworkElement what)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            what.Margin = new Thickness();
            line.Children.Add(new Border { BorderBrush = Paint("#FFD23F"), BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(7), Padding = new Thickness(2), Child = what });
            TextBlock arrow = Text("\u2190 here", 13, true);
            arrow.Foreground = Paint("#FFD23F");
            arrow.Margin = new Thickness(6, 0, 0, 0);
            line.Children.Add(arrow);
            return line;
        }

        static FrameworkElement AtRight(FrameworkElement e) { e.HorizontalAlignment = HorizontalAlignment.Right; return e; }
    }
}
