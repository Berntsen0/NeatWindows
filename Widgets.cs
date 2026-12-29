// Widgets: small live panels on the desktop. This file holds what every widget shares: its saved
// settings (Widget), its window (WidgetWindow) and the host that places, shows and hides them.
// What a widget shows is in WidgetViews.cs, the list of kinds and presets in WidgetCatalog.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    // One widget, as saved in config.json.
    public class Widget
    {
        public static readonly string[] Shows = { "always", "folders" };
        public static readonly string[] Backs = { "card", "solid", "none" };
        public static readonly string[] Inks = { "auto", "white", "black" };

        public string id { get; set; }
        public string kind { get; set; }      // a WidgetKind.Id; unknown kinds are kept but not shown
        public string name { get; set; }      // the user's own name for it, or of a saved preset
        public double x { get; set; }
        public double y { get; set; }
        public double width { get; set; }     // of a resizable widget, before scaling; 0 means the usual
        public double height { get; set; }
        public string show { get; set; }      // one of Shows
        public int scale { get; set; }        // percent, 60 to 250
        public string back { get; set; }      // one of Backs
        public int opacity { get; set; }      // of the background, 0 to 100 percent
        public string color { get; set; }     // #RRGGBB, or null for the general accent
        public string ink { get; set; }       // one of Inks
        public bool locked { get; set; }      // cannot be dragged or resized
        public Dictionary<string, string> options { get; set; }

        public Widget() { opacity = -1; }

        public Widget Check()
        {
            if (string.IsNullOrEmpty(id)) id = Config.NewId();
            kind = (kind ?? "").Trim().ToLowerInvariant();
            show = Look.OneOf(Shows, show);
            back = Look.OneOf(Backs, back);
            ink = Look.OneOf(Inks, ink);
            scale = scale <= 0 ? 100 : Math.Max(60, Math.Min(250, scale));
            opacity = opacity < 0 ? 90 : Math.Min(100, opacity);
            if (Theme.Parse(color) == null) color = null;
            if (double.IsNaN(x) || double.IsInfinity(x)) x = 0;
            if (double.IsNaN(y) || double.IsInfinity(y)) y = 0;
            width = width > 0 ? Math.Min(1200, width) : 0;
            height = height > 0 ? Math.Min(1200, height) : 0;
            if (options == null) options = new Dictionary<string, string>();
            return this;
        }

        public string Get(string key, string otherwise = "")
        {
            string value;
            return options.TryGetValue(key, out value) && value != null ? value : otherwise;
        }

        public void Set(string key, string value)
        {
            if (value == null) options.Remove(key);
            else options[key] = value;
        }

        public bool Flag(string key, bool otherwise)
        {
            bool b;
            return bool.TryParse(Get(key), out b) ? b : otherwise;
        }

        public int Number(string key, int otherwise, int min, int max)
        {
            int n;
            if (!int.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) n = otherwise;
            return Math.Max(min, Math.Min(max, n));
        }

        // Is there something in it that would be missed?
        public bool HoldsContent
        {
            get { return kind == "note" && Get("text").Trim().Length > 0 || (kind == "todo" || kind == "launcher") && Get("items").Length > 0; }
        }

        // A copy without what was written in it or what was running, for a preset.
        public Widget AsPreset()
        {
            Widget copy = Clone();
            foreach (string key in new[] { "text", "state", "end", "left", "since", "counted", "phase", "for" }) copy.options.Remove(key);
            if (kind == "todo") copy.options.Remove("items");
            return copy;
        }

        public Widget Clone()
        {
            var copy = (Widget)MemberwiseClone();
            copy.options = new Dictionary<string, string>(options);
            return copy;
        }
    }

    // The window of one widget: its background, dragging, resizing, menu and fading.
    class WidgetWindow : Window
    {
        public const double Edge = 6;   // around the card, for its shadow

        public readonly Widget Widget;
        readonly WidgetHost host;
        readonly Grid root = new Grid { Margin = new Thickness(Edge) };
        readonly Thumb grip = new Thumb { Width = 16, Height = 16, Cursor = Cursors.SizeNWSE, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        WidgetView view;
        string failure;               // why the widget stopped, or null
        int failures;
        DateTime failedAt;
        bool leaving;                 // closed by us, not by Alt+F4
        int fades, lastSecond = -1;
        Point pressedAt, startedAt;
        bool pressed, dragging, gone;
        Size resizeStart;
        System.Drawing.Point resizeFrom;

        public bool Menued { get { return ContextMenu != null && ContextMenu.IsOpen; } }

        public WidgetWindow(Widget widget, WidgetHost host)
        {
            Widget = widget;
            this.host = host;
            Ui.Setup(this);
            ShowActivated = false;
            // No Title: scripts take a titled tool window of ours for an opened folder.
            Content = root;
            ContextMenuOpening += FillMenu;
            grip.Template = GripTemplate();
            grip.DragStarted += delegate
            {
                resizeFrom = Forms.Cursor.Position;
                resizeStart = BodySize;
            };
            grip.DragDelta += delegate
            {
                double unit = host.Scale * Widget.scale / 100.0;
                Size least = Kind.MinSize;
                System.Drawing.Point now = Forms.Cursor.Position;
                Widget.width = Math.Round(Math.Max(least.Width, resizeStart.Width + (now.X - resizeFrom.X) / unit));
                Widget.height = Math.Round(Math.Max(least.Height, resizeStart.Height + (now.Y - resizeFrom.Y) / unit));
                SetSize();
            };
            grip.DragCompleted += delegate { Build(); host.Owner.SaveSoon(); };
            Build();
        }

        WidgetKind Kind { get { return WidgetCatalog.Of(Widget.kind); } }

        Size BodySize
        {
            get
            {
                Size usual = Kind.SizeOf(Widget);
                if (!Kind.Resizable) return usual;
                return new Size(Widget.width > 0 ? Widget.width : usual.Width, Widget.height > 0 ? Widget.height : usual.Height);
            }
        }

        public Size WindowSize
        {
            get
            {
                Size body = BodySize;
                double s = Widget.scale / 100.0;
                return new Size(Math.Ceiling(body.Width * s) + 2 * Edge, Math.Ceiling(body.Height * s) + 2 * Edge);
            }
        }

        void SetSize()
        {
            Size size = WindowSize;
            Width = size.Width;
            Height = size.Height;
        }

        // Makes the content again, after a setting or the theme changed. What the widget holds is in
        // its options, so nothing is lost.
        public void Build()
        {
            if (view != null) view.Close();
            view = null;
            failure = null;
            SetSize();
            Left = Widget.x;
            Top = Widget.y;
            if (PresentationSource.FromVisual(this) != null) KeepOnScreen();
            root.Children.Clear();
            try
            {
                view = Kind.NewView();
                root.Children.Add(Chrome(Widget, view, host.Context(Widget, this), BodySize));
                AllowDrop = view.TakesFiles;
                view.Tick(DateTime.Now);
            }
            catch (Exception ex) { Fail(ex); }
            if (Kind.Resizable && !Widget.locked) root.Children.Add(grip);
            AutomationProperties.SetName(root, "Widget: " + Kind.Name);
            ContextMenu = new ContextMenu();
            ContextMenu.Items.Add(new MenuItem());   // so that it opens; filled each time, to tick what is chosen
            // Changed while hidden: draw it now, so that the next reveal stays instant.
            if (IsLoaded && !IsVisible && !ShouldShow) WarmUp();
        }

        // The background and the content at its scale. Also used for the pictures in the settings.
        public static FrameworkElement Chrome(Widget widget, WidgetView view, WidgetContext context, Size body)
        {
            view.Start(widget, context);
            var whole = new Grid();
            double corner = Theme.Look.corner;
            if (widget.back != "none" || context.Paper != null)
            {
                Color back = context.Paper ?? ((SolidColorBrush)Theme.Solid).Color;
                byte alpha = (byte)(widget.back == "solid" ? 255 : 255 * widget.opacity / 100);
                var card = new Border
                {
                    CornerRadius = new CornerRadius(corner), Background = Theme.Frozen(Theme.Alpha(back, alpha)),
                    BorderThickness = new Thickness(1), BorderBrush = Theme.Line
                };
                // A shadow behind a see-through card would darken it.
                if (alpha > 200) card.Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Direction = 270, Opacity = 0.3 };
                whole.Children.Add(card);
            }
            FrameworkElement inside = view.Build();
            var holder = new Border
            {
                Width = body.Width, Height = body.Height, Padding = new Thickness(12),
                Child = inside, LayoutTransform = new ScaleTransform(widget.scale / 100.0, widget.scale / 100.0),
                ClipToBounds = true
            };
            System.Windows.Documents.TextElement.SetForeground(holder, context.Ink);
            System.Windows.Documents.TextElement.SetFontFamily(holder, new FontFamily("Segoe UI"));
            System.Windows.Documents.TextElement.SetFontSize(holder, 13);
            // Without a card, text is read against the wallpaper.
            if (widget.back == "none" && context.Paper == null)
                holder.Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Direction = 270, Opacity = 0.9,
                    Color = context.InkColor.R > 128 ? Colors.Black : Colors.White };
            // So that the whole widget can be dragged and right-clicked. Not on the holder: its shadow would show.
            whole.Children.Add(new Border { Background = Theme.Hit });
            whole.Children.Add(holder);
            return whole;
        }

        static ControlTemplate GripTemplate()
        {
            var lines = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
            lines.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M12,4 L4,12 M12,9 L9,12"));
            lines.SetValue(System.Windows.Shapes.Shape.StrokeProperty, Theme.Faint);
            lines.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.5);
            var back = new FrameworkElementFactory(typeof(Border));
            back.SetValue(Border.BackgroundProperty, Theme.Hit);
            back.AppendChild(lines);
            return new ControlTemplate(typeof(Thumb)) { VisualTree = back };
        }

        // A broken widget says so and stops, instead of failing again every second.
        void Fail(Exception ex)
        {
            failure = ex.Message;
            failures++;
            failedAt = DateTime.Now;
            root.Children.Clear();
            root.Children.Add(new Border
            {
                Background = Theme.Solid, BorderBrush = Theme.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(Theme.Look.corner), Padding = new Thickness(10),
                Child = new TextBlock { Text = Kind.Name + " stopped: " + ex.Message, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Text }
            });
            host.Log(Kind.Name + " widget: " + ex);
        }

        // Called several times a second; the view hears of each new second.
        public void Tick(DateTime now)
        {
            // What stopped it may pass, so try again a couple of times.
            if (failure != null && failures <= 3 && now - failedAt > TimeSpan.FromSeconds(30)) Build();
            // Ten good minutes, and earlier failures are forgotten.
            if (failure == null && failures > 0 && now - failedAt > TimeSpan.FromMinutes(10)) failures = 0;
            if (view == null || failure != null || now.Second == lastSecond) return;
            if (!IsVisible && !view.RunsHidden) return;
            lastSecond = now.Second;
            try { view.Tick(now); }
            catch (Exception ex) { Fail(ex); }
        }

        // ---- Showing and hiding --------------------------------------------------------

        public bool ShouldShow { get { return Widget.show == "always" || host.Owner.Visible; } }

        // Draws it once while it cannot be seen, so that the first reveal is instant.
        public void WarmUp()
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 0;
            Show();
            KeepOnScreen();
            Dispatcher.BeginInvoke(new Action(() => { if (!gone && !ShouldShow) Hide(); }), DispatcherPriority.ContextIdle);
        }

        // Shows or hides it as its mode and the folders now ask for.
        public void Follow()
        {
            if (ShouldShow) FadeIn();
            else if (IsVisible) FadeOut();
            else if (!IsLoaded) WarmUp();
        }

        void FadeIn()
        {
            fades++;
            bool was = IsVisible && Opacity == 1;
            DesktopLayer.Place(this);
            Show();
            KeepOnScreen();
            lastSecond = -1;
            Tick(DateTime.Now);
            if (was) return;
            if (Still)
            {
                BeginAnimation(OpacityProperty, null);
                Opacity = 1;
            }
            else BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(Theme.Look.fadeMs)));
        }

        void FadeOut()
        {
            int number = ++fades;
            if (Still)
            {
                BeginAnimation(OpacityProperty, null);
                Opacity = 0;
                Hide();
                return;
            }
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(Theme.Look.fadeMs));
            fade.Completed += delegate { if (number == fades && !gone && !ShouldShow) Hide(); };
            BeginAnimation(OpacityProperty, fade);
        }

        static bool Still { get { return Theme.Look.fadeMs == 0 || !SystemParameters.ClientAreaAnimation; } }

        // Pulls it back if its monitor is gone or it grew past the edge. The saved place stays.
        public void KeepOnScreen()
        {
            Rect area = Ui.WorkAreaAt(this, new Point(Left + Width / 2, Top + Height / 2));
            Left = Math.Max(area.Left, Math.Min(Left, area.Right - Width));
            Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
        }

        public void Dismiss()
        {
            leaving = true;
            Close();
        }

        // Alt+F4 on a widget that has the keyboard must not take it away.
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = !leaving;
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            gone = true;
            if (view != null) view.Close();
            view = null;
            base.OnClosed(e);
        }

        // ---- Dragging ------------------------------------------------------------------

        // Buttons and text fields keep their clicks, so this only hears of the rest.
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (e.ClickCount == 2 && (view == null || !view.Clickable))
            {
                host.Owner.OpenWidgetSettings(Widget);
                return;
            }
            pressed = true;
            pressedAt = MouseOnScreen(e);
            startedAt = new Point(Left, Top);
            CaptureMouse();
        }

        // In the units of Left and Top.
        Point MouseOnScreen(MouseEventArgs e)
        {
            Point px = PointToScreen(e.GetPosition(this));
            return PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice.Transform(px);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!pressed || Widget.locked || e.LeftButton != MouseButtonState.Pressed) return;
            Vector by = MouseOnScreen(e) - pressedAt;
            if (!dragging && Math.Abs(by.X) < 5 && Math.Abs(by.Y) < 5) return;
            dragging = true;
            Point to = host.Snap(startedAt + by, new Size(Width, Height), this);
            Left = to.X;
            Top = to.Y;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            // A press that did not move it is a click on what it shows.
            bool click = pressed && !dragging && view != null && failure == null
                && (MouseOnScreen(e) - pressedAt).Length < 5;
            pressed = false;
            ReleaseMouseCapture();
            EndMove();
            if (click) view.Clicked();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (!ReferenceEquals(e.OriginalSource, this)) return;   // a button inside it, not the drag
            pressed = false;
            EndMove();
        }

        void EndMove()
        {
            if (!dragging) return;
            dragging = false;
            Point to = host.FreeSpot(new Point(Left, Top), new Size(Width, Height), this);
            Left = Widget.x = to.X;
            Top = Widget.y = to.Y;
            host.Owner.Save();
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            grip.Opacity = 1;
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (!grip.IsDragging) grip.Opacity = 0;
        }

        // A click on a plain part takes the keyboard out of a text field.
        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseDown(e);
            if (Keyboard.FocusedElement is TextBox && Within<TextBox>(e.OriginalSource as DependencyObject) == null)
            {
                root.Focusable = true;
                root.Focus();
            }
        }

        // The element of a type that o is, or lies inside; or null.
        public static T Within<T>(DependencyObject o) where T : DependencyObject
        {
            for (; o != null; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
                if (o is T) return (T)o;
            return null;
        }

        // ---- Files dropped on it -------------------------------------------------------

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            // Never "Move": Explorer would delete the dragged file.
            e.Effects = view != null && view.TakesFiles && e.Data.GetDataPresent(DataFormats.FileDrop)
                ? e.AllowedEffects & (DragDropEffects.Link | DragDropEffects.Copy) : DragDropEffects.None;
            e.Handled = true;
            host.Owner.KeepAlive();
        }

        public void IconLoaded(string path) { if (view != null && failure == null) view.IconLoaded(path); }

        // Would it keep apps that are dragged onto it from a folder?
        public WidgetView AppTaker { get { return view != null && failure == null && view.TakesApps ? view : null; } }

        protected override void OnDrop(DragEventArgs e)
        {
            base.OnDrop(e);
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || view == null || !view.TakesFiles) return;
            e.Effects = e.AllowedEffects & (DragDropEffects.Link | DragDropEffects.Copy);
            e.Handled = true;
            WidgetView taker = view;
            // Explorer waits for this call, so let it finish first.
            Dispatcher.BeginInvoke(new Action(() => { if (taker == view) taker.Dropped(files); }));
        }

        // ---- Its menu ------------------------------------------------------------------

        void FillMenu(object sender, ContextMenuEventArgs e)
        {
            ContextMenu menu = ContextMenu;
            menu.Items.Clear();
            TextBox box = Within<TextBox>(e.OriginalSource as DependencyObject);
            if (box != null)
            {
                var cut = Ui.Item("Cut", box.Cut);
                var copy = Ui.Item("Copy", box.Copy);
                cut.IsEnabled = copy.IsEnabled = box.SelectionLength > 0;
                menu.Items.Add(cut);
                menu.Items.Add(copy);
                menu.Items.Add(Ui.Item("Paste", box.Paste));
                menu.Items.Add(Ui.Item("Select all", () => { box.Focus(); box.SelectAll(); }));
                menu.Items.Add(new Separator());
            }
            if (view != null && failure == null) view.Menu(menu, (DependencyObject)e.OriginalSource);
            if (menu.Items.Count > 0 && !(menu.Items[menu.Items.Count - 1] is Separator)) menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Item("Settings for this widget...", () => host.Owner.OpenWidgetSettings(Widget)));

            var when = new MenuItem { Header = "Show" };
            Choice(when, "Always", Widget.show == "always", () => Widget.show = "always");
            Choice(when, "Only with the folders", Widget.show == "folders", () => Widget.show = "folders");
            menu.Items.Add(when);

            var size = new MenuItem { Header = "Size" };
            foreach (var s in new[] { new { n = "Small", v = 80 }, new { n = "Medium", v = 100 }, new { n = "Large", v = 130 }, new { n = "Very large", v = 170 } })
            {
                int percent = s.v;
                Choice(size, s.n, Widget.scale == percent, () => Widget.scale = percent);
            }
            menu.Items.Add(size);

            var back = new MenuItem { Header = "Background" };
            Choice(back, "Card", Widget.back == "card", () => Widget.back = "card");
            Choice(back, "Solid", Widget.back == "solid", () => Widget.back = "solid");
            Choice(back, "None", Widget.back == "none", () => Widget.back = "none");
            menu.Items.Add(back);

            var locked = Ui.Item("Lock in place", () => { Widget.locked = !Widget.locked; host.Changed(Widget); });
            locked.IsChecked = Widget.locked;
            menu.Items.Add(locked);
            menu.Items.Add(Ui.Item("Duplicate", () => host.Duplicate(Widget)));
            // Asked twice when text would be lost with it.
            if (Widget.HoldsContent)
            {
                var remove = new MenuItem { Header = "Remove widget" };
                remove.Items.Add(Ui.Item("Remove it and what is in it", () => host.Remove(Widget)));
                menu.Items.Add(remove);
            }
            else menu.Items.Add(Ui.Item("Remove widget", () => host.Remove(Widget)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Item("Add widget...", () => host.Owner.OpenWidgetSettings(null)));
        }

        void Choice(MenuItem parent, string name, bool on, Action set)
        {
            // Later, so that the menu is gone before the widget is rebuilt.
            MenuItem item = Ui.Item(name, () => Dispatcher.BeginInvoke(new Action(() => { set(); host.Changed(Widget); })));
            item.IsChecked = on;
            parent.Items.Add(item);
        }
    }

    // All widgets on the desktop.
    class WidgetHost : IDisposable
    {
        public readonly Controller Owner;
        readonly List<WidgetWindow> windows = new List<WidgetWindow>();
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(200) };
        string looked = "";   // the look the widgets were built with

        public WidgetHost(Controller owner)
        {
            Owner = owner;
            timer.Tick += delegate
            {
                DateTime now = DateTime.Now;
                foreach (WidgetWindow w in windows.ToList()) w.Tick(now);
            };
        }

        List<Widget> All { get { return Owner.Config.widgets; } }

        public double Scale
        {
            get { using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96.0; }
        }

        static string LookNow()
        {
            Look l = Theme.Look;
            return Theme.Dark + " " + l.accent + " " + l.corner;
        }

        // Makes the windows for a config, replacing those there are.
        public void Load()
        {
            Clear();
            looked = LookNow();
            foreach (Widget w in All.Where(w => WidgetCatalog.Of(w.kind) != null)) Open(w);
            if (windows.Count > 0) timer.Start();
        }

        void Open(Widget w)
        {
            var window = new WidgetWindow(w, this);
            windows.Add(window);
            window.Follow();
            timer.Start();
        }

        void Clear()
        {
            timer.Stop();
            foreach (WidgetWindow w in windows) w.Dismiss();
            windows.Clear();
        }

        public void Dispose() { Clear(); }

        // The folders were shown or hidden.
        public void Follow()
        {
            foreach (WidgetWindow w in windows.Where(w => w.Widget.show == "folders")) w.Follow();
        }

        // The icon and name of a file on the network came in.
        public void IconLoaded(string path) { foreach (WidgetWindow w in windows) w.IconLoaded(path); }

        // Keeps those on screen above the desktop. Clicking the desktop, or Win+D, puts it in front.
        public void StayOnDesktop()
        {
            foreach (WidgetWindow w in windows)
                if (w.IsVisible && DesktopLayer.Covered(w)) DesktopLayer.Place(w);
        }

        // Are the folders being kept up by a widget that hides with them?
        public bool InUse
        {
            get { return windows.Any(w => w.Menued || w.Widget.show == "folders" && w.IsVisible && (w.IsMouseOver || w.IsActive && Keyboard.FocusedElement is TextBox)); }
        }

        // Is the user typing in, or using, a widget that stays when the folders hide?
        public bool HasFocus { get { return windows.Any(w => w.Widget.show == "always" && w.IsActive); } }

        // Is a widget being typed in? Then the settings file is not reloaded under it.
        public bool Typing { get { return windows.Any(w => w.IsActive && Keyboard.FocusedElement is TextBox); } }

        public void ToSavedPlaces()
        {
            foreach (WidgetWindow w in windows)
            {
                w.Left = w.Widget.x;
                w.Top = w.Widget.y;
                w.KeepOnScreen();
            }
        }

        // Those that were pulled in from a monitor that is gone, and now lie on something, go to the nearest free place.
        public void Spread()
        {
            foreach (WidgetWindow w in windows.Where(w => DeskGrid.Away(w, w.Widget.x, w.Widget.y)))
            {
                var box = new Rect(w.Left, w.Top, w.Width, w.Height);
                if (!DeskGrid.Taken(box, Boxes(w).Concat(Owner.FolderBoxes()))) continue;
                Point to = FreeSpot(box.TopLeft, box.Size, w);
                w.Left = to.X;
                w.Top = to.Y;
            }
        }

        // Builds them again if the general look changed.
        public void Restyle()
        {
            if (looked == LookNow()) return;
            looked = LookNow();
            foreach (WidgetWindow w in windows) w.Build();
        }

        public WidgetContext Context(Widget widget, WidgetWindow window)
        {
            var context = new WidgetContext(widget) { Owner = Owner };
            context.Save = Owner.SaveSoon;
            // Not during the click that asked for it.
            context.Rebuild = () => window.Dispatcher.BeginInvoke(new Action(() => { if (windows.Contains(window)) window.Build(); }));
            return context;
        }

        public void Log(string what) { Owner.Log(what); }

        // Call after a setting of a widget changed.
        public void Changed(Widget widget)
        {
            widget.Check();
            WidgetWindow window = windows.FirstOrDefault(w => w.Widget == widget);
            if (window != null)
            {
                window.Build();
                window.Follow();
            }
            Owner.SaveSoon();
        }

        // Adds a widget from a preset, in the first free place.
        public Widget Add(Preset preset) { return Add(preset.Make()); }

        // Adds one of the user's own presets.
        public Widget Add(Widget saved)
        {
            Widget w = saved.Clone();
            w.id = Config.NewId();
            w.name = null;
            if (w.kind == "weather" && w.Get("city").Length == 0) w.Set("city", Owner.Config.taskbar.city);
            All.Add(w);
            Put(w);
            Owner.Save();
            return w;
        }

        // The window at a place on the screen (in pixels) that keeps apps, or null.
        public WidgetView AppTakerAt(System.Drawing.Point px)
        {
            WidgetWindow window = WindowAt(px);
            return window == null ? null : window.AppTaker;
        }

        WidgetWindow WindowAt(System.Drawing.Point px)
        {
            return windows.FirstOrDefault(w => w.IsVisible && new Rect(w.RenderSize).Contains(w.PointFromScreen(new Point(px.X, px.Y))));
        }

        // A place for an icon at or left of px that no widget covers.
        public System.Drawing.Point Beside(System.Drawing.Point px)
        {
            for (int tries = 0; tries < 10; tries++)
            {
                WidgetWindow w = WindowAt(px);
                if (w == null) break;
                var left = (int)w.PointToScreen(new Point()).X - 60;
                if (left < Forms.Screen.FromPoint(px).WorkingArea.Left + 40) left = (int)w.PointToScreen(new Point(w.ActualWidth, 0)).X + 60;
                px = new System.Drawing.Point(left, px.Y);
            }
            return px;
        }

        // Launchers point at files by their path.
        public void Renamed(string from, string to)
        {
            foreach (Widget w in All.Concat(Owner.Config.presets).Where(w => w.kind == "launcher"))
            {
                var items = w.Get("items").Split('\n').ToList();
                int at = items.FindIndex(i => i.Trim().Equals(from, StringComparison.OrdinalIgnoreCase));
                if (at < 0) continue;
                items[at] = to;
                w.Set("items", string.Join("\n", items.ToArray()));
                foreach (WidgetWindow window in windows.Where(x => x.Widget == w)) window.Build();
            }
        }

        public Widget Duplicate(Widget source)
        {
            Widget w = source.Clone();
            w.id = Config.NewId();
            All.Add(w);
            Put(w);
            Owner.Save();
            return w;
        }

        // Opens the window of a new widget in a free place on the main screen.
        void Put(Widget w)
        {
            var window = new WidgetWindow(w, this);
            Point at = FirstFree(window.WindowSize);
            w.x = window.Left = at.X;
            w.y = window.Top = at.Y;
            windows.Add(window);
            window.Follow();
            timer.Start();
        }

        public void Remove(Widget widget)
        {
            All.Remove(widget);
            DesktopLayer.ReturnFocus();
            foreach (WidgetWindow w in windows.Where(w => w.Widget == widget).ToList())
            {
                windows.Remove(w);
                w.Dismiss();
            }
            if (windows.Count == 0) timer.Stop();
            Owner.Save();
        }

        // ---- Places ---------------------------------------------------------------------

        // The places of the widgets, so that folders are not put on them.
        public IEnumerable<Rect> Boxes(WidgetWindow except = null)
        {
            return windows.Where(w => w != except).Select(w => new Rect(w.Left, w.Top, w.Width, w.Height));
        }

        // Widgets have sizes of their own, so they snap to a fine grid and can sit close together.
        static readonly Size Cell = new Size(16, 16);

        public Point Snap(Point at, Size size, WidgetWindow window)
        {
            return DeskGrid.Snap(at, size, Cell, Ui.WorkAreaAt(window, new Point(at.X + size.Width / 2, at.Y + size.Height / 2)));
        }

        // The place itself if it is free, or else the free grid place closest to it.
        public Point FreeSpot(Point at, Size size, WidgetWindow window)
        {
            Rect area = Ui.WorkAreaAt(window, new Point(at.X + size.Width / 2, at.Y + size.Height / 2));
            var taken = Boxes(window).Concat(Owner.FolderBoxes()).ToList();
            return DeskGrid.Free(at, size, Cell, area, r => DeskGrid.Taken(r, taken));
        }

        // New widgets fill the main screen from the top right, downwards and then to the left; folders start top left.
        Point FirstFree(Size size)
        {
            var px = Forms.Screen.PrimaryScreen.WorkingArea;
            double s = Scale;
            var area = new Rect(px.Left / s, px.Top / s, px.Width / s, px.Height / s);
            var taken = Boxes().Concat(Owner.FolderBoxes()).ToList();
            for (double x = area.Right - size.Width; x >= area.Left; x -= Cell.Width)
                for (double y = area.Top; y + size.Height <= area.Bottom; y += Cell.Height)
                {
                    var box = new Rect(new Point(x, y), size);
                    if (!DeskGrid.Taken(box, taken)) return box.TopLeft;
                }
            return new Point(Math.Max(area.Left, area.Right - size.Width), area.Top);   // full: on top of another
        }
    }
}
