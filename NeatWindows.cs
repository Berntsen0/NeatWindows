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
        public string name { get; set; }
        public double x { get; set; }
        public double y { get; set; }
        public List<string> apps { get; set; }
    }

    public class Config
    {
        public List<string> hotkey { get; set; }     // System.Windows.Forms.Keys names
        public int holdMs { get; set; }
        public double visibleSeconds { get; set; }
        public List<Folder> folders { get; set; }
        public bool realIcons { get; set; }          // folders are real desktop shortcuts
        public List<string> hidden { get; set; }     // desktop files hidden by NeatWindows

        public static Config Load(string path)
        {
            Config c = File.Exists(path)
                ? new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(path))
                : CreateDefault();
            if (c.hotkey == null || c.hotkey.Count == 0) c.hotkey = DefaultHotkey();
            if (c.visibleSeconds <= 0) c.visibleSeconds = 5;
            if (c.folders == null) c.folders = new List<Folder>();
            if (c.hidden == null) c.hidden = new List<string>();
            foreach (Folder f in c.folders)
                if (f.apps == null) f.apps = new List<string>();
            if (!File.Exists(path)) c.Save(path);
            return c;
        }

        static List<string> DefaultHotkey()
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
            b.Append("  \"folders\": [\r\n");
            b.Append(string.Join(",\r\n", folders.Select(f => "    " + js.Serialize(f)).ToArray()));
            b.Append("\r\n  ]\r\n}\r\n");
            File.WriteAllText(path, b.ToString());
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
        readonly Config config;
        readonly int[] keys;
        readonly List<Tile> tiles = new List<Tile>();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        readonly Stopwatch clock = Stopwatch.StartNew();
        Forms.NotifyIcon tray;
        FolderView view;
        bool visible, dialogOpen;
        long heldSince = -1, hideAt;

        public Controller(string configPath)
        {
            this.configPath = configPath;
            config = Config.Load(configPath);
            keys = config.hotkey.Select(k => (int)(Forms.Keys)Enum.Parse(typeof(Forms.Keys), k, true)).ToArray();
            if (config.realIcons)
                foreach (Folder f in config.folders) Shortcuts.Write(f, configPath, false);
            else
                foreach (Folder f in config.folders) tiles.Add(new Tile(f, this));
            CreateTray();
            timer.Tick += delegate { Tick(); };
            timer.Start();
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
                Text = "NeatWindows - hold " + string.Join("+", config.hotkey.ToArray()),
                ContextMenu = menu,
                Visible = true
            };
        }

        public void Dispose()
        {
            // Leave the folder shortcuts visible, so they can still start NeatWindows.
            if (config.realIcons)
                foreach (Folder f in config.folders) Shortcuts.SetVisible(f, configPath, true);
            tray.Dispose();
        }

        void Tick()
        {
            long now = clock.ElapsedMilliseconds;
            bool held = keys.All(k => (Native.GetAsyncKeyState(k) & 0x8000) != 0);
            if (!held) heldSince = -1;
            else if (heldSince < 0) heldSince = now;

            if (held && now - heldSince >= config.holdMs) Reveal();

            if (!visible) return;
            // The countdown does not run while the folders are being used.
            bool inUse = view != null || dialogOpen
                || (config.realIcons && (Native.GetAsyncKeyState(1) & 0x8000) != 0)   // dragging
                || tiles.Any(t => t.IsMouseOver || (t.ContextMenu != null && t.ContextMenu.IsOpen));
            if (inUse) KeepAlive();
            else if (now >= hideAt) HideAll();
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
            foreach (Tile t in tiles) t.Show();
            SetShortcutsVisible(true);
        }

        void HideAll()
        {
            visible = false;
            foreach (Tile t in tiles) t.Hide();
            SetShortcutsVisible(false);
        }

        void SetShortcutsVisible(bool show)
        {
            if (!config.realIcons) return;
            foreach (Folder f in config.folders) Shortcuts.SetVisible(f, configPath, show);
        }

        // A message from a second copy, started by a folder shortcut or with --restore.
        public void Handle(string[] message)
        {
            if (message.Length == 1 && message[0] == "--restore") { RestoreAll(); return; }
            if (message.Length < 2 || message[0] != "--folder") return;
            Folder folder = config.folders.FirstOrDefault(f => f.name == message[1]);
            if (folder == null) return;
            if (message.Length > 2) { AddApps(folder, message.Skip(2)); Reveal(); return; }
            if (view != null) view.Dismiss();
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
            DesktopFiles.RestoreAll(config);
            Save();
        }

        void Changed(Folder folder)
        {
            foreach (Tile t in tiles.Where(t => t.Folder == folder)) t.RefreshPreview();
            if (config.realIcons && config.folders.Contains(folder)) Shortcuts.Write(folder, configPath, visible);
        }

        public void Save()
        {
            config.Save(configPath);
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
            foreach (string p in paths.ToList())
            {
                if (Shortcuts.IsOurs(p)) continue;   // a folder cannot go inside a folder
                if (!folder.apps.Contains(p, StringComparer.OrdinalIgnoreCase)) folder.apps.Add(p);
                DesktopFiles.Hide(config, p, Save);
            }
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
            Folder folder = new Folder { name = "Folder " + n, x = 80 + 120 * (config.folders.Count % 8), y = 200, apps = new List<string>() };
            config.folders.Add(folder);
            Save();
            if (config.realIcons) Shortcuts.Write(folder, configPath, visible);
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
            Shortcuts.Delete(folder, configPath);
            Save();
            foreach (Tile t in tiles.Where(t => t.Folder == folder).ToList())
            {
                tiles.Remove(t);
                t.Close();
            }
        }
    }

    // Hides and restores single files on the user's own desktop. Files are never moved or deleted.
    static class DesktopFiles
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern void SHChangeNotify(int ev, uint flags, string path, IntPtr unused);

        public static void Refresh(string path)
        {
            SHChangeNotify(0x2000 /* UPDATEITEM */, 0x1005 /* PATHW | FLUSH */, path, IntPtr.Zero);
        }

        public static void SetHidden(string path, bool hide)
        {
            FileAttributes a = File.GetAttributes(path);
            FileAttributes wanted = hide ? a | FileAttributes.Hidden : a & ~FileAttributes.Hidden;
            if (a == wanted) return;
            File.SetAttributes(path, wanted);
            Refresh(path);
        }

        // Public Desktop items need admin rights, so only the user's desktop is handled.
        static bool OnDesktop(string path)
        {
            return string.Equals(Path.GetDirectoryName(path),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), StringComparison.OrdinalIgnoreCase);
        }

        static bool Exists(string path) { return File.Exists(path) || Directory.Exists(path); }

        public static void Hide(Config c, string path, Action save)
        {
            if (!OnDesktop(path) || !Exists(path)) return;
            if ((File.GetAttributes(path) & FileAttributes.Hidden) != 0) return;   // not ours to restore later
            if (!c.hidden.Contains(path, StringComparer.OrdinalIgnoreCase)) c.hidden.Add(path);
            save();   // record first, so a crash cannot lose track of the file
            SetHidden(path, true);
        }

        public static void Unhide(Config c, string path)
        {
            if (!c.hidden.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
            try { if (Exists(path)) SetHidden(path, false); }
            catch (Exception) { return; }   // keep it listed so it can be retried
            c.hidden.RemoveAll(h => string.Equals(h, path, StringComparison.OrdinalIgnoreCase));
        }

        public static void RestoreAll(Config c)
        {
            foreach (string p in c.hidden.ToList()) Unhide(c, p);
        }
    }

    // A folder as a real desktop shortcut. Explorer passes files dropped on it as arguments.
    static class Shortcuts
    {
        const string Marker = "NeatWindows folder";

        static string PathFor(Folder f)
        {
            string name = string.Join("_", f.name.Split(Path.GetInvalidFileNameChars()));
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name + ".lnk");
        }

        static dynamic Open(string path)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            return shell.CreateShortcut(path);
        }

        public static bool IsOurs(string path)
        {
            if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return false;
            string description = Open(path).Description;
            return description == Marker;
        }

        public static void Write(Folder f, string configPath, bool show)
        {
            string path = PathFor(f);
            if (File.Exists(path) && !IsOurs(path)) return;   // never overwrite the user's own shortcut
            if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
            dynamic link = Open(path);
            link.TargetPath = Process.GetCurrentProcess().MainModule.FileName;
            link.Arguments = "\"" + configPath + "\" --folder \"" + f.name + "\"";
            link.Description = Marker;
            link.IconLocation = IconFile(f, configPath) + ",0";
            link.Save();
            if (!show) File.SetAttributes(path, FileAttributes.Hidden);
            DesktopFiles.Refresh(path);
        }

        public static void SetVisible(Folder f, string configPath, bool show)
        {
            string path = PathFor(f);
            if (!File.Exists(path)) { Write(f, configPath, show); return; }
            if (IsOurs(path)) DesktopFiles.SetHidden(path, !show);
        }

        public static void Delete(Folder f, string configPath)
        {
            string path = PathFor(f);
            if (!IsOurs(path)) return;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }

        // Draws the first four app icons into an .ico file (a PNG inside an icon header).
        static string IconFile(Folder f, string configPath)
        {
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRoundedRectangle(Ui.Panel, new Pen(Ui.Edge, 3), new Rect(8, 8, 240, 240), 48, 48);
                int i = 0;
                foreach (string app in f.apps.Take(4))
                {
                    ImageSource img = Native.IconFor(app);
                    if (img != null) dc.DrawImage(img, new Rect(30 + (i % 2) * 104, 30 + (i / 2) * 104, 92, 92));
                    i++;
                }
            }
            var bitmap = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            var data = new MemoryStream();
            png.Save(data);

            string dir = Path.Combine(Path.GetDirectoryName(configPath), "icons");
            Directory.CreateDirectory(dir);
            // A new name when the contents change, so Explorer's icon cache is not stale.
            uint hash = 2166136261;
            foreach (char ch in f.name + "|" + string.Join("|", f.apps.ToArray())) hash = unchecked((hash ^ ch) * 16777619);
            string file = Path.Combine(dir, hash.ToString("x8") + ".ico");
            using (var w = new BinaryWriter(File.Create(file)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)1);
                w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write((int)data.Length); w.Write(22);
                w.Write(data.ToArray());
            }
            return file;
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        // NeatWindows.exe [config.json] [--folder NAME [files...]] [--restore]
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
                if (message.Length == 1 && message[0] == "--restore")
                {
                    Config c = Config.Load(path);
                    DesktopFiles.RestoreAll(c);
                    c.Save(path);
                    return;
                }
                Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Controller controller;
                try { controller = new Controller(path); }
                catch (Exception ex)
                {
                    MessageBox.Show("Could not load " + path + "\n" + ex.Message, "NeatWindows");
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
