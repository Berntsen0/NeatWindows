// The opened folder, modelled on how folders work on a phone: it fills the screen over a blurred
// picture of the desktop and holds nine apps per page. The apps work like icons on the desktop:
// click selects, double-click opens, dragging sorts them or takes them out, Delete deletes. There is
// also an edit mode (hold an app) in which they wiggle and have remove badges.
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
        bool busy;                                     // a Windows dialog of ours is open
        readonly List<Cell> selected = new List<Cell>();
        Cell anchor;                                   // where the arrow keys continue from

        // Mouse state
        Cell pressed;
        Point pressedAt, grab;
        bool swiping, dragging, outside, editBegan;
        Cell dragged;
        List<Cell> group = new List<Cell>();           // other selected apps that move along
        bool peeking;
        readonly DispatcherTimer holdTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(500) };
        readonly DispatcherTimer edgeTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(650) };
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
            Background = Brushes.Black;
            Native.HideFromAltTab(this);
            DesktopLayer.Pin(this, true);

            using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96.0;
            var screen = Forms.Screen.FromPoint(originPx).Bounds;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = screen.Left / scale;
            Top = screen.Top / scale;
            Width = screen.Width / scale;
            Height = screen.Height / scale;
            origin = new Point((originPx.X - screen.Left) / scale, (originPx.Y - screen.Top) / scale);

            done = Pill("Done", () => EndEdit());
            add = Pill("+", AddFiles);
            Grid root = new Grid();
            AddBackdrop(root, screen);
            root.Children.Add(dim);
            BuildBody();
            root.Children.Add(body);
            root.Children.Add(overlay);
            Content = root;
            Focusable = true;
            Fill();

            // Stay invisible until the first frame is drawn, to avoid a black flash.
            SourceInitialized += delegate { Cloak(true); };
            ContentRendered += delegate { Cloak(false); AnimateOpen(true, null); };
            Deactivated += delegate { if (!closing && !busy) { closing = true; Close(); } };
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
            {
                try
                {
                    using (var g = System.Drawing.Graphics.FromImage(shot)) g.CopyFromScreen(screen.Location, System.Drawing.Point.Empty, screen.Size);
                }
                catch (System.ComponentModel.Win32Exception) { }   // keeps a black backdrop
                int w = Math.Max(1, screen.Width / 6), h = Math.Max(1, screen.Height / 6);
                // Without the apps, which would otherwise smear out from under their own windows.
                System.Drawing.Bitmap small = DesktopLayer.Picture(screen, w, h) ?? new System.Drawing.Bitmap(shot, w, h);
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
                small.Dispose();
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

            hint.Text = "Release to put it on the desktop";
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
                if (renaming) EndRename(true);
                if (c.IsRenaming) return;
                Focus();   // ends the renaming of another file
                bool add = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                if (e.ClickCount == 2 && !editing && !add) { Launch(new List<Cell> { c }); return; }
                if (add) Mark(c, !selected.Contains(c));
                else if (!selected.Contains(c)) SelectOnly(c);
                anchor = c;
                pressed = c;
                editBegan = false;
                pressedAt = e.GetPosition(this);
                grab = e.GetPosition(c);
                if (!editing) holdTimer.Start();
                CaptureMouse();
            };
            c.MouseRightButtonDown += (s, e) =>
            {
                if (!selected.Contains(c)) SelectOnly(c);
                anchor = c;
            };
            c.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (!c.IsRenaming && !dragging) Later(() => ShowMenu(c));
            };
            c.Badge.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
            c.Badge.MouseLeftButtonUp += (s, e) => { e.Handled = true; TakeOut(new List<Cell> { c }, null); };
            c.Renamed += name =>
            {
                string now = owner.RenameFile(c.App, name);
                if (now != null) c.SetApp(now);
            };
        }

        void AddFiles()
        {
            busy = true;
            bool added;
            try { added = owner.Pick(folder, this); }
            finally { busy = false; }
            Activate();
            if (!added) return;
            selected.Clear();
            anchor = null;
            Fill();
            GoTo(Pages - 1);
        }

        void ShowMenu(Cell c)
        {
            if (closing) return;
            List<Cell> chosen = Chosen();
            bool desktop = chosen.All(x => DesktopFiles.OnDesktop(x.App));
            var menu = new ShellMenu();
            menu.Extra.Add(new KeyValuePair<string, Action>(desktop ? "Move back to the desktop" : "Remove from folder", () => TakeOut(chosen, null)));
            if (chosen.Count == 1)
                menu.Extra.Add(new KeyValuePair<string, Action>("Show in Explorer", () => CloseThen(() => Process.Start("explorer.exe", "/select,\"" + c.App + "\""))));
            menu.Extra.Add(new KeyValuePair<string, Action>("Edit folder", BeginEdit));
            menu.Instead["delete"] = DeleteFiles;
            menu.Instead["rename"] = () => Later(RenameChosen);
            if (chosen.Count > 1) menu.Without.Add("rename");
            // Files elsewhere, such as Windows programs, can only be taken out of the folder.
            if (!desktop) menu.Without.UnionWith(new[] { "delete", "rename", "cut" });
            else if (chosen.Any(x => IsShared(x.App))) menu.DeleteText = SharedDelete;

            var cursor = Forms.Cursor.Position;
            bool shown;
            busy = true;
            try
            {
                shown = menu.Show((HwndSource)PresentationSource.FromVisual(this), chosen.Select(x => x.App).ToList(),
                    cursor.X, cursor.Y, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            }
            finally { busy = false; }
            if (!shown)
            {
                // Missing files, network paths, or files from different places: a simple menu of our own.
                ContextMenu simple = MenuFor(c);
                simple.PlacementTarget = c;
                simple.IsOpen = true;
                return;
            }
            if (closing) return;
            if (!DesktopLayer.Focused) { closing = true; Close(); return; }   // the command opened something
            Later(owner.FollowFiles);
        }

        const string SharedDelete = "Delete (for every account on this PC)";

        static bool IsShared(string app)
        {
            return app.StartsWith(DesktopFiles.PublicDesktop + "\\", StringComparison.OrdinalIgnoreCase);
        }

        ContextMenu MenuFor(Cell c)
        {
            List<Cell> chosen = Chosen();
            bool one = chosen.Count == 1, desktop = chosen.All(x => DesktopFiles.OnDesktop(x.App));
            ContextMenu menu = new ContextMenu();
            menu.Items.Add(Ui.Item("Open", () => Launch(chosen)));
            if (one) menu.Items.Add(Ui.Item("Show file in Explorer", () => CloseThen(() => Process.Start("explorer.exe", "/select,\"" + c.App + "\""))));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Item("Copy", CopyFiles));
            if (one && desktop) menu.Items.Add(Ui.Item("Rename", () => Later(c.BeginRename)));
            // Files elsewhere, such as Windows programs, can only be taken out of the folder.
            if (desktop)
            {
                menu.Items.Add(Ui.Item(chosen.Any(x => IsShared(x.App)) ? SharedDelete : "Delete", () => DeleteFiles()));
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Item(desktop ? "Move back to the desktop" : "Remove from folder", () => TakeOut(chosen, null)));
            menu.Items.Add(Ui.Item("Edit folder", () => BeginEdit()));
            if (one)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(Ui.Item("Properties", () => CloseThen(() => SHObjectProperties(IntPtr.Zero, 2 /* SHOP_FILEPATH */, c.App, null))));
            }
            return menu;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern bool SHObjectProperties(IntPtr window, uint type, string name, string page);

        // ---- Selection and file actions --------------------------------------------------

        // The selected apps, in the order in which they are shown.
        List<Cell> Chosen() { return cells.Where(c => selected.Contains(c)).ToList(); }

        void Mark(Cell c, bool on)
        {
            selected.Remove(c);
            if (on) selected.Add(c);
            c.Highlight(on);
        }

        void SelectOnly(Cell c)
        {
            foreach (Cell x in selected.ToList()) Mark(x, false);
            if (c != null) Mark(c, true);
        }

        void CopyFiles()
        {
            var files = new System.Collections.Specialized.StringCollection();
            files.AddRange(Chosen().Select(c => c.App).Where(a => DesktopFiles.Exists(a)).ToArray());
            if (files.Count == 0) return;
            try { Clipboard.SetFileDropList(files); }
            catch (COMException) { owner.Tell("The clipboard is in use by another program."); }
        }

        void DeleteFiles()
        {
            List<Cell> chosen = Chosen();
            if (chosen.Count == 0) return;
            if (!chosen.All(c => DesktopFiles.OnDesktop(c.App)))
                owner.Tell("Only files from the desktop can be deleted here. Others can be removed from the folder.");
            busy = true;   // Windows may ask something, which takes the focus away
            List<string> gone;
            try { gone = owner.Delete(folder, chosen.Select(c => c.App).ToList(), new WindowInteropHelper(this).Handle); }
            finally { busy = false; }
            Activate();
            foreach (Cell c in chosen.Where(c => gone.Contains(c.App))) Forget(c);
            Layout(true);
            if (cells.Count == 0) CloseThen(() => owner.RemoveFolder(folder));
        }

        void Forget(Cell c)
        {
            Mark(c, false);
            if (anchor == c) anchor = null;
            cells.Remove(c);
            strip.Children.Remove(c);
            overlay.Children.Remove(c);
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

        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        public void Dismiss() { CloseThen(null); }

        void CloseThen(Action next)
        {
            if (closing) return;
            if (renaming) EndRename(true);
            closing = true;
            AnimateOpen(false, () =>
            {
                AllowSetForegroundWindow(-1);   // lets a launched app come to the front
                if (next != null) next();
                DesktopLayer.ReturnFocus();
                Close();
            });
        }

        void Launch(List<Cell> chosen)
        {
            if (chosen.Count > 0) CloseThen(() => { foreach (Cell c in chosen) owner.Launch(c.App); });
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

        void TakeOut(List<Cell> chosen, System.Drawing.Point? dropPx)
        {
            List<string> apps = chosen.Select(c => c.App).ToList();
            foreach (Cell c in chosen) Forget(c);
            Layout(true);
            bool last = cells.Count == 0;
            // As on a phone, a folder goes away when its last app leaves.
            Action take = () => { owner.RemoveApps(folder, apps, dropPx); if (last) owner.RemoveFolder(folder); };
            // Show the desktop again after something was dropped on it.
            if (last || dropPx != null) CloseThen(take);
            else Later(take);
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
            Focus();   // ends the renaming of a file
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
                holdTimer.Stop();
                BeginDrag(p);
                return;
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
                if (Math.Abs(dx) < 6) SelectOnly(null);
                GoTo(page + (dx < -50 ? 1 : dx > 50 ? -1 : 0));
            }
            else if (clicked != null)
            {
                // A plain click on one of several selected apps leaves only that one selected.
                if (!editBegan && (Keyboard.Modifiers & ModifierKeys.Control) == 0) SelectOnly(clicked);
            }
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
            // Put everything back in the saved order.
            cells.Sort((a, b) => folder.apps.IndexOf(a.App).CompareTo(folder.apps.IndexOf(b.App)));
            Layout(true);
        }

        // Read from Windows directly: WPF drops the wheel until the mouse has moved over a new window.
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook((IntPtr h, int message, IntPtr wp, IntPtr lp, ref bool handled) =>
            {
                if (message != 0x20A /* WM_MOUSEWHEEL */) return IntPtr.Zero;
                handled = true;
                if (!dragging && !closing) GoTo(page + ((short)(wp.ToInt64() >> 16) < 0 ? 1 : -1));
                return IntPtr.Zero;
            });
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
            if (cells.Any(c => c.IsRenaming)) return;   // the text box handles its own keys
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (e.Key == Key.Escape) { if (dragging) ReleaseMouseCapture(); else if (editing) EndEdit(); else Dismiss(); }
            else if (dragging) return;
            else if (e.Key == Key.Enter) Launch(Chosen());
            else if (e.Key == Key.Delete) DeleteFiles();
            else if (e.Key == Key.F2) RenameChosen();
            else if (e.Key == Key.A && ctrl) foreach (Cell c in cells) Mark(c, true);
            else if (e.Key == Key.C && ctrl) CopyFiles();
            else if (e.Key == Key.Right) Step(1);
            else if (e.Key == Key.Left) Step(-1);
            else if (e.Key == Key.Down) Step(Columns);
            else if (e.Key == Key.Up) Step(-Columns);
            else if (e.Key == Key.PageDown) GoTo(page + 1);
            else if (e.Key == Key.PageUp) GoTo(page - 1);
            else return;
            e.Handled = true;
        }

        // Moves the selection with the arrow keys, and turns the page when needed.
        void Step(int by)
        {
            if (cells.Count == 0) return;
            int at = anchor == null ? -1 : cells.IndexOf(anchor);
            int next = at < 0 ? page * PerPage : at + by;
            if (next < 0 || next >= cells.Count) return;
            anchor = cells[next];
            SelectOnly(anchor);
            if (next / PerPage != page) GoTo(next / PerPage);
        }

        // F2: the selected file, or the folder if nothing is selected.
        void RenameChosen()
        {
            List<Cell> chosen = Chosen();
            if (chosen.Count == 0) BeginRename();
            else if (chosen.Count == 1 && DesktopFiles.OnDesktop(chosen[0].App)) chosen[0].BeginRename();
            else if (chosen.Count == 1) owner.Tell("Only files from the desktop can be renamed here.");
        }

        // ---- Dragging an app -----------------------------------------------------------------
        // This is our own drag, not a Windows file drag, so Explorer can never move or copy the file.

        void BeginDrag(Point p)
        {
            dragged = pressed;
            dragging = true;
            if (!selected.Contains(dragged)) SelectOnly(dragged);
            group = Chosen().Where(c => c != dragged).ToList();
            foreach (Cell c in group)
            {
                cells.Remove(c);
                c.Visibility = Visibility.Hidden;
            }
            dragged.ShowCount(group.Count + 1);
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
            Peek(!inside);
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

        // Shows the desktop picture sharply while an app is held outside the panel, to aim at a place.
        void Peek(bool on)
        {
            if (peeking == on) return;
            peeking = on;
            hint.Opacity = on ? 1 : 0;
            blurred.BeginAnimation(OpacityProperty, Ease(on ? 0 : 1, 180));
            dim.BeginAnimation(OpacityProperty, Ease(on ? 0 : 0.25, 180));
            body.BeginAnimation(OpacityProperty, Ease(on ? 0.35 : 1, 180));
        }

        void EndDrag()
        {
            dragging = false;
            edgeTimer.Stop();
            Peek(false);
            Cell c = dragged;
            dragged = null;
            c.ShowCount(1);
            // Apps that moved along go right after the one that was held.
            foreach (Cell g in group) g.Visibility = Visibility.Visible;
            cells.InsertRange(cells.IndexOf(c) + 1, group);
            group = new List<Cell>();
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
            List<Cell> moved = new[] { c }.Concat(group).ToList();
            EndDrag();
            if (!inside)
            {
                Point px = PointToScreen(p);
                TakeOut(moved, new System.Drawing.Point((int)px.X, (int)px.Y));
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
            public string App { get; private set; }
            public event Action<string> Renamed;
            public bool IsRenaming { get { return box != null; } }
            public readonly Border Badge;
            readonly Border plate, count;
            readonly TextBlock label;
            TextBox box;
            readonly RotateTransform tilt = new RotateTransform();
            readonly ScaleTransform size = new ScaleTransform(1, 1);

            public Cell(string app, int pixels)
            {
                App = app;
                Width = CellW;
                Height = CellH;
                Background = Brushes.Transparent;
                ToolTip = app;

                Children.Add(plate = new Border
                {
                    Width = 72,
                    Height = 72,
                    CornerRadius = new CornerRadius(17),
                    Background = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                    BorderThickness = new Thickness(1.5),
                    Margin = new Thickness(0, 10, 0, 0),
                    Child = new Image { Source = Icons.Get(app, pixels), Width = IconSize, Height = IconSize }
                });
                Children.Add(label = new TextBlock
                {
                    Padding = new Thickness(5, 1, 5, 2),
                    Text = Icons.NameOf(app),
                    Foreground = Brushes.White,
                    FontSize = 13,
                    MaxWidth = CellW - 4,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 87, 0, 0)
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
                Children.Add(count = new Border
                {
                    MinWidth = 24,
                    Height = 24,
                    CornerRadius = new CornerRadius(12),
                    Background = new SolidColorBrush(Color.FromRgb(40, 110, 200)),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 1, (CellW - 72) / 2 - 9, 0),
                    Visibility = Visibility.Collapsed,
                    Child = new TextBlock { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                });

                TransformGroup t = new TransformGroup();
                t.Children.Add(size);
                t.Children.Add(tilt);
                RenderTransform = t;
                RenderTransformOrigin = new Point(0.5, 0.42);
            }

            public void SetApp(string app)
            {
                App = app;
                ToolTip = app;
                label.Text = Icons.NameOf(app);
            }

            public void Highlight(bool on)
            {
                plate.Background = on ? Ui.Selected : new SolidColorBrush(Color.FromArgb(56, 255, 255, 255));
                plate.BorderBrush = on ? Ui.SelectedEdge : Brushes.Transparent;
                label.Background = on ? Ui.Selected : null;
            }

            // How many apps are being dragged, if more than one.
            public void ShowCount(int n)
            {
                ((TextBlock)count.Child).Text = n.ToString();
                count.Visibility = n > 1 ? Visibility.Visible : Visibility.Collapsed;
            }

            // Edits the file name in place of the label. Enter keeps it, Esc does not.
            public void BeginRename()
            {
                if (box != null) return;
                string old = System.IO.Directory.Exists(App) ? System.IO.Path.GetFileName(App) : System.IO.Path.GetFileNameWithoutExtension(App);
                box = new TextBox
                {
                    Text = old,
                    FontSize = 13,
                    Width = CellW - 4,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 86, 0, 0)
                };
                Action<bool> end = keep =>
                {
                    if (box == null) return;
                    string name = box.Text.Trim();
                    TextBox b = box;
                    box = null;
                    Children.Remove(b);
                    label.Visibility = Visibility.Visible;
                    if (keep && name.Length > 0 && name != old && Renamed != null) Renamed(name);
                };
                box.PreviewKeyDown += (s, e) =>
                {
                    if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                    e.Handled = true;
                    Window w = Window.GetWindow(this);
                    end(e.Key == Key.Enter);   // before the focus moves, because losing it means "keep"
                    w.Focus();
                };
                box.LostKeyboardFocus += delegate { end(true); };
                label.Visibility = Visibility.Hidden;
                Children.Add(box);
                box.Focus();
                box.SelectAll();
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
