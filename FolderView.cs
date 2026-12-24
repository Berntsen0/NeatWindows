// The opened folder, modelled on how folders work on a phone: it fills the screen over a blurred
// picture of the desktop, holds nine apps per page, and has an edit mode (hold an app) in which
// apps wiggle and can be reordered, removed, or dragged out.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    class FolderView : Window
    {
        const int Columns = 3, PerPage = 9;
        const double CellW = 116, CellH = 122, Pad = 22;
        const double PageW = Columns * CellW, PageH = 3 * CellH;

        readonly Folder folder;
        readonly Controller owner;
        readonly Point origin;                // where the folder icon is, in this window's units
        readonly double scale;                // screen pixels per WPF unit
        readonly bool motion = SystemParameters.ClientAreaAnimation;

        readonly Canvas overlay = new Canvas();        // holds the app being dragged
        readonly Canvas strip = new Canvas();          // all pages, side by side
        readonly TranslateTransform stripMove = new TranslateTransform();
        readonly StackPanel dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        readonly Grid body = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        readonly TranslateTransform slide = new TranslateTransform();
        readonly Image blurred = new Image { Stretch = Stretch.Fill, Opacity = 0 };
        readonly Rectangle dim = new Rectangle { Fill = Brushes.Black, Opacity = 0 };
        readonly TextBlock title = new TextBlock();
        readonly TextBox titleBox = new TextBox();
        readonly TextBlock hint = new TextBlock();
        readonly TextBlock empty = new TextBlock();
        readonly Border done, add;
        Border panel;

        readonly List<Cell> cells = new List<Cell>();  // in display order
        int page;
        bool editing, renaming, closing;

        // Mouse state
        Cell pressed;
        Point pressedAt, grab;
        bool swiping, dragging, outside, editBegan;
        Cell dragged;
        readonly DispatcherTimer holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        readonly DispatcherTimer edgeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        int edge;

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

        // originPx: middle of the folder's icon, in screen pixels.
        public FolderView(Folder folder, Controller owner, System.Drawing.Point originPx)
        {
            this.folder = folder;
            this.owner = owner;
            Title = folder.name;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.Black;
            Native.HideFromAltTab(this);

            using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96.0;
            var screen = Forms.Screen.FromPoint(originPx).Bounds;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = screen.Left / scale;
            Top = screen.Top / scale;
            Width = screen.Width / scale;
            Height = screen.Height / scale;
            origin = new Point((originPx.X - screen.Left) / scale, (originPx.Y - screen.Top) / scale);

            done = Pill("Done", () => EndEdit());
            add = Pill("+", () => { CloseThen(() => owner.PickApp(folder)); });
            Grid root = new Grid();
            AddBackdrop(root, screen);
            root.Children.Add(dim);
            BuildBody();
            root.Children.Add(body);
            root.Children.Add(overlay);
            Content = root;
            Fill();

            // Stay invisible until the first frame is drawn, to avoid a black flash.
            SourceInitialized += delegate { Cloak(true); };
            ContentRendered += delegate { Cloak(false); AnimateOpen(true, null); };
            Deactivated += delegate { if (!closing) { closing = true; Close(); } };
            Closing += delegate { closing = true; holdTimer.Stop(); edgeTimer.Stop(); };

            holdTimer.Tick += delegate { holdTimer.Stop(); if (pressed != null) { editBegan = true; BeginEdit(); } };
            edgeTimer.Tick += delegate { if (dragging && edge != 0) { GoTo(page + edge); PlaceDragged(Mouse.GetPosition(this)); } };
        }

        void Cloak(bool on)
        {
            int value = on ? 1 : 0;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 13 /* DWMWA_CLOAK */, ref value, 4);
        }

        // ---- Building ----------------------------------------------------------------

        // A picture of the screen, with a blurred copy that fades in over it. The window itself is
        // opaque, which keeps full-screen animation fast. The picture only ever exists in memory.
        void AddBackdrop(Grid root, System.Drawing.Rectangle screen)
        {
            using (var shot = new System.Drawing.Bitmap(screen.Width, screen.Height))
            using (var small = new System.Drawing.Bitmap(Math.Max(1, screen.Width / 6), Math.Max(1, screen.Height / 6)))
            {
                try
                {
                    using (var g = System.Drawing.Graphics.FromImage(shot)) g.CopyFromScreen(screen.Location, System.Drawing.Point.Empty, screen.Size);
                }
                catch (System.ComponentModel.Win32Exception) { }   // keeps a black backdrop
                using (var g = System.Drawing.Graphics.FromImage(small))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    g.DrawImage(shot, 0, 0, small.Width, small.Height);
                }
                root.Children.Add(new Image { Source = ToSource(shot), Stretch = Stretch.Fill });

                // The blur fades out at the edges, so draw the picture larger than the canvas.
                Image soft = new Image { Source = ToSource(small), Stretch = Stretch.Fill, Effect = new BlurEffect { Radius = 14, KernelType = KernelType.Gaussian } };
                Rect wide = new Rect(-20, -20, small.Width + 40, small.Height + 40);
                soft.Measure(wide.Size);
                soft.Arrange(wide);
                var target = new RenderTargetBitmap(small.Width, small.Height, 96, 96, PixelFormats.Pbgra32);
                target.Render(soft);
                target.Freeze();
                blurred.Source = target;
                RenderOptions.SetBitmapScalingMode(blurred, BitmapScalingMode.HighQuality);
                root.Children.Add(blurred);
            }
        }

        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        static BitmapSource ToSource(System.Drawing.Bitmap b)
        {
            IntPtr h = b.GetHbitmap();
            try
            {
                var s = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                s.Freeze();
                return s;
            }
            finally { DeleteObject(h); }
        }

        void BuildBody()
        {
            title.FontSize = 30;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = Brushes.White;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.VerticalAlignment = VerticalAlignment.Center;
            title.Cursor = Cursors.IBeam;
            title.ToolTip = "Click to rename";
            title.ContextMenu = new ContextMenu();
            title.ContextMenu.Items.Add(Ui.Item("Rename", () => Later(BeginRename)));
            title.ContextMenu.Items.Add(Ui.Item("Edit folder", () => BeginEdit()));
            title.ContextMenu.Items.Add(new Separator());
            title.ContextMenu.Items.Add(Ui.Item("Remove folder (its icons return to the desktop)", () => CloseThen(() => owner.RemoveFolder(folder))));
            title.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginRename(); };

            titleBox.FontSize = 30;
            titleBox.FontWeight = FontWeights.SemiBold;
            titleBox.Foreground = Brushes.White;
            titleBox.CaretBrush = Brushes.White;
            titleBox.Background = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255));
            titleBox.BorderThickness = new Thickness(0);
            titleBox.MaxLength = 60;
            titleBox.VerticalAlignment = VerticalAlignment.Center;
            titleBox.Visibility = Visibility.Collapsed;
            titleBox.LostKeyboardFocus += delegate { EndRename(true); };

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(done);
            buttons.Children.Add(add);
            done.Visibility = Visibility.Collapsed;

            DockPanel header = new DockPanel { Margin = new Thickness(Pad, 0, Pad, 14), Height = 46 };
            DockPanel.SetDock(buttons, Dock.Right);
            header.Children.Add(buttons);
            Grid names = new Grid();
            names.Children.Add(title);
            names.Children.Add(titleBox);
            header.Children.Add(names);

            strip.RenderTransform = stripMove;
            Canvas window = new Canvas { Width = PageW, Height = PageH, ClipToBounds = true };
            window.Children.Add(strip);
            empty.Text = "No apps yet. Press + or drop icons on the folder.";
            empty.Foreground = Brushes.White;
            empty.Opacity = 0.7;
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            Grid inside = new Grid();
            inside.Children.Add(window);
            inside.Children.Add(empty);
            panel = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(40),
                Padding = new Thickness(Pad),
                Child = inside
            };

            hint.Text = "Release to take it out of the folder";
            hint.Foreground = Brushes.White;
            hint.FontSize = 15;
            hint.Opacity = 0;
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            hint.Margin = new Thickness(0, 10, 0, 0);

            StackPanel stack = new StackPanel { Width = PageW + 2 * Pad + 2 };
            stack.Children.Add(header);
            stack.Children.Add(panel);
            dots.Margin = new Thickness(0, 14, 0, 0);
            dots.Height = 14;
            stack.Children.Add(dots);
            stack.Children.Add(hint);
            body.Children.Add(stack);

            TransformGroup t = new TransformGroup();
            t.Children.Add(zoom);
            t.Children.Add(slide);
            body.RenderTransform = t;
            body.RenderTransformOrigin = new Point(0.5, 0.5);
        }

        static Border Pill(string text, Action action)
        {
            Border b = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
                CornerRadius = new CornerRadius(17),
                Height = 34,
                MinWidth = 34,
                Margin = new Thickness(8, 0, 0, 0),
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 16,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    Margin = new Thickness(12, 0, 12, 1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            b.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; action(); };
            return b;
        }

        void Fill()
        {
            title.Text = folder.name;
            strip.Children.Clear();
            cells.Clear();
            foreach (string app in folder.apps)
            {
                Cell c = new Cell(app, (int)Math.Ceiling(Cell.IconSize * scale));
                Attach(c);
                cells.Add(c);
                strip.Children.Add(c);
            }
            Layout(false);
        }

        void Attach(Cell c)
        {
            c.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if (renaming) { EndRename(true); return; }
                pressed = c;
                editBegan = false;
                pressedAt = e.GetPosition(this);
                grab = e.GetPosition(c);
                if (!editing) holdTimer.Start();
                CaptureMouse();
            };
            c.Badge.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
            c.Badge.MouseLeftButtonUp += (s, e) => { e.Handled = true; TakeOut(c, null); };

            ContextMenu menu = new ContextMenu();
            menu.Items.Add(Ui.Item("Open", () => Launch(c)));
            menu.Items.Add(Ui.Item("Show file in Explorer", () => CloseThen(() => Process.Start("explorer.exe", "/select,\"" + c.App + "\""))));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Item("Edit folder", () => BeginEdit()));
            menu.Items.Add(Ui.Item("Remove from folder", () => TakeOut(c, null)));
            c.ContextMenu = menu;
        }

        // ---- Layout and pages ----------------------------------------------------------

        int Pages { get { return Math.Max(1, (cells.Count + PerPage - 1) / PerPage); } }

        void Layout(bool animate)
        {
            for (int i = 0; i < cells.Count; i++)
            {
                if (cells[i] == dragged) continue;
                double x = i / PerPage * PageW + i % Columns * CellW, y = i % PerPage / Columns * CellH;
                Move(cells[i], x, y, animate);
            }
            empty.Visibility = cells.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            GoTo(page);
        }

        void Move(UIElement e, double x, double y, bool animate)
        {
            if (!animate || !motion || double.IsNaN(Canvas.GetLeft(e)))
            {
                e.BeginAnimation(Canvas.LeftProperty, null);
                e.BeginAnimation(Canvas.TopProperty, null);
                Canvas.SetLeft(e, x);
                Canvas.SetTop(e, y);
                return;
            }
            e.BeginAnimation(Canvas.LeftProperty, Ease(x, 220));
            e.BeginAnimation(Canvas.TopProperty, Ease(y, 220));
        }

        DoubleAnimation Ease(double to, int ms)
        {
            return new DoubleAnimation(to, TimeSpan.FromMilliseconds(motion ? ms : 0)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        }

        void GoTo(int wanted)
        {
            page = Math.Max(0, Math.Min(Pages - 1, wanted));
            stripMove.BeginAnimation(TranslateTransform.XProperty, Ease(-page * PageW, 260));
            dots.Children.Clear();
            for (int i = 0; Pages > 1 && i < Pages; i++)
            {
                int target = i;
                Border dot = new Border { Width = 18, Height = 14, Background = Brushes.Transparent, Cursor = Cursors.Hand };
                dot.Child = new Ellipse { Width = 8, Height = 8, Fill = Brushes.White, Opacity = i == page ? 1 : 0.4 };
                dot.MouseLeftButtonDown += (s, e) => { e.Handled = true; GoTo(target); };
                dots.Children.Add(dot);
            }
        }

        // ---- Opening and closing ---------------------------------------------------------

        void AnimateOpen(bool open, Action after)
        {
            // Zoom between the folder's icon and the middle of the screen.
            double dx = origin.X - ActualWidth / 2, dy = origin.Y - ActualHeight / 2;
            const double Small = 0.12;
            if (open)
            {
                zoom.ScaleX = zoom.ScaleY = Small;
                slide.X = dx;
                slide.Y = dy;
                body.Opacity = 0;
            }
            int ms = open ? 300 : 200;
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Ease(open ? 1 : Small, ms));
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Ease(open ? 1 : Small, ms));
            slide.BeginAnimation(TranslateTransform.XProperty, Ease(open ? 0 : dx, ms));
            slide.BeginAnimation(TranslateTransform.YProperty, Ease(open ? 0 : dy, ms));
            blurred.BeginAnimation(OpacityProperty, Ease(open ? 1 : 0, ms));
            dim.BeginAnimation(OpacityProperty, Ease(open ? 0.25 : 0, ms));
            DoubleAnimation fade = Ease(open ? 1 : 0, ms);
            if (after != null) fade.Completed += delegate { after(); };
            body.BeginAnimation(OpacityProperty, fade);
        }

        public void Dismiss() { CloseThen(null); }

        void CloseThen(Action next)
        {
            if (closing) return;
            if (renaming) EndRename(true);
            closing = true;
            AnimateOpen(false, () => { Close(); if (next != null) next(); });
        }

        void Launch(Cell c)
        {
            CloseThen(() => owner.Launch(c.App));
        }

        // ---- Edit mode -------------------------------------------------------------------

        void BeginEdit()
        {
            if (editing || closing) return;
            editing = true;
            done.Visibility = Visibility.Visible;
            add.Visibility = Visibility.Collapsed;
            foreach (Cell c in cells) c.Wiggle(true, motion);
        }

        void EndEdit()
        {
            editing = false;
            done.Visibility = Visibility.Collapsed;
            add.Visibility = Visibility.Visible;
            foreach (Cell c in cells) c.Wiggle(false, motion);
        }

        void TakeOut(Cell c, System.Drawing.Point? dropPx)
        {
            cells.Remove(c);
            strip.Children.Remove(c);
            overlay.Children.Remove(c);
            Layout(true);
            bool last = cells.Count == 0;
            // As on a phone, a folder goes away when its last app leaves.
            if (last) CloseThen(() => { owner.RemoveApp(folder, c.App, dropPx); owner.RemoveFolder(folder); });
            else Later(() => owner.RemoveApp(folder, c.App, dropPx));
        }

        // Redrawing the folder's icon takes a moment; let the animation start first.
        void Later(Action a) { Dispatcher.BeginInvoke(a, DispatcherPriority.Background); }

        void BeginRename()
        {
            if (renaming || closing) return;
            renaming = true;
            titleBox.Text = folder.name;
            title.Visibility = Visibility.Collapsed;
            titleBox.Visibility = Visibility.Visible;
            titleBox.Focus();
            titleBox.SelectAll();
        }

        void EndRename(bool keep)
        {
            if (!renaming) return;
            renaming = false;
            string name = titleBox.Text.Trim();
            titleBox.Visibility = Visibility.Collapsed;
            title.Visibility = Visibility.Visible;
            if (!keep || name.Length == 0 || name == folder.name) return;
            title.Text = name;
            Later(() => owner.Rename(folder, name));
        }

        // ---- Mouse and keyboard ------------------------------------------------------------

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (renaming) { EndRename(true); return; }
            pressedAt = e.GetPosition(this);
            Point p = e.GetPosition(panel);
            outside = !new Rect(panel.RenderSize).Contains(p);
            swiping = !outside;
            CaptureMouse();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!IsMouseCaptured) return;
            Point p = e.GetPosition(this);
            if (dragging) { PlaceDragged(p); return; }
            if (pressed != null && (p - pressedAt).Length > 6)
            {
                if (editing) { BeginDrag(p); return; }
                holdTimer.Stop();
                pressed = null;
                swiping = true;
            }
            if (swiping)
            {
                stripMove.BeginAnimation(TranslateTransform.XProperty, null);
                stripMove.X = -page * PageW + (p.X - pressedAt.X);
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            holdTimer.Stop();
            Cell clicked = pressed;
            bool wasSwiping = swiping, wasOutside = outside, wasDragging = dragging;
            Point p = e.GetPosition(this);
            if (wasDragging) DropAt(p);
            pressed = null;
            swiping = outside = false;
            ReleaseMouseCapture();
            if (wasDragging) return;
            if (wasSwiping)
            {
                double dx = p.X - pressedAt.X;
                GoTo(page + (dx < -50 ? 1 : dx > 50 ? -1 : 0));
            }
            else if (clicked != null) { if (!editing && !editBegan) Launch(clicked); }
            else if (wasOutside)
            {
                if (editing) EndEdit();
                else Dismiss();
            }
        }

        // Something took the mouse away: put a dragged app back where it was.
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            holdTimer.Stop();
            pressed = null;
            swiping = outside = false;
            if (!dragging) return;
            EndDrag();
            Layout(true);
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (!dragging) GoTo(page + (e.Delta < 0 ? 1 : -1));
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (renaming)
            {
                if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                EndRename(e.Key == Key.Enter);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Escape) { if (dragging) ReleaseMouseCapture(); else if (editing) EndEdit(); else Dismiss(); }
            else if (e.Key == Key.Right || e.Key == Key.PageDown) GoTo(page + 1);
            else if (e.Key == Key.Left || e.Key == Key.PageUp) GoTo(page - 1);
            else if (e.Key == Key.F2) BeginRename();
            else return;
            e.Handled = true;
        }

        // ---- Dragging an app -----------------------------------------------------------------
        // This is our own drag, not a Windows file drag, so Explorer can never move or copy the file.

        void BeginDrag(Point p)
        {
            dragged = pressed;
            dragging = true;
            strip.Children.Remove(dragged);
            overlay.Children.Add(dragged);
            dragged.Lift(true, motion);
            edgeTimer.Start();
            PlaceDragged(p);
        }

        bool InPanel(Point p)
        {
            Point q = TranslatePoint(p, panel);
            return new Rect(panel.RenderSize).Contains(q);
        }

        void PlaceDragged(Point p)
        {
            Move(dragged, p.X - grab.X, p.Y - grab.Y, false);
            bool inside = InPanel(p);
            hint.Opacity = inside ? 0 : 1;
            edge = 0;
            if (!inside) return;

            Point q = TranslatePoint(p, panel);
            if (q.X < Pad + 14 && page > 0) edge = -1;
            else if (q.X > panel.ActualWidth - Pad - 14 && page < Pages - 1) edge = 1;
            int column = Math.Max(0, Math.Min(Columns - 1, (int)((q.X - Pad) / CellW)));
            int row = Math.Max(0, Math.Min(2, (int)((q.Y - Pad) / CellH)));
            int index = Math.Min(cells.Count - 1, page * PerPage + row * Columns + column);
            if (cells.IndexOf(dragged) == index) return;
            cells.Remove(dragged);
            cells.Insert(index, dragged);
            Layout(true);
        }

        void EndDrag()
        {
            dragging = false;
            edgeTimer.Stop();
            hint.Opacity = 0;
            Cell c = dragged;
            dragged = null;
            // Hand the app back to the page at the place where it is on screen now.
            Point at = overlay.TranslatePoint(new Point(Canvas.GetLeft(c), Canvas.GetTop(c)), strip);
            overlay.Children.Remove(c);
            strip.Children.Add(c);
            Move(c, at.X, at.Y, false);
            c.Lift(false, motion);
        }

        void DropAt(Point p)
        {
            Cell c = dragged;
            bool inside = InPanel(p);
            EndDrag();
            if (!inside)
            {
                Point px = PointToScreen(p);
                TakeOut(c, new System.Drawing.Point((int)px.X, (int)px.Y));
                return;
            }
            Layout(true);
            List<string> order = cells.Select(x => x.App).ToList();
            if (!order.SequenceEqual(folder.apps)) Later(() => owner.Reorder(folder, order));
        }

        // ---- One app ---------------------------------------------------------------------------

        class Cell : Grid
        {
            public const double IconSize = 48;
            static readonly Random random = new Random();
            public readonly string App;
            public readonly Border Badge;
            readonly RotateTransform tilt = new RotateTransform();
            readonly ScaleTransform size = new ScaleTransform(1, 1);

            public Cell(string app, int pixels)
            {
                App = app;
                Width = CellW;
                Height = CellH;
                Background = Brushes.Transparent;
                Cursor = Cursors.Hand;
                ToolTip = app;

                Border plate = new Border
                {
                    Width = 72,
                    Height = 72,
                    CornerRadius = new CornerRadius(17),
                    Background = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 10, 0, 0),
                    Child = new Image { Source = Icons.Get(app, pixels), Width = IconSize, Height = IconSize }
                };
                Children.Add(plate);
                Children.Add(new TextBlock
                {
                    Text = Icons.NameOf(app),
                    Foreground = Brushes.White,
                    FontSize = 13,
                    MaxWidth = CellW - 10,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 88, 0, 0)
                });
                Badge = new Border
                {
                    Width = 24,
                    Height = 24,
                    CornerRadius = new CornerRadius(12),
                    Background = new SolidColorBrush(Color.FromRgb(225, 228, 232)),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness((CellW - 72) / 2 - 9, 1, 0, 0),
                    Visibility = Visibility.Collapsed,
                    ToolTip = "Remove from folder (nothing is deleted)",
                    Child = new Rectangle { Width = 11, Height = 2.5, Fill = Brushes.Black }
                };
                Children.Add(Badge);

                TransformGroup t = new TransformGroup();
                t.Children.Add(size);
                t.Children.Add(tilt);
                RenderTransform = t;
                RenderTransformOrigin = new Point(0.5, 0.42);
            }

            public void Wiggle(bool on, bool motion)
            {
                Badge.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                if (!on || !motion) { tilt.BeginAnimation(RotateTransform.AngleProperty, null); return; }
                tilt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-1.8, 1.8, TimeSpan.FromMilliseconds(120 + random.Next(40)))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    BeginTime = TimeSpan.FromMilliseconds(-random.Next(200))
                });
            }

            public void Lift(bool on, bool motion)
            {
                var a = new DoubleAnimation(on ? 1.15 : 1, TimeSpan.FromMilliseconds(motion ? 130 : 0));
                size.BeginAnimation(ScaleTransform.ScaleXProperty, a);
                size.BeginAnimation(ScaleTransform.ScaleYProperty, a);
                Opacity = on ? 0.9 : 1;
                IsHitTestVisible = !on;
            }
        }
    }
}
