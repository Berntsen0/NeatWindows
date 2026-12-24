// NeatWindows - proof of concept.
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
        public string shortcut { get; set; }     // its desktop shortcut, if realIcons is on
    }

    public class Config
    {
        public List<string> hotkey { get; set; }     // System.Windows.Forms.Keys names
        public int holdMs { get; set; }
        public double visibleSeconds { get; set; }
        public List<Folder> folders { get; set; }
        public bool realIcons { get; set; }          // leave folder shortcuts on the desktop after exit
        public List<string> hidden { get; set; }     // desktop files hidden by NeatWindows
        public Dictionary<string, string> ids { get; set; }   // file IDs, to find moved files again

        public static Config Load(string path)
        {
            Config c = File.Exists(path)
                ? new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(path))
                : CreateDefault();
            if (c == null) throw new InvalidDataException("The file is empty.");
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

        // Key codes for the hotkey, or null if a name is not a usable key.
        public static int[] KeyCodes(List<string> names)
        {
            var codes = new List<int>();
            foreach (string name in names)
            {
                string n = (name ?? "").Trim();
                switch (n.ToLowerInvariant())
                {
                    case "ctrl": case "control": n = "ControlKey"; break;
                    case "shift": n = "ShiftKey"; break;
                    case "alt": n = "Menu"; break;
                    case "win": n = "LWin"; break;
                }
                if (n.Length == 1 && char.IsDigit(n[0])) n = "D" + n;
                Forms.Keys key;
                if (!Enum.TryParse(n, true, out key) || (int)key < 8 || (int)key > 254) return null;
                codes.Add((int)key);
            }
            return codes.Count == 0 ? null : codes.ToArray();
        }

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
                holdMs = 0,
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
        public static readonly Brush Hit = new SolidColorBrush(Color.FromArgb(1, 255, 255, 255));
        public static readonly Brush Selected = new SolidColorBrush(Color.FromArgb(90, 120, 180, 240));
        public static readonly Brush SelectedEdge = new SolidColorBrush(Color.FromArgb(170, 160, 205, 250));
        public static readonly Brush Edge = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255));

        public static void Setup(Window w)
        {
            w.WindowStyle = WindowStyle.None;
            w.AllowsTransparency = true;
            w.Background = Brushes.Transparent;
            w.ShowInTaskbar = false;
            w.ResizeMode = ResizeMode.NoResize;
            Native.HideFromAltTab(w);
            DesktopLayer.Pin(w);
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

    // The closed folder on the desktop. Drawn by NeatWindows, because Explorer takes about 2 seconds
    // to show an icon. Works like a desktop icon: click selects, double-click opens, dragging moves it.
    class Tile : Window
    {
        public readonly Folder Folder;
        readonly Controller owner;
        readonly UniformGrid preview = new UniformGrid { Rows = 3, Columns = 3, Margin = new Thickness(8) };
        readonly TextBlock label = new TextBlock { Foreground = Brushes.White, MaxWidth = 78, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly Border frame;
        Point pressedAt;
        bool pressed;

        public Tile(Folder folder, Controller owner)
        {
            Folder = folder;
            this.owner = owner;
            Ui.Setup(this);
            ShowActivated = false;
            AllowDrop = true;
            Width = 92;
            Height = 106;
            Left = folder.x;
            Top = folder.y;

            StackPanel stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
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
                Child = label
            });
            // Almost invisible, so that the whole square can be clicked.
            Content = frame = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = stack };
            Select(false);
            RefreshPreview();

            ContextMenu menu = new ContextMenu();
            menu.Items.Add(Ui.Item("Open", Open));
            menu.Items.Add(Ui.Item("Add app...", () => owner.PickApp(folder)));
            menu.Items.Add(Ui.Item("Remove folder (its icons return to the desktop)", () => owner.RemoveFolder(folder)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Item("New folder", () => owner.NewFolder()));
            menu.Items.Add(Ui.Item("Exit NeatWindows", () => Application.Current.Shutdown()));
            ContextMenu = menu;
        }

        public void Select(bool on)
        {
            frame.Background = on ? Ui.Selected : Ui.Hit;
            frame.BorderBrush = on ? Ui.SelectedEdge : Brushes.Transparent;
        }

        // Draws the window once while it cannot be seen, so that the first reveal is instant too.
        public void WarmUp()
        {
            Opacity = 0;
            Show();
            KeepOnScreen();
            Dispatcher.BeginInvoke(new Action(() => { if (!owner.Visible) Hide(); Opacity = 1; }), DispatcherPriority.ContextIdle);
        }

        // Pulls the tile back if its monitor is gone.
        public void KeepOnScreen()
        {
            Rect area = Ui.WorkAreaAt(this, new Point(Left + Width / 2, Top + Height / 2));
            Left = Math.Max(area.Left, Math.Min(Left, area.Right - Width));
            Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
        }

        public void RefreshPreview()
        {
            label.Text = Folder.name;
            preview.Children.Clear();
            foreach (string app in Folder.apps.Take(9))
                preview.Children.Add(new Image { Source = Icons.Get(app, 32), Margin = new Thickness(2) });
        }

        void Open()
        {
            Point middle = PointToScreen(new Point(Width / 2, 42));
            owner.OpenView(Folder, new System.Drawing.Point((int)middle.X, (int)middle.Y));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            owner.SelectTile(this);
            if (e.ClickCount == 2)
            {
                pressed = false;
                Open();
                return;
            }
            pressed = true;
            pressedAt = e.GetPosition(this);
            CaptureMouse();
        }

        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            owner.SelectTile(this);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
            Point p = e.GetPosition(this);
            if (Math.Abs(p.X - pressedAt.X) < 5 && Math.Abs(p.Y - pressedAt.Y) < 5) return;
            pressed = false;
            ReleaseMouseCapture();
            DragMove();
            KeepOnScreen();
            Folder.x = Left;
            Folder.y = Top;
            owner.Save();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            pressed = false;
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            pressed = false;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Enter) Open();
        }

        protected override void OnDeactivated(EventArgs e)
        {
            base.OnDeactivated(e);
            Select(false);
        }

        protected override void OnDragEnter(DragEventArgs e) { Select(true); }
        protected override void OnDragLeave(DragEventArgs e) { Select(false); }

        protected override void OnDragOver(DragEventArgs e)
        {
            // Never "Move": Explorer would delete the dragged file.
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
                ? e.AllowedEffects & (DragDropEffects.Link | DragDropEffects.Copy)
                : DragDropEffects.None;
            e.Handled = true;
            owner.KeepAlive();
        }

        protected override void OnDrop(DragEventArgs e)
        {
            Select(false);
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            e.Effects = e.AllowedEffects & (DragDropEffects.Link | DragDropEffects.Copy);
            e.Handled = true;
            // Explorer waits for this call, so let it finish first.
            Dispatcher.BeginInvoke(new Action(() => owner.AddApps(Folder, files)));
        }
    }

    // A picture of a file that was just dropped on the desktop, shown until Explorer shows the real icon.
    class Ghost : Window
    {
        public Ghost(string path, System.Drawing.Point px)
        {
            Ui.Setup(this);
            ShowActivated = false;
            IsHitTestVisible = false;
            Width = 76;
            Height = 86;
            double scale;
            using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96.0;
            Left = px.X / scale - Width / 2;
            Top = px.Y / scale - 24;
            StackPanel stack = new StackPanel();
            stack.Children.Add(new Image { Source = Icons.Get(path, 48), Width = 48, Height = 48 });
            stack.Children.Add(new TextBlock
            {
                Text = Icons.NameOf(path),
                Foreground = Brushes.White,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 4, 0, 0)
            });
            Content = stack;
        }
    }

    class Controller
    {
        readonly string configPath;
        Config config;
        int[] keys;
        DateTime configWritten;
        readonly List<Tile> tiles = new List<Tile>();
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(10) };
        readonly Stopwatch clock = Stopwatch.StartNew();
        Forms.NotifyIcon tray;
        FolderView view;
        bool visible, dialogOpen;
        bool byHotkey;         // revealed by the press that is still going on
        bool blocked;          // another key was pressed together with the hotkey
        long heldSince = -1, hideAt, nextConfigCheck;

        public Controller(string configPath)
        {
            this.configPath = configPath;
            Shortcuts.ConfigPath = configPath;
            CreateTray();
            Config first = Config.Load(configPath);
            configWritten = File.GetLastWriteTimeUtc(configPath);
            Apply(first);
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
            keys = Config.KeyCodes(config.hotkey);
            if (keys == null)
            {
                Tell("The hotkey in config.json is not valid. Using Ctrl+Shift+Space.");
                keys = Config.KeyCodes(Config.DefaultHotkey());
            }
            string text = "NeatWindows - hold " + string.Join("+", config.hotkey.ToArray());
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;

            DesktopFiles.Reconcile(config);
            if (config.realIcons) foreach (Folder f in config.folders) Shortcuts.Write(f, false);
            foreach (Folder f in config.folders) AddTile(f);
            Shortcuts.Clean(config);
            // Only for the normal config, so test copies leave the menu alone.
            if (Path.GetDirectoryName(configPath) + "\\" == AppDomain.CurrentDomain.BaseDirectory) Shortcuts.WriteSendTo(true);
            // If the file was edited again since it was read, leave it: it is reloaded in a second.
            if (!File.Exists(configPath) || File.GetLastWriteTimeUtc(configPath) == configWritten) Save();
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
            var autostart = new Forms.MenuItem("Start with Windows") { Checked = Autostart.On };
            autostart.Click += delegate
            {
                try { Autostart.On = !Autostart.On; }
                catch (Exception ex) { Tell("Not changed: " + ex.Message); }
                autostart.Checked = Autostart.On;
            };
            menu.MenuItems.Add(autostart);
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
            // While NeatWindows runs its shortcuts are hidden. Show them now, as a way back in.
            if (config.realIcons)
                foreach (Folder f in config.folders)
                    try { Shortcuts.SetVisible(f, true); }
                    catch (Exception) { }
            tray.Dispose();
        }

        void Tick()
        {
            long now = clock.ElapsedMilliseconds;
            bool held = keys.All(k => (Native.GetAsyncKeyState(k) & 0x8000) != 0);
            if (!held) { heldSince = -1; blocked = byHotkey = false; }
            else
            {
                if (heldSince < 0)
                {
                    heldSince = now;
                    if (!DesktopLayer.Focused) blocked = true;   // the user is in some app, not at the desktop
                }
                if (!blocked && OtherKeyDown())
                {
                    blocked = true;   // part of another shortcut, such as Ctrl+Shift+T
                    if (byHotkey && view == null) HideAll();
                }
                if (!blocked && now - heldSince >= config.holdMs)
                {
                    if (!visible) byHotkey = true;
                    Reveal();
                }
            }

            if (now >= nextConfigCheck && view == null && !dialogOpen)
            {
                nextConfigCheck = now + 1000;
                ReloadIfEdited();
            }

            if (!visible) return;
            // The countdown does not run while the folders are being used.
            bool inUse = view != null || dialogOpen
                || ((Native.GetAsyncKeyState(1) | Native.GetAsyncKeyState(2)) & 0x8000) != 0   // dragging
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

        public bool Visible { get { return visible; } }

        void Reveal()
        {
            KeepAlive();
            if (visible)
            {
                // "Show desktop" may have put the desktop in front of them.
                if (view == null) foreach (Tile t in tiles) DesktopLayer.Place(t);
                return;
            }
            visible = true;
            foreach (Tile t in tiles) { DesktopLayer.Place(t); t.Opacity = 1; t.Show(); }
            Later(FollowFiles);   // reads the disk, so not before the folders are on screen
        }

        void HideAll()
        {
            visible = false;
            DesktopLayer.ReturnFocus();
            foreach (Tile t in tiles) { t.Select(false); t.Hide(); }
            Later(FollowFiles);
        }

        static void Later(Action a) { Application.Current.Dispatcher.BeginInvoke(a, DispatcherPriority.Background); }

        public void FollowFiles()
        {
            if (!DesktopFiles.Reconcile(config)) return;
            Save();
            foreach (Tile t in tiles) t.RefreshPreview();
        }

        void AddTile(Folder f)
        {
            Tile t = new Tile(f, this);
            tiles.Add(t);
            if (visible) { DesktopLayer.Place(t); t.Show(); }
            else t.WarmUp();
        }

        public void SelectTile(Tile chosen)
        {
            foreach (Tile t in tiles) t.Select(t == chosen);
        }

        // A message from a second copy, started by a folder shortcut or with --restore.
        public void Handle(string[] message)
        {
            if (message.Length == 1 && message[0] == "--restore") { RestoreAll(); return; }
            if (message.Length == 1 && message[0] == "--exit") { Application.Current.Shutdown(); return; }
            if (view == null && !dialogOpen) ReloadIfEdited();
            if (message.Length > 1 && message[0] == "--new") { NewFolderFrom(message.Skip(1).ToList()); return; }
            if (message.Length < 2 || message[0] != "--folder") return;
            Folder folder = config.folders.FirstOrDefault(f => f.id == message[1])
                ?? config.folders.FirstOrDefault(f => f.name == message[1]);
            if (folder == null) return;
            if (message.Length > 2) { AddApps(folder, message.Skip(2)); Reveal(); return; }
            OpenView(folder, Forms.Cursor.Position);
        }

        // Opens a folder, zooming out of the point where its icon is (in screen pixels).
        public void OpenView(Folder folder, System.Drawing.Point from)
        {
            if (view != null) view.Close();
            if (DesktopFiles.Reconcile(config)) Save();
            FolderView v = new FolderView(folder, this, from);
            v.Closed += delegate { if (view == v) view = null; KeepAlive(); };
            view = v;
            DesktopLayer.Place(v);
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

        public void Rename(Folder folder, string name)
        {
            folder.name = name;
            Changed(folder);
            Save();
        }

        public void Reorder(Folder folder, List<string> apps)
        {
            folder.apps = apps;
            Changed(folder);
            Save();
        }

        void Changed(Folder folder)
        {
            foreach (Tile t in tiles.Where(t => t.Folder == folder)) t.RefreshPreview();
            if (!config.realIcons || !config.folders.Contains(folder)) return;
            Shortcuts.Write(folder, false);
            Shortcuts.Clean(config);
            Save();
        }

        public void Save()
        {
            config.Save(configPath);
            configWritten = File.GetLastWriteTimeUtc(configPath);
        }

        public void Launch(string app)
        {
            try
            {
                Process.Start(new ProcessStartInfo(app) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(app) });
                HideAll();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not start " + app + "\n" + ex.Message, "NeatWindows");
            }
        }

        public void PickApp(Folder folder)
        {
            if (Pick(folder, null)) OpenView(folder, Forms.Cursor.Position);
        }

        // Lets the user choose files and adds them. False if nothing was added.
        public bool Pick(Folder folder, Window window)
        {
            if (dialogOpen) return false;
            dialogOpen = true;
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Add apps to " + folder.name,
                Filter = "Apps and shortcuts|*.exe;*.lnk;*.url;*.bat|All files|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Multiselect = true,
                DereferenceLinks = false
            };
            bool picked;
            try { picked = (window == null ? dialog.ShowDialog() : dialog.ShowDialog(window)) == true; }
            finally { dialogOpen = false; }
            KeepAlive();
            if (!picked || !config.folders.Contains(folder)) return false;   // removed in the meantime
            AddApps(folder, dialog.FileNames);
            return true;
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

        // Takes apps out of a folder. With dropPx they were dragged to that place on the screen.
        public void RemoveApps(Folder folder, List<string> apps, System.Drawing.Point? dropPx)
        {
            int n = 0;
            foreach (string app in apps)
            {
                folder.apps.RemoveAll(a => string.Equals(a, app, StringComparison.OrdinalIgnoreCase));
                Unfile(app);
                if (dropPx == null) continue;
                string icon = app;
                if (!DesktopFiles.OnDesktop(app))
                {
                    // It never was on the desktop: leave the file alone and put a shortcut there.
                    try { icon = Shortcuts.PutOnDesktop(app); }
                    catch (Exception ex) { Tell("No shortcut made for " + Icons.NameOf(app) + ": " + ex.Message); continue; }
                }
                PlaceWhenShown(icon, new System.Drawing.Point(dropPx.Value.X, dropPx.Value.Y + 100 * n++));
            }
            Save();
            Changed(folder);
        }

        // Puts files in the Recycle Bin. Only files on a desktop are deleted, as on the desktop itself;
        // entries that point elsewhere (such as programs in C:\Windows) are never touched.
        // Returns the ones that are gone.
        public List<string> Delete(Folder folder, List<string> apps, IntPtr window)
        {
            var gone = new List<string>();
            foreach (string app in apps.Where(a => DesktopFiles.OnDesktop(a)))
            {
                if (DesktopFiles.Exists(app) && !config.ids.ContainsKey(app)) config.ids[app] = FileIds.Of(app);
                if (!DesktopFiles.Recycle(app, window)) continue;
                gone.Add(app);
                foreach (Folder f in config.folders) f.apps.RemoveAll(a => string.Equals(a, app, StringComparison.OrdinalIgnoreCase));
                DesktopFiles.Unhide(config, app);   // in the bin, so that it is visible if it is restored
                config.hidden.RemoveAll(h => string.Equals(h, app, StringComparison.OrdinalIgnoreCase));
            }
            Save();
            Changed(folder);
            return gone;
        }

        // Renames a file on the desktop. Returns its new path, or null if that failed.
        public string RenameFile(string app, string name)
        {
            string target = Path.Combine(Path.GetDirectoryName(app), name + (Directory.Exists(app) ? "" : Path.GetExtension(app)));
            try { DesktopFiles.Move(config, app, target); }
            catch (Exception ex) { Tell("Not renamed: " + ex.Message); return null; }
            Save();
            foreach (Folder f in config.folders.Where(f => f.apps.Contains(target)).ToList()) Changed(f);
            return target;
        }

        // Explorer needs up to a few seconds to show a new or unhidden icon. Until then a picture of
        // it is shown, and the icon is moved to its place as soon as it can be.
        void PlaceWhenShown(string path, System.Drawing.Point px)
        {
            Ghost ghost = new Ghost(path, px);
            DesktopLayer.Place(ghost);
            ghost.Show();
            int tries = 0, moves = 0, steady = 0;
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            wait.Tick += delegate
            {
                try
                {
                    DesktopView.POINT p;
                    if (DesktopView.FindOnScreen(path, out p))
                    {
                        // Explorer may move it once more after a second or two, so watch until it stays.
                        if (Math.Abs(p.x + 24 - px.X) < 60 && Math.Abs(p.y + 24 - px.Y) < 60) steady++;
                        else
                        {
                            steady = 0;
                            if (moves++ < 5) DesktopView.MoveToScreen(path, px.X - 24, px.Y - 24);
                        }
                        ghost.Hide();
                    }
                }
                catch (Exception) { }   // Explorer is restarting or busy
                if (steady <= 18 && ++tries <= 50) return;
                wait.Stop();
                ghost.Close();
            };
            wait.Start();
        }

        // Makes a folder from files, in the place of the first one if that is on the desktop.
        void NewFolderFrom(List<string> files)
        {
            files = files.Where(p => DesktopFiles.Exists(p) && !Shortcuts.IsFolder(p)).ToList();
            if (files.Count == 0) return;
            System.Drawing.Point? at = null;
            try
            {
                DesktopView.POINT p;
                if (DesktopView.FindOnScreen(files[0], out p)) at = new System.Drawing.Point(p.x + 24, p.y + 24);
            }
            catch (Exception) { }
            Folder folder = Add(Naming.Suggest(files), at ?? Forms.Cursor.Position);
            AddApps(folder, files);
            Reveal();
            // Sent from a window: the folder is ready, but do not open it underneath that window.
            if (DesktopLayer.Focused) OpenView(folder, at ?? Forms.Cursor.Position);
        }

        // Show the desktop icon again once no folder holds it.
        void Unfile(string app)
        {
            if (!config.folders.Any(f => f.apps.Contains(app, StringComparer.OrdinalIgnoreCase)))
                DesktopFiles.Unhide(config, app);
        }

        public void NewFolder()
        {
            int n = 1;
            while (config.folders.Any(f => f.name == "Folder " + n)) n++;
            Folder folder = Add("Folder " + n, Forms.Cursor.Position);
            Reveal();
            OpenView(folder, Forms.Cursor.Position);
        }

        // px: where the middle of its icon goes, in screen pixels.
        Folder Add(string name, System.Drawing.Point px)
        {
            double scale;
            using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96.0;
            Folder folder = new Folder { id = Config.NewId(), name = name, x = px.X / scale - 46, y = px.Y / scale - 42, apps = new List<string>() };
            config.folders.Add(folder);
            if (config.realIcons) Shortcuts.Write(folder, false);
            Save();
            AddTile(folder);
            return folder;
        }

        public void RemoveFolder(Folder folder)
        {
            config.folders.Remove(folder);
            foreach (string app in folder.apps) Unfile(app);
            if (config.realIcons) Shortcuts.Delete(folder);
            Shortcuts.Clean(config);
            Save();
            DesktopLayer.ReturnFocus();
            foreach (Tile t in tiles.Where(t => t.Folder == folder).ToList())
            {
                tiles.Remove(t);
                t.Close();
            }
        }
    }

    // Starts NeatWindows at sign-in, for this user only.
    static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "NeatWindows";

        static string Command { get { return "\"" + Process.GetCurrentProcess().MainModule.FileName + "\""; } }

        public static bool On
        {
            get
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && string.Equals(key.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
            }
            set
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) key.SetValue(Name, Command);
                    else key.DeleteValue(Name, false);
            }
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        // NeatWindows.exe [config.json] [--folder ID [files...]] [--new files...] [--restore] [--exit]
        [STAThread]
        static void Main(string[] args)
        {
            string path = args.Length > 0 && !args[0].StartsWith("--")
                ? Path.GetFullPath(args[0])
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
            string[] message = args.SkipWhile(a => !a.StartsWith("--")).ToArray();

            // One running copy per config file.
            string id;
            using (var md5 = System.Security.Cryptography.MD5.Create())
                id = "NeatWindows." + Process.GetCurrentProcess().SessionId + "."
                    + BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(path.ToLowerInvariant()))).Replace("-", "");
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
                    try
                    {
                        Config c = Config.Load(path);
                        DesktopFiles.RestoreAll(c);
                        c.Save(path);
                    }
                    catch (Exception ex) { MessageBox.Show("Could not restore with " + path + "\n" + ex.Message, "NeatWindows"); }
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
                    catch (UnauthorizedAccessException) { Thread.Sleep(1000); }
                }
            });
            thread.IsBackground = true;
            thread.Start();
        }
    }
}
