// Talking with the AI assistant without its chat: the keys let it listen, it answers aloud, and a small window shows the
// newest of what was said. The conversation is the same as in the chat.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    // Everything is for the window thread.
    class Talk
    {
        const int Twice = 1000;        // milliseconds between two presses of Esc that stop everything

        readonly Controller owner;
        readonly DispatcherTimer escape = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(25) };
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        Listener listener;
        Captions captions;
        bool on;                       // from the keys until the last answer is done
        bool open;                     // the microphone is
        bool writing;                  // it no longer is, but what was said is not written down yet
        bool wasDown;
        bool between;                  // what was heard is being handed over
        int past = -1;                 // the question that is over, because the user begins with another. The window no longer shows it
        long pressedAt = -Twice;
        string heard = "", problem = "";

        public Talk(Controller owner)
        {
            this.owner = owner;
            owner.Chat.Changed += Show;
            owner.Voice.Changed += Show;
            owner.Voice.Finished += Answered;
            escape.Tick += delegate { LookForEscape(); };
        }

        public bool On { get { return on; } }

        CaptionOptions Options { get { return owner.Config.assistant.captions; } }

        // The keys: listen, or no longer. It can be told something else while it works or talks.
        public void Pressed()
        {
            if (listener != null) { StopListening(); EndIfDone(); return; }
            if (owner.Voice.Hears) return;   // the chat listens
            if (owner.Chat.Problem != null) { owner.OpenAssistantSettings(); return; }
            Listen(false);
        }

        void Listen(bool again)
        {
            if (owner.Voice.Talking) owner.Voice.Hush();
            if (!on)
            {
                on = true;
                Native.GetAsyncKeyState(0x1B);   // forgets an earlier press
                escape.Start();
            }
            heard = problem = "";
            open = writing = false;
            past = again ? -1 : owner.Chat.Question;
            owner.Voice.Prepare();
            Listener mine = listener = new Listener(owner.Config.assistant.speech);
            mine.Started += () => { if (listener == mine) { open = true; owner.Voice.Listening(this, true); } };
            mine.Heard += text => { if (listener == mine) { heard = text; Show(); } };
            mine.Closed += () => { if (listener == mine) { writing = true; owner.Voice.Writing(); Show(); } };
            mine.Ended += (text, wrong) =>
            {
                if (listener != mine) return;
                bool said = text.Trim().Length > 0;
                between = true;
                StopListening();
                if (said) owner.Voice.Hush();   // what was still to come of the answer before
                between = false;
                if (said)
                {
                    if (!owner.Chat.Send(text, mine.Language.Length > 0 ? mine.Language : "en")) End();
                    return;
                }
                if (wrong != null) Say(wrong);
                else if (!again) problem = "Nothing was heard.";
                EndIfDone();
            };
            mine.Start();
            Show();
        }

        // An answer that came in while it listened is still read.
        void EndIfDone() { if (!owner.Chat.Busy && !owner.Voice.Reads) End(); else Show(); }

        void StopListening()
        {
            Listener l = listener;
            listener = null;
            heard = "";
            if (l == null) return;
            l.Cancel();
            owner.Voice.Listening(this, false);
        }

        // Something that the user has to know, also when nothing shows it.
        void Say(string text)
        {
            problem = text;
            if (!Options.on) owner.Tell(text);
        }

        void Answered()
        {
            if (!on || listener != null) return;
            ChatLine last = owner.Chat.Lines.LastOrDefault();
            if (last != null && last.Kind == ChatKind.Error) Say(last.Text);
            // It asked something. Without listening again the answer could only be given with the keys.
            bool asks = last != null && last.Kind == ChatKind.Reply && Regex.IsMatch(last.Text, @"[?\uFF1F][""')\s]*$");
            if (last != null && last.Kind == ChatKind.Reply && (asks || owner.Config.assistant.keepListening)) Listen(true);
            else End();
        }

        // Stops all: listening, talking, and what the AI does.
        public void Stop()
        {
            StopListening();
            owner.Chat.Stop();
            owner.Voice.Hush();
            End();
        }

        void End()
        {
            on = false;
            escape.Stop();
            Show();
            if (captions != null) captions.Leave(Options.stay);
        }

        public void Close()
        {
            on = false;
            escape.Stop();
            StopListening();
            if (captions != null) captions.Close();
        }

        // Only looks, so the program in front gets the key too.
        void LookForEscape()
        {
            int state = Native.GetAsyncKeyState(0x1B);
            bool down = (state & 0x8000) != 0, press = down && !wasDown || !down && !wasDown && (state & 1) != 0;   // the lowest bit: a quick one between two looks
            wasDown = down;
            if (!press) return;
            if (clock.ElapsedMilliseconds - pressedAt < Twice) { pressedAt = -Twice; Stop(); }
            else pressedAt = clock.ElapsedMilliseconds;
        }

        // ---- The small window

        void Show()
        {
            // Hushed elsewhere, or something else was typed in the chat.
            if (on && !between && listener == null && !owner.Chat.Busy && !owner.Voice.Reads) { End(); return; }
            if (!on && captions == null) return;
            if (!Options.on) { if (captions != null) captions.Close(); return; }
            if (on) Make();
            string state = listener != null ? writing ? "Writing it down" : open ? "Listening" : "Getting ready to listen" : owner.Voice.Talking ? "Talking" : owner.Chat.Busy || on && owner.Voice.Reads ? "Working" : "";
            captions.Set(Now(), heard, state, problem, Options);
            if (on) captions.Stay();
        }

        // Only what belongs to the newest question. The AI still knows the ones before, and they are in the chat.
        List<ChatLine> Now()
        {
            if (listener == null && (owner.Chat.Busy || owner.Voice.Reads)) past = -1;   // nothing new was said, so it goes on with it
            List<ChatLine> all = owner.Chat.Lines;
            if (past == owner.Chat.Question) return new List<ChatLine>();
            int from = Math.Max(0, all.FindLastIndex(l => l.Kind == ChatKind.User) + (listener != null ? 1 : 0));   // what it asked, while the user answers
            return all.GetRange(from, all.Count - from);
        }

        void Make()
        {
            if (captions != null) return;
            Captions c = captions = new Captions();
            c.Closed += delegate { if (captions == c) captions = null; };
        }

        // For the settings: how it looks, for a moment.
        public void Example()
        {
            if (on) { Show(); return; }
            if (!Options.on) { if (captions != null) captions.Close(); return; }
            Make();
            captions.Set(new List<ChatLine>
            {
                new ChatLine { Kind = ChatKind.User, Text = "How much space is left on this PC?" },
                new ChatLine { Kind = ChatKind.Reply, Text = "212 GB of 931 GB are free on C." },
                new ChatLine { Kind = ChatKind.User, Text = "Is there an update for Discord?" },
                new ChatLine { Kind = ChatKind.Reply, Text = "Yes, a small one. Shall I install it?" }
            }, "", "Listening", "", Options);
            captions.Leave(4);
        }
    }

    // A game in exclusive full screen hides every other window on its monitor, also those that are on top. What the assistant
    // shows then goes to another monitor, if there is one. Over ordinary full screen it can be seen, so there it stays.
    static class FreeScreen
    {
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Box box);
        [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }

        static readonly int me = System.Diagnostics.Process.GetCurrentProcess().Id;

        // This monitor, or another one if nothing can be seen on it now.
        public static Forms.Screen For(Forms.Screen wanted)
        {
            if (Forms.Screen.AllScreens.Length < 2 || !Hidden(wanted)) return wanted;
            return Forms.Screen.AllScreens.Where(s => s.DeviceName != wanted.DeviceName).OrderByDescending(s => s.Primary).First();
        }

        static bool Hidden(Forms.Screen screen)
        {
            IntPtr front = GetForegroundWindow();
            int process, state;
            if (front == IntPtr.Zero || Forms.Screen.FromHandle(front).DeviceName != screen.DeviceName) return false;
            GetWindowThreadProcessId(front, out process);
            if (process == me) return false;
            if (SHQueryUserNotificationState(out state) == 0 && state == 3 /* QUNS_RUNNING_D3D_FULL_SCREEN */) return true;
            // One that keeps itself on top can cover ours too.
            Box b;
            System.Drawing.Rectangle all = screen.Bounds;
            return (Native.GetWindowLong(front, -20) & 8 /* WS_EX_TOPMOST */) != 0 && GetWindowRect(front, out b)
                && b.Left <= all.Left && b.Top <= all.Top && b.Right >= all.Right && b.Bottom >= all.Bottom;
        }
    }

    // Text over all other windows. It never takes the keyboard or a click.
    class Captions : Window
    {
        readonly StackPanel list = new StackPanel();
        readonly Border plate;
        readonly Forms.Screen begun = Forms.Screen.FromPoint(Forms.Cursor.Position);   // stays on the monitor where it began, unless a game hides it there
        readonly DispatcherTimer follow = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(500) };
        Forms.Screen screen;
        readonly DispatcherTimer leave = new DispatcherTimer(DispatcherPriority.Normal);
        CaptionOptions o;
        string shown;

        public Captions()
        {
            Title = "NeatWindows captions";
            screen = FreeScreen.For(begun);
            follow.Tick += delegate
            {
                Forms.Screen now = FreeScreen.For(begun);
                if (now.DeviceName == screen.DeviceName) return;
                screen = now;
                Place();
            };
            follow.Start();
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = ShowActivated = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            IsHitTestVisible = false;
            SizeToContent = SizeToContent.Height;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI");
            Left = -10000;
            plate = new Border { Child = list, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 10, 7) };
            Content = plate;
            Native.HideFromAltTab(this);
            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x08000020 /* WS_EX_NOACTIVATE | WS_EX_TRANSPARENT */);
            };
            SizeChanged += delegate { Place(); };
            leave.Tick += delegate
            {
                leave.Stop();
                if (!SystemParameters.ClientAreaAnimation) { Close(); return; }
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(400));
                fade.Completed += delegate { if (!leaving) return; Close(); };
                leaving = true;
                BeginAnimation(OpacityProperty, fade);
            };
            Closed += delegate { leave.Stop(); follow.Stop(); };
        }

        bool leaving;

        public void Stay()
        {
            leave.Stop();
            leaving = false;
            BeginAnimation(OpacityProperty, null);
        }

        public void Leave(int seconds)
        {
            Stay();
            leave.Interval = TimeSpan.FromSeconds(seconds);
            leave.Start();
        }

        public void Set(List<ChatLine> lines, string heard, string state, string problem, CaptionOptions options)
        {
            o = options;
            // What it does shows only while it does it.
            var newest = new List<ChatLine>();
            for (int i = lines.Count - 1; i >= 0 && newest.Count < o.messages; i--)
                if (lines[i].Kind != ChatKind.Step || i == lines.Count - 1 && state == "Working") newest.Insert(0, lines[i]);
            if (heard.Length > 0) newest.Add(new ChatLine { Kind = ChatKind.User, Text = heard });
            if (problem.Length > 0 && (newest.Count == 0 || newest.Last().Text != problem)) newest.Add(new ChatLine { Kind = ChatKind.Error, Text = problem });
            while (newest.Count > o.messages) newest.RemoveAt(0);
            string now = state + "|" + o.font + "|" + o.width + "|" + o.opacity + "|" + o.place + "|" + string.Join("|", newest.Select(l => l.Kind + l.Text).ToArray());
            if (now == shown) return;   // it is told of every change in the conversation
            shown = now;
            Width = o.width;
            FontSize = o.font;
            // Dark whatever the look is: it lies over anything, and white on dark can be read there.
            plate.Background = Theme.Frozen(Color.FromArgb((byte)(255 * o.opacity / 100), 18, 20, 24));
            Fill(list, newest, state, o.font, 6, Colors.White, true);
            if (!IsVisible) Show();
            Place();
        }

        // Also for the answer under the small box of the chat. most: lines of each message. edge: the
        // text gets one of its own, for when there is not much behind it.
        public static void Fill(StackPanel list, List<ChatLine> newest, string state, double font, int most, Color ink, bool edge)
        {
            list.Children.Clear();
            if (state.Length > 0)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new Ellipse
                {
                    Width = 6, Height = 6, Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                    Fill = state == "Talking" ? Theme.Frozen(Glow.Speaks) : state == "Working" || state == "Writing it down" ? Theme.Frozen(Color.FromRgb(230, 180, 80)) : Theme.Accent(null)
                });
                TextBlock what = Line(state, 0.6, ink, edge);
                what.FontSize = Math.Max(9, font - 2);
                AutomationProperties.SetAutomationId(what, "captions state");
                row.Children.Add(what);
                list.Children.Add(row);
            }
            foreach (ChatLine l in newest)
            {
                string text = Regex.Replace(l.Text.Trim(), @"\s*\n\s*", "\n");
                TextBlock t = Line(text, l.Kind == ChatKind.Reply ? 1 : l.Kind == ChatKind.Error ? 0.95 : 0.65, ink, edge);
                t.Margin = new Thickness(0, 2, 0, 0);
                t.LineHeight = Math.Round(font * 1.35);
                t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                t.MaxHeight = t.LineHeight * (l.Kind == ChatKind.Step ? 1 : most);   // all of it is in the chat
                if (l.Kind == ChatKind.Error) t.Foreground = Theme.Frozen(ink.R > 128 ? Color.FromRgb(255, 170, 150) : Color.FromRgb(170, 40, 20));
                AutomationProperties.SetAutomationId(t, "captions " + l.Kind.ToString().ToLowerInvariant());
                list.Children.Add(t);
            }
        }

        static TextBlock Line(string text, double strong, Color ink, bool edge)
        {
            return new TextBlock
            {
                Text = text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Theme.Frozen(Theme.Alpha(ink, (byte)(255 * strong))),
                Effect = !edge ? null : new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.9, Color = Colors.Black }
            };
        }

        void Place()
        {
            if (o == null) return;
            Rect room = Taskbar.Room(screen);
            double free = 12;
            Left = o.place.EndsWith("left") ? room.Left + free : o.place.EndsWith("right") ? room.Right - Width - free : room.Left + (room.Width - Width) / 2;
            Top = o.place.StartsWith("top") ? room.Top + free : room.Bottom - ActualHeight - free;
        }
    }
}
