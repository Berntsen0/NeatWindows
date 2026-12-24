// NeatWindows - rough proof of concept.
// Hidden desktop "folders" that appear while/after you hold a hotkey.
// Built with the C# 5 compiler that ships with Windows (see build.ps1).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    public class Folder
    {
        public string id { get; set; }           // stays the same when the folder is renamed
        public string name { get; set; }
        public double x { get; set; }
        public double y { get; set; }
        public List<string> apps { get; set; }
        public string shortcut { get; set; }     // its desktop shortcut in realIcons mode
    }

    public class Config
    {
        public List<string> hotkey { get; set; }     // System.Windows.Forms.Keys names
        public int holdMs { get; set; }
        public double visibleSeconds { get; set; }
        public List<Folder> folders { get; set; }
        public bool realIcons { get; set; }          // folders are real desktop shortcuts
        public List<string> hidden { get; set; }     // desktop files hidden by NeatWindows
        public Dictionary<string, string> ids { get; set; }   // file IDs, to find moved files again

        public static Config Load(string path)
        {
            Config c = File.Exists(path)
                ? new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(path))
                : CreateDefault();
            if (c.hotkey == null || c.hotkey.Count == 0) c.hotkey = DefaultHotkey();
            if (c.visibleSeconds <= 0) c.visibleSeconds = 5;
            if (c.folders == null) c.folders = new List<Folder>();
            if (c.hidden == null) c.hidden = new List<string>();
            if (c.holdMs < 0) c.holdMs = 0;
            c.ids = new Dictionary<string, string>(c.ids ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            c.folders.RemoveAll(f => f == null);
            c.hidden.RemoveAll(h => string.IsNullOrEmpty(h));
            var seen = new HashSet<string>();
            foreach (Folder f in c.folders)
            {
                if (string.IsNullOrWhiteSpace(f.name)) f.name = "Folder";
                if (f.apps == null) f.apps = new List<string>();
                f.apps.RemoveAll(a => string.IsNullOrEmpty(a));
                if (string.IsNullOrEmpty(f.id) || !seen.Add(f.id)) seen.Add(f.id = NewId());
            }
            if (!File.Exists(path)) c.Save(path);
            return c;
        }

        public static string NewId() { return Guid.NewGuid().ToString("N").Substring(0, 12); }

        public static List<string> DefaultHotkey()
        {
            return new List<string> { "ControlKey", "ShiftKey", "Space" };
        }

        static Config CreateDefault()
        {
            string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return new Config
            {
                hotkey = DefaultHotkey(),
                holdMs = 300,
                visibleSeconds = 5,
                hidden = new List<string>(),
                folders = new List<Folder>
                {
                    new Folder { name = "Tools", x = 80, y = 80, apps = new List<string> {
                        Path.Combine(sys, "notepad.exe"), Path.Combine(sys, "calc.exe"), Path.Combine(sys, "mspaint.exe") } },
                    new Folder { name = "System", x = 200, y = 80, apps = new List<string> {
                        Path.Combine(win, "explorer.exe"), Path.Combine(sys, "Taskmgr.exe"), Path.Combine(sys, "cmd.exe") } }
                }
            };
        }

        public void Save(string path)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            StringBuilder b = new StringBuilder();
            b.Append("{\r\n");
            b.Append("  \"hotkey\": " + js.Serialize(hotkey) + ",\r\n");
            b.Append("  \"holdMs\": " + js.Serialize(holdMs) + ",\r\n");
            b.Append("  \"visibleSeconds\": " + js.Serialize(visibleSeconds) + ",\r\n");
            b.Append("  \"realIcons\": " + js.Serialize(realIcons) + ",\r\n");
            b.Append("  \"hidden\": " + js.Serialize(hidden) + ",\r\n");
            b.Append("  \"ids\": " + js.Serialize(ids ?? new Dictionary<string, string>()) + ",\r\n");
            b.Append("  \"folders\": [\r\n");
            b.Append(string.Join(",\r\n", folders.Select(f => "    " + js.Serialize(f)).ToArray()));
            b.Append("\r\n  ]\r\n}\r\n");
            // This file is the only record of what is hidden, so never leave it half written.
            string temp = path + ".tmp";
            File.WriteAllText(temp, b.ToString());
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
            else File.Move(temp, path);
        }
    }

    static class Native
    {
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, int size, uint flags);

        public static ImageSource IconFor(string path)
        {
            SHFILEINFO info = new SHFILEINFO();
            SHGetFileInfo(path, 0, ref info, Marshal.SizeOf(info), 0x100 /* SHGFI_ICON, large */);
            if (info.hIcon == IntPtr.Zero) return null;
            BitmapSource img = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            img.Freeze();
            DestroyIcon(info.hIcon);
            return img;
        }

        // Keep our windows out of Alt-Tab.
        public static void HideFromAltTab(Window w)
        {
            w.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(w).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80 /* WS_EX_TOOLWINDOW */);
            };
        }
    }

    static class Ui
    {
        public static readonly Brush Panel = new SolidColorBrush(Color.FromArgb(230, 32, 34, 40));
        public static readonly Brush Edge = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255));

        public static void Setup(Window w)
        {
            w.WindowStyle = WindowStyle.None;
            w.AllowsTransparency = true;
            w.Background = Brushes.Transparent;
            w.ShowInTaskbar = false;
            w.Topmost = true;
            w.ResizeMode = ResizeMode.NoResize;
            Native.HideFromAltTab(w);
        }

        public static TextBlock Label(string text, double width)
        {
            return new TextBlock
            {
                Text = text,
                Width = width,
                Foreground = Brushes.White,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        // Work area of the monitor that holds a point, in WPF units (SystemParameters.WorkArea is the primary only).
        public static Rect WorkAreaAt(Window w, Point p)
        {
            Matrix toDevice = PresentationSource.FromVisual(w).CompositionTarget.TransformToDevice;
            Point d = toDevice.Transform(p);
            var r = Forms.Screen.FromPoint(new System.Drawing.Point((int)d.X, (int)d.Y)).WorkingArea;
            Matrix back = PresentationSource.FromVisual(w).CompositionTarget.TransformFromDevice;
            return new Rect(back.Transform(new Point(r.Left, r.Top)), back.Transform(new Point(r.Right, r.Bottom)));
        }

        public static MenuItem Item(string header, Action action)
        {
            MenuItem m = new MenuItem { Header = header };
            m.Click += delegate { action(); };
            return m;
        }
    }

    // The closed folder: a small tile with a preview of its first four apps.
    class Tile : Window
    {
        public readonly Folder Folder;
        readonly Controller owner;
        readonly UniformGrid preview = new UniformGrid { Rows = 2, Columns = 2, Margin = new Thickness(6) };
        Point pressedAt;
        bool pressed;

        public Tile(Folder folder, Controller owner)
        {
            Folder = folder;
            this.owner = owner;
            Ui.Setup(this);
            ShowActivated = false;
            AllowDrop = true;
            Width = 90;
            Height = 100;
            Left = folder.x;
            Top = folder.y;

            StackPanel stack = new StackPanel { Background = Brushes.Transparent };
            stack.Children.Add(new Border
            {
                Width = 72,
                Height = 72,
                CornerRadius = new CornerRadius(16),
                Background = Ui.Panel,
                BorderBrush = Ui.Edge,
                BorderThickness = new Thickness(1),
                Child = preview
            });
            stack.Children.Add(new Border
            {
                Background = Ui.Panel,
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(0, 4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(6, 1, 6, 2),
                Child = new TextBlock { Text = folder.name, Foreground = Brushes.White, MaxWidth = 74, TextTrimming = TextTrimming.CharacterEllipsis }
            });
            Content = stack;
            RefreshPreview();

            ContextMenu menu = new ContextMenu();
            menu.Items.Add(Ui.Item("Add app...", () => owner.PickApp(folder)));
            menu.Items.Add(Ui.Item("Remove folder", () => owner.RemoveFolder(folder)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Item("Exit NeatWindows", () => Application.Current.Shutdown()));
            ContextMenu = menu;
        }

        public void RefreshPreview()
        {
            preview.Children.Clear();
            foreach (string app in Folder.apps.Take(4))
                preview.Children.Add(new Image { Source = Native.IconFor(app), Margin = new Thickness(3) });
        }

        // Click opens the folder; click-and-drag moves the tile.
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            pressed = true;
            pressedAt = e.GetPosition(this);
            CaptureMouse();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!pressed) return;
            Point p = e.GetPosition(this);
            if (Math.Abs(p.X - pressedAt.X) < 5 && Math.Abs(p.Y - pressedAt.Y) < 5) return;
            pressed = false;
            ReleaseMouseCapture();
            DragMove();
            Folder.x = Left;
            Folder.y = Top;
            owner.Save();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!pressed) return;
            pressed = false;
            ReleaseMouseCapture();
            owner.Open(this);
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            // Never "Move": Explorer would delete the dragged shortcut.
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
                ? e.AllowedEffects & (DragDropEffects.Link | DragDropEffects.Copy)
                : DragDropEffects.None;
            e.Handled = true;
            owner.KeepAlive();
        }

        protected override void OnDrop(DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            e.Effects = e.AllowedEffects & (DragDropEffects.Link | DragDropEffects.Copy);
            e.Handled = true;
            owner.AddApps(Folder, files);
        }
    }

    // The expanded view: every app in one folder.
    class FolderView : Window
    {
        bool closing;

        public FolderView(Folder folder, Controller owner)
        {
            Ui.Setup(this);
            SizeToContent = SizeToContent.WidthAndHeight;

            WrapPanel grid = new WrapPanel { MaxWidth = 4 * 96 };
            foreach (string path in folder.apps)
            {
                string app = path;
                Button b = AppButton(Path.GetFileNameWithoutExtension(app), new Image { Source = Native.IconFor(app), Width = 40, Height = 40 });
                b.ToolTip = app;
                b.Click += delegate { Dismiss(); owner.Launch(app); };
                ContextMenu menu = new ContextMenu();
                menu.Items.Add(Ui.Item("Remove from folder", () => { Dismiss(); owner.RemoveApp(folder, app); }));
                b.ContextMenu = menu;
                grid.Children.Add(b);
            }
            Button add = AppButton("Add app", new TextBlock { Text = "+", FontSize = 30, Height = 40, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
            add.Click += delegate { Dismiss(); owner.PickApp(folder); };
            grid.Children.Add(add);

            StackPanel stack = new StackPanel();
            TextBlock title = new TextBlock { Text = folder.name, Foreground = Brushes.White, FontSize = 18, Margin = new Thickness(8, 0, 0, 8) };
            title.ContextMenu = new ContextMenu();
            title.ContextMenu.Items.Add(Ui.Item("Remove folder", () => { Dismiss(); owner.RemoveFolder(folder); }));
            stack.Children.Add(title);
            stack.Children.Add(grid);
            Content = new Border
            {
                Background = Ui.Panel,
                BorderBrush = Ui.Edge,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(14),
                Child = stack
            };

            Deactivated += delegate { Dismiss(); };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Dismiss(); };
            Closing += delegate { closing = true; };
        }

        public void Dismiss()
        {
            if (!closing) Close();
        }

        static Button AppButton(string text, UIElement icon)
        {
            StackPanel content = new StackPanel();
            content.Children.Add(icon);
            TextBlock label = Ui.Label(text, 80);
            label.Margin = new Thickness(0, 6, 0, 0);
            content.Children.Add(label);

            // Flat button with a hover highlight instead of the default grey chrome.
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border), "bg");
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            border.SetValue(Border.PaddingProperty, new Thickness(6, 8, 6, 8));
            border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            ControlTemplate template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, Ui.Edge, "bg"));
            template.Triggers.Add(hover);

            return new Button { Content = content, Template = template, Margin = new Thickness(2) };
        }
    }

    class Controller
    {
        readonly string configPath;
        Config config;
        int[] keys;
        DateTime configWritten;
        readonly List<Tile> tiles = new List<Tile>();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        readonly Stopwatch clock = Stopwatch.StartNew();
        Forms.NotifyIcon tray;
        FolderView view;
        bool visible, dialogOpen;
        bool blocked;          // another key was pressed together with the hotkey
        long heldSince = -1, hideAt, nextConfigCheck;

        public Controller(string configPath)
        {
            this.configPath = configPath;
            Shortcuts.ConfigPath = configPath;
            CreateTray();
            Apply(Config.Load(configPath));
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        // Starts using a config: at start-up, and again after the user edited the file.
        void Apply(Config next)
        {
            foreach (Tile t in tiles) t.Close();
            tiles.Clear();
            visible = false;
            if (config != null)
                foreach (string h in config.hidden)   // never forget a hidden file because of an edit
                    if (!next.hidden.Contains(h, StringComparer.OrdinalIgnoreCase))
                    {
                        next.hidden.Add(h);
                        string id;
                        if (config.ids.TryGetValue(h, out id)) next.ids[h] = id;
                    }
            config = next;
            try { keys = config.hotkey.Select(k => (int)(Forms.Keys)Enum.Parse(typeof(Forms.Keys), k, true)).ToArray(); }
            catch (ArgumentException)
            {
                Tell("The hotkey in config.json is not valid. Using Ctrl+Shift+Space.");
                keys = Config.DefaultHotkey().Select(k => (int)(Forms.Keys)Enum.Parse(typeof(Forms.Keys), k)).ToArray();
            }
            string text = "NeatWindows - hold " + string.Join("+", config.hotkey.ToArray());
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;

            DesktopFiles.Reconcile(config);
            if (config.realIcons) foreach (Folder f in config.folders) Shortcuts.Write(f, false);
            else foreach (Folder f in config.folders) tiles.Add(new Tile(f, this));
            Shortcuts.Clean(config);
            Save();
        }

        void ReloadIfEdited()
        {
            try
            {
                if (!File.Exists(configPath) || File.GetLastWriteTimeUtc(configPath) == configWritten) return;
                configWritten = File.GetLastWriteTimeUtc(configPath);
                Apply(Config.Load(configPath));
            }
            catch (IOException) { configWritten = DateTime.MinValue; }   // still being written; try again
            catch (Exception ex) { Tell("config.json was not reloaded: " + ex.Message); }
        }

        public void Tell(string message)
        {
            tray.ShowBalloonTip(5000, "NeatWindows", message, Forms.ToolTipIcon.Info);
        }

        void CreateTray()
        {
            Forms.ContextMenu menu = new Forms.ContextMenu();
            menu.MenuItems.Add("Show folders", delegate { Reveal(); });
            menu.MenuItems.Add("New folder", delegate { NewFolder(); });
            menu.MenuItems.Add("Open config file", delegate { Process.Start("notepad.exe", "\"" + configPath + "\""); });
            menu.MenuItems.Add("Restore all desktop icons", delegate { RestoreAll(); });
            menu.MenuItems.Add("Exit", delegate { Application.Current.Shutdown(); });
            tray = new Forms.NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Application,
                ContextMenu = menu,
                Visible = true
            };
        }

        public void Dispose()
        {
            // Leave the folder shortcuts visible, so they can still start NeatWindows.
            if (config.realIcons)
                foreach (Folder f in config.folders) Shortcuts.SetVisible(f, true);
            tray.Dispose();
        }

        void Tick()
        {
            long now = clock.ElapsedMilliseconds;
            bool held = keys.All(k => (Native.GetAsyncKeyState(k) & 0x8000) != 0);
            if (!held) { heldSince = -1; blocked = false; }
            else
            {
                if (heldSince < 0) heldSince = now;
                if (OtherKeyDown()) blocked = true;   // part of another shortcut, such as Ctrl+Shift+T
                if (!blocked && now - heldSince >= config.holdMs) Reveal();
            }

            if (now >= nextConfigCheck && view == null && !dialogOpen)
            {
                nextConfigCheck = now + 1000;
                ReloadIfEdited();
            }

            if (!visible) return;
            // The countdown does not run while the folders are being used.
            bool inUse = view != null || dialogOpen
                || (config.realIcons && (Native.GetAsyncKeyState(1) & 0x8000) != 0)   // dragging
                || tiles.Any(t => t.IsMouseOver || (t.ContextMenu != null && t.ContextMenu.IsOpen));
            if (inUse) KeepAlive();
            else if (now >= hideAt) HideAll();
        }

        bool OtherKeyDown()
        {
            for (int k = 8; k < 255; k++)   // below 8 are mouse buttons
            {
                if ((Native.GetAsyncKeyState(k) & 0x8000) == 0) continue;
                // Shift, Ctrl and Alt also report a left or right key; treat those as the same key.
                int general = k == 0xA0 || k == 0xA1 ? 0x10 : k == 0xA2 || k == 0xA3 ? 0x11 : k == 0xA4 || k == 0xA5 ? 0x12 : k;
                bool ours = keys.Contains(k) || keys.Contains(general)
                    || (k == 0x10 && (keys.Contains(0xA0) || keys.Contains(0xA1)))
                    || (k == 0x11 && (keys.Contains(0xA2) || keys.Contains(0xA3)))
                    || (k == 0x12 && (keys.Contains(0xA4) || keys.Contains(0xA5)));
                if (!ours) return true;
            }
            return false;
        }

        public void KeepAlive()
        {
            hideAt = clock.ElapsedMilliseconds + (long)(config.visibleSeconds * 1000);
        }

        void Reveal()
        {
            KeepAlive();
            if (visible) return;
            visible = true;
            if (DesktopFiles.Reconcile(config)) Save();
            foreach (Tile t in tiles) t.Show();
            SetShortcutsVisible(true);
        }

        void HideAll()
        {
            visible = false;
            if (DesktopFiles.Reconcile(config)) Save();
            foreach (Tile t in tiles) t.Hide();
            SetShortcutsVisible(false);
        }

        void SetShortcutsVisible(bool show)
        {
            if (!config.realIcons) return;
            foreach (Folder f in config.folders)
            {
                string name = f.name, path = f.shortcut;
                Shortcuts.SetVisible(f, show);
                if (f.name != name || f.shortcut != path) Save();   // renamed in Explorer, or made again
            }
        }

        // A message from a second copy, started by a folder shortcut or with --restore.
        public void Handle(string[] message)
        {
            if (message.Length == 1 && message[0] == "--restore") { RestoreAll(); return; }
            if (message.Length == 1 && message[0] == "--exit") { Application.Current.Shutdown(); return; }
            if (message.Length < 2 || message[0] != "--folder") return;
            Folder folder = config.folders.FirstOrDefault(f => f.id == message[1])
                ?? config.folders.FirstOrDefault(f => f.name == message[1]);
            if (folder == null) return;
            if (message.Length > 2) { AddApps(folder, message.Skip(2)); Reveal(); return; }
            if (view != null) view.Dismiss();
            if (DesktopFiles.Reconcile(config)) Save();
            FolderView v = new FolderView(folder, this);
            v.Closed += delegate { if (view == v) view = null; KeepAlive(); };
            view = v;
            var cursor = Forms.Cursor.Position;
            v.Left = cursor.X;
            v.Top = cursor.Y;
            v.Loaded += delegate
            {
                // Cursor position is in pixels; WPF wants device-independent units.
                Matrix m = PresentationSource.FromVisual(v).CompositionTarget.TransformFromDevice;
                Point p = m.Transform(new Point(cursor.X, cursor.Y));
                Rect area = Ui.WorkAreaAt(v, p);
                v.Left = Math.Max(area.Left, Math.Min(p.X, area.Right - v.ActualWidth));
                v.Top = Math.Max(area.Top, Math.Min(p.Y, area.Bottom - v.ActualHeight));
            };
            v.Show();
            v.Activate();
        }

        void RestoreAll()
        {
            List<string> missing = DesktopFiles.RestoreAll(config);
            Save();
            if (missing.Count > 0)
                Tell("Not found, so possibly still hidden: " + string.Join(", ", missing.Select(m => Path.GetFileName(m)).ToArray()));
        }

        void Changed(Folder folder)
        {
            foreach (Tile t in tiles.Where(t => t.Folder == folder)) t.RefreshPreview();
            if (!config.realIcons || !config.folders.Contains(folder)) return;
            Shortcuts.Write(folder, visible);
            Shortcuts.Clean(config);
            Save();
        }

        public void Save()
        {
            config.Save(configPath);
            configWritten = File.GetLastWriteTimeUtc(configPath);
        }

        public void Open(Tile tile)
        {
            if (view != null) view.Dismiss();
            FolderView v = new FolderView(tile.Folder, this);
            v.Closed += delegate { if (view == v) view = null; KeepAlive(); };
            view = v;
            // Place beside the tile, then pull back inside the work area.
            v.Left = tile.Left + tile.Width;
            v.Top = tile.Top;
            v.Loaded += delegate
            {
                Rect area = Ui.WorkAreaAt(v, new Point(tile.Left + tile.Width / 2, tile.Top + tile.Height / 2));
                if (v.Left + v.ActualWidth > area.Right) v.Left = Math.Max(area.Left, tile.Left - v.ActualWidth);
                if (v.Top + v.ActualHeight > area.Bottom) v.Top = Math.Max(area.Top, area.Bottom - v.ActualHeight);
            };
            v.Show();
            v.Activate();
        }

        public void Launch(string app)
        {
            try
            {
                Process.Start(new ProcessStartInfo(app) { UseShellExecute = true });
                HideAll();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not start " + app + "\n" + ex.Message, "NeatWindows");
            }
        }

        public void PickApp(Folder folder)
        {
            if (dialogOpen) return;
            dialogOpen = true;
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Add apps to " + folder.name,
                Filter = "Apps and shortcuts|*.exe;*.lnk;*.url;*.bat|All files|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Multiselect = true,
                DereferenceLinks = false
            };
            if (dialog.ShowDialog() == true) AddApps(folder, dialog.FileNames);
            dialogOpen = false;
            KeepAlive();
        }

        public void AddApps(Folder folder, IEnumerable<string> paths)
        {
            var refused = new List<string>();
            foreach (string p in paths.ToList())
            {
                if (Shortcuts.IsFolder(p)) continue;   // a folder cannot go inside a folder
                if (!folder.apps.Contains(p, StringComparer.OrdinalIgnoreCase)) folder.apps.Add(p);
                if (!config.ids.ContainsKey(p)) config.ids[p] = FileIds.Of(p);
                if (!DesktopFiles.Hide(config, p, Save)) refused.Add(Path.GetFileNameWithoutExtension(p));
            }
            if (refused.Count > 0)
                Tell("Added, but no rights to hide the icon: " + string.Join(", ", refused.ToArray()));
            Save();
            Changed(folder);
        }

        public void RemoveApp(Folder folder, string app)
        {
            folder.apps.Remove(app);
            Unfile(app);
            Save();
            Changed(folder);
        }

        // Show the desktop icon again once no folder holds it.
        void Unfile(string app)
        {
            if (!config.folders.Any(f => f.apps.Contains(app, StringComparer.OrdinalIgnoreCase)))
                DesktopFiles.Unhide(config, app);
        }

        void NewFolder()
        {
            int n = 1;
            while (config.folders.Any(f => f.name == "Folder " + n)) n++;
            Folder folder = new Folder { id = Config.NewId(), name = "Folder " + n, x = 80 + 120 * (config.folders.Count % 8), y = 200, apps = new List<string>() };
            config.folders.Add(folder);
            Save();
            if (config.realIcons) { Shortcuts.Write(folder, visible); Save(); }
            else
            {
                Tile tile = new Tile(folder, this);
                tiles.Add(tile);
                if (visible) tile.Show();
            }
            Reveal();
        }

        public void RemoveFolder(Folder folder)
        {
            config.folders.Remove(folder);
            foreach (string app in folder.apps) Unfile(app);
            if (config.realIcons) Shortcuts.Delete(folder);
            Shortcuts.Clean(config);
            Save();
            foreach (Tile t in tiles.Where(t => t.Folder == folder).ToList())
            {
                tiles.Remove(t);
                t.Close();
            }
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        // NeatWindows.exe [config.json] [--folder NAME [files...]] [--restore] [--exit]
        [STAThread]
        static void Main(string[] args)
        {
            string path = args.Length > 0 && !args[0].StartsWith("--")
                ? Path.GetFullPath(args[0])
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
            string[] message = args.SkipWhile(a => !a.StartsWith("--")).ToArray();

            // One running copy per config file.
            string id = "NeatWindows." + path.ToLowerInvariant().Replace('\\', '_').Replace(':', '_');
            bool first;
            using (new Mutex(true, id, out first))
            {
                if (!first)
                {
                    if (message.Length > 0) Send(id, message);
                    return;
                }
                if (message.Length == 1 && message[0] == "--exit") return;
                if (message.Length == 1 && message[0] == "--restore")
                {
                    Config c = Config.Load(path);
                    DesktopFiles.RestoreAll(c);
                    c.Save(path);
                    return;
                }
                Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Controller controller = null;
                app.DispatcherUnhandledException += (s, e) =>
                {
                    File.AppendAllText(path + ".errors.log", DateTime.Now + " " + e.Exception + "\r\n");
                    e.Handled = true;
                    if (controller != null) controller.Tell("Something went wrong: " + e.Exception.Message);
                };
                try { controller = new Controller(path); }
                catch (Exception ex)
                {
                    MessageBox.Show("Could not start with " + path + "\n" + ex.Message + "\n\nThe previous version is in " + path + ".bak", "NeatWindows");
                    return;
                }
                Listen(id, controller, app);
                if (message.Length > 0) app.Dispatcher.BeginInvoke(new Action(() => controller.Handle(message)));
                app.Run();
                controller.Dispose();
            }
        }

        static void Send(string id, string[] message)
        {
            AllowSetForegroundWindow(-1);
            try
            {
                using (var pipe = new NamedPipeClientStream(".", id, PipeDirection.Out))
                {
                    pipe.Connect(3000);
                    using (var w = new StreamWriter(pipe))
                        foreach (string line in message) w.WriteLine(line);
                }
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "NeatWindows"); }
        }

        static void Listen(string id, Controller controller, Application app)
        {
            var thread = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        using (var pipe = new NamedPipeServerStream(id, PipeDirection.In))
                        {
                            pipe.WaitForConnection();
                            var lines = new List<string>();
                            using (var r = new StreamReader(pipe))
                                for (string l = r.ReadLine(); l != null; l = r.ReadLine()) lines.Add(l);
                            app.Dispatcher.BeginInvoke(new Action(() => controller.Handle(lines.ToArray())));
                        }
                    }
                    catch (IOException) { Thread.Sleep(100); }
                }
            });
            thread.IsBackground = true;
            thread.Start();
        }
    }
}
