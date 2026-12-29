// NeatWindows.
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

[assembly: System.Reflection.AssemblyTitle("NeatWindows")]
[assembly: System.Reflection.AssemblyProduct("NeatWindows")]
[assembly: System.Reflection.AssemblyVersion("0.8.0.0")]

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
        public string color { get; set; }        // #RRGGBB, or null for the general one
        public string view { get; set; }         // one of Look.Views, or null for the general one
        public string sort { get; set; }         // one of Look.Sorts; null means manual
        public double width { get; set; }        // size of the opened folder, if the user changed it; else 0
        public double height { get; set; }
    }

    public class Config
    {
        public List<string> hotkey { get; set; }     // System.Windows.Forms.Keys names
        public int holdMs { get; set; }
        public double visibleSeconds { get; set; }
        public List<Folder> folders { get; set; }
        public bool realIcons { get; set; }          // leave folder shortcuts on the desktop after exit
        public bool doubleClick { get; set; }        // a double-click on the bare desktop shows the folders too
        public bool typeToSearch { get; set; }       // typing at the desktop while the folders show searches them
        public bool updates { get; set; }            // look for a newer version once a day
        public List<string> hidden { get; set; }     // desktop files hidden by NeatWindows
        public Dictionary<string, string> ids { get; set; }   // file IDs, to find moved files again

        public Look look { get; set; }
        public TaskbarOptions taskbar { get; set; }
        public List<Widget> widgets { get; set; }
        public List<Widget> presets { get; set; }     // the user's own, each with a name
        public NotificationOptions notifications { get; set; }
        public string discordPeople { get; set; }    // everyone ever added to a list of Discord people, to choose from again

        public AssistantOptions assistant { get; set; }

        // Each list of Discord people that is in use: of the widgets, and of the dots.
        IEnumerable<string> DiscordLists()
        {
            return widgets.Where(w => w.kind == "discord").Select(w => w.Get("people") ?? "").Concat(new[] { notifications.people ?? "" });
        }

        public HashSet<string> DiscordChannels() { return new HashSet<string>(DiscordLists().SelectMany(l => Discord.Chosen(l)).Select(c => c.Key)); }

        public Config() { doubleClick = typeToSearch = updates = true; }   // on unless the file says otherwise

        public static Config Load(string path)
        {
            Config c = File.Exists(path)
                // No limit on length: the default one would make a file with long notes unreadable.
                ? new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Config>(File.ReadAllText(path))
                : CreateDefault();
            if (c == null) throw new InvalidDataException("The file is empty.");
            if (c.hotkey == null || c.hotkey.Count == 0) c.hotkey = DefaultHotkey();
            if (c.visibleSeconds <= 0) c.visibleSeconds = 5;
            if (c.folders == null) c.folders = new List<Folder>();
            if (c.hidden == null) c.hidden = new List<string>();
            if (c.holdMs < 0) c.holdMs = 0;
            c.ids = new Dictionary<string, string>(c.ids ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            c.look = (c.look ?? new Look()).Check();
            c.taskbar = (c.taskbar ?? new TaskbarOptions()).Check();
            c.notifications = (c.notifications ?? new NotificationOptions()).Check();
            c.assistant = (c.assistant ?? new AssistantOptions()).Check();
            c.folders.RemoveAll(f => f == null);
            if (c.widgets == null) c.widgets = new List<Widget>();
            c.widgets.RemoveAll(w => w == null);
            var widgetIds = new HashSet<string>();
            foreach (Widget w in c.widgets)
            {
                w.Check();
                while (!widgetIds.Add(w.id)) w.id = NewId();
            }
            if (c.presets == null) c.presets = new List<Widget>();
            c.presets.RemoveAll(w => w == null);
            foreach (Widget w in c.presets) w.Check();
            foreach (string list in c.DiscordLists()) c.discordPeople = Discord.Remember(c.discordPeople, list, false);
            c.hidden.RemoveAll(h => string.IsNullOrWhiteSpace(h));
            foreach (string blank in c.ids.Keys.Where(string.IsNullOrWhiteSpace).ToList()) c.ids.Remove(blank);
            var seen = new HashSet<string>();
            foreach (Folder f in c.folders)
            {
                if (string.IsNullOrWhiteSpace(f.name)) f.name = "Folder";
                if (f.apps == null) f.apps = new List<string>();
                f.apps.RemoveAll(a => string.IsNullOrWhiteSpace(a));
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
                if (!Enum.TryParse(n, true, out key) || (int)key < 4 /* the mouse buttons that only click */ || (int)key > 254) return null;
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
            JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            StringBuilder b = new StringBuilder();
            b.Append("{\r\n");
            b.Append("  \"hotkey\": " + js.Serialize(hotkey) + ",\r\n");
            b.Append("  \"holdMs\": " + js.Serialize(holdMs) + ",\r\n");
            b.Append("  \"visibleSeconds\": " + js.Serialize(visibleSeconds) + ",\r\n");
            b.Append("  \"realIcons\": " + js.Serialize(realIcons) + ",\r\n");
            b.Append("  \"doubleClick\": " + js.Serialize(doubleClick) + ",\r\n");
            b.Append("  \"typeToSearch\": " + js.Serialize(typeToSearch) + ",\r\n");
            b.Append("  \"updates\": " + js.Serialize(updates) + ",\r\n");
            b.Append("  \"look\": " + js.Serialize((look ?? new Look()).Check()) + ",\r\n");
            b.Append("  \"taskbar\": " + js.Serialize((taskbar ?? new TaskbarOptions()).Check()) + ",\r\n");
            b.Append("  \"notifications\": " + js.Serialize((notifications ?? new NotificationOptions()).Check()) + ",\r\n");
            b.Append("  \"discordPeople\": " + js.Serialize(discordPeople ?? "") + ",\r\n");
            b.Append("  \"assistant\": " + js.Serialize((assistant ?? new AssistantOptions()).Check()) + ",\r\n");
            b.Append("  \"hidden\": " + js.Serialize(hidden) + ",\r\n");
            b.Append("  \"ids\": " + js.Serialize(ids ?? new Dictionary<string, string>()) + ",\r\n");
            b.Append("  \"widgets\": [\r\n");
            var all = widgets ?? new List<Widget>();
            if (all.Count > 0) b.Append(string.Join(",\r\n", all.Select(w => "    " + js.Serialize(w)).ToArray()) + "\r\n");
            b.Append("  ],\r\n");
            b.Append("  \"presets\": " + js.Serialize(presets ?? new List<Widget>()) + ",\r\n");
            b.Append("  \"folders\": [\r\n");
            b.Append(string.Join(",\r\n", folders.Select(f => "    " + js.Serialize(f)).ToArray()));
            b.Append("\r\n  ]\r\n}\r\n");
            // This file is the only record of what is hidden, so never leave it half written.
            string temp = path + ".tmp";
            File.WriteAllText(temp, b.ToString());
            // Another program reading the file at this instant makes it fail, so try for half a second.
            for (int attempt = 0; ; attempt++)
                try
                {
                    if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                    else File.Move(temp, path);
                    return;
                }
                catch (IOException)
                {
                    if (attempt == 25) throw;
                    Thread.Sleep(20);
                }
        }
    }

    static class Native
    {
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref int size);

        // The name of a program's file without ".exe", or "" if it has closed. Process.ProcessName gives the same,
        // but reads the list of every program first: some 6 ms each time.
        public static string ProgramOf(uint pid)
        {
            IntPtr h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
            if (h != IntPtr.Zero)
                try
                {
                    var path = new StringBuilder(1024);
                    int length = path.Capacity;
                    if (QueryFullProcessImageNameW(h, 0, path, ref length)) return Path.GetFileNameWithoutExtension(path.ToString());
                }
                finally { CloseHandle(h); }
            try { using (Process p = Process.GetProcessById((int)pid)) return p.ProcessName; }   // one that may not be opened
            catch (ArgumentException) { return ""; }
            catch (InvalidOperationException) { return ""; }
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr id);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool on);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

        // Brings one of our windows forward, with the keyboard in a text box of it. Windows may refuse that to a program in
        // the background, and then what is typed goes to the window behind. Sharing input with that window's thread gets
        // past this. Can fail in the first moment, so do it again until the text box has the focus.
        public static void TakeKeyboard(Window w, UIElement box)
        {
            IntPtr me = new WindowInteropHelper(w).Handle, front = GetForegroundWindow();
            if (front == me)
            {
                if (!box.IsKeyboardFocused) box.Focus();
                return;
            }
            uint other = GetWindowThreadProcessId(front, IntPtr.Zero), mine = GetCurrentThreadId();
            bool joined = other != 0 && other != mine && AttachThreadInput(mine, other, true);
            SetForegroundWindow(me);
            w.Activate();
            box.Focus();
            if (joined) AttachThreadInput(mine, other, false);
        }

        // Calls left, again and again, once a window that had the front has lost it. After TakeKeyboard shared the input of
        // another thread Windows no longer tells the window of that, so with Alt+Tab it would stay open above the others.
        public static void WhenLeft(Window w, Action left)
        {
            bool had = false;
            var look = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
            look.Tick += delegate
            {
                IntPtr front = GetForegroundWindow();
                if (front == new WindowInteropHelper(w).Handle) had = true;
                else if (had && front != IntPtr.Zero) left();   // none while Windows asks for an administrator
            };
            w.Loaded += delegate { look.Start(); };
            w.Closed += delegate { look.Stop(); };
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

    class Controller
    {
        readonly string configPath;
        Config config;
        volatile int[] keys;
        HotkeyWatch hotkey;
        DateTime configWritten;
        readonly List<Tile> tiles = new List<Tile>();
        static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(10), Slow = TimeSpan.FromMilliseconds(100);
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = Fast };
        readonly Stopwatch clock = Stopwatch.StartNew();
        Forms.NotifyIcon tray;
        PanelIcon panelIcon;
        readonly MouseWatch mouse;
        QuickPanel panel;
        long panelClosed = -1000;
        StartMenu startMenu;
        SearchWindow search;
        readonly Chat chat;
        readonly Voice voice;
        AssistantWindow assistant;
        readonly Talk talk;
        AssistantHotkey chatKeys, voiceKeys;
        readonly DeskTyping typing;
        long nextTaskbar;
        FolderView view;
        SettingsWindow settings;
        readonly WidgetHost widgets;
        readonly Notifier notifier;
        readonly Updater updater;
        Action toldClick;      // what a click on the last message does
        readonly Action serverBack;   // looks at the files again, once a server answers
        readonly DispatcherTimer saveTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(500) };
        bool visible, dialogOpen;
        bool byHotkey;         // revealed by the press that is still going on
        bool blocked;          // another key was pressed together with the hotkey
        bool settled;          // this press of the hotkey showed the folders, or was seen to be meant for something else
        long heldSince = -1, hideAt, nextConfigCheck;

        public Controller(string configPath)
        {
            this.configPath = configPath;
            Shortcuts.ConfigPath = configPath;
            chat = new Chat(() => config.assistant);
            voice = new Voice(chat, () => config.assistant);
            talk = new Talk(this);
            widgets = new WidgetHost(this);
            notifier = new Notifier(this, IsNormalConfig);
            CreateTray();
            // Test copies, with settings elsewhere, only look when told to.
            updater = new Updater(() => IsNormalConfig && config.updates, s => Tell(s, OpenAbout));
            mouse = new MouseWatch(ShowDesktopMenu, Pressed);
            typing = new DeskTyping(() => keys, () => OpenSearch(""));
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            serverBack = () => ui.BeginInvoke(new Action(FollowFiles), DispatcherPriority.Background);
            Icons.Loaded += path =>
            {
                foreach (Tile t in tiles.Where(t => t.Folder.apps.Contains(path))) t.RefreshPreview();
                if (view != null) view.IconLoaded(path);
                widgets.IconLoaded(path);
            };
            bool isNew = !File.Exists(configPath);
            Config first = Config.Load(configPath);
            if (!isNew) BackUp();
            configWritten = File.GetLastWriteTimeUtc(configPath);
            Apply(first);
            timer.Tick += delegate { Tick(); };
            saveTimer.Tick += delegate { Save(); };
            timer.Start();
            hotkey = new HotkeyWatch(() => keys, HotkeyChanged, KeepLayout);
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemLookChanged;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += ScreensChanged;
            if (isNew) Tell("Hold " + string.Join(" + ", first.hotkey.ToArray()) + " at the desktop to see your folders. Click this icon for settings.");
        }

        // A monitor came, went or changed. Folders without a monitor move to one that is there, but
        // their saved place stays, so they return when the monitor does.
        void ScreensChanged(object sender, EventArgs e)
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (view != null) view.Dismiss();
                foreach (Tile t in tiles) t.ToSavedPlace();
                widgets.ToSavedPlaces();
                Spread();
            }));
        }

        // Folders and widgets whose monitor is gone were pulled to the edge of another one, perhaps on top of each other. Those
        // that lie on something go to the nearest free place, and so does a new folder. Call it after placing all of them again.
        void Spread(Tile added = null)
        {
            widgets.Spread();
            List<Tile> pulled = tiles.Where(t => t == added || DeskGrid.Away(t, t.Folder.x, t.Folder.y)).ToList();
            List<Rect> placed = tiles.Except(pulled).Select(t => t.Box).Concat(widgets.Boxes()).ToList();
            foreach (Tile t in pulled)
            {
                if (DeskGrid.Taken(t.Box, placed)) ToFreeCell(t, placed);
                placed.Add(t.Box);
            }
        }

        static void ToFreeCell(Tile t, List<Rect> placed)
        {
            t.MoveTo(DeskGrid.Free(t.Box.TopLeft, t.Box.Size, AreaFor(t, t.Box.TopLeft), r => DeskGrid.Taken(r, placed)));
        }

        // Windows was switched between dark and light.
        void SystemLookChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (e.Category != Microsoft.Win32.UserPreferenceCategory.General || config.look.theme != "system") return;
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                bool was = Theme.Dark;
                Theme.Use(config.look);
                if (Theme.Dark == was) return;
                foreach (Tile t in tiles) t.Restyle();
                widgets.Restyle();
                Spread();
                if (settings != null) settings.Reload();
            }));
        }

        // Keeps a copy of the settings for each of the last ten days it was started, as they were at that start.
        void BackUp()
        {
            try
            {
                Directory.CreateDirectory(BackupDir);
                string copy = BackupFile(DateTime.Now.ToString("yyyy-MM-dd"));
                if (File.Exists(copy)) return;
                File.Copy(configPath, copy);
                foreach (string old in Directory.GetFiles(BackupDir, Path.GetFileName(BackupFile("????-??-??"))).OrderByDescending(f => f).Skip(10)) File.Delete(old);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        string BackupDir { get { return Path.Combine(Path.GetDirectoryName(configPath), "backups"); } }

        string BackupFile(string which) { return Path.Combine(BackupDir, Path.GetFileNameWithoutExtension(configPath) + "-" + which + ".json"); }

        // Newest first, without days on which nothing had changed. The settings from just before the last restore are among them.
        public List<string> Backups()
        {
            try
            {
                return Directory.GetFiles(BackupDir, Path.GetFileName(BackupFile("*")))
                    .GroupBy(f => File.GetLastWriteTimeUtc(f)).OrderByDescending(g => g.Key).Select(g => g.First()).ToList();
            }
            catch (IOException) { return new List<string>(); }
            catch (UnauthorizedAccessException) { return new List<string>(); }
        }

        // Goes back to a backup. Afterwards exactly the desktop files that are in a folder are hidden.
        public void RestoreBackup(string backup)
        {
            try
            {
                Config next = Config.Load(backup);
                next.hidden.Clear();   // what is hidden now counts, and Apply adds that
                Save();
                // The one from the time before is kept too.
                Directory.CreateDirectory(BackupDir);
                if (File.Exists(BackupFile("before-restore"))) File.Copy(BackupFile("before-restore"), BackupFile("before-restore-2"), true);
                File.Copy(configPath, BackupFile("before-restore"), true);
                if (view != null) view.Close();
                foreach (Folder f in config.folders) Shortcuts.Delete(f);
                Apply(next);
                var filed = new HashSet<string>(config.folders.SelectMany(f => f.apps), StringComparer.OrdinalIgnoreCase);
                List<string> show = config.hidden.Where(h => !filed.Contains(h)).ToList().Where(h => !DesktopFiles.Unhide(config, h)).ToList();
                List<string> hide = filed.Where(f => !DesktopFiles.Hide(config, f, Save)).ToList();
                Save();
                ShowAsAdministrator(show, null);
                HideAsAdministrator(hide);
                if (settings != null) Reveal();
            }
            catch (Exception ex) { Tell("The backup was not restored: " + ex.Message); }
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
            // Nor what Windows had before its banners and notification sounds were turned off.
            if (config != null) next.notifications.soundBefore = config.notifications.soundBefore;
            if (config != null)
                foreach (var b in config.notifications.bannersBefore)
                    next.notifications.bannersBefore[b.Key] = b.Value;
            config = next;
            Theme.Use(config.look);
            keys = Config.KeyCodes(config.hotkey);
            if (keys == null)
            {
                Tell("The hotkey in config.json is not valid. Using Ctrl+Shift+Space.");
                keys = Config.KeyCodes(Config.DefaultHotkey());
            }
            ShowHotkey();

            DesktopFiles.Reconcile(config, serverBack);
            if (config.realIcons) foreach (Folder f in config.folders) Shortcuts.Write(f, false);
            foreach (Folder f in config.folders) AddTile(f);
            widgets.Load();
            Spread();
            Shortcuts.Clean(config);
            // Only for the normal config, so test copies leave the menu alone.
            if (IsNormalConfig)
            {
                Shortcuts.WriteSendTo(true);
                Shortcuts.WriteDesktopMenu();
            }
            ApplyTaskbar();
            ApplyAssistant();
            notifier.Apply();
            // If the file was edited again since it was read, leave it: it is reloaded in a second.
            if (!File.Exists(configPath) || File.GetLastWriteTimeUtc(configPath) == configWritten) Save();
            if (assistant != null) assistant.Restyle();
            if (settings != null) settings.Reload();
        }

        // ---- For the settings window. Read Config again each time: it is replaced when the file is edited.

        public Config Config { get { return config; } }

        bool IsNormalConfig { get { return Path.GetDirectoryName(configPath) + "\\" == AppDomain.CurrentDomain.BaseDirectory; } }

        // Call after changing Config.taskbar.
        public void ApplyTaskbar()
        {
            config.taskbar.Check();
            if (IsNormalConfig) Taskbar.Apply(config.taskbar.style);
            if (IsNormalConfig && config.taskbar.lockedLayout != 0) KeyboardLock.Start();
            ApplyStart();
            if (config.taskbar.panel && panelIcon == null)
            {
                // A click on it while the panel is open closes that already when the button goes down, because it loses the focus.
                // Letting go must not open it again. (Windows 11 tells of the press only then, too.)
                panelIcon = new PanelIcon(delegate
                {
                    if (panel != null) panel.Dismiss();
                    else if (clock.ElapsedMilliseconds - panelClosed > 500) OpenPanel();
                });
            }
            else if (!config.taskbar.panel && panelIcon != null)
            {
                panelIcon.Dispose();
                panelIcon = null;
            }
        }

        void ApplyStart()
        {
            // The variable lets a test copy, with settings elsewhere, try the menu.
            bool ours = config.taskbar.start != "normal"
                && (IsNormalConfig || Environment.GetEnvironmentVariable("NEATWINDOWS_TEST_START") == "1");
            if (!ours)
            {
                StartKeys.Stop();
                CloseStart();
                return;
            }
            StartApps.Refresh();
            StartKeys.Start(ToggleStart, CloseStart);
        }

        void ToggleStart(bool byMouse)
        {
            if (startMenu != null)
            {
                CloseStart();
                return;
            }
            startMenu = new StartMenu(config.taskbar.start, byMouse, () => Finder.Filed(config));
            startMenu.Closed += delegate { startMenu = null; StartApps.Refresh(); };   // for next time
            startMenu.Show();
        }

        void CloseStart()
        {
            if (startMenu != null) startMenu.Dismiss();
        }

        // The window that finds files and apps by name.
        public void OpenSearch(string text)
        {
            CloseDesktopMenu();
            if (search != null)
            {
                typing.Release();
                return;
            }
            search = new SearchWindow(this, text);
            search.Ready += typing.Release;
            search.Closed += delegate { search = null; KeepAlive(); };
            search.Show();
        }

        // ---- The AI assistant

        public Chat Chat { get { return chat; } }

        public Voice Voice { get { return voice; } }

        public Talk Talk { get { return talk; } }

        // What the user should know about its hotkeys, or empty.
        public string ChatKeysNote { get; private set; }
        public string VoiceKeysNote { get; private set; }

        // Call after changing its hotkeys. Without on the keys are free, to choose them anew.
        public void ApplyAssistant(bool on = true)
        {
            AssistantOptions o = config.assistant.Check();
            ChatKeysNote = Watch(ref chatKeys, on ? o.chatKeys : null, AssistantPressed, new[] { config.hotkey });
            VoiceKeysNote = Watch(ref voiceKeys, on ? o.voiceKeys : null, talk.Pressed, new[] { config.hotkey, o.chatKeys });
        }

        static string Watch(ref AssistantHotkey keys, List<string> names, Action pressed, List<string>[] taken)
        {
            bool wanted = names != null && names.Count > 0;
            if (!wanted && keys == null) return "";
            if (keys == null) keys = new AssistantHotkey(pressed);
            int[] codes = wanted ? Config.KeyCodes(names) : null;
            bool twice = codes != null && taken.Select(t => Config.KeyCodes(t)).Any(t => t != null && t.OrderBy(k => k).SequenceEqual(codes.OrderBy(k => k)));
            keys.Set(twice ? null : codes);
            return twice ? "Another hotkey of NeatWindows has these keys. Choose others." : wanted && codes == null ? "These keys cannot be used." : keys.Note;
        }

        void AssistantPressed()
        {
            if (assistant != null && assistant.InFront) assistant.Close();
            else OpenAssistant();
        }

        // Its window. It stays open beside other programs, and what the AI does goes on when it is closed.
        public void OpenAssistant()
        {
            CloseDesktopMenu();
            if (assistant == null)
            {
                assistant = new AssistantWindow(this);
                assistant.Closed += delegate { assistant = null; KeepAlive(); };
                assistant.Show();
            }
            if (assistant.WindowState == WindowState.Minimized) assistant.WindowState = WindowState.Normal;
            Native.TakeKeyboard(assistant, assistant.View.Box);
        }

        // Call after changing what is behind it.
        public void RestyleAssistant() { if (assistant != null) assistant.Restyle(); }

        public void OpenAssistantSettings()
        {
            OpenSettings(null);
            settings.ShowAssistant();
        }

        // 0 unlocks.
        public void LockKeyboard(long layout)
        {
            if (!IsNormalConfig) return;
            TaskbarOptions o = config.taskbar;
            if (layout != 0)
            {
                if (o.shortcutsBefore == null) o.shortcutsBefore = KeyboardLock.ReadShortcuts();
                o.lockedLayout = layout;
                Save();   // before changing them, so that the old ones are never lost
                KeyboardLock.Start();
            }
            else
            {
                KeyboardLock.Stop(o.shortcutsBefore);
                o.lockedLayout = 0;
                o.shortcutsBefore = null;
                Save();
            }
        }

        public void OpenPanel()
        {
            if (panel != null) return;
            panel = new QuickPanel(this);
            panel.Closed += delegate { panel = null; panelClosed = clock.ElapsedMilliseconds; };
            panel.Show();
            panel.Activate();
            Native.TakeKeyboard(panel, panel);   // if Windows refused that: else neither Esc nor a click elsewhere closes it
        }

        // Opens the settings, on the page of one folder unless it is null.
        public void OpenSettings(Folder folder)
        {
            if (settings == null)
            {
                settings = new SettingsWindow(this);
                settings.Closed += delegate { settings = null; KeepAlive(); };
                settings.Show();
            }
            if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
            settings.Activate();
            settings.ShowFolder(folder);
            Reveal();   // the folders stay up while the settings are open, to see what changes do
        }

        public Updater Updater { get { return updater; } }

        void OpenAbout()
        {
            OpenSettings(null);
            settings.ShowAbout();
        }

        // ---- Widgets

        public WidgetHost Widgets { get { return widgets; } }

        public Notifier Notifier { get { return notifier; } }

        // Opens the settings on the widgets page, at one widget unless it is null.
        public void OpenWidgetSettings(Widget widget)
        {
            OpenSettings(null);
            settings.ShowWidget(widget);
        }

        // The places of the closed folders, so that widgets are not put on them.
        public IEnumerable<Rect> FolderBoxes()
        {
            return tiles.Select(t => t.Box);
        }

        public void Log(string what)
        {
            try { File.AppendAllText(configPath + ".errors.log", DateTime.Now + " " + what + "\r\n"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // Call after changing Config.look or the colour, view or sorting of a folder.
        public void ApplyLook()
        {
            config.look.Check();
            Theme.Use(config.look);
            foreach (Tile t in tiles) t.Restyle();
            widgets.Restyle();
            if (assistant != null) assistant.Restyle();
            Spread();
            SaveSoon();
        }

        // Saves once changes stop coming, for sliders and typing.
        public void SaveSoon()
        {
            saveTimer.Stop();
            saveTimer.Start();
        }

        // False if a name is not a usable key; then nothing changes.
        public bool SetHotkey(List<string> names)
        {
            int[] codes = Config.KeyCodes(names);
            if (codes == null) return false;
            config.hotkey = names;
            keys = codes;
            blocked = true;   // the keys are probably still down
            ShowHotkey();
            Save();
            return true;
        }

        public void SetRealIcons(bool on)
        {
            config.realIcons = on;
            foreach (Folder f in config.folders)
                if (on) Shortcuts.Write(f, false);
                else Shortcuts.Delete(f);
            Shortcuts.Clean(config);
            Save();
        }

        void ShowHotkey()
        {
            string text = "NeatWindows - hold " + string.Join("+", config.hotkey.ToArray());
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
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

        public void Tell(string message) { Tell(message, null); }

        void Tell(string message, Action click)
        {
            toldClick = click;
            tray.ShowBalloonTip(5000, "NeatWindows", message, Forms.ToolTipIcon.Info);
        }

        // A click on the last message, in the list behind the grey dot.
        public void MessageClicked()
        {
            if (toldClick != null) toldClick();
            else OpenSettings(null);
        }

        void CreateTray()
        {
            Forms.ContextMenu menu = new Forms.ContextMenu();
            menu.MenuItems.Add(new Forms.MenuItem("Settings...", delegate { OpenSettings(null); }) { DefaultItem = true });
            menu.MenuItems.Add("Show folders", delegate { Reveal(); });
            menu.MenuItems.Add("Search...", delegate { OpenSearch(""); });
            menu.MenuItems.Add("AI assistant", delegate { OpenAssistant(); });
            menu.MenuItems.Add("Talk to the AI assistant", delegate { talk.Pressed(); });
            menu.MenuItems.Add("New folder", delegate { NewFolder(); });
            menu.MenuItems.Add("Add widget...", delegate { OpenWidgetSettings(null); });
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
                Icon = AppIcon.Tray(Forms.SystemInformation.SmallIconSize.Width),
                ContextMenu = menu,
                Visible = true
            };
            tray.BalloonTipClicked += delegate { if (toldClick != null) toldClick(); };
            tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) OpenSettings(null); };
        }

        public void Dispose()
        {
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemLookChanged;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= ScreensChanged;
            hotkey.Dispose();
            mouse.Dispose();
            typing.Dispose();
            talk.Close();
            voice.Close();
            SpeechEngine.Shared.Close();   // it would hold on to the program's file, which an update replaces
            chat.Close();
            if (chatKeys != null) chatKeys.Dispose();
            if (voiceKeys != null) voiceKeys.Dispose();
            updater.Stop();
            if (saveTimer.IsEnabled) Save();
            widgets.Dispose();
            notifier.Dispose();
            // While NeatWindows runs its shortcuts are hidden. Show them now, as a way back in.
            if (config.realIcons)
                foreach (Folder f in config.folders)
                    try
                    {
                        // Icons from the network came in after its picture was made.
                        if (f.apps.Any(Icons.Away)) Shortcuts.Write(f, true);
                        else Shortcuts.SetVisible(f, true);
                    }
                    catch (Exception) { }
            tray.Dispose();
            if (panelIcon != null) panelIcon.Dispose();
            Taskbar.Restore();
            StartKeys.Dispose();
            if (IsNormalConfig && config.taskbar.lockedLayout != 0) KeyboardLock.Stop(config.taskbar.shortcutsBefore);
        }

        // Runs on the thread of the hotkey, about 60 times a second.
        void KeepLayout()
        {
            long layout = config.taskbar.lockedLayout;
            if (layout != 0 && IsNormalConfig) KeyboardLock.Keep(new IntPtr(layout));
        }

        // The hotkey went down, or was let go after so many milliseconds (-1: another key was pressed with it).
        void HotkeyChanged(bool down, int lasted)
        {
            if (!down)
            {
                // While this thread is busy for a moment, a quick press is over before it can look at the keys.
                if (!settled && lasted >= config.holdMs && DesktopLayer.Free) Reveal();
                settled = false;
            }
            Tick();
        }

        void Tick()
        {
            Follow();
            // Fast only while there is something to follow closely. The hotkey is watched elsewhere and calls this.
            TimeSpan pace = visible || desktopMenu != null || heldSince >= 0 && !blocked ? Fast : Slow;
            if (timer.Interval != pace) timer.Interval = pace;
        }

        void Follow()
        {
            long now = clock.ElapsedMilliseconds;
            if (now >= nextTaskbar)
            {
                nextTaskbar = now + 90;
                if (panelIcon != null) QuickPanel.Watch();
                if (IsNormalConfig && config.taskbar.style != "normal") Taskbar.Apply(config.taskbar.style);
                widgets.StayOnDesktop();
            }
            bool held = HotkeyWatch.Held(keys);
            if (!held) { heldSince = -1; blocked = byHotkey = false; }
            else
            {
                if (heldSince < 0)
                {
                    heldSince = now;
                    if (!DesktopLayer.Free) blocked = settled = true;   // the user is in some app, not at the desktop
                }
                if (!blocked && HotkeyWatch.OthersDown(keys))
                {
                    blocked = settled = true;   // part of another shortcut, such as Ctrl+Shift+T
                    if (byHotkey && view == null) HideAll();
                }
                if (!blocked && now - heldSince >= config.holdMs)
                {
                    if (!visible) byHotkey = true;
                    settled = true;
                    Reveal();
                }
            }

            if (now >= nextConfigCheck && view == null && search == null && !dialogOpen && !widgets.Typing)
            {
                nextConfigCheck = now + 1000;
                ReloadIfEdited();
            }

            if (desktopMenu != null && desktopMenu.IsOpen
                // Esc is down, or was since the last look (the lowest bit): a quick press can fall in between.
                && ((Native.GetAsyncKeyState(0x1B) & 0x8001) != 0
                    // Another program came forward. The desktop itself taking the focus back does not count.
                    || (GetForegroundWindow() != menuFront && !DesktopLayer.Focused))) CloseDesktopMenu();

            typing.Listen(visible && config.typeToSearch && search == null && desktopMenu == null && view == null);
            if (!visible) { EndBand(); return; }
            WatchBand();
            // Another program took over: nothing stays selected.
            if (desktopMenu == null && !DesktopLayer.Focused)
                foreach (Tile t in tiles.Where(t => t.Selected)) t.Select(false);
            // The countdown does not run while the folders are being used.
            bool inUse = view != null || search != null || dialogOpen || settings != null || widgets.InUse
                || ((Native.GetAsyncKeyState(1) | Native.GetAsyncKeyState(2)) & 0x8000) != 0   // dragging
                || tiles.Any(t => t.IsMouseOver || (t.ContextMenu != null && t.ContextMenu.IsOpen));
            if (inUse) KeepAlive();
            else if (now >= hideAt) HideAll();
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
            timer.Interval = Fast;
            foreach (Tile t in tiles) t.FadeIn();
            widgets.Follow();
            Later(FollowFiles);   // reads the disk, so not before the folders are on screen
            if (config.typeToSearch && StartApps.Known.Count == 0) StartApps.Refresh();
        }

        void HideAll()
        {
            visible = false;
            typing.Listen(false);   // not at the next look: what is typed now is for the desktop
            // Not while the user types in a widget that stays.
            if (!widgets.HasFocus) DesktopLayer.ReturnFocus();
            foreach (Tile t in tiles) t.FadeOut();
            widgets.Follow();
            Later(FollowFiles);
        }

        static void Later(Action a) { Application.Current.Dispatcher.BeginInvoke(a, DispatcherPriority.Background); }

        public void FollowFiles()
        {
            Icons.LookAgain();
            if (!DesktopFiles.Reconcile(config, serverBack)) return;
            Save();
            foreach (Tile t in tiles) t.RefreshPreview();
        }

        Tile AddTile(Folder f)
        {
            Tile t = new Tile(f, this);
            tiles.Add(t);
            if (visible) t.FadeIn();
            else t.WarmUp();
            return t;
        }

        public void SelectTile(Tile chosen)
        {
            foreach (Tile t in tiles) t.Select(t == chosen);
        }

        // ---- Moving folders on the grid ------------------------------------------------

        readonly Dictionary<Tile, Point> dragged = new Dictionary<Tile, Point>();   // where each started

        public void StartDrag()
        {
            dragged.Clear();
            foreach (Tile t in tiles.Where(t => t.Selected)) dragged[t] = new Point(t.Left, t.Top);
        }

        static Rect AreaFor(Tile t, Point at)
        {
            return Ui.WorkAreaAt(t, new Point(at.X + t.Width / 2, at.Y + t.Height / 2));
        }

        public void Drag(Vector by)
        {
            foreach (var d in dragged)
            {
                Point to = d.Value + by;
                Point cell = DeskGrid.Snap(to, new Size(d.Key.Width, d.Key.Height), AreaFor(d.Key, to));
                d.Key.Left = cell.X;
                d.Key.Top = cell.Y;
            }
        }

        // Puts each moved folder in a cell of its own, and remembers the places.
        public void EndDrag()
        {
            List<Rect> placed = tiles.Where(t => !dragged.ContainsKey(t)).Select(t => t.Box).Concat(widgets.Boxes()).ToList();
            foreach (Tile t in dragged.Keys)
            {
                ToFreeCell(t, placed);
                t.Folder.x = t.Left;
                t.Folder.y = t.Top;
                placed.Add(t.Box);
            }
            dragged.Clear();
            Save();
        }

        // ---- Selecting by dragging over the desktop ------------------------------------

        bool mouseWas;
        System.Drawing.Point? band;      // where the drag over the bare desktop began
        HashSet<Tile> before;            // what Ctrl keeps selected

        Band rectangle;                  // ours, when Explorer draws none

        // Selects the folders covered by a drag that began on the bare desktop.
        void WatchBand()
        {
            bool down = (Native.GetAsyncKeyState(Forms.SystemInformation.MouseButtonsSwapped ? 2 : 1) & 0x8000) != 0;
            bool began = down && !mouseWas;
            mouseWas = down;
            if (!down) { EndBand(); return; }
            System.Drawing.Point now = Forms.Cursor.Position;
            if (began && DesktopHit.Blank(now.X, now.Y))
            {
                band = now;
                bool ctrl = (Native.GetAsyncKeyState(0x11) & 0x8000) != 0;
                before = new HashSet<Tile>(tiles.Where(t => ctrl && t.Selected));
                foreach (Tile t in tiles) t.Select(before.Contains(t));
            }
            if (band == null) return;
            // The press on the desktop can have put it in front of the folders.
            foreach (Tile t in tiles.Where(t => t.IsVisible)) DesktopLayer.Place(t);
            var from = band.Value;
            if (Math.Abs(now.X - from.X) < 4 && Math.Abs(now.Y - from.Y) < 4) return;
            var area = new Rect(new Point(from.X, from.Y), new Point(now.X, now.Y));
            if (rectangle == null && Band.Needed) rectangle = new Band();
            if (rectangle != null) rectangle.Cover(area);
            foreach (Tile t in tiles.Where(t => t.IsVisible))
                t.Select(before.Contains(t) || area.IntersectsWith(new Rect(t.PointToScreen(new Point(0, 0)), t.PointToScreen(new Point(t.ActualWidth, t.ActualHeight)))));
        }

        void EndBand()
        {
            band = null;
            if (rectangle != null) rectangle.Close();
            rectangle = null;
        }

        // ---- Our menu on the bare desktop ----------------------------------------------

        ContextMenu desktopMenu;
        IntPtr menuFront;                // the window in front while the menu is open

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        static MenuItem Entry(string glyph, string header, Action action)
        {
            MenuItem item = Ui.Item(header, action);
            item.Icon = Menus.Symbol(glyph);
            return item;
        }

        void ShowDesktopMenu(int x, int y)
        {
            CloseDesktopMenu();
            var at = new System.Drawing.Point(x, y);
            // StaysOpen: WPF would close it at once when a folder had the focus, so we close it ourselves.
            var menu = new ContextMenu { Placement = PlacementMode.AbsolutePoint, StaysOpen = true };
            menu.Items.Add(Entry("\uE8F4", "New NeatWindows folder", () => NewFolder(at)));
            // With the desktop icons turned off, a new Windows folder or file could not be seen.
            bool icons = !Band.Needed;
            if (icons)
            {
                menu.Items.Add(Entry("\uE8B7", "New folder", () => NewDirectory(at)));
                menu.Items.Add(NewFileEntry(at));
            }
            menu.Items.Add(Entry("\uE710", "Add widget...", () => OpenWidgetSettings(null)));
            menu.Items.Add(Entry("\uE721", "Search...", () => OpenSearch("")));
            if (config.assistant.provider.Length > 0) menu.Items.Add(Entry("\uE8F2", "AI assistant", OpenAssistant));
            menu.Items.Add(new Separator());
            MenuItem show = Ui.Item("Show desktop icons", DesktopView.ToggleIcons);
            show.IsChecked = icons;
            menu.Items.Add(show);
            menu.Items.Add(Entry("\uE7F4", "Display settings", () => Start("ms-settings:display")));
            menu.Items.Add(Entry("\uE771", "Personalise", () => Start("ms-settings:personalization")));
            menu.Items.Add(Entry("\uE713", "NeatWindows settings", () => OpenSettings(null)));
            menu.Items.Add(new Separator());
            MenuItem more = Entry("\uE712", "More options", () => Later(() => MouseWatch.WindowsMenu(x, y)));
            more.InputGestureText = "Shift+right-click";
            menu.Items.Add(more);

            double scale;
            using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96.0;
            menu.HorizontalOffset = x / scale;
            menu.VerticalOffset = y / scale;
            menu.Opened += delegate
            {
                menuFront = GetForegroundWindow();
            };
            menu.Closed += delegate { if (desktopMenu == menu) desktopMenu = null; };
            Native.GetAsyncKeyState(0x1B);   // an Esc from before does not count
            desktopMenu = menu;
            timer.Interval = Fast;
            menu.IsOpen = true;
        }

        MenuItem NewFileEntry(System.Drawing.Point at)
        {
            MenuItem item = new MenuItem { Header = "New file", Icon = Menus.Symbol("\uE8A5") };
            item.Items.Add(new MenuItem { IsEnabled = false });     // makes it a submenu before it is filled
            bool filled = false;
            item.SubmenuOpened += delegate
            {
                if (filled) return;
                filled = true;
                item.Items.Clear();
                foreach (NewFileKind each in NewFiles.All())
                {
                    NewFileKind kind = each;
                    item.Items.Add(Ui.Item(kind.Name.Replace("_", "__"), () => NewFile(kind, at)));
                }
            };
            return item;
        }

        // Whether a place on the screen is on a menu or on one of its open submenus, each a window of its own.
        static bool OnMenu(Visual part, ItemsControl menu, Point at)
        {
            var source = part == null ? null : PresentationSource.FromVisual(part);
            var box = source == null ? null : source.RootVisual as FrameworkElement;
            if (box != null && new Rect(box.RenderSize).Contains(box.PointFromScreen(at))) return true;
            return menu.Items.OfType<MenuItem>().Where(i => i.IsSubmenuOpen)
                .Any(i => OnMenu(i.Items.OfType<MenuItem>().FirstOrDefault(), i, at));
        }

        void CloseDesktopMenu()
        {
            if (desktopMenu != null) desktopMenu.IsOpen = false;
            desktopMenu = null;
        }

        bool clicked;                    // a first click on the bare desktop, waiting for a second
        uint clickTime;
        System.Drawing.Point clickAt;

        // Both clicks must hit the bare desktop, so that closing a window with the first does not count.
        void DoubleClick(int x, int y, bool primary, uint time)
        {
            if (!primary || !config.doubleClick || !DesktopHit.Blank(x, y)) { clicked = false; return; }
            var within = Forms.SystemInformation.DoubleClickSize;
            bool second = clicked && time - clickTime <= (uint)Forms.SystemInformation.DoubleClickTime
                && Math.Abs(x - clickAt.X) <= within.Width / 2 && Math.Abs(y - clickAt.Y) <= within.Height / 2;
            clicked = !second;
            clickTime = time;
            clickAt = new System.Drawing.Point(x, y);
            if (second) Reveal();
        }

        // A button went down somewhere: outside the menu, that closes it.
        void Pressed(int x, int y, bool primary, uint time)
        {
            DoubleClick(x, y, primary, time);
            if (search != null) search.Pressed(new Point(x, y));
            ContextMenu menu = desktopMenu;
            if (menu == null || PresentationSource.FromVisual(menu) == null) return;
            if (!OnMenu(menu, menu, new Point(x, y))) CloseDesktopMenu();
        }

        void Start(string what)
        {
            try { Process.Start(what); }
            catch (Exception ex) { Tell("Not opened: " + ex.Message); }
        }

        void NewDirectory(System.Drawing.Point at)
        {
            try
            {
                string path = Path.Combine(DesktopFiles.UserDesktop, "New folder");
                for (int n = 2; Directory.Exists(path) || File.Exists(path); n++)
                    path = Path.Combine(DesktopFiles.UserDesktop, "New folder (" + n + ")");
                Directory.CreateDirectory(path);
                PlaceWhenShown(path, at);
            }
            catch (IOException ex) { Tell("No folder made: " + ex.Message); }
            catch (UnauthorizedAccessException ex) { Tell("No folder made: " + ex.Message); }
        }

        void NewFile(NewFileKind kind, System.Drawing.Point at)
        {
            try { PlaceWhenShown(kind.Make(DesktopFiles.UserDesktop), at); }
            catch (IOException ex) { Tell("No file made: " + ex.Message); }
            catch (UnauthorizedAccessException ex) { Tell("No file made: " + ex.Message); }
        }

        // A message from a second copy, started by a folder shortcut or with --restore.
        public void Handle(string[] message)
        {
            if (message.Length == 1 && message[0] == "--restore") { RestoreAll(); return; }
            if (message.Length == 1 && message[0] == "--exit") { Application.Current.Shutdown(); return; }
            if (message.Length == 1 && message[0] == "--settings") { OpenSettings(null); return; }
            if (message.Length == 1 && message[0] == "--updated") { Tell("NeatWindows is updated to version " + Updater.Running + "."); return; }
            if (message.Length == 1 && message[0] == "--panel") { OpenPanel(); return; }
            if (message.Length == 1 && message[0] == "--assistant") { OpenAssistant(); return; }
            if (message.Length == 1 && message[0] == "--talk") { talk.Pressed(); return; }
            if (message.Length > 0 && message[0] == "--search") { OpenSearch(string.Join(" ", message.Skip(1).ToArray())); return; }
            if (message.Length == 1 && message[0] == "--examples") { notifier.Examples(); return; }
            if (view == null && !dialogOpen) ReloadIfEdited();
            if (message.Length == 1 && message[0] == "--new") { NewFolder(); return; }
            if (message.Length > 1 && message[0] == "--new") { NewFolderFrom(message.Skip(1).ToList()); return; }
            if (message.Length < 2 || message[0] != "--folder") return;
            Folder folder = config.folders.FirstOrDefault(f => f.id == message[1])
                ?? config.folders.FirstOrDefault(f => f.name == message[1]);
            if (folder == null) return;
            if (message.Length > 2)
            {
                AddApps(folder, message.Skip(2));
                if (view != null) view.Sync();
                Reveal();
                return;
            }
            OpenView(folder, Forms.Cursor.Position);
        }

        // The same, from its place on the desktop. The settings may have been read again since folder was looked up.
        public void OpenFolder(Folder folder)
        {
            Tile tile = tiles.FirstOrDefault(t => t.Folder.id == folder.id);
            if (tile == null) return;
            Reveal();
            tile.Open();
        }

        // Opens a folder, zooming out of the point where its icon is (in screen pixels).
        public void OpenView(Folder folder, System.Drawing.Point from)
        {
            if (view != null) view.Close();
            if (DesktopFiles.Reconcile(config, serverBack)) Save();
            FolderView v = new FolderView(folder, this, from);
            v.Closed += delegate { if (view == v) view = null; KeepAlive(); };
            view = v;
            DesktopLayer.Place(v);
            v.Show();
            v.Activate();
        }

        public void RestoreAll()
        {
            List<string> failed = DesktopFiles.RestoreAll(config);
            Save();
            ShowAsAdministrator(failed, null);
            List<string> missing = failed.Where(m => !DesktopFiles.Exists(m)).ToList();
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
            saveTimer.Stop();
            config.Save(configPath);
            configWritten = File.GetLastWriteTimeUtc(configPath);
        }

        public void Launch(string app, bool asAdmin = false)
        {
            var info = new ProcessStartInfo(app) { UseShellExecute = true };
            if (asAdmin) info.Verb = "runas";
            Network.Start(info, wrong => { if (wrong == null) HideAll(); else NotStarted(app, wrong); });
        }

        public static void NotStarted(string what, Exception wrong)
        {
            var refused = wrong as System.ComponentModel.Win32Exception;
            if (refused != null && refused.NativeErrorCode == 1223) return;   // the user said no to Windows' question
            // On a thread of its own. Else it belongs to the window of ours that is in front, such as the search. That one closes
            // when the message comes up, and would take it along. Above all windows, because for a server that is off it comes
            // most of a minute later, when the user is doing something else.
            new Thread(() => MessageBoxW(IntPtr.Zero, "Could not start " + what + "\n" + wrong.Message, "NeatWindows",
                0x10000 /* MB_SETFOREGROUND */ | 0x40000 /* MB_TOPMOST */)) { IsBackground = true }.Start();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBoxW(IntPtr owner, string text, string title, uint type);

        // The same for something found by searching, which can be a Store app.
        public void Launch(StartApp app, bool asAdmin)
        {
            if (!app.Store) { Launch(app.Path, asAdmin); return; }
            Process.Start("explorer.exe", "shell:AppsFolder\\" + app.Path);
            HideAll();
        }

        public void PickApp(Folder folder)
        {
            if (Pick(folder, null)) OpenView(folder, Forms.Cursor.Position);
        }

        // Lets the user choose files and adds them. False if nothing was added.
        public bool Pick(Folder folder, Window window)
        {
            string[] files = PickFiles("Add apps to " + folder.name, "Apps and shortcuts|*.exe;*.lnk;*.url;*.bat|All files|*.*", window);
            if (files == null || !config.folders.Contains(folder)) return false;   // removed in the meantime
            AddApps(folder, files);
            return true;
        }

        // The files the user chose, or null. The folders stay while they are asked.
        public string[] PickFiles(string title, string filter, Window window = null)
        {
            if (dialogOpen) return null;
            dialogOpen = true;
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = title,
                Filter = filter,
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Multiselect = true,
                DereferenceLinks = false
            };
            bool picked;
            try { picked = (window == null ? dialog.ShowDialog() : dialog.ShowDialog(window)) == true; }
            finally { dialogOpen = false; }
            KeepAlive();
            return picked ? dialog.FileNames : null;
        }

        public void AddApps(Folder folder, IEnumerable<string> paths)
        {
            var refused = new List<string>();
            foreach (string p in paths.ToList())
            {
                // A script can pass a blank or mistyped path; stored, it would break the folder's shortcut.
                if (!DesktopFiles.Exists(p) || Shortcuts.IsFolder(p)) continue;   // nor can a folder go inside a folder
                if (!folder.apps.Contains(p, StringComparer.OrdinalIgnoreCase)) folder.apps.Add(p);
                if (!config.ids.ContainsKey(p)) config.ids[p] = FileIds.Of(p);
                if (!DesktopFiles.Hide(config, p, Save)) refused.Add(p);
            }
            Save();
            Changed(folder);
            HideAsAdministrator(refused);
        }

        // Takes apps out of a folder. With dropPx they were dragged to that place on the screen.
        public void RemoveApps(Folder folder, List<string> apps, System.Drawing.Point? dropPx)
        {
            int n = 0;
            var failed = new List<string>();
            var places = new Dictionary<string, System.Drawing.Point>(StringComparer.OrdinalIgnoreCase);
            foreach (string app in apps)
            {
                folder.apps.RemoveAll(a => string.Equals(a, app, StringComparison.OrdinalIgnoreCase));
                bool back = Unfile(app);
                if (!back) failed.Add(app);
                if (dropPx == null) continue;
                string icon = app;
                if (!DesktopFiles.OnDesktop(app))
                {
                    // It never was on the desktop: leave the file alone and put a shortcut there.
                    try { icon = Shortcuts.PutOnDesktop(app); }
                    catch (Exception ex) { Tell("No shortcut made for " + Icons.NameOf(app) + ": " + ex.Message); continue; }
                }
                // Each one below the last, and none underneath a widget.
                System.Drawing.Point place = widgets.Beside(new System.Drawing.Point(dropPx.Value.X, dropPx.Value.Y + 100 * n++));
                if (back) PlaceWhenShown(icon, place);
                else places[app] = place;
            }
            Save();
            Changed(folder);
            ShowAsAdministrator(failed, places);
        }

        // The closed folder at a place on the screen (in pixels), or null.
        public Folder FolderAt(System.Drawing.Point px)
        {
            Tile t = tiles.FirstOrDefault(x => x.IsVisible
                && new Rect(x.RenderSize).Contains(x.PointFromScreen(new Point(px.X, px.Y))));
            return t == null ? null : t.Folder;
        }

        // Marks the folder that would get a dragged app. Null for none.
        public void ShowDropTarget(Folder target)
        {
            foreach (Tile t in tiles) t.ShowDropTarget(t.Folder == target);
        }

        // Moves apps from one folder to another. Hidden files stay hidden.
        public void MoveApps(Folder from, List<string> apps, Folder to)
        {
            if (from == to) return;
            from.apps.RemoveAll(a => apps.Contains(a, StringComparer.OrdinalIgnoreCase));
            to.apps.AddRange(apps.Where(a => !to.apps.Contains(a, StringComparer.OrdinalIgnoreCase)));
            Save();
            Changed(from);
            Changed(to);
        }

        // Puts files in the Recycle Bin. Only files on a desktop are deleted, as on the desktop itself;
        // entries that point elsewhere (such as programs in C:\Windows) are never touched.
        // Returns the ones that are gone.
        public List<string> Delete(Folder folder, List<string> apps, IntPtr window)
        {
            var gone = new List<string>();
            var hidden = new List<string>();   // in the Recycle Bin
            List<string> files = apps.Where(a => DesktopFiles.OnDesktop(a)).ToList();
            foreach (string app in files)
                if (DesktopFiles.Exists(app) && !config.ids.ContainsKey(app)) config.ids[app] = FileIds.Of(app);
            // Hidden icons for all users: an administrator has to show them as well as delete them.
            List<string> shared = Rights.OwnAdministrator ? files.Where(f => DesktopFiles.CanAsk(f, false)).ToList() : new List<string>();
            DesktopFiles.AskToRecycle(shared);
            foreach (string app in files)
            {
                if (shared.Contains(app) ? DesktopFiles.Exists(app) : !DesktopFiles.Recycle(app, window)) continue;
                gone.Add(app);
                foreach (Folder f in config.folders) f.apps.RemoveAll(a => string.Equals(a, app, StringComparison.OrdinalIgnoreCase));
                // In the bin, so that it is visible if it is restored.
                string id;
                if (!DesktopFiles.Unhide(config, app) && config.ids.TryGetValue(app, out id)) hidden.Add(FileIds.Find(id));
                config.hidden.RemoveAll(h => string.Equals(h, app, StringComparison.OrdinalIgnoreCase));
            }
            Save();
            Changed(folder);
            hidden.RemoveAll(h => h == null || !DesktopFiles.CanAsk(h, false));
            if (hidden.Count > 0)
                Ask(false, hidden, () =>
                {
                    if (hidden.Any(h => DesktopFiles.CanAsk(h, false)))
                        Tell("Deleted, but still hidden in the Recycle Bin, as only an administrator can change that. You will not see it if you restore it.");
                });
            return gone;
        }

        // Renames a file on the desktop. Returns its new path, or null if that failed.
        public string RenameFile(string app, string name)
        {
            string target = Path.Combine(Path.GetDirectoryName(app), name + (Directory.Exists(app) ? "" : Path.GetExtension(app)));
            try { DesktopFiles.Move(config, app, target); }
            catch (Exception ex) { Tell("Not renamed: " + ex.Message); return null; }
            widgets.Renamed(app, target);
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
            var wait = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(150) };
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

        // Show the desktop icon again once no folder holds it. False if that failed.
        bool Unfile(string app)
        {
            return config.folders.Any(f => f.apps.Contains(app, StringComparer.OrdinalIgnoreCase))
                || DesktopFiles.Unhide(config, app);
        }

        static string Names(List<string> files)
        {
            return string.Join(", ", files.Select(f => Path.GetFileNameWithoutExtension(f)).ToArray());
        }

        // Waits for Windows' administrator question on a thread of its own, so that the folders keep working.
        void Ask(bool hide, List<string> files, Action then)
        {
            Dispatcher ui = Application.Current.Dispatcher;
            var thread = new Thread(() =>
            {
                try { DesktopFiles.Ask(hide, files); }
                finally { ui.BeginInvoke(then); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
        }

        // For files in a folder that could not be hidden: icons for all users of the PC.
        void HideAsAdministrator(List<string> files)
        {
            List<string> ask = files.Where(f => DesktopFiles.CanAsk(f, true)).ToList(), others = files.Except(ask).ToList();
            if (others.Count > 0) Tell("Added, but no rights to hide the icon: " + Names(others));
            if (ask.Count == 0) return;
            DesktopFiles.Record(config, ask);
            Save();
            Ask(true, ask, () =>
            {
                List<string> refused = DesktopFiles.Settle(config, ask);
                Save();
                if (refused.Count > 0) Tell("In the folder, but also still on the desktop, as only an administrator can hide it: " + Names(refused));
                // Taken out of the folder again before the answer.
                ShowAsAdministrator(ask.Except(refused).Where(f => !Unfile(f)).ToList(), null);
            });
        }

        // For files that left their folder and could not be shown. They then go to their place, if they have one.
        void ShowAsAdministrator(List<string> files, Dictionary<string, System.Drawing.Point> places)
        {
            List<string> ask = files.Where(f => DesktopFiles.CanAsk(f, false)).ToList();
            if (ask.Count == 0) return;
            Ask(false, ask, () =>
            {
                List<string> refused = ask.Where(f => DesktopFiles.CanAsk(f, false)).ToList();
                foreach (string f in ask.Except(refused))
                {
                    DesktopFiles.Unhide(config, f);   // takes it off the record
                    System.Drawing.Point place;
                    if (places != null && places.TryGetValue(f, out place)) PlaceWhenShown(f, place);
                }
                Save();
                if (refused.Count > 0)
                    Tell("Still hidden, as only an administrator can show it: " + Names(refused)
                        + ". In a Command Prompt run as administrator: attrib -h \"" + refused[0] + "\"");
            });
        }

        string FreeName()
        {
            int n = 1;
            while (config.folders.Any(f => f.name == "Folder " + n)) n++;
            return "Folder " + n;
        }

        // Adds an empty folder in the first free place on the main screen, without opening it.
        public Folder AddFolder()
        {
            var area = Forms.Screen.PrimaryScreen.WorkingArea;
            int step = Theme.Look.tileSize + 60;
            var at = new System.Drawing.Point(area.Left + step, area.Top + step);
            while (FolderNear(at, step - 10))
            {
                at.X += step;
                if (at.X > area.Right - step) at = new System.Drawing.Point(area.Left + step, at.Y + step);
                if (at.Y > area.Bottom - step) break;
            }
            return Add(FreeName(), at);
        }

        bool FolderNear(System.Drawing.Point px, int distance)
        {
            if (widgets.Boxes().Any(b => Near(b, px, distance))) return true;
            return tiles.Any(t =>
            {
                Point p = t.PointToScreen(Tile.PictureMiddle(Theme.Look));
                return Math.Abs(p.X - px.X) < distance && Math.Abs(p.Y - px.Y) < distance;
            });
        }

        // Would a folder with its picture here lie on a widget? b is in WPF units.
        static bool Near(Rect b, System.Drawing.Point px, int distance)
        {
            double scale;
            using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96.0;
            b.Inflate(distance / 2.0 / scale, distance / 2.0 / scale);
            return b.Contains(new Point(px.X / scale, px.Y / scale));
        }

        public void NewFolder() { NewFolder(Forms.Cursor.Position); }

        void NewFolder(System.Drawing.Point at)
        {
            // At that place, unless it is on the taskbar.
            Folder folder = Forms.Screen.FromPoint(at).WorkingArea.Contains(at) ? Add(FreeName(), at) : AddFolder();
            Reveal();
            OpenView(folder, Forms.Cursor.Position);
        }

        // px: where the middle of its icon goes, in screen pixels. It ends up on the screen and not on top of something else.
        Folder Add(string name, System.Drawing.Point px)
        {
            double scale;
            using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96.0;
            Point middle = Tile.PictureMiddle(Theme.Look);
            Folder folder = new Folder { id = Config.NewId(), name = name, x = px.X / scale - middle.X, y = px.Y / scale - middle.Y, apps = new List<string>() };
            config.folders.Add(folder);
            Tile tile = AddTile(folder);
            Spread(tile);
            folder.x = tile.Left;
            folder.y = tile.Top;
            if (config.realIcons) Shortcuts.Write(folder, false);
            Save();
            return folder;
        }

        public void RemoveFolder(Folder folder)
        {
            config.folders.Remove(folder);
            List<string> failed = folder.apps.Where(app => !Unfile(app)).ToList();
            if (config.realIcons) Shortcuts.Delete(folder);
            Shortcuts.Clean(config);
            Save();
            DesktopLayer.ReturnFocus();
            foreach (Tile t in tiles.Where(t => t.Folder == folder).ToList())
            {
                tiles.Remove(t);
                t.Close();
            }
            ShowAsAdministrator(failed, null);
        }
    }

    // Starts NeatWindows at sign-in, for this user only.
    static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "NeatWindows";

        public static bool On
        {
            get { return PointsTo(Process.GetCurrentProcess().MainModule.FileName); }
            set
            {
                if (value) Set(Process.GetCurrentProcess().MainModule.FileName);
                else Remove();
            }
        }

        // The program that starts at sign-in, or null.
        public static string Target()
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
            {
                string command = key == null ? null : key.GetValue(Name) as string;
                return command == null ? null : command.Trim('"');
            }
        }

        public static bool PointsTo(string exe) { return string.Equals(Target(), exe, StringComparison.OrdinalIgnoreCase); }

        public static void Set(string exe)
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                key.SetValue(Name, "\"" + exe + "\"");
        }

        public static void Remove()
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                key.DeleteValue(Name, false);
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        // NeatWindows.exe [config.json] [--folder ID [files...]] [--new [files...]] [--settings] [--search [text]] [--restore] [--examples] [--exit] | --agent claude
        // Or --install and --uninstall: see Install.cs.
        [STAThread]
        static void Main(string[] args)
        {
            // Run by the hooks of Claude Code: note what happened and leave.
            if (args.Length == 2 && args[0] == "--agent")
            {
                AgentSignals.Hook(args[1]);
                return;
            }
            // Run by VoiceEngine: only makes sound out of words.
            if (args.Length == 1 && args[0] == "--voice-engine")
            {
                VoiceEngine.Run();
                return;
            }
            // Run by SpeakerEngine: the same, on the graphics card.
            if (args.Length == 1 && args[0] == "--speaker-engine")
            {
                SpeakerEngine.Run();
                return;
            }
            // Run by SpeechEngine: only writes down what it is given as sound.
            if (args.Length == 3 && args[0] == "--speech-engine")
            {
                SpeechEngine.Run(args[1] == "gpu", args[2]);
                return;
            }
            // Run as administrator by DesktopFiles.Ask.
            if (args.Length > 1 && (args[0] == "--hide" || args[0] == "--show" || args[0] == "--recycle"))
            {
                DesktopFiles.AsAdministrator(args);
                return;
            }
            if (args.Length > 0 && (args[0] == "--install" || args[0] == "--uninstall"))
            {
                Environment.ExitCode = Installer.Run(args);
                return;
            }
            string path = args.Length > 0 && !args[0].StartsWith("--")
                ? Path.GetFullPath(args[0])
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
            string[] message = args.SkipWhile(a => !a.StartsWith("--")).ToArray();
            // Restoring keeps administrator rights: files on the Public Desktop may need them.
            bool leaving = message.Length == 1 && (message[0] == "--exit" || message[0] == "--restore");
            if (!leaving && Rights.Restarted(path)) return;

            // One running copy per config file.
            string id = IdFor(path);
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
                        DesktopFiles.RestoreAllAsking(c);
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
                if (WindowsVersion.Mismatch != null) controller.Tell(WindowsVersion.Mismatch);   // it still runs
                if (Rights.Problem != null) controller.Tell(Rights.Problem);
                if (message.Length > 0) app.Dispatcher.BeginInvoke(new Action(() => controller.Handle(message)));
                app.Run();
                controller.Dispose();
            }
        }

        public static string IdFor(string configPath)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
                return "NeatWindows." + Process.GetCurrentProcess().SessionId + "."
                    + BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(configPath.ToLowerInvariant()))).Replace("-", "");
        }

        public static void Send(string id, string[] message)
        {
            AllowSetForegroundWindow(-1);
            try
            {
                using (var pipe = new NamedPipeClientStream(".", id, PipeDirection.Out))
                {
                    pipe.Connect(15000);   // the other copy may still be starting: slow just after signing in
                    using (var w = new StreamWriter(pipe))
                        foreach (string line in message) w.WriteLine(line);
                }
            }
            catch (TimeoutException) { MessageBox.Show("NeatWindows is running but does not answer. Try again in a moment.", "NeatWindows"); }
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
