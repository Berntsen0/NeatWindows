// The chat with the AI assistant, as a widget and as a window of its own. Both show the one conversation in Chat.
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

        public TextBox Box { get; private set; }
        Chat Chat { get { return C.Owner.Chat; } }

        public override FrameworkElement Build()
        {
            size = W.Number("font", 13, 10, 28);
            var all = new DockPanel();

            // The top is also what a widget is dragged by: the text takes all other clicks.
            var top = new DockPanel { Background = Theme.Hit, Margin = new Thickness(0, 0, 0, 6) };
            Button fresh = Small("New chat", '\uE710', () => { if (!C.Preview) Chat.New(); });
            Button options = Small("Assistant settings", '\uE713', () => { if (!C.Preview) C.Owner.OpenAssistantSettings(); });
            DockPanel.SetDock(options, Dock.Right);
            DockPanel.SetDock(fresh, Dock.Right);
            top.Children.Add(options);
            top.Children.Add(fresh);
            head = Faint("AI assistant");
            head.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(head, "assistant model");
            top.Children.Add(head);
            DockPanel.SetDock(top, Dock.Top);
            all.Children.Add(top);

            Box = Entry("");
            Box.FontSize = size;
            Box.AcceptsReturn = true;
            Box.TextWrapping = TextWrapping.Wrap;
            Box.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            Box.MaxHeight = 110;
            Box.MaxLength = 100000;
            Box.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(Box, "Ask the assistant");
            prompt = Faint("Ask something...", size);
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
            var frame = new Border { Child = field, CornerRadius = new CornerRadius(8), Background = C.Soft, BorderBrush = C.Line, BorderThickness = new Thickness(1), Padding = new Thickness(4) };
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
            return all;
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
            scroll.ScrollToEnd();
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

        void ShowState()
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
            prompt.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            string say = listener != null ? writing ? "Writing it down..." : open ? "Listening..." : "Getting ready to listen..." : C.Owner.Voice.Talking ? "Talking..." : Chat.Busy ? "Working..." : heard;
            if (state.Text != say) state.Text = say;
            state.Visibility = say.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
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

    // An ordinary window, so that it can stay open beside the program that is asked about.
    class AssistantWindow : Window
    {
        static Size last = new Size(460, 600);

        readonly Controller owner;
        readonly Widget widget = new Widget { id = "window", kind = "assistant" };
        readonly System.Windows.Threading.DispatcherTimer tick = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(1) };

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        public AssistantView View { get; private set; }

        // Not IsActive: after TakeKeyboard Windows does not always tell that another window came in front.
        public bool InFront { get { return GetForegroundWindow() == new WindowInteropHelper(this).Handle; } }

        public AssistantWindow(Controller owner)
        {
            this.owner = owner;
            widget.Check();
            Title = "NeatWindows assistant";
            Icon = AppIcon.Window();
            MinWidth = 320;
            MinHeight = 260;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            // In the lower right corner of the monitor with the mouse.
            double scale = Glass.Scale();
            System.Drawing.Rectangle work = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
            Width = Math.Min(last.Width, work.Width / scale - 32);
            Height = Math.Min(last.Height, work.Height / scale - 32);
            Left = work.Right / scale - Width - 16;
            Top = work.Bottom / scale - Height - 16;
            Restyle();
            SourceInitialized += delegate { SettingsWindow.PaintTitleBar(this); };
            Loaded += delegate { Native.TakeKeyboard(this, View.Box); };
            tick.Tick += delegate { View.Tick(DateTime.Now); };
            tick.Start();
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
            Closing += delegate { if (WindowState == WindowState.Normal) last = new Size(ActualWidth, ActualHeight); };
            Closed += delegate { tick.Stop(); View.Close(); if (owner.Voice.Talking && !owner.Talk.On) owner.Voice.Hush(); };
        }

        // Makes it again in the colours of now.
        public void Restyle()
        {
            if (View != null) View.Close();
            View = new AssistantView();
            View.Start(widget, new WidgetContext(widget) { Owner = owner });
            Background = Theme.Solid;
            var body = new Border { Padding = new Thickness(14, 10, 14, 14), Child = View.Build() };
            ContextMenu menu = new ContextMenu();
            body.ContextMenu = menu;
            body.ContextMenuOpening += (s, e) =>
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
                View.Menu(menu, text);
            };
            Content = body;
            if (IsLoaded) SettingsWindow.PaintTitleBar(this);
        }
    }
}
