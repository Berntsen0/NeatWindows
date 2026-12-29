// Neat notifications: small dots near the top right corner, over all windows, in place of banners.
// Green pulses for a Discord call, red counts Discord messages, blue and amber are Claude and Codex
// (finished, and waiting for an answer), and grey counts other programs' notifications. A click opens
// what the dot is about and takes it away; the grey one opens into a list first.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    public class NotificationOptions
    {
        public bool on { get; set; }
        public bool claude { get; set; }
        public bool codex { get; set; }
        public bool others { get; set; }        // other programs' notifications
        public bool hideBanners { get; set; }   // Windows' own banners, while NeatWindows runs
        public bool muteWindows { get; set; }   // the sounds of Windows' notifications, while NeatWindows runs
        public string app { get; set; }         // Discord application ID; empty takes the Discord widget's
        public string people { get; set; }      // whose direct messages; empty takes the Discord widget's
        public bool sound { get; set; }         // a tune when a dot comes or its number grows
        public int soundPause { get; set; }     // seconds before the same tune is heard again
        public Dictionary<string, string> tunes { get; set; }   // by kind of dot; else its own
        public Dictionary<string, int> volumes { get; set; }    // in percent, by kind of dot
        public List<string> screensOff { get; set; }   // device names of the screens without dots
        public Dictionary<string, int> bannersBefore { get; set; }   // what Windows had, to put back
        public int? soundBefore { get; set; }   // the same for the sounds: -1 for nothing, null if they are not turned off

        public NotificationOptions() { on = claude = codex = others = hideBanners = sound = true; soundPause = 10; }

        public NotificationOptions Check()
        {
            app = (app ?? "").Trim();
            people = (people ?? "").Trim();
            screensOff = screensOff ?? new List<string>();
            tunes = tunes ?? new Dictionary<string, string>();
            volumes = volumes ?? new Dictionary<string, int>();
            soundPause = Math.Max(3, Math.Min(60, soundPause));
            bannersBefore = new Dictionary<string, int>(bannersBefore ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase);
            return this;
        }

        internal string TuneOf(Chime kind)
        {
            string name;
            return tunes.TryGetValue(kind.ToString(), out name) ? name : Sounds.Default(kind);
        }

        internal int VolumeOf(Chime kind)
        {
            int volume;
            return volumes.TryGetValue(kind.ToString(), out volume) ? Math.Max(0, Math.Min(100, volume)) : Sounds.DefaultVolume;
        }
    }

    class Notifier : IDisposable
    {
        class Dot
        {
            public string Key, Tip, Mark = "";
            public Color Colour;
            public bool Pulse;
            public Chime Chime;
            public int Count = 1;   // how many it stands for
            public bool Expands;    // a click shows the list under the dots
            public Action Click;
        }

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int how);   // ShowWindow waits while the program is busy
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder text, int size);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);

        static readonly Color Green = Color.FromRgb(46, 204, 96), Red = Color.FromRgb(232, 60, 60),
            Blue = Color.FromRgb(62, 140, 250), Amber = Color.FromRgb(245, 166, 35), Grey = Color.FromRgb(120, 126, 138);

        // Programs in which Claude Code and Codex are used.
        static readonly string[] Editors = { "Antigravity IDE", "Antigravity", "Code", "Cursor", "claude", "Codex", "WindowsTerminal" };

        readonly Controller owner;
        readonly bool real;       // false for a test copy: it leaves Windows' settings alone
        // Without a priority a timer waits until no message at all is waiting. That made the dots come seconds late, for
        // example just after all windows were minimized.
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(500) };
        readonly Dictionary<string, Window> windows = new Dictionary<string, Window>();   // one for each screen, by its name
        string drawn = "";
        int ticks;
        DateTime examplesUntil;
        string openOn;                   // the screen whose list is open
        DateTime openUsed;               // when the mouse was last over it
        Dictionary<string, int> heard;   // what each dot stood for the last time
        string foreground = "";
        IntPtr front;                    // the window that name belongs to

        // Other programs' notifications that came while running and have not been dismissed.
        List<WindowsNote> notes = new List<WindowsNote>();
        HashSet<uint> seen;
        bool reading;

        public string Problem { get; private set; }

        public Notifier(Controller owner, bool real)
        {
            this.owner = owner;
            this.real = real;
            timer.Tick += delegate { Tick(); };
        }

        NotificationOptions Options { get { return owner.Config.notifications; } }

        // Call after changing Config.notifications, and after a config was loaded.
        public void Apply()
        {
            NotificationOptions o = Options;
            if (o.on) timer.Start();
            else
            {
                timer.Stop();
                Hide();
            }
            if (!o.on || !o.others) { seen = null; notes.Clear(); }
            Banners(o.on && o.others && o.hideBanners);
            WindowsSounds(o.muteWindows);   // also without the dots
        }

        void WindowsSounds(bool mute)
        {
            if (!real) return;
            try
            {
                if (mute) WindowsNotes.Mute(Options, owner.Save);
                else if (Options.soundBefore != null)
                {
                    WindowsNotes.Unmute(Options);
                    owner.Save();
                }
            }
            catch (Exception ex) { owner.Log("Windows' notification sounds: " + ex.Message); }
        }

        void Banners(bool hide)
        {
            if (!real) return;
            NotificationOptions o = Options;
            try
            {
                if (hide) WindowsNotes.Hide(o.bannersBefore, notes.Select(n => n.App), owner.Save);
                else if (o.bannersBefore.Count > 0)
                {
                    WindowsNotes.Restore(o.bannersBefore);
                    o.bannersBefore.Clear();
                    owner.Save();
                }
            }
            catch (Exception ex) { owner.Log("Windows' banners: " + ex.Message); }
        }

        // The Discord application and people: our own settings, or else the Discord widget's.
        public string DiscordApp { get { return Options.app.Length > 0 ? Options.app : FromWidget("app"); } }
        public string DiscordPeople { get { return Options.people.Length > 0 ? Options.people : FromWidget("people"); } }

        public bool WidgetHasPeople { get { return FromWidget("people").Length > 0; } }
        // Also when the widget has nobody yet: whoever is added here is then added there.
        public bool PeopleShared { get { return Options.people.Length == 0 && owner.Config.widgets.Any(w => w.kind == "discord"); } }

        // Changes the list where it comes from. A list taken from the widget is changed there, or the last person
        // removed here would come back from it at once.
        public void SetPeople(string people)
        {
            Widget from = !PeopleShared ? null : owner.Config.widgets.Where(w => w.kind == "discord")
                .OrderByDescending(w => (w.Get("people") ?? "").Trim().Length > 0).First();
            if (from == null) Options.people = people.Trim();
            else
            {
                from.Set("people", people);
                owner.Widgets.Changed(from);
            }
            owner.SaveSoon();
        }

        string FromWidget(string key)
        {
            return owner.Config.widgets.Where(w => w.kind == "discord").Select(w => (w.Get(key) ?? "").Trim()).FirstOrDefault(v => v.Length > 0) ?? "";
        }

        // Shows one of every dot for a while.
        public void Examples()
        {
            examplesUntil = DateTime.UtcNow.AddSeconds(8);
            timer.Start();
            Tick();
        }

        void Tick()
        {
            ticks++;
            string was = foreground;
            IntPtr h = GetForegroundWindow();
            if (h != front)
            {
                front = h;
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                foreground = Native.ProgramOf(pid);
            }
            bool arrived = foreground != was;   // the user just switched to another program
            var dots = new List<Dot>();
            if (DateTime.UtcNow < examplesUntil) AddExamples(dots);
            else if (!Options.on) { timer.Stop(); }
            else
            {
                AddDiscord(dots, foreground.StartsWith("Discord", StringComparison.OrdinalIgnoreCase));
                if (ticks % 2 == 0 || agents == null) ReadAgents();
                AddAgents(dots, arrived && Editors.Contains(foreground, StringComparer.OrdinalIgnoreCase));
                if (Options.others)
                {
                    if (ticks % 4 == 1) ReadOthers();
                    AddOthers(dots);
                }
                Ring(dots);
            }
            Draw(dots);
        }

        // A tune for what is new since the last time. What was there at the start is not news.
        void Ring(List<Dot> dots)
        {
            if (heard != null && Options.sound)
            {
                int before;
                var fresh = dots.Where(d => d.Count > (heard.TryGetValue(d.Key, out before) ? before : 0)).Select(d => d.Chime).ToList();
                if (fresh.Count > 0)
                {
                    Chime first = fresh.Min();
                    Sounds.Ring(first, Options.TuneOf(first), Options.VolumeOf(first), TimeSpan.FromSeconds(Options.soundPause));
                }
            }
            heard = dots.ToDictionary(d => d.Key, d => d.Count);
        }

        // ---- Discord

        void AddDiscord(List<Dot> dots, bool opened)
        {
            string app = DiscordApp;
            var chosen = Discord.Chosen(DiscordPeople);
            if (app.Length == 0 || !app.All(char.IsDigit) || chosen.Count == 0) return;
            Discord.Listen(app, chosen.Select(c => c.Key));
            var waiting = Discord.Waiting(chosen);
            // Discord does not say what was read in it, so being in it counts as having seen.
            if (opened)
            {
                foreach (DiscordPerson p in waiting) Discord.Seen(p.Channel);
                return;
            }
            var calls = waiting.Where(p => p.Calling).ToList();
            if (calls.Count > 0)
                dots.Add(new Dot
                {
                    Key = "call", Colour = Green, Pulse = true, Chime = Chime.Call,
                    Tip = string.Join(", ", calls.Select(p => p.Name).ToArray()) + " is calling",
                    Click = () => OpenDirect(calls[0])
                });
            var written = waiting.Where(p => p.Unread > 0).ToList();
            if (written.Count > 0)
                dots.Add(new Dot
                {
                    Key = "messages", Colour = Red, Mark = Number(written.Sum(p => p.Unread)), Chime = Chime.Message, Count = written.Sum(p => p.Unread),
                    Tip = string.Join("\n", written.Select(p => p.Name + ": " + Short(p.Text)).ToArray()),
                    Click = () => OpenDirect(written[0])
                });
        }

        void OpenDirect(DiscordPerson p)
        {
            Discord.Seen(p.Channel);
            Open("discord://-/channels/@me/" + p.Channel);
        }

        // ---- Claude and Codex

        List<AgentNote> agents;

        void ReadAgents()
        {
            agents = new List<AgentNote>();
            if (Options.claude) agents.AddRange(AgentSignals.Read());
            if (Options.codex) agents.AddRange(AgentSignals.ReadCodex());
        }

        void AddAgents(List<Dot> dots, bool opened)
        {
            foreach (string tool in new[] { "claude", "codex" })
                foreach (bool waiting in new[] { true, false })
                {
                    var these = agents.Where(a => a.Tool == tool && a.Waiting == waiting).OrderByDescending(a => a.Time).ToList();
                    if (these.Count == 0) continue;
                    // Going to the editor is enough to have seen that one finished, but not to have answered.
                    if (opened && !waiting)
                    {
                        foreach (AgentNote a in these) Forget(a);
                        continue;
                    }
                    string name = tool == "claude" ? "Claude" : "Codex";
                    string where = string.Join(", ", these.Select(a => a.Where).Where(w => w.Length > 0).Distinct().ToArray());
                    dots.Add(new Dot
                    {
                        Key = tool + (waiting ? "?" : "!"), Colour = waiting ? Amber : Blue, Pulse = waiting,
                        Chime = waiting ? Chime.Input : Chime.Done, Count = these.Count,
                        Mark = name.Substring(0, tool == "claude" ? 1 : 2) + (these.Count > 1 ? Number(these.Count) : ""),
                        Tip = name + (waiting ? " needs your answer" : " has finished") + (where.Length > 0 ? " in " + where : ""),
                        Click = () =>
                        {
                            foreach (AgentNote a in these) Forget(a);
                            Focus(these[0].Where);
                        }
                    });
                }
        }

        void Forget(AgentNote a)
        {
            AgentSignals.Forget(a);
            agents.Remove(a);
        }

        // Brings the editor to the front, the window of that folder if there is one.
        void Focus(string folder)
        {
            IntPtr best = IntPtr.Zero;
            int score = 0;
            var names = new Dictionary<uint, string>();
            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h)) return true;
                var title = new StringBuilder(300);
                if (GetWindowText(h, title, title.Capacity) == 0) return true;
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                string name;
                if (!names.TryGetValue(pid, out name)) names[pid] = name = Native.ProgramOf(pid);
                int rank = Array.FindIndex(Editors, e => e.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (rank < 0) return true;
                int found = 100 - rank + (folder.Length > 0 && title.ToString().IndexOf(folder, StringComparison.OrdinalIgnoreCase) >= 0 ? 1000 : 0);
                if (found > score) { score = found; best = h; }
                return true;
            }, IntPtr.Zero);
            if (best == IntPtr.Zero) return;
            if (IsIconic(best)) ShowWindowAsync(best, 9);
            SetForegroundWindow(best);
        }

        // ---- Other programs

        void ReadOthers()
        {
            if (reading) return;
            reading = true;
            var ui = Application.Current.Dispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<WindowsNote> now = null;
                string problem = null;
                try
                {
                    now = WindowsNotes.Read();
                    if (now == null) problem = "Allow apps to read notifications in Windows Settings, under Privacy, Notifications.";
                }
                catch (Exception ex) { problem = "Notifications cannot be read: " + ex.Message; }
                ui.BeginInvoke(new Action(() =>
                {
                    reading = false;
                    Problem = problem;
                    if (now != null) Take(now);
                }));
            });
        }

        void Take(List<WindowsNote> now)
        {
            if (!Options.on || !Options.others) return;
            var ids = new HashSet<uint>(now.Select(n => n.Id));
            notes.RemoveAll(n => !ids.Contains(n.Id));                  // cleared in Windows
            var fresh = seen == null ? new List<WindowsNote>() : now.Where(n => !seen.Contains(n.Id)).ToList();
            var all = seen == null ? now : fresh;                       // at first, only to learn who sends
            seen = ids;
            // A program's first notification is what makes Windows list it, so look each time there are new ones.
            if (all.Count > 0 && real && Options.hideBanners)
                try { WindowsNotes.Hide(Options.bannersBefore, all.Select(n => n.App), owner.Save); }
                catch (Exception ex) { owner.Log("Windows' banners: " + ex.Message); }
            // Discord's own notification about someone who already has a red dot would count twice.
            var listened = new List<string>();
            if (Discord.State == DiscordState.Connected)
                listened = Discord.Chosen(DiscordPeople).Select(c => c.Value).Where(v => v.Length > 0).ToList();
            notes.AddRange(fresh.Where(n => !(n.App.IndexOf("discord", StringComparison.OrdinalIgnoreCase) >= 0
                && listened.Contains(n.Title.Trim(), StringComparer.OrdinalIgnoreCase))));
        }

        // Goes to the program that sent one: its window if it has one, else starts it. Windows does not
        // tell which page or message the notification was about.
        void Visit(WindowsNote n)
        {
            // Our own message, shown here because the banners are off.
            if (n.AppName == "NeatWindows") { owner.MessageClicked(); return; }
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h) || GetWindowText(h, new StringBuilder(2), 2) == 0) return true;
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                string name = Native.ProgramOf(pid);
                if (name.Length < 4 || name == "explorer" || (n.App.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0
                    && n.AppName.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0)) return true;
                found = h;
                return false;
            }, IntPtr.Zero);
            if (found != IntPtr.Zero)
            {
                if (IsIconic(found)) ShowWindowAsync(found, 9);
                SetForegroundWindow(found);
            }
            // Balloons from tray icons have no program that can be started.
            else if (n.App.Length == 0 || n.App.StartsWith("Microsoft.Explorer.Notification", StringComparison.OrdinalIgnoreCase)) Open("ms-actioncenter:");
            else Open("shell:AppsFolder\\" + n.App);
        }

        static List<WindowsNote> Samples()
        {
            return new List<WindowsNote>
            {
                new WindowsNote { AppName = "Mail", Title = "Example: a new message", Text = "This is what another program's notification looks like." },
                new WindowsNote { AppName = "Steam", Title = "Example: download finished", Text = "Click an entry to go to the program." }
            };
        }

        // The notifications behind the grey dot, newest first.
        FrameworkElement List()
        {
            bool example = DateTime.UtcNow < examplesUntil;
            var all = new StackPanel();
            foreach (WindowsNote each in (example ? Samples() : notes.AsEnumerable().Reverse().ToList()))
            {
                WindowsNote n = each;
                var words = new StackPanel();
                words.Children.Add(Line(n.AppName.Length > 0 ? n.AppName : "Notification", 11, Theme.Faint));
                if (n.Title.Length > 0) words.Children.Add(Line(n.Title, 13, Theme.Text));
                if (n.Text.Length > 0) words.Children.Add(Line(n.Text, 12, Theme.Faint));
                var away = Line("\u00D7", 18, Theme.Faint);
                away.Padding = new Thickness(8, 0, 2, 4);
                away.VerticalAlignment = VerticalAlignment.Top;
                away.ToolTip = "Take away";
                away.MouseLeftButtonUp += (s, e) =>
                {
                    e.Handled = true;
                    notes.Remove(n);
                    Redraw();
                };
                var both = new DockPanel();
                DockPanel.SetDock(away, Dock.Right);
                both.Children.Add(away);
                both.Children.Add(words);
                var entry = new Border { Child = both, Padding = new Thickness(10, 7, 8, 7), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Cursor = Cursors.Hand };
                entry.MouseEnter += delegate { entry.Background = Theme.Hover; };
                entry.MouseLeave += delegate { entry.Background = Brushes.Transparent; };
                entry.MouseLeftButtonUp += delegate
                {
                    if (example) return;
                    notes.Remove(n);
                    openOn = null;
                    Redraw();
                    Visit(n);
                };
                all.Children.Add(entry);
            }
            var clear = Line("Clear all", 12, Theme.Faint);
            clear.HorizontalAlignment = HorizontalAlignment.Right;
            clear.Padding = new Thickness(10, 6, 10, 4);
            clear.Cursor = Cursors.Hand;
            clear.MouseLeftButtonUp += delegate
            {
                if (example) examplesUntil = DateTime.MinValue;
                else notes.Clear();
                openOn = null;
                Redraw();
            };
            all.Children.Add(clear);
            return new Border
            {
                Width = 320, Background = Theme.Solid, BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Right,
                Child = new ScrollViewer { Content = all, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }
            };
        }

        static TextBlock Line(string text, double size, Brush colour)
        {
            return new TextBlock
            {
                Text = text, FontFamily = new FontFamily("Segoe UI"), FontSize = size, Foreground = colour, Background = Brushes.Transparent,
                TextWrapping = TextWrapping.Wrap, MaxHeight = size * 4.2, TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        void Redraw()
        {
            drawn = "";
            Tick();
        }

        void AddOthers(List<Dot> dots)
        {
            if (notes.Count == 0) return;
            var lines = notes.AsEnumerable().Reverse().Take(6)
                .Select(n => (n.AppName.Length > 0 ? n.AppName + ": " : "") + Short(n.Title.Length > 0 ? n.Title : n.Text));
            dots.Add(new Dot
            {
                Key = "others", Colour = Grey, Mark = Number(notes.Count), Chime = Chime.Other, Count = notes.Count,
                Tip = string.Join("\n", lines.ToArray()),
                Expands = true
            });
        }

        void AddExamples(List<Dot> dots)
        {
            Action gone = () => { examplesUntil = DateTime.MinValue; Tick(); };
            dots.Add(new Dot { Key = "e1", Colour = Green, Pulse = true, Tip = "Someone is calling", Click = gone });
            dots.Add(new Dot { Key = "e2", Colour = Red, Mark = "3", Tip = "Discord messages", Click = gone });
            dots.Add(new Dot { Key = "e3", Colour = Amber, Pulse = true, Mark = "C", Tip = "Claude needs your answer", Click = gone });
            dots.Add(new Dot { Key = "e4", Colour = Blue, Mark = "Co", Tip = "Codex has finished", Click = gone });
            dots.Add(new Dot { Key = "e5", Colour = Grey, Mark = "2", Tip = "Other notifications", Expands = true });
        }

        // ---- The dots themselves

        void Draw(List<Dot> dots)
        {
            if (dots.Count == 0) { Hide(); return; }
            var screens = Forms.Screen.AllScreens.Where(s => !Options.screensOff.Contains(s.DeviceName)).ToList();
            foreach (string gone in windows.Keys.Where(k => screens.All(s => s.DeviceName != k)).ToList())
            {
                windows[gone].Close();
                windows.Remove(gone);
            }
            Window open;
            // The list closes with its dot, and when the mouse has been elsewhere for a while.
            if (openOn != null && windows.TryGetValue(openOn, out open) && open.IsMouseOver) openUsed = DateTime.UtcNow;
            if (!dots.Any(d => d.Expands) || DateTime.UtcNow - openUsed > TimeSpan.FromSeconds(12)) openOn = null;
            string now = string.Join("\n", dots.Select(d => d.Key + "|" + d.Mark + "|" + d.Tip).ToArray())
                + "|" + openOn + "|" + string.Join(",", notes.Select(n => n.Id.ToString()).ToArray());
            bool changed = now != drawn;
            drawn = now;
            foreach (Forms.Screen screen in screens)
            {
                Window window;
                bool added = !windows.TryGetValue(screen.DeviceName, out window);
                if (added) windows[screen.DeviceName] = window = Make(screen.DeviceName);
                if (changed || added)
                {
                    var all = (StackPanel)window.Content;
                    var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                    foreach (Dot d in dots) row.Children.Add(Make(d, screen.DeviceName));
                    all.Children.Clear();
                    all.Children.Add(row);
                    if (openOn == screen.DeviceName) all.Children.Add(List());
                }
                if (!window.IsVisible) window.Show();
                Place(window, screen);
            }
        }

        Window Make(string screen)
        {
            var window = new Window
            {
                Title = "NeatWindows notifications", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                ShowInTaskbar = false, ShowActivated = false, Topmost = true, ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight, Content = new StackPanel(),
                Left = -10000, Top = 0
            };
            Native.HideFromAltTab(window);
            // Clicking a dot must not take the keyboard from what the user is doing.
            window.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(window).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x08000000 /* WS_EX_NOACTIVATE */);
            };
            window.SizeChanged += delegate
            {
                Forms.Screen now = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == screen);
                if (now != null) Place(window, now);
            };
            return window;
        }

        // Below the close button of a maximized window, so that it stays free to click. In the screen's
        // own pixels, which also works for a screen left of or above the main one.
        static void Place(Window window, Forms.Screen screen)
        {
            var source = PresentationSource.FromVisual(window);
            if (source == null) return;
            double scale = source.CompositionTarget.TransformToDevice.M11;
            var area = screen.WorkingArea;
            // Also lifts it above other windows that stay on top: no size change, no focus.
            SetWindowPos(new WindowInteropHelper(window).Handle, new IntPtr(-1),
                area.Right - (int)Math.Ceiling((window.ActualWidth + 4) * scale), area.Top + (int)(34 * scale), 0, 0, 0x11);
        }

        void Hide()
        {
            drawn = "";
            openOn = null;
            foreach (Window window in windows.Values)
            {
                ((StackPanel)window.Content).Children.Clear();   // ends the pulsing
                window.Hide();
            }
        }

        FrameworkElement Make(Dot d, string screen)
        {
            double size = d.Mark.Length == 0 ? 14 : 18;
            var colour = new SolidColorBrush(d.Colour);
            var dot = new Grid
            {
                Width = 24, Height = 24, Cursor = Cursors.Hand, ToolTip = d.Tip,
                VerticalAlignment = VerticalAlignment.Center
            };
            ToolTipService.SetShowDuration(dot, 30000);
            if (d.Pulse)
            {
                // A ring that grows out of the dot and fades.
                var ring = new Ellipse { Width = size, Height = size, Fill = colour, RenderTransformOrigin = new Point(0.5, 0.5), IsHitTestVisible = false };
                var grow = new ScaleTransform(1, 1);
                ring.RenderTransform = grow;
                var time = new Duration(TimeSpan.FromSeconds(1.2));
                var wider = new DoubleAnimation(1, 24 / size, time) { RepeatBehavior = RepeatBehavior.Forever };
                grow.BeginAnimation(ScaleTransform.ScaleXProperty, wider);
                grow.BeginAnimation(ScaleTransform.ScaleYProperty, wider);
                ring.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.7, 0, time) { RepeatBehavior = RepeatBehavior.Forever });
                dot.Children.Add(ring);
            }
            dot.Children.Add(new Ellipse
            {
                Width = size, Height = size, Fill = colour, Stroke = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), StrokeThickness = 1,
                Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.6 }
            });
            if (d.Mark.Length > 0)
                dot.Children.Add(new TextBlock
                {
                    Text = d.Mark, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.Bold,
                    FontSize = d.Mark.Length > 2 ? 8 : 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                });
            Action click = d.Click;
            bool expands = d.Expands;
            dot.MouseLeftButtonUp += delegate
            {
                if (expands)
                {
                    openOn = openOn == screen ? null : screen;
                    openUsed = DateTime.UtcNow;
                    // Examples stay long enough to look at the list.
                    if (DateTime.UtcNow < examplesUntil) examplesUntil = DateTime.UtcNow.AddSeconds(15);
                }
                else click();
                Redraw();
            };
            return dot;
        }

        // ----

        static string Number(int n) { return n > 99 ? "99+" : n.ToString(); }

        static string Short(string text)
        {
            text = text.Replace('\r', ' ').Replace('\n', ' ');
            return text.Length > 60 ? text.Substring(0, 60) + "..." : text;
        }

        void Open(string what)
        {
            try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception ex) { owner.Tell("Could not open " + what + ": " + ex.Message); }
        }

        public void Dispose()
        {
            timer.Stop();
            foreach (Window window in windows.Values) window.Close();
            windows.Clear();
            Banners(false);
            WindowsSounds(false);
        }
    }
}
