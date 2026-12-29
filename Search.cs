// Finds files and apps by name: what is in the folders, and the installed apps. The small window for it opens from the
// desktop menu, with --search, or by typing at the desktop while the folders show. Our Start menu uses the same list.
// After a "!" the window finds almost any file on the PC instead (FileIndex).
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    static class Finder
    {
        // What is in the folders. A file that is in two of them is listed once.
        public static List<StartApp> Filed(Config config)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return (from f in config.folders
                    from path in f.apps
                    where seen.Add(path)
                    select new StartApp { Name = Icons.NameOf(path), Path = path, Folder = f }).ToList();
        }

        // Those whose name fits, the best first. What is in a folder goes before an installed app that fits as well,
        // and takes the place of one with the same name.
        public static List<StartApp> Find(List<StartApp> filed, IEnumerable<StartApp> installed, string wanted)
        {
            var names = new HashSet<string>(filed.Select(a => a.Name), StringComparer.CurrentCultureIgnoreCase);
            return filed.Concat(installed.Where(a => !names.Contains(a.Name)))
                .Select(a => new { a, rank = Rank(a.Name, wanted) }).Where(x => x.rank >= 0)
                .OrderBy(x => x.rank).ThenBy(x => x.a.Folder == null).ThenBy(x => x.a.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(x => x.a).ToList();
        }

        const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;   // e finds é

        // How well a name fits what was typed: 0 is best, -1 does not fit.
        public static int Rank(string name, string wanted)
        {
            CompareInfo compare = CultureInfo.CurrentCulture.CompareInfo;
            if (compare.IsPrefix(name, wanted, Loose)) return 0;
            // Where its words start: after a space or a sign, at a capital after a small letter, and at a number.
            var starts = new List<int>();
            for (int i = 0; i < name.Length; i++)
                if (char.IsLetterOrDigit(name[i]) && (i == 0 || !char.IsLetterOrDigit(name[i - 1])
                    || char.IsUpper(name[i]) && char.IsLower(name[i - 1]) || char.IsDigit(name[i]) && !char.IsDigit(name[i - 1])))
                    starts.Add(i);
            Func<string, bool> startsWord = w => starts.Any(i => compare.IsPrefix(name.Substring(i), w, Loose));
            if (startsWord(wanted)) return 1;
            string[] words = wanted.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 1 && words.All(startsWord)) return 2;
            // Its first letters: "gta" finds Grand Theft Auto.
            if (wanted.Length > 1 && compare.IsPrefix(new string(starts.Select(i => name[i]).ToArray()), wanted, Loose)) return 3;
            if (compare.IndexOf(name, wanted, Loose) >= 0) return 4;
            return words.Length > 1 && words.All(w => compare.IndexOf(name, w, Loose) >= 0) ? 5 : -1;
        }
    }

    // A text box with the best matches under it. Unlike the folders it is above all apps, because the user asked for it
    // and is typing in it. It closes as soon as the user goes elsewhere.
    class SearchWindow : Window
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        const double Wide = 560, Field = 52, Line = 36 /* as in the list's style */, Edge = 24 /* room for the shadow */;
        const int Most = 9;            // results in view; the others scroll
        const int Settling = 500;      // milliseconds

        readonly Controller owner;
        readonly TextBox box = new TextBox();
        readonly TextBlock prompt = new TextBlock { Text = "Search folders and apps, or ! for all files", IsHitTestVisible = false };
        readonly ListBox list = new ListBox();
        readonly ObservableCollection<StartRow> rows = new ObservableCollection<StartRow>();
        readonly List<StartApp> filed;
        readonly IntPtr before = GetForegroundWindow();
        readonly Stopwatch age = new Stopwatch();   // since it opened
        readonly DispatcherTimer settle = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(30) };
        readonly Border panel = new Border();
        ContextMenu menu;
        bool closing, ready;

        // For a search of all files.
        readonly DispatcherTimer again = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(400) };
        volatile int asked;            // goes up with each change of the text, so that late answers are not used
        string shown;                  // what the files in the list were found with

        // Once, when what is typed arrives in the text box.
        public event Action Ready;

        public SearchWindow(Controller owner, string text)
        {
            this.owner = owner;
            filed = Finder.Filed(owner.Config);
            Title = "NeatWindows search";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Native.HideFromAltTab(this);

            // On the monitor with the mouse, a bit above the middle.
            double scale = Glass.Scale();
            System.Drawing.Rectangle work = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
            Width = Wide + 2 * Edge;
            Height = Field + Most * Line + 8 + 2 * Edge;
            Left = work.Left / scale + (work.Width / scale - Width) / 2;
            Top = work.Top / scale + Math.Max(0, (work.Height / scale - Height) * 0.3);

            Build();
            box.Text = text;
            box.CaretIndex = text.Length;
            Fill();

            Loaded += delegate
            {
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(100)));
                age.Start();
                TakeKeyboard();
                settle.Start();
            };
            // In its first moment the window that was in front may take the keyboard back. That is not the user leaving.
            settle.Tick += delegate { if (age.ElapsedMilliseconds > Settling) settle.Stop(); else TakeKeyboard(); };
            Action left = () => { if (age.ElapsedMilliseconds > Settling) Dismiss(false); };
            Deactivated += delegate { left(); };
            Native.WhenLeft(this, left);
            Closing += delegate { closing = true; settle.Stop(); again.Stop(); asked++; };
            again.Tick += delegate { again.Stop(); AskFiles(); };
            PreviewKeyDown += Keys;
            // Apps installed since the last time, or all of them if this is the first.
            StartApps.Refresh(() => Dispatcher.BeginInvoke(new Action(() => { if (!closing && !AllFiles && list.SelectedIndex <= 0) Fill(); })));
        }

        void Build()
        {
            TextBlock glass = Menus.Symbol("\uE721");
            glass.Foreground = Theme.Faint;
            glass.FontSize = 18;
            glass.VerticalAlignment = VerticalAlignment.Center;
            glass.Margin = new Thickness(18, 0, 12, 0);
            box.Background = Brushes.Transparent;
            box.BorderThickness = new Thickness(0);
            box.Foreground = Theme.Text;
            box.CaretBrush = Theme.Text;
            box.FontSize = 18;
            box.VerticalContentAlignment = VerticalAlignment.Center;
            box.TextChanged += delegate { Fill(); };
            AutomationProperties.SetName(box, "Search");
            AutomationProperties.SetAutomationId(box, "find");
            prompt.Foreground = Theme.Faint;
            prompt.FontSize = 18;
            prompt.VerticalAlignment = VerticalAlignment.Center;
            prompt.Margin = new Thickness(3, 0, 0, 0);

            var field = new DockPanel { Height = Field };
            DockPanel.SetDock(glass, Dock.Left);
            field.Children.Add(glass);
            var typed = new Grid { Margin = new Thickness(0, 0, 14, 0) };
            typed.Children.Add(prompt);
            typed.Children.Add(box);
            field.Children.Add(typed);

            ResourceDictionary look = StartMenu.ListLook(Theme.Text, Theme.Faint, Theme.Hover, Theme.Selected(null));
            Resources.MergedDictionaries.Add(look);
            list.Style = (Style)look["List"];
            list.ItemContainerStyle = (Style)look["Row"];
            list.ItemTemplate = (DataTemplate)look["Line"];
            list.ItemsSource = rows;
            list.PreviewMouseLeftButtonUp += (s, e) => { StartRow row = StartMenu.RowAt(list, e.OriginalSource); if (row != null) Open(row.App, false); };
            list.PreviewMouseRightButtonUp += (s, e) => { StartRow row = StartMenu.RowAt(list, e.OriginalSource); if (row != null && row.App != null) RowMenu(row.App); e.Handled = true; };

            var stack = new StackPanel();
            stack.Children.Add(field);
            stack.Children.Add(list);
            // The shadow has an element of its own: an effect on the panel would make its text less sharp.
            var corner = new CornerRadius(Theme.Look.corner);
            var shade = new Border
            {
                CornerRadius = corner, Background = Theme.Solid,
                Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 5, Direction = 270, Opacity = 0.45 }
            };
            panel.CornerRadius = corner;
            panel.BorderBrush = Theme.Line;
            panel.BorderThickness = new Thickness(1);
            panel.Background = Theme.Solid;
            panel.Child = stack;
            var root = new Grid { Margin = new Thickness(Edge), VerticalAlignment = VerticalAlignment.Top };
            root.Children.Add(shade);
            root.Children.Add(panel);
            Content = root;
        }

        void TakeKeyboard()
        {
            if (closing) return;
            Native.TakeKeyboard(this, box);
            if (ready || !box.IsKeyboardFocused || GetForegroundWindow() != new WindowInteropHelper(this).Handle) return;
            ready = true;
            if (Ready != null) Ready();
        }

        // Closes it. Without back another window has the keyboard already, or gets it from the click that closes this one.
        public void Dismiss(bool back)
        {
            if (closing) return;
            closing = true;
            if (back) DesktopLayer.GiveBack(this, before);
            Close();
        }

        // A mouse button went down somewhere.
        public void Pressed(Point at)
        {
            if (closing || PresentationSource.FromVisual(panel) == null || menu != null && menu.IsOpen) return;
            if (!new Rect(panel.RenderSize).Contains(panel.PointFromScreen(at))) Dismiss(false);
        }

        void Fill()
        {
            string wanted = box.Text.Trim();
            prompt.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            asked++;
            again.Stop();
            if (AllFiles) { FillFiles(); return; }
            shown = null;
            rows.Clear();
            if (wanted.Length > 0)
            {
                foreach (StartApp a in Finder.Find(filed, StartApps.Flat(StartApps.Known), wanted)) rows.Add(new StartRow { Name = a.Name, App = a });
                if (rows.Count == 0) rows.Add(new StartRow { Name = "Nothing found" });
                list.SelectedIndex = rows[0].App == null ? -1 : 0;
                list.ScrollIntoView(rows[0]);
            }
            SetHeight();
        }

        void SetHeight()
        {
            list.Height = Math.Min(Most, rows.Count) * Line;
            list.Margin = new Thickness(6, 0, 6, rows.Count == 0 ? 0 : 6);
        }

        // ---- All files: what is typed starts with "!" ----

        bool AllFiles { get { return box.Text.TrimStart().StartsWith("!"); } }
        string WantedFile { get { return box.Text.TrimStart().Substring(1).Trim(); } }

        void FillFiles()
        {
            // What was found for the text before stays until there is something new. Else the list flickers with each key.
            bool nothing = new FileIndex.Wish(WantedFile).Words.Length == 0;
            if (nothing || shown == null)
            {
                shown = null;
                rows.Clear();
                rows.Add(new StartRow { Name = nothing ? "Type part of a name.   name\\  finds only folders,   e:\\ name  looks on one drive" : "Searching..." });
                SetHeight();
            }
            AskFiles();   // also without a name: then the drives are read meanwhile
        }

        void AskFiles()
        {
            int mine = asked;
            string wanted = WantedFile;
            ThreadPool.QueueUserWorkItem(delegate
            {
                FileIndex.Result found = null;
                // An error on this thread would end the program and leave its files hidden.
                try { found = FileIndex.Find(wanted, () => mine != asked); }
                catch (Exception) { }
                if (found != null) Dispatcher.BeginInvoke(new Action(() => { if (mine == asked && !closing && new FileIndex.Wish(wanted).Words.Length > 0) ShowFiles(wanted, found); }));
            });
        }

        void ShowFiles(string wanted, FileIndex.Result found)
        {
            bool first = shown != wanted;
            List<StartApp> old = rows.Where(r => r.App != null).Select(r => r.App).ToList(), files = found.Files;
            // While the drives are read more comes in. Nothing may then move that the user is about to open: it goes below.
            if (!first && old.Count > 0 && (list.SelectedIndex > 0 || list.IsMouseOver || menu != null && menu.IsOpen))
            {
                var there = new HashSet<string>(old.Select(a => a.Path));
                files = old.Concat(files.Where(a => !there.Contains(a.Path))).ToList();
            }
            shown = wanted;
            int same = 0;
            while (same < files.Count && same < old.Count && files[same].Path == old[same].Path) same++;
            while (rows.Count > same) rows.RemoveAt(rows.Count - 1);
            foreach (StartApp a in files.Skip(same)) rows.Add(new StartRow { Name = a.Name, App = a });
            if (found.More) rows.Add(new StartRow { Name = "Searching..." });
            else if (rows.Count == 0) rows.Add(new StartRow { Name = "Nothing found" });
            if (first || list.SelectedIndex < 0)
            {
                list.SelectedIndex = rows[0].App == null ? -1 : 0;
                list.ScrollIntoView(rows[0]);
            }
            SetHeight();
            if (found.More) again.Start();
        }

        void Keys(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) Dismiss(true);
            else if (e.Key == Key.Down || e.Key == Key.Up)
            {
                int at = list.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                if (at >= 0 && at < rows.Count && rows[at].App != null)
                {
                    list.SelectedIndex = at;
                    list.ScrollIntoView(rows[at]);
                }
            }
            else if (e.Key == Key.Enter)
            {
                var row = list.SelectedItem as StartRow;
                // Not while the list is still that of the text before: it would open something else.
                if (row != null && (!AllFiles || shown == WantedFile)) Open(row.App, false);
            }
            else return;
            e.Handled = true;
        }

        void Open(StartApp app, bool asAdmin)
        {
            if (app == null || closing) return;
            // Gone at once, but closed only after the start: the app gets the front from the window that has it.
            BeginAnimation(OpacityProperty, null);
            Opacity = 0;
            owner.Launch(app, asAdmin);
            Dismiss(true);
        }

        void RowMenu(StartApp app)
        {
            menu = new ContextMenu();
            menu.Items.Add(Ui.Item("Open", () => Open(app, false)));
            if (!app.Store && (app.Kind == null || app.Kind == ".exe" || app.Kind == ".bat" || app.Kind == ".cmd" || app.Kind == ".lnk"))
                menu.Items.Add(Ui.Item("Run as administrator", () => Open(app, true)));
            if (app.Folder != null)
                menu.Items.Add(Ui.Item("Open folder \"" + app.Folder.name.Replace("_", "__") + "\"", () => { Dismiss(true); owner.OpenFolder(app.Folder); }));
            if (!app.Store) menu.Items.Add(Ui.Item("Open file location", () => { Dismiss(true); StartMenu.ShowFile(app.Path); }));
            menu.IsOpen = true;
        }
    }

    // Hears what is typed at the desktop while the folders show, to search with it. The first key opens the search. That
    // key and the next ones are kept until the text box has the keyboard, and are then pressed again. So none is lost, and
    // capitals, accents and other keyboards come out right. Keys for any other window are only passed on.
    class DeskTyping : IDisposable
    {
        delegate IntPtr Hook(int code, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct KeyInfo { public int vk, scan, flags, time; public IntPtr extra; }
        struct Press { public int Key, Scan, Extended; public bool Shift; }

        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int type, Hook hook, IntPtr module, int thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);

        readonly Action open;
        readonly Func<int[]> hotkey;
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        readonly Hook proc;            // kept, so that it is not collected
        Dispatcher own;                // of the hook's thread. Not ours, so that typing never waits while the program is busy
        volatile bool listening;

        // These are only used on the hook's thread.
        IntPtr hook;
        bool keeping;                  // the search is opening
        readonly List<Press> kept = new List<Press>();
        readonly HashSet<int> down = new HashSet<int>();   // keys whose press was kept from the others: so is letting go
        DispatcherTimer limit;

        // open runs on the calling thread. Release has to follow when its text box has the keyboard.
        public DeskTyping(Func<int[]> hotkey, Action open)
        {
            this.hotkey = hotkey;
            this.open = open;
            proc = OnKey;
        }

        // Call it as often as you like. The hook is only there while this is on.
        public void Listen(bool on)
        {
            if (on == listening) return;
            listening = on;
            if (own == null)
            {
                var started = new ManualResetEvent(false);
                new Thread(() =>
                {
                    own = Dispatcher.CurrentDispatcher;
                    // If the text box never gets the keyboard, the keys must work again.
                    limit = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(1500) };
                    limit.Tick += delegate { kept.Clear(); End(); };
                    started.Set();
                    Dispatcher.Run();
                }) { IsBackground = true, Name = "Typing at the desktop" }.Start();
                started.WaitOne();
            }
            own.BeginInvoke(new Action(Update));
        }

        void Update()
        {
            bool needed = listening || keeping;
            if (needed && hook == IntPtr.Zero) hook = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, proc, GetModuleHandle(null), 0);
            else if (!needed && hook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
                down.Clear();
            }
        }

        void End()
        {
            limit.Stop();
            keeping = false;
            Update();
        }

        IntPtr OnKey(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0)
            {
                var info = (KeyInfo)Marshal.PtrToStructure(l, typeof(KeyInfo));
                bool up = ((int)w & 1) != 0;   // WM_KEYUP 0x101, WM_SYSKEYUP 0x105
                if (info.extra != StartKeys.Ours && (up ? down.Remove(info.vk) : Take(info))) return new IntPtr(1);
            }
            return CallNextHookEx(hook, code, w, l);
        }

        // Whether this press is for the search.
        bool Take(KeyInfo info)
        {
            int key = info.vk;
            bool modifier = key >= 0x10 && key <= 0x12 || key >= 0xA0 && key <= 0xA5 || key == 0x5B || key == 0x5C || key == 0x14;
            if (modifier || Held(0x11) || Held(0x12) || Held(0x5B) || Held(0x5C)) return false;   // a shortcut
            if (!keeping)
            {
                down.Remove(key);   // still held since before: its repeats go to the text box, and then so does letting go
                // Windows tells here how the key was before this press, so one that is held is a repeat.
                if (!listening || !Types(key) || Held(key) || IsHotkey(key) || !DesktopLayer.Bare) return false;
                keeping = true;
                limit.Start();
                ui.BeginInvoke(open);
            }
            kept.Add(new Press { Key = key, Scan = info.scan, Extended = info.flags & 1, Shift = Held(0x10) });
            down.Add(key);
            return true;
        }

        // Letters, digits, the number pad and signs, which are letters such as ø on some keyboards.
        static bool Types(int key)
        {
            return key >= 0x30 && key <= 0x39 || key >= 0x41 && key <= 0x5A || key >= 0x60 && key <= 0x69
                || key >= 0xBA && key <= 0xC0 || key >= 0xDB && key <= 0xDF || key == 0xE2;
        }

        // Is this the last key that the hotkey still needs?
        bool IsHotkey(int key)
        {
            int[] keys = hotkey();
            return keys.Contains(key) && keys.All(k => k == key || Held(k));
        }

        static bool Held(int key) { return (Native.GetAsyncKeyState(key) & 0x8000) != 0; }

        // The text box has the keyboard: the keys that were kept are pressed again.
        public void Release()
        {
            if (own == null) return;
            own.BeginInvoke(new Action(() =>
            {
                for (int i = 0; i < kept.Count; i++)   // more can come while this runs
                {
                    Press p = kept[i];
                    bool shift = p.Shift && !Held(0x10);
                    if (shift) Send(0x10, 0x2A, 0);
                    Send(p.Key, p.Scan, p.Extended);
                    Send(p.Key, p.Scan, p.Extended | 2 /* released */);
                    if (shift) Send(0x10, 0x2A, 2);
                }
                kept.Clear();
                End();
            }));
        }

        static void Send(int key, int scan, int flags) { keybd_event((byte)key, (byte)scan, flags, StartKeys.Ours); }

        public void Dispose()
        {
            if (own == null) return;
            Listen(false);
            own.BeginInvokeShutdown(DispatcherPriority.Background);
        }
    }
}
