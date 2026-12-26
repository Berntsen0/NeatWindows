// Our own Start menu: clear, blurred or liquid glass. Windows' own cannot be restyled from
// outside, so this one opens in its place. "Normal" leaves Windows' menu alone.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    // One line of the list: a heading, an app, a folder, or Expand/Collapse.
    public class StartRow : INotifyPropertyChanged
    {
        internal StartApp App;
        internal bool Open, More;
        internal int Depth;
        public event PropertyChangedEventHandler PropertyChanged;

        public string Name { get; set; }
        public bool Heading { get { return App == null && !More; } }
        public Thickness Indent { get { return new Thickness(14 * Depth, 0, 0, 0); } }
        public Visibility IconShown { get { return App == null ? Visibility.Collapsed : Visibility.Visible; } }

        public ImageSource Icon
        {
            get
            {
                if (App == null) return null;
                int pixels = (int)Math.Round(24 * Glass.Scale());
                return App.Store ? Icons.OfApp(App.Path, pixels) : Icons.Get(App.Path, pixels);
            }
        }

        public string Arrow
        {
            get
            {
                if (More) return Open ? "\uE70E" : "\uE70D";
                return App == null || App.Children == null ? "" : Open ? "\uE70E" : "\uE70D";
            }
        }

        internal void Flip(bool open)
        {
            Open = open;
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Arrow"));
        }
    }

    class StartMenu : Window
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Accent { public int State, Flags; public uint Color; public int Animation; }
        [StructLayout(LayoutKind.Sequential)]
        struct Data { public int Attribute; public IntPtr Value; public int Size; }

        [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr window, ref Data data);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool LockWorkStation();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr id);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool on);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Box box);

        public static readonly string[] Styles = { "normal", "clear", "blur", "glass" };
        const double MenuWidth = 320, MenuHeight = 640, Edge = 24 /* room for the glass' shadow */, Gap = 8, Round = 24, Rail = 48;
        const int Settling = 500;   // milliseconds

        readonly string style;
        readonly TextBox search = new TextBox();
        readonly Border searchBox = new Border();
        readonly ListBox list = new ListBox();
        readonly ObservableCollection<StartRow> rows = new ObservableCollection<StartRow>();
        readonly List<StartApp> apps = StartApps.All;
        readonly Brush ink, faint, hover, chosen;
        bool closing;
        readonly Stopwatch age = new Stopwatch();   // since it opened
        Rect pane;                    // where the menu is on screen, without the room for the shadow
        readonly DispatcherTimer follow = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) };

        public StartMenu(string style, bool byMouse)
        {
            this.style = style;
            bool glass = style == "glass", dark = Theme.Dark;
            Color text = dark ? Colors.White : Color.FromRgb(16, 18, 22);
            ink = Theme.Frozen(text);
            faint = Theme.Frozen(Theme.Alpha(text, 170));
            hover = Theme.Frozen(Theme.Alpha(text, 28));
            chosen = Theme.Frozen(Theme.Alpha(text, 48));

            Title = "NeatWindows Start menu";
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

            Forms.Screen screen = byMouse ? Forms.Screen.FromPoint(Forms.Cursor.Position) : Forms.Screen.PrimaryScreen;
            pane = Place(screen, glass);
            var resources = (ResourceDictionary)XamlReader.Parse(Xaml
                .Replace("{ink}", Hex(ink)).Replace("{faint}", Hex(faint)).Replace("{hover}", Hex(hover)).Replace("{chosen}", Hex(chosen)));
            Resources.MergedDictionaries.Add(resources);

            var body = new DockPanel();
            UIElement rail = RailButtons();
            DockPanel.SetDock(rail, Dock.Left);
            body.Children.Add(rail);
            var right = new DockPanel { Margin = new Thickness(0, glass ? 12 : 6, 6, glass ? 12 : 0) };
            SearchField();
            DockPanel.SetDock(searchBox, Dock.Top);
            right.Children.Add(searchBox);
            list.Style = (Style)resources["List"];
            list.ItemContainerStyle = (Style)resources["Row"];
            list.ItemTemplate = (DataTemplate)resources["Line"];
            list.ItemsSource = rows;
            list.PreviewMouseLeftButtonUp += (s, e) => { StartRow row = RowAt(e.OriginalSource); if (row != null) Use(row); };
            list.PreviewMouseRightButtonUp += (s, e) => { StartRow row = RowAt(e.OriginalSource); if (row != null) { RowMenu(row); e.Handled = true; } };
            right.Children.Add(list);
            body.Children.Add(right);
            // Over clear glass the words need a shadow to stay readable.
            if (style == "clear")
                body.Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.9, Color = dark ? Colors.Black : Colors.White };

            var root = new Grid();
            Action repaint = null;
            Color tint = dark ? Color.FromRgb(24, 25, 32) : Color.FromRgb(244, 245, 248);
            if (glass)
            {
                Rect captured = pane;
                captured.Inflate(Gap + Edge, Gap + Edge);
                // Down to the edge of the monitor, for when the taskbar leaves and the menu moves down.
                captured.Height = Math.Max(captured.Height, screen.Bounds.Bottom / global::NeatWindows.Glass.Scale() - captured.Top);
                BitmapSource behind = global::NeatWindows.Glass.Capture(captured);
                root.Margin = new Thickness(Edge);
                root.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(Round), Background = Theme.Frozen(tint),
                    Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Direction = 270, Opacity = 0.45 }
                });
                var holder = new Grid();
                Action paint = () => global::NeatWindows.Glass.Paint(holder, behind, captured, pane, Round, Theme.Alpha(tint, (byte)(dark ? 110 : 150)));
                paint();
                repaint = paint;
                root.Children.Add(holder);
                Left = pane.Left - Edge;
                Top = pane.Top - Edge;
                Width = pane.Width + 2 * Edge;
                Height = pane.Height + 2 * Edge;
            }
            else
            {
                byte alpha = (byte)(style == "clear" ? (dark ? 70 : 90) : (dark ? 150 : 165));
                root.Children.Add(new Border { Background = Theme.Frozen(Theme.Alpha(tint, alpha)) });
                Left = pane.Left;
                Top = pane.Top;
                Width = pane.Width;
                Height = pane.Height;
            }
            root.Children.Add(body);
            Content = root;

            SourceInitialized += delegate
            {
                if (style == "blur") Blur();
                HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(Wheel);
            };
            Loaded += delegate
            {
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
                age.Start();
                TakeKeyboard();
            };
            // In its first moment the window that was in front may take the keyboard back. That is not
            // the user leaving, so it is taken again. A click elsewhere is seen by StartKeys.
            Deactivated += delegate { if (age.ElapsedMilliseconds > Settling) Dismiss(); };
            Closing += delegate { closing = true; follow.Stop(); };
            PreviewKeyDown += Keys;

            // A taskbar that hides itself comes and goes while the menu is open: stay next to it.
            double around = glass ? Edge : 0;
            follow.Tick += delegate
            {
                if (age.ElapsedMilliseconds <= Settling) TakeKeyboard();
                Rect now = Place(screen, glass);
                if (now == pane) return;
                pane = now;
                Top = now.Top - around;
                Height = now.Height + 2 * around;
                if (repaint != null) repaint();
            };
            follow.Start();

            Fill();
        }

        // Windows may refuse to bring a window of a background program forward, and then what is
        // typed goes to the window behind. Sharing input with that window's thread gets past this.
        void TakeKeyboard()
        {
            IntPtr me = new WindowInteropHelper(this).Handle, front = GetForegroundWindow();
            if (closing) return;
            if (front == me)
            {
                if (!search.IsKeyboardFocused) search.Focus();
                return;
            }
            uint other = GetWindowThreadProcessId(front, IntPtr.Zero), mine = GetCurrentThreadId();
            bool joined = other != 0 && other != mine && AttachThreadInput(mine, other, true);
            SetForegroundWindow(me);
            Activate();
            search.Focus();
            if (joined) AttachThreadInput(mine, other, false);
        }

        public void Dismiss()
        {
            if (!closing) Close();
        }

        // Where the menu goes, in WPF units: by the Start button, on the monitor in use.
        static Rect Place(Forms.Screen screen, bool glass)
        {
            double scale = global::NeatWindows.Glass.Scale(), gap = glass ? Gap : 0;
            System.Drawing.Rectangle work = screen.WorkingArea, bar = TaskbarOn(screen);
            // A taskbar that hides itself is not left out of the work area. While it shows, stay clear of it.
            bool atTop = work.Y > screen.Bounds.Y;
            if (bar.Width > bar.Height && bar.Height > 8)
            {
                if (bar.Top <= screen.Bounds.Top) { atTop = true; work = System.Drawing.Rectangle.FromLTRB(work.Left, Math.Max(work.Top, bar.Bottom), work.Right, work.Bottom); }
                else work = System.Drawing.Rectangle.FromLTRB(work.Left, work.Top, work.Right, Math.Min(work.Bottom, bar.Top));
            }
            var area = new Rect(work.X / scale, work.Y / scale, work.Width / scale, work.Height / scale);
            double height = Math.Min(MenuHeight, area.Height - 2 * gap);
            double left = area.Left + gap;
            if (Platform.StartInMiddle) left = area.Left + Math.Max(gap, (area.Width - MenuWidth) / 2);
            return new Rect(left, atTop ? area.Top + gap : area.Bottom - height - gap, MenuWidth, height);
        }

        // The part of this monitor's taskbar that is on screen now.
        static System.Drawing.Rectangle TaskbarOn(Forms.Screen screen)
        {
            foreach (string cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
                for (IntPtr h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, cls, null); h != IntPtr.Zero; h = FindWindowEx(IntPtr.Zero, h, cls, null))
                {
                    Box b;
                    if (!GetWindowRect(h, out b)) continue;
                    var seen = System.Drawing.Rectangle.Intersect(screen.Bounds, System.Drawing.Rectangle.FromLTRB(b.Left, b.Top, b.Right, b.Bottom));
                    if (seen.Width > 8 && seen.Height > 8) return seen;
                }
            return System.Drawing.Rectangle.Empty;
        }

        static string Hex(Brush b) { return ((SolidColorBrush)b).Color.ToString(); }

        void Blur()
        {
            var accent = new Accent { State = 3, Flags = 2, Color = 0x01000000 };
            IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Accent)));
            try
            {
                Marshal.StructureToPtr(accent, p, false);
                var data = new Data { Attribute = 19 /* WCA_ACCENT_POLICY */, Value = p, Size = Marshal.SizeOf(typeof(Accent)) };
                SetWindowCompositionAttribute(new WindowInteropHelper(this).Handle, ref data);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        // WPF can lose the first turn of the wheel in a window that opened under the mouse, so it is taken here.
        IntPtr Wheel(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message != 0x020A /* WM_MOUSEWHEEL */) return IntPtr.Zero;
            var scroll = list.Template == null ? null : list.Template.FindName("scroll", list) as ScrollViewer;
            if (scroll == null) return IntPtr.Zero;
            int turned = unchecked((short)(w.ToInt64() >> 16));
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset - turned * 0.9);
            handled = true;
            return IntPtr.Zero;
        }

        // ---- The list

        static StartRow Heading(string name) { return new StartRow { Name = name }; }

        static StartRow Line(StartApp app, int depth) { return new StartRow { Name = app.Name, App = app, Depth = depth }; }

        static List<StartApp> Recent(List<StartApp> apps)
        {
            DateTime since = DateTime.Now.AddDays(-7);
            return StartApps.Flat(apps)
                .Where(a => a.Program && a.Added > since && a.Name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) < 0)
                .OrderByDescending(a => a.Added).Take(9).ToList();
        }

        void Fill()
        {
            rows.Clear();
            string wanted = search.Text.Trim();
            searchBox.Height = search.Text.Length == 0 ? 0 : 36;
            if (wanted.Length > 0)
            {
                foreach (StartApp a in StartApps.Flat(apps).Select(a => new { a, rank = Rank(a.Name, wanted) })
                        .Where(x => x.rank >= 0).OrderBy(x => x.rank).ThenBy(x => x.a.Name).Select(x => x.a))
                    rows.Add(Line(a, 0));
                if (rows.Count == 0) rows.Add(Heading("No app has that name"));
                list.SelectedIndex = rows[0].Heading ? -1 : 0;
            }
            else
            {
                List<StartApp> recent = Recent(apps);
                if (recent.Count > 0)
                {
                    rows.Add(Heading("Recently added"));
                    foreach (StartApp a in recent.Take(3)) rows.Add(Line(a, 0));
                    if (recent.Count > 3) rows.Add(new StartRow { Name = "Expand", More = true });
                }
                string letter = null;
                foreach (StartApp a in apps)
                {
                    if (a.Letter != letter) rows.Add(Heading(letter = a.Letter));
                    rows.Add(Line(a, 0));
                }
                list.SelectedIndex = -1;
            }
            if (rows.Count > 0) list.ScrollIntoView(rows[0]);
        }

        // 0: the name starts so, 1: one of its words does, 2: it is in it somewhere, -1: not at all.
        static int Rank(string name, string wanted)
        {
            int at = name.IndexOf(wanted, StringComparison.CurrentCultureIgnoreCase);
            if (at <= 0) return at;
            return name.IndexOf(" " + wanted, StringComparison.CurrentCultureIgnoreCase) >= 0 ? 1 : 2;
        }

        StartRow RowAt(object source)
        {
            var item = ItemsControl.ContainerFromElement(list, (DependencyObject)source) as ListBoxItem;
            return item == null ? null : (StartRow)item.Content;
        }

        // A click or Enter.
        void Use(StartRow row)
        {
            int at = rows.IndexOf(row);
            if (row.More)
            {
                List<StartApp> recent = Recent(apps);
                if (!row.Open)
                    for (int i = 3; i < recent.Count; i++) rows.Insert(at++, Line(recent[i], 0));
                else
                    for (int i = 3; i < recent.Count; i++) rows.RemoveAt(--at);
                // A new line, so that the list shows the other word.
                rows[at] = new StartRow { Name = row.Open ? "Expand" : "Collapse", More = true, Open = !row.Open };
            }
            else if (row.App == null) return;
            else if (row.App.Children != null)
            {
                if (row.Open)
                    while (at + 1 < rows.Count && rows[at + 1].Depth > row.Depth && !rows[at + 1].Heading) rows.RemoveAt(at + 1);
                else
                    foreach (StartApp child in row.App.Children) rows.Insert(++at, Line(child, row.Depth + 1));
                row.Flip(!row.Open);
            }
            else Run(row.App, false);
        }

        void Run(StartApp app, bool asAdmin)
        {
            Dismiss();
            if (app.Store) Start("explorer.exe", "shell:AppsFolder\\" + app.Path, null);
            else Start(app.Path, null, asAdmin ? "runas" : null);
        }

        static void Start(string file, string arguments, string verb)
        {
            try
            {
                var info = new ProcessStartInfo(file) { UseShellExecute = true };
                if (arguments != null) info.Arguments = arguments;
                if (verb != null) info.Verb = verb;
                Process.Start(info);
            }
            catch (Win32Exception) { }   // refused at the administrator question, or the file is gone
            catch (FileNotFoundException) { }
        }

        void RowMenu(StartRow row)
        {
            if (row.App == null) return;
            StartApp app = row.App;
            var menu = new ContextMenu();
            if (app.Children != null) menu.Items.Add(Ui.Item("Open folder", () => { Dismiss(); Start(app.Path, null, null); }));
            else
            {
                menu.Items.Add(Ui.Item("Open", () => Run(app, false)));
                if (!app.Store)
                {
                    menu.Items.Add(Ui.Item("Run as administrator", () => Run(app, true)));
                    menu.Items.Add(Ui.Item("Open file location", () => { Dismiss(); Start("explorer.exe", "/select,\"" + app.Path + "\"", null); }));
                }
                menu.Items.Add(Ui.Item("Uninstall in Settings", () => { Dismiss(); Start("ms-settings:appsfeatures", null, null); }));
            }
            menu.IsOpen = true;
        }

        // ---- Typing

        void SearchField()
        {
            search.Background = Brushes.Transparent;
            search.BorderThickness = new Thickness(0);
            search.Foreground = ink;
            search.CaretBrush = ink;
            search.FontSize = 14;
            search.VerticalContentAlignment = VerticalAlignment.Center;
            search.TextChanged += delegate { Fill(); };
            System.Windows.Automation.AutomationProperties.SetName(search, "Search apps");
            searchBox.Child = search;
            searchBox.Height = 0;   // there, to take the keys, but unseen until something is typed
            searchBox.ClipToBounds = true;
            searchBox.Background = hover;
            searchBox.CornerRadius = new CornerRadius(8);
            searchBox.Padding = new Thickness(8, 0, 8, 0);
        }

        void Keys(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (search.Text.Length > 0) search.Text = "";
                else Dismiss();
            }
            else if (e.Key == Key.Down || e.Key == Key.Up)
            {
                int step = e.Key == Key.Down ? 1 : -1, at = list.SelectedIndex + step;
                while (at >= 0 && at < rows.Count && rows[at].Heading) at += step;
                if (at >= 0 && at < rows.Count)
                {
                    list.SelectedIndex = at;
                    list.ScrollIntoView(rows[at]);
                }
            }
            else if (e.Key == Key.Enter)
            {
                var row = list.SelectedItem as StartRow;
                if (row != null) Use(row);
            }
            else return;
            e.Handled = true;
        }

        // ---- The buttons at the side

        UIElement RailButtons()
        {
            var buttons = new StackPanel { Width = Rail, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, style == "glass" ? 12 : 0) };

            Border user = RailButton(Environment.UserName, Symbol("\uE77B"), null);
            ImageSource picture = AccountPicture();
            if (picture != null) user.Child = new System.Windows.Shapes.Ellipse { Width = 24, Height = 24, Fill = new ImageBrush(picture) };
            user.MouseLeftButtonUp += delegate
            {
                Menu(user, Ui.Item("Change account settings", () => { Dismiss(); Start("ms-settings:yourinfo", null, null); }),
                    Ui.Item("Lock", () => { Dismiss(); LockWorkStation(); }),
                    Ui.Item("Sign out", () => Shutdown("/l")));
            };
            buttons.Children.Add(user);
            buttons.Children.Add(RailButton("Documents", Symbol("\uE7C3"), () => Start(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), null, null)));
            buttons.Children.Add(RailButton("Pictures", Symbol("\uEB9F"), () => Start(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), null, null)));
            buttons.Children.Add(RailButton("Settings", Symbol("\uE713"), () => Start("ms-settings:", null, null)));

            Border power = RailButton("Power", Symbol("\uE7E8"), null);
            power.MouseLeftButtonUp += delegate
            {
                Menu(power, Ui.Item("Sleep", () => { Dismiss(); Forms.Application.SetSuspendState(Forms.PowerState.Suspend, false, false); }),
                    // /hybrid keeps Windows' fast start-up. Without /f, programs with unsaved work can still object.
                    Ui.Item("Shut down", () => Shutdown("/s /hybrid /t 0")),
                    Ui.Item("Restart", () => Shutdown("/r /t 0")));
            };
            buttons.Children.Add(power);
            return buttons;
        }

        void Shutdown(string arguments)
        {
            Dismiss();
            Process.Start(new ProcessStartInfo("shutdown.exe", arguments) { UseShellExecute = false, CreateNoWindow = true });
        }

        static void Menu(UIElement by, params MenuItem[] items)
        {
            var menu = new ContextMenu { PlacementTarget = by, Placement = System.Windows.Controls.Primitives.PlacementMode.Right };
            foreach (MenuItem item in items) menu.Items.Add(item);
            menu.IsOpen = true;
        }

        TextBlock Symbol(string glyph)
        {
            return new TextBlock
            {
                Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16, Foreground = ink,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
        }

        Border RailButton(string name, UIElement child, Action act)
        {
            var button = new Border { Height = Rail, Child = child, Background = Theme.Hit, ToolTip = name };
            button.MouseEnter += delegate { button.Background = hover; };
            button.MouseLeave += delegate { button.Background = Theme.Hit; };
            if (act != null) button.MouseLeftButtonUp += delegate { Dismiss(); act(); };
            return button;
        }

        static ImageSource AccountPicture()
        {
            try
            {
                string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
                using (var key = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                    .OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\" + sid))
                {
                    string file = key == null ? null : key.GetValue("Image96") as string;
                    if (file == null || !File.Exists(file)) return null;
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.UriSource = new Uri(file);
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch (Exception) { return null; }
        }

        const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='List' TargetType='ListBox'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='ScrollViewer.CanContentScroll' Value='True'/>
    <Setter Property='VirtualizingPanel.ScrollUnit' Value='Pixel'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBox'>
      <ScrollViewer x:Name='scroll' Focusable='False' CanContentScroll='True' VerticalScrollBarVisibility='Hidden' HorizontalScrollBarVisibility='Disabled'>
        <ItemsPresenter/>
      </ScrollViewer>
    </ControlTemplate></Setter.Value></Setter>
    <Setter Property='ItemsPanel'><Setter.Value><ItemsPanelTemplate><VirtualizingStackPanel/></ItemsPanelTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Row' TargetType='ListBoxItem'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
      <Border x:Name='back' CornerRadius='6' Background='#01000000' Height='36'>
        <ContentPresenter/>
      </Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='back' Property='Background' Value='{hover}'/></Trigger>
        <Trigger Property='IsSelected' Value='True'><Setter TargetName='back' Property='Background' Value='{chosen}'/></Trigger>
        <DataTrigger Binding='{Binding Heading}' Value='True'><Setter TargetName='back' Property='Background' Value='#01000000'/></DataTrigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <DataTemplate x:Key='Line'>
    <DockPanel Margin='{Binding Indent}'>
      <Image DockPanel.Dock='Left' Source='{Binding Icon}' Visibility='{Binding IconShown}' Width='24' Height='24' Margin='8,0,10,0'
             RenderOptions.BitmapScalingMode='HighQuality'/>
      <TextBlock DockPanel.Dock='Right' Text='{Binding Arrow}' FontFamily='Segoe MDL2 Assets' FontSize='10' Foreground='{faint}'
                 VerticalAlignment='Center' Margin='6,0,10,0'/>
      <TextBlock x:Name='name' Text='{Binding Name}' Foreground='{ink}' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/>
    </DockPanel>
    <DataTemplate.Triggers>
      <DataTrigger Binding='{Binding IconShown}' Value='Collapsed'><Setter TargetName='name' Property='Margin' Value='10,0,0,0'/></DataTrigger>
    </DataTemplate.Triggers>
  </DataTemplate>
</ResourceDictionary>";
    }
}
