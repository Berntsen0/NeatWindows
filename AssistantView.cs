// The chat with the AI assistant, as a widget and as a window of its own, which is a small box to ask in until it is clicked.
// All show the one conversation in Chat.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    class AssistantView : WidgetView
    {
        readonly StackPanel list = new StackPanel();
        readonly List<ChatLine> shown = new List<ChatLine>();
        readonly List<TextBox> boxes = new List<TextBox>();   // for each that is shown
        ScrollViewer scroll;
        TextBlock head, prompt, hint, state;
        Button setUp, send, mic;
        double size;
        Listener listener;
        string before = "";            // what was in the box before it listened

        // For the window. Compact: only the box, and the newest answer with it.
        public bool Compact;
        public bool Upward;            // the answer is above the box, which so stays where it is at the bottom of the screen
        public bool Example;           // shows a pretend answer, for the settings
        public int Past = -1;          // the question that is over: it shows only what comes after it
        public Action Leave;           // closes the window; null in a widget
        Border plate;                  // what the answer is in
        readonly StackPanel answer = new StackPanel();
        string answered;               // what is in it now

        public TextBox Box { get; private set; }
        Chat Chat { get { return C.Owner.Chat; } }

        public override FrameworkElement Build()
        {
            size = W.Number("font", 13, 10, 28);
            if (Compact) return BuildCompact();
            var all = new DockPanel();

            // The top is also what a widget is dragged by: the text takes all other clicks.
            var top = new DockPanel { Background = Theme.Hit, Margin = new Thickness(0, 0, 0, 6) };
            Button fresh = Small("New chat", '\uE710', () => { if (!C.Preview) Chat.New(); });
            Button options = Small("Assistant settings", '\uE713', () => { if (!C.Preview) C.Owner.OpenAssistantSettings(); });
            DockPanel.SetDock(options, Dock.Right);
            DockPanel.SetDock(fresh, Dock.Right);
            if (Leave != null)
            {
                Button close = Small("Close", '\uE711', Leave);
                DockPanel.SetDock(close, Dock.Right);
                top.Children.Add(close);
            }
            top.Children.Add(options);
            top.Children.Add(fresh);
            head = Faint("AI assistant");
            head.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(head, "assistant model");
            top.Children.Add(head);
            DockPanel.SetDock(top, Dock.Top);
            all.Children.Add(top);

            DockPanel field = Field(size);
            bool window = Leave != null;
            var frame = new Border { Child = field, CornerRadius = new CornerRadius(window ? 12 : 8), Background = C.Soft, BorderBrush = C.Line, BorderThickness = new Thickness(window ? 0 : 1), Padding = new Thickness(window ? 6 : 4) };
            DockPanel.SetDock(frame, Dock.Bottom);
            all.Children.Add(frame);

            state = Faint("", 11);
            state.TextWrapping = TextWrapping.Wrap;
            state.Margin = new Thickness(2, 4, 2, 4);
            AutomationProperties.SetAutomationId(state, "assistant state");
            DockPanel.SetDock(state, Dock.Bottom);
            all.Children.Add(state);

            scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
            // Else each text takes the wheel for itself.
            scroll.PreviewMouseWheel += (s, e) => { scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta / 2.0); e.Handled = true; };
            var middle = new Grid();
            middle.Children.Add(scroll);
            var empty = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            hint = Hint("");
            empty.Children.Add(hint);
            setUp = Push("Connect an AI", "Connect an AI", () => { if (!C.Preview) C.Owner.OpenAssistantSettings(); });
            setUp.HorizontalAlignment = HorizontalAlignment.Center;
            setUp.Margin = new Thickness(0, 8, 0, 0);
            empty.Children.Add(setUp);
            middle.Children.Add(empty);
            all.Children.Add(middle);

            if (C.Preview)
            {
                setUp.Visibility = Visibility.Collapsed;
                Add(new ChatLine { Kind = ChatKind.User, Text = "Why is my PC slow?" });
                Add(new ChatLine { Kind = ChatKind.Step, Text = "Runs: Get-Process" });
                Add(new ChatLine { Kind = ChatKind.Reply, Text = "A browser tab uses most of the memory. Shall I close it?" });
                return all;
            }
            Follow();
            return all;
        }

        FrameworkElement BuildCompact()
        {
            PopupOptions o = C.Owner.Config.assistant.popup;
            DockPanel field = Field(o.font + 5);
            field.Margin = new Thickness(6, 8, 8, 8);
            TextBlock sign = Symbol('\uE8F2', 18);
            sign.Foreground = C.Faint;
            sign.VerticalAlignment = VerticalAlignment.Center;
            sign.Margin = new Thickness(10, 0, 6, 0);
            DockPanel.SetDock(sign, Dock.Left);
            field.Children.Insert(0, sign);
            plate = new Border { Child = answer, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, Upward ? 0 : 1, 0, Upward ? 1 : 0), Margin = new Thickness(1, 0, 1, 0), Padding = new Thickness(16, 9, 16, 12), Visibility = Visibility.Collapsed };
            var both = new StackPanel();
            both.Children.Add(field);
            both.Children.Insert(Upward ? 0 : 1, plate);
            Follow();
            return both;
        }

        // The box to type in, with its buttons.
        DockPanel Field(double font)
        {
            Box = Entry("");
            Box.FontSize = font;
            Box.AcceptsReturn = true;
            Box.TextWrapping = TextWrapping.Wrap;
            Box.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            Box.MaxHeight = 110;
            Box.MaxLength = 100000;
            Box.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(Box, "Ask the assistant");
            prompt = Faint("Ask something...", font);
            prompt.IsHitTestVisible = false;
            prompt.VerticalAlignment = VerticalAlignment.Center;
            prompt.Margin = new Thickness(2, 0, 0, 0);
            var typed = new Grid { Margin = new Thickness(4, 0, 4, 0) };
            typed.Children.Add(Box);
            typed.Children.Add(prompt);
            var field = new DockPanel();
            send = Small("Send", '\uE724', SendOrStop);
            mic = Small("Speak", '\uE720', () => { if (!C.Preview) Listen(); });
            DockPanel.SetDock(send, Dock.Right);
            DockPanel.SetDock(mic, Dock.Right);
            field.Children.Add(send);
            field.Children.Add(mic);
            field.Children.Add(typed);
            return field;
        }

        // Shows the conversation, and goes on doing so.
        void Follow()
        {
            Box.Text = Chat.Draft;
            Box.CaretIndex = Box.Text.Length;
            Box.TextChanged += delegate { if (Box.Text.Length == 0) spoken = null; Chat.Draft = Box.Text; ShowState(); };
            Box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter || (Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
                e.Handled = true;
                Send();
            };
            Chat.Changed += Show;
            C.Owner.Voice.Changed += ShowState;
            Show();
        }

        Button Small(string name, char glyph, Action click)
        {
            Button b = Push(name, Symbol(glyph, 14), click);
            b.Background = Brushes.Transparent;
            b.Padding = new Thickness(6);
            b.ToolTip = name;
            b.VerticalAlignment = VerticalAlignment.Bottom;
            return b;
        }

        // Follows the settings: the AI and its model can be changed while this shows.
        public override void Tick(DateTime now) { if (!C.Preview) ShowState(); }

        public override void Close()
        {
            if (!C.Preview)
            {
                Chat.Changed -= Show;
                C.Owner.Voice.Changed -= ShowState;
            }
            if (listener != null) StopListening();
        }

        public override void Menu(ContextMenu menu, DependencyObject clicked)
        {
            if (Chat.Lines.Count > 0) menu.Items.Add(Ui.Item("Copy the conversation", Copy));
            menu.Items.Add(Ui.Item("New chat", Chat.New));
        }

        void Copy()
        {
            string text = string.Join("\r\n\r\n", Chat.Lines.Select(l => (l.Kind == ChatKind.User ? "> " : "") + l.Text.Replace("\r", "").Replace("\n", "\r\n")).ToArray());
            try { Clipboard.SetText(text); }
            catch (System.Runtime.InteropServices.COMException) { C.Owner.Tell("The clipboard is in use by another program. Try again."); }
        }

        void Send()
        {
            if (Box.Text.Trim().Length == 0) return;
            StopListening();
            if (Chat.Problem != null) { C.Owner.OpenAssistantSettings(); return; }
            string text = Box.Text, language = spoken;
            Box.Text = "";
            C.Owner.Voice.Hush();
            if (!Chat.Send(text, language)) Box.Text = text;
            if (!Compact) scroll.ScrollToEnd();
        }

        void SendOrStop()
        {
            if (C.Preview) return;
            if (Box.Text.Trim().Length > 0) { Send(); return; }
            Chat.Stop();
            C.Owner.Voice.Hush();
        }

        // ---- What is said

        void Add(ChatLine line)
        {
            TextBox t = Entry(line.Text);   // so that it can be selected and copied
            t.IsReadOnly = true;
            t.TextWrapping = TextWrapping.Wrap;
            t.FontSize = line.Kind == ChatKind.Step ? size - 2 : size;
            t.Foreground = line.Kind == ChatKind.Step ? C.Faint : line.Kind == ChatKind.Error ? Theme.Frozen(C.InkColor.R > 128 ? Color.FromRgb(255, 170, 150) : Color.FromRgb(170, 40, 20)) : C.Ink;
            AutomationProperties.SetName(t, line.Kind == ChatKind.User ? "You" : line.Kind == ChatKind.Reply ? "Assistant" : line.Kind == ChatKind.Step ? "Step" : "Error");
            UIElement e = t;
            if (line.Kind == ChatKind.User)
                e = new Border { Child = t, Background = C.Soft, CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(24, 6, 0, 6), HorizontalAlignment = HorizontalAlignment.Right };
            else t.Margin = new Thickness(0, line.Kind == ChatKind.Step ? 1 : 4, 0, line.Kind == ChatKind.Step ? 1 : 4);
            list.Children.Add(e);
            shown.Add(line);
            boxes.Add(t);
        }

        void Show()
        {
            if (Compact)
            {
                if (!Box.IsKeyboardFocused && Box.Text != Chat.Draft) Box.Text = Chat.Draft;
                ShowState();
                return;
            }
            bool end = scroll.VerticalOffset >= scroll.ScrollableHeight - 30;
            List<ChatLine> lines = Chat.Lines;
            if (shown.Count > lines.Count || shown.Count > 0 && shown[0] != lines[0])
            {
                list.Children.Clear();
                shown.Clear();
                boxes.Clear();
            }
            // Only the last one that is shown can have grown.
            if (shown.Count > 0 && boxes[shown.Count - 1].Text != shown[shown.Count - 1].Text) boxes[shown.Count - 1].Text = shown[shown.Count - 1].Text;
            for (int i = shown.Count; i < lines.Count; i++) Add(lines[i]);
            if (!Box.IsKeyboardFocused && Box.Text != Chat.Draft) Box.Text = Chat.Draft;   // sent from the window, or from the widget
            ShowState();
            if (end) scroll.ScrollToEnd();
        }

        // Is there something to read, or will there be?
        public bool Answering { get { return Chat.Busy || Chat.Question != Past && Chat.Lines.Count > 0; } }
        public bool Active { get { return Chat.Busy || listener != null || C.Owner.Voice.Reads || C.Owner.Voice.Talking; } }

        // As the small text while talking without the chat: the newest question and what came of it.
        void ShowAnswer(string doing)
        {
            double font = C.Owner.Config.assistant.popup.font;
            var lines = new List<ChatLine>();
            if (Example)
            {
                doing = "";
                lines.Add(new ChatLine { Kind = ChatKind.User, Text = "Is there an update for Discord?" });
                lines.Add(new ChatLine { Kind = ChatKind.Reply, Text = "Yes, a small one. Shall I install it?" });
            }
            else if (Answering)
            {
                int from = Math.Max(0, Chat.Lines.FindLastIndex(l => l.Kind == ChatKind.User));
                for (int i = from; i < Chat.Lines.Count; i++)
                    if (Chat.Lines[i].Kind != ChatKind.Step || i == Chat.Lines.Count - 1 && Chat.Busy) lines.Add(Chat.Lines[i]);
                if (lines.Count > 3) lines.RemoveRange(1, lines.Count - 3);
            }
            string wrong = Chat.Problem ?? heard;
            if (wrong.Length > 0 && listener == null && !Example) lines.Add(new ChatLine { Kind = ChatKind.Error, Text = wrong });
            string now = doing + "|" + string.Join("|", lines.Select(l => l.Kind + l.Text).ToArray());
            if (now == answered) return;
            answered = now;
            plate.Visibility = doing.Length == 0 && lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            Captions.Fill(answer, lines, doing, font, 10, C.InkColor, false);
        }

        void ShowState()
        {
            string doing = listener != null ? writing ? "Writing it down" : open ? "Listening" : "Getting ready to listen" : C.Owner.Voice.Talking ? "Talking" : Chat.Busy ? "Working" : "";
            if (Compact) ShowAnswer(doing); else ShowWhole(doing.Length > 0 ? doing + "..." : heard);
            prompt.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            bool stop = (Chat.Busy || C.Owner.Voice.Talking) && Box.Text.Trim().Length == 0;   // else it is told something new
            string act = stop ? "Stop" : "Send";
            if (AutomationProperties.GetName(send) != act)
            {
                AutomationProperties.SetName(send, act);
                send.ToolTip = act;
                ((TextBlock)send.Content).Text = stop ? "\uE71A" : "\uE724";
            }
            mic.Foreground = listener != null ? C.Accent : C.Ink;
        }

        void ShowWhole(string say)
        {
            AssistantOptions o = C.Owner.Config.assistant;
            Provider p = Provider.Of(o.provider);
            string model = Chat.Model.Length > 0 && Chat.Lines.Count > 0 ? Chat.Model : o.Model;
            head.Text = p == null ? "AI assistant" : p.Name + (model.Length == 0 ? "" : "  \u00B7  " + model) + (o.fullAccess ? "  \u00B7  Full access" : "");
            string problem = Chat.Problem;
            bool none = Chat.Lines.Count == 0;
            hint.Text = problem ?? (o.fullAccess ? "Ask something, or let it download, update or fix something on this PC." : "Ask something. It can look things up, but not change anything.");
            hint.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
            setUp.Visibility = none && problem != null ? Visibility.Visible : Visibility.Collapsed;
            if (state.Text != say) state.Text = say;
            state.Visibility = say.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        // ---- Listening

        string heard = "";             // why nothing was heard
        bool open;                     // the microphone is
        bool writing;                  // it no longer is, but what was said is not written down yet
        string spoken;                 // the language of what is in the box, or null if it was typed

        // Starts to listen, or stops and keeps what was heard.
        public void Listen()
        {
            if (listener != null) { StopListening(); return; }
            if (C.Owner.Voice.Hears) return;   // without the chat, or in the other one
            C.Owner.Voice.Prepare();
            before = Box.Text.Trim().Length == 0 ? "" : Box.Text.TrimEnd() + " ";
            heard = "";
            Listener mine = listener = new Listener(C.Owner.Config.assistant.speech);
            mine.Heard += text => { if (listener == mine) Put(text); };
            mine.Ended += (text, problem) =>
            {
                if (listener != mine) return;
                listener = null;
                C.Owner.Voice.Listening(this, false);
                if (text.Length > 0) Put(text);
                if (text.Length > 0) spoken = mine.Language;
                heard = problem ?? (text.Length == 0 ? "Nothing was heard." : "");
                if (text.Length > 0 && C.Owner.Config.assistant.sendSpoken) Send();
                ShowState();
            };
            open = writing = false;
            if (C.Owner.Voice.Talking) C.Owner.Voice.Hush();
            mine.Started += () => { if (listener == mine) { open = true; C.Owner.Voice.Listening(this, true); ShowState(); } };
            mine.Closed += () => { if (listener == mine) { writing = true; C.Owner.Voice.Writing(); ShowState(); } };
            mine.Start();
            Box.Focus();
            ShowState();
        }

        void Put(string text)
        {
            Box.Text = before + text;
            Box.CaretIndex = Box.Text.Length;
        }

        // What is in the box stays.
        void StopListening()
        {
            Listener l = listener;
            listener = null;
            if (l != null)
            {
                l.Cancel();
                C.Owner.Voice.Listening(this, false);
                if (Box.Text.Length > before.Length) spoken = l.Language;
            }
            ShowState();
        }
    }

    // Opens as a small box over all windows, with the answer in it. That closes by itself when the user goes elsewhere and has
    // had time to read. A click on it makes it the whole chat: an ordinary window that stays open beside other programs.
    class AssistantWindow : Window
    {
        const double Free = 12 /* to the edge of the screen */, Edge = 24 /* room for the shadow of the box */, WholeEdge = 12, Grip = 6;
        const int Settling = 500;      // milliseconds

        static Size last = new Size(484, 624);

        readonly Controller owner;
        readonly Widget widget = new Widget { id = "window", kind = "assistant" };
        readonly System.Windows.Threading.DispatcherTimer tick = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(1) };
        readonly System.Windows.Threading.DispatcherTimer look = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
        readonly System.Diagnostics.Stopwatch age = new System.Diagnostics.Stopwatch(), away = new System.Diagnostics.Stopwatch();   // since it opened, and since the user left
        readonly IntPtr before = GetForegroundWindow();
        readonly List<FrameworkElement> panes = new List<FrameworkElement>();   // what can be seen of the window
        readonly Rect room;            // of the monitor with the mouse
        readonly int past;
        readonly bool example;         // for the settings: only to look at, for a moment
        static AssistantWindow shown;  // the example
        bool small = true, closing;
        Point? pressed;
        string cut = "";               // the shape the window has now

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr to, IntPtr a, IntPtr b, int how);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

        public AssistantView View { get; private set; }

        // Not IsActive: after TakeKeyboard Windows does not always tell that another window came in front.
        public bool InFront { get { return GetForegroundWindow() == new WindowInteropHelper(this).Handle; } }

        string Behind { get { return owner.Config.assistant.window; } }

        PopupOptions Popup { get { return owner.Config.assistant.popup; } }
        bool Upward { get { return Popup.place.StartsWith("bottom"); } }

        // For the settings: how the small box looks and where it is, for a moment.
        public static void Example(Controller owner)
        {
            if (shown == null)
            {
                AssistantWindow w = shown = new AssistantWindow(owner, true);
                w.Closed += delegate { shown = null; };
                w.Show();
            }
            else shown.Restyle();
            shown.away.Restart();
        }

        public AssistantWindow(Controller owner, bool example = false)
        {
            this.owner = owner;
            this.example = example;
            widget.Check();
            past = owner.Chat.Busy ? -1 : owner.Chat.Question;
            Title = example ? "NeatWindows assistant example" : "NeatWindows assistant";
            ShowActivated = !example;
            Icon = AppIcon.Window();
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            room = Taskbar.Room(FreeScreen.For(Forms.Screen.FromPoint(Forms.Cursor.Position)));
            SizeToContent = SizeToContent.Height;
            Restyle();
            SizeChanged += delegate { if (small) Place(); };
            SourceInitialized += delegate
            {
                HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(Edges);
                if (example)
                {
                    IntPtr h = new WindowInteropHelper(this).Handle;
                    Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x080000A0 /* WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT */);
                }
                Dress();
            };
            Loaded += delegate
            {
                Appear();
                if (!example) Native.TakeKeyboard(this, View.Box);
                age.Start();
                away.Start();
                look.Start();
            };
            LayoutUpdated += delegate { Cut(); };
            tick.Tick += delegate { View.Tick(DateTime.Now); };
            tick.Start();
            look.Tick += delegate { LookIfLeft(); };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
            PreviewMouseLeftButtonDown += (s, e) => { pressed = small && OnBox(e.OriginalSource) ? e.GetPosition(this) : (Point?)null; };
            PreviewMouseLeftButtonUp += (s, e) =>
            {
                // Selecting text in the box is no click.
                if (pressed == null || (e.GetPosition(this) - pressed.Value).Length > 4) return;
                pressed = null;
                Dispatcher.BeginInvoke(new Action(Grow));
            };
            // Any empty place of the whole chat moves it. Buttons and text keep their clicks.
            MouseLeftButtonDown += (s, e) => { if (!small && e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            // Without a title bar it would cover the taskbar, and could not be made small again.
            StateChanged += delegate { if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal; };
            Closing += delegate
            {
                closing = true;
                if (example) return;
                if (small) DesktopLayer.GiveBack(this, before);
                else if (WindowState == WindowState.Normal) last = new Size(ActualWidth, ActualHeight);
            };
            Closed += delegate { tick.Stop(); look.Stop(); View.Close(); if (!example && owner.Voice.Talking && !owner.Talk.On) owner.Voice.Hush(); };
        }

        static bool OnBox(object source)
        {
            var at = source as DependencyObject;
            if (at is Window) return false;
            while (at != null && !(at is Button)) at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
            return at == null;
        }

        // The box stays where it is while the answer grows: down from it, or up at the bottom of the screen.
        void Place()
        {
            string place = Popup.place;
            Left = place.EndsWith("left") ? room.Left + Free - Edge : place.EndsWith("right") ? room.Right - Free + Edge - Width : room.Left + (room.Width - Width) / 2;
            double top = place.StartsWith("top") ? room.Top + Free - Edge : room.Top + room.Height * (place == "center" ? 0.42 : 0.2);
            Top = Upward ? room.Bottom - Free + Edge - ActualHeight : top;
            MaxHeight = Upward ? room.Height : room.Bottom + Edge - top;
        }

        void LookIfLeft()
        {
            if (!small || closing) return;
            if (example) { if (away.Elapsed.TotalSeconds > 4) Close(); return; }
            // In its first moment the window that was in front may take the keyboard back. That is not the user leaving.
            if (age.ElapsedMilliseconds < Settling) { Native.TakeKeyboard(this, View.Box); return; }
            if (InFront || IsMouseOver || View.Active || GetForegroundWindow() == IntPtr.Zero) { away.Restart(); return; }
            if (!View.Answering || away.Elapsed.TotalSeconds >= owner.Config.assistant.captions.stay) Close();
        }

        // The small box becomes the whole chat, in the same place.
        void Grow()
        {
            if (!small || closing) return;
            small = false;
            look.Stop();
            double middle = Left + ActualWidth / 2, top = Upward ? Top + ActualHeight - Edge + WholeEdge - Math.Min(last.Height, room.Height) : Top + Edge - WholeEdge;
            SizeToContent = SizeToContent.Manual;
            MaxHeight = double.PositiveInfinity;
            Width = Math.Min(last.Width, room.Width);
            Height = Math.Min(last.Height, room.Height);
            MinWidth = 344;
            MinHeight = 284;
            Left = Math.Max(room.Left, Math.Min(room.Right - Width, middle - Width / 2));
            Top = Math.Max(room.Top, Math.Min(room.Bottom - Height, top));
            ResizeMode = ResizeMode.CanResize;
            Topmost = false;
            ShowInTaskbar = true;
            Restyle();
            Appear();
            // The new box can only have the keyboard once it is there.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() => { if (!closing) Native.TakeKeyboard(this, View.Box); }));
        }

        void Appear()
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            var time = TimeSpan.FromMilliseconds(small ? 100 : 160);
            BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(small ? 0 : 0.3, 1, time));
            if (small || Behind == "blur") return;   // the blur has the shape of the window, and does not grow with it
            var grow = new ScaleTransform(1, 1);
            var content = (UIElement)Content;
            content.RenderTransformOrigin = new Point(0.5, 0);
            content.RenderTransform = grow;
            var from = new System.Windows.Media.Animation.DoubleAnimation(0.85, 1, time) { EasingFunction = new System.Windows.Media.Animation.CubicEase() };
            grow.BeginAnimation(ScaleTransform.ScaleXProperty, from);
            grow.BeginAnimation(ScaleTransform.ScaleYProperty, from);
        }

        // Makes it again in the colours of now.
        public void Restyle()
        {
            if (closing) return;
            bool typing = View != null && View.Box.IsKeyboardFocused;
            if (View != null) View.Close();
            View = new AssistantView { Compact = small, Upward = small && Upward, Example = example, Past = past, Leave = Close };
            View.Start(widget, new WidgetContext(widget) { Owner = owner });
            panes.Clear();
            FrameworkElement inside = View.Build();
            Grid pane = Pane(small ? inside : new Border { Padding = new Thickness(16, 10, 12, 12), Child = inside });
            pane.Margin = new Thickness(small ? Edge : WholeEdge);
            Content = pane;
            if (small)
            {
                Width = Math.Min(Popup.width + 2 * Edge, room.Width);
                Place();
            }
            var menu = new ContextMenu();
            var body = (FrameworkElement)Content;
            body.ContextMenu = menu;
            body.ContextMenuOpening += (s, e) => FillMenu(menu);
            if (IsLoaded) Dress();
            // The new box can only have the keyboard once it is there.
            if (typing) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() => { if (!closing) View.Box.Focus(); }));
        }

        // The rounded background, with what is on it.
        Grid Pane(FrameworkElement inside)
        {
            string behind = Behind;
            var corner = new CornerRadius(Theme.Look.corner);
            Color solid = ((SolidColorBrush)Theme.Solid).Color;
            var pane = new Grid();
            // Has an element of its own: an effect on the background would make the text less sharp. Not behind clear glass: it would be seen through it.
            if (behind == "solid")
                pane.Children.Add(new Border
                {
                    CornerRadius = corner, Background = Theme.Solid, IsHitTestVisible = false,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = small ? 22 : 12, ShadowDepth = small ? 5 : 2, Direction = 270, Opacity = 0.45 }
                });
            byte alpha = (byte)(behind == "solid" ? 255 : behind == "clear" ? (Theme.Dark ? 110 : 140) : (Theme.Dark ? 150 : 165));
            var back = new Border { CornerRadius = corner, Background = Theme.Frozen(Theme.Alpha(solid, alpha)), BorderBrush = Theme.Line, BorderThickness = new Thickness(1) };
            pane.Children.Add(back);
            pane.Children.Add(inside);
            // Over clear glass the words need a shadow to stay readable.
            if (behind == "clear")
                inside.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.9, Color = Theme.Dark ? Colors.Black : Colors.White };
            panes.Add(back);
            return pane;
        }

        void FillMenu(ContextMenu menu)
        {
            menu.Items.Clear();
            var box = Mouse.DirectlyOver as DependencyObject;
            while (box != null && !(box is TextBox)) box = box is Visual ? VisualTreeHelper.GetParent(box) : null;
            var text = box as TextBox;
            if (text != null)
            {
                MenuItem copy = Ui.Item("Copy", text.Copy);
                copy.IsEnabled = text.SelectionLength > 0;
                menu.Items.Add(copy);
                if (!text.IsReadOnly) menu.Items.Add(Ui.Item("Paste", text.Paste));
                menu.Items.Add(new Separator());
            }
            if (small) menu.Items.Add(Ui.Item("Open the whole chat", Grow));
            View.Menu(menu, text);
        }

        // ---- The blur and the edges

        void Dress()
        {
            Cut();
            StartMenu.Blur(this, Behind == "blur", true);
        }

        // Windows blurs behind the whole window, a rectangle. So with a blur the window is cut to the shape of what is seen.
        void Cut()
        {
            IntPtr h = new WindowInteropHelper(this).Handle;
            PresentationSource source = PresentationSource.FromVisual(this);
            if (h == IntPtr.Zero || source == null || closing) return;
            var parts = new List<Int32Rect>();
            var rounds = new List<int>();
            if (Behind == "blur")
            {
                Matrix real = source.CompositionTarget.TransformToDevice;
                foreach (FrameworkElement p in panes)
                {
                    if (p.Visibility != Visibility.Visible || p.ActualWidth <= 0 || p.ActualHeight <= 0 || !IsAncestorOf(p)) continue;
                    Rect r = p.TransformToAncestor(this).TransformBounds(new Rect(p.RenderSize));
                    r.Transform(real);
                    parts.Add(new Int32Rect((int)Math.Round(r.X), (int)Math.Round(r.Y), (int)Math.Round(r.Width), (int)Math.Round(r.Height)));
                    rounds.Add((int)Math.Round(2 * ((Border)p).CornerRadius.TopLeft * real.M11));
                }
            }
            string now = string.Join("|", parts.Select((p, i) => p + ":" + rounds[i]).ToArray());
            if (now == cut) return;
            cut = now;
            IntPtr all = IntPtr.Zero;
            for (int i = 0; i < parts.Count; i++)
            {
                Int32Rect p = parts[i];
                IntPtr one = CreateRoundRectRgn(p.X, p.Y, p.X + p.Width + 1, p.Y + p.Height + 1, rounds[i], rounds[i]);
                if (all == IntPtr.Zero) { all = one; continue; }
                CombineRgn(all, all, one, 2 /* RGN_OR */);
                DeleteObject(one);
            }
            SetWindowRgn(h, all, true);   // Windows owns it from now on. None: the whole window
        }

        // The whole chat has no frame of Windows, so its edges are told to Windows here, to resize it.
        IntPtr Edges(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message != 0x0084 /* WM_NCHITTEST */ || small || panes.Count == 0 || PresentationSource.FromVisual(panes[0]) == null) return IntPtr.Zero;
            long both = l.ToInt64();
            Point at = panes[0].PointFromScreen(new Point(unchecked((short)both), unchecked((short)(both >> 16))));
            int x = at.X < Grip ? 0 : at.X >= panes[0].ActualWidth - Grip ? 2 : 1, y = at.Y < Grip ? 0 : at.Y >= panes[0].ActualHeight - Grip ? 2 : 1;
            if (x == 1 && y == 1) return IntPtr.Zero;
            handled = true;
            return new IntPtr(new[] { 13, 12, 14, 10, 0, 11, 16, 15, 17 }[y * 3 + x]);   // HTTOPLEFT, HTTOP, HTTOPRIGHT, HTLEFT and so on
        }
    }
}
