// The opened folder: a small panel on the desktop beside the folder's icon, as a grid or a list.
// The rest of the screen is left alone, so a live wallpaper keeps moving. The apps work like icons
// on the desktop: click selects, double-click opens, dragging sorts them, moves them to another
// folder or takes them out, Delete deletes. Typing searches. It can also fill the screen, with
// everything behind it blurred.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    class FolderView : Window
    {
        const double Edge = 14;                           // around the panel, for the shadow
        const double HeaderH = 44, StripH = 3, Pad = 10, Gutter = 10;
        const double ExtraW = 2 * Pad + Gutter + 2, ExtraH = StripH + HeaderH + Pad + 2;
        const double MinPanel = 440;                  // the header needs this much
        const double RowH = 34, ListColumn = 280;
        const int MinColumns = 4;

        enum Drags { None, Press, Drag, Band, Resize }   // what the held mouse button does

        readonly Folder folder;
        readonly Controller owner;
        readonly Point origin;                        // middle of the folder's icon, in WPF units
        Rect work;                                    // work area of its monitor, in WPF units
        readonly double scale;                        // screen pixels per WPF unit
        readonly bool motion = SystemParameters.ClientAreaAnimation;

        readonly Grid root = new Grid();
        readonly ScaleTransform zoom = new ScaleTransform();          // for opening, closing and full screen
        readonly TranslateTransform slide = new TranslateTransform();
        readonly ScaleTransform settle = new ScaleTransform();        // the panel, into and out of full screen
        // Behind a full-screen folder. A little too large, so that the soft edges of the blur are cut off.
        readonly Image backdrop = new Image { Stretch = Stretch.Fill, Visibility = Visibility.Collapsed, IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1.07, 1.07) };
        bool switching;                                // between the small panel and full screen
        readonly Grid shade = new Grid();
        readonly Border panel = new Border();
        readonly Grid inside = new Grid();
        readonly DockPanel header = new DockPanel();
        readonly ScrollViewer scroll = new ScrollViewer();
        readonly Canvas content = new Canvas();       // the apps
        readonly Canvas overlay = new Canvas { IsHitTestVisible = false };
        readonly Rectangle band = new Rectangle { Visibility = Visibility.Collapsed };
        readonly TextBlock title = new TextBlock();
        readonly TextBox titleBox = new TextBox();
        readonly TextBlock count = new TextBlock();
        readonly TextBox search = new TextBox();
        readonly TextBlock empty = new TextBlock();
        Button viewButton, fullButton;
        DockPanel stack;                                // the strip, the header and the apps
        Rectangle strip;                                // the folder's colour along the top
        readonly List<Border> grips = new List<Border>();
        bool Full;                                      // over the whole screen; every opening starts small
        bool emptyPress;                                // a click that closes a full-screen folder

        readonly List<Cell> cells = new List<Cell>();  // all apps, in the folder's own order
        List<Cell> shown = new List<Cell>();           // the ones on screen, sorted and filtered
        readonly List<Cell> selected = new List<Cell>();
        Cell anchor;                                   // where a Shift+click range starts
        Cell current;                                  // where the arrow keys continue from
        int columns = 1;
        double cellW, cellH, left;                     // size of one app, and the space before the first

        bool renaming, closing, finished, gone, rendered, moved;
        bool busy;                                     // a Windows dialog or menu is open
        bool handBack;                                 // give the focus back to the desktop on closing
        Action pending;                                // what to do once the folder has faded out
        int loading;                                   // stops an older round of icon loading

        // Mouse state
        Drags mode;
        Cell pressed;
        Point pressedAt;                               // in window units; for the band, in the content
        List<Cell> group = new List<Cell>();           // other selected apps that move along
        List<Cell> before;                             // the order before the drag
        List<Cell> banded;                             // selected before the rectangle was started
        int dragCount;
        FrameworkElement picture;                      // the dragged picture inside the panel
        Window dragWindow;                             // and outside it
        TextBlock dragHint;
        readonly DispatcherTimer edgeTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(30) };
        System.Drawing.Point resizeFrom;
        Size resizeStart;
        bool resizeX, resizeY;

        // Smooth scrolling: the offset itself cannot be animated.
        static readonly DependencyProperty ScrollProperty = DependencyProperty.Register("Scroll", typeof(double), typeof(FolderView),
            new PropertyMetadata(0.0, (d, e) => ((FolderView)d).scroll.ScrollToVerticalOffset((double)e.NewValue)));
        double scrollTarget;
        bool scrolling;
        int scrolls;                                   // an old animation still reports that it is done

        // originPx: middle of the folder's icon, in screen pixels.
        public FolderView(Folder folder, Controller owner, System.Drawing.Point originPx)
        {
            this.folder = folder;
            this.owner = owner;
            Title = folder.name;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            AllowDrop = true;
            UseLayoutRounding = true;
            Native.HideFromAltTab(this);
            DesktopLayer.Pin(this, true);

            using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96.0;
            work = WorkArea(originPx);
            origin = new Point(originPx.X / scale, originPx.Y / scale);
            WindowStartupLocation = WindowStartupLocation.Manual;

            Build();
            Content = root;
            Fill();

            if (FadeMs > 0) root.Opacity = 0;   // until the first frame is drawn
            ContentRendered += delegate { root.Opacity = 1; rendered = true; FocusPanel(); AnimateOpen(); LoadIcons(); };
            Deactivated += delegate
            {
                if (busy || closing) return;
                if (!ButtonDown) { Leave(null, false); return; }
                buttonWas = true;
                draggedOver = dropped = false;
                dropTimer.Start();
            };
            dropTimer.Tick += delegate { FollowDrag(); };
            Closing += delegate
            {
                // Also when closed from outside, halfway through fading.
                gone = closing = true;
                loading++;
                if (mode != Drags.None) CancelMouse();
                Finish();
            };
            edgeTimer.Tick += delegate { EdgeScroll(); };
        }

        bool IsList { get { return Look.OneOf(Look.Views, folder.view ?? Theme.Look.view) == "list"; } }
        string Sorting { get { return Look.OneOf(Look.Sorts, folder.sort); } }
        double Margins { get { return Full ? 0 : Edge; } }
        static double SideOf(double width) { return Math.Round(width * 0.08); }
        bool CanReorder { get { return Sorting == "manual" && search.Text.Length == 0; } }

        // ---- Sizes and places --------------------------------------------------------

        // Size of the panel, without its shadow. saved: the size the user chose, 0 where not chosen.
        public static Size PanelSize(int n, bool list, double cellW, double cellH, Size work, Size saved)
        {
            double maxW = work.Width * 0.55, maxH = work.Height * 0.6, w, h;
            if (list) cellH = RowH;
            double least = MinWidthOf(list, cellW);
            if (saved.Width > 0) w = Math.Max(least, Math.Min(saved.Width, work.Width));
            else if (list) w = n > 10 && maxW >= 2 * ListColumn + ExtraW ? 2 * ListColumn + ExtraW : MinPanel;
            else
            {
                // All columns that fit, unless fewer give a shape nearer to 16:10 without scrolling.
                int min = Math.Max(MinColumns, (int)Math.Ceiling((MinPanel - ExtraW) / cellW));
                int max = Math.Max(min, (int)((maxW - ExtraW) / cellW));
                int best = max;
                double off = double.MaxValue;
                for (int c = min; c <= max; c++)
                {
                    double high = Math.Max(1, (n + c - 1) / c) * cellH + ExtraH;
                    if (high > maxH) continue;
                    double d = Math.Abs(Math.Log(Math.Max(MinPanel, c * cellW + ExtraW) / high / 1.6));
                    if (d < off) { off = d; best = c; }
                }
                w = Math.Max(MinPanel, best * cellW + ExtraW);
            }
            if (saved.Height > 0) h = Math.Max(cellH + ExtraH, Math.Min(saved.Height, work.Height));
            else
            {
                int c = ColumnsIn(w - ExtraW, list, cellW);
                h = Math.Min(Math.Max(1, (n + c - 1) / c) * cellH + ExtraH, maxH);
            }
            return new Size(Math.Ceiling(w), Math.Ceiling(h));
        }

        static double MinWidthOf(bool list, double cellW)
        {
            return list ? MinPanel : Math.Max(MinPanel, MinColumns * cellW + ExtraW);
        }

        static int ColumnsIn(double width, bool list, double cellW)
        {
            if (list) return width >= 2 * ListColumn ? 2 : 1;
            return Math.Max(1, (int)((width + 0.5) / cellW));
        }

        // Top left of the panel: beside the icon without covering it (right, left, below, above), or
        // in the middle. Always inside the work area.
        public static Point PanelPlace(Size size, Point icon, Rect iconBox, Rect work, bool center)
        {
            const double Gap = 8;
            double x, y;
            if (center)
            {
                x = work.Left + (work.Width - size.Width) / 2;
                y = work.Top + (work.Height - size.Height) / 2;
            }
            else
            {
                x = iconBox.Right + Gap;
                y = icon.Y - size.Height / 2;
                if (x + size.Width > work.Right)
                {
                    if (iconBox.Left - Gap - size.Width >= work.Left) x = iconBox.Left - Gap - size.Width;
                    else if (iconBox.Bottom + Gap + size.Height <= work.Bottom) { x = icon.X - size.Width / 2; y = iconBox.Bottom + Gap; }
                    else if (iconBox.Top - Gap - size.Height >= work.Top) { x = icon.X - size.Width / 2; y = iconBox.Top - Gap - size.Height; }
                }
            }
            return Inside(new Point(x, y), size, work);
        }

        static Point Inside(Point p, Size size, Rect work)
        {
            return new Point(Math.Round(Math.Max(work.Left, Math.Min(p.X, work.Right - size.Width))),
                Math.Round(Math.Max(work.Top, Math.Min(p.Y, work.Bottom - size.Height))));
        }

        Rect WorkArea(System.Drawing.Point px)
        {
            var area = Forms.Screen.FromPoint(px).WorkingArea;
            return new Rect(area.Left / scale, area.Top / scale, area.Width / scale, area.Height / scale);
        }

        Size PanelNow { get { return new Size(Width - 2 * Margins, Height - 2 * Margins); } }

        // Sizes and places the window for the apps it has now.
        void Arrange()
        {
            if (Full)
            {
                var all = Monitor();
                Left = all.Left / scale;
                Top = all.Top / scale;
                SetSize(new Size(all.Width / scale, all.Height / scale));
                return;
            }
            Size size = PanelSize(cells.Count, IsList, cellW, cellH, work.Size, new Size(Math.Max(0, folder.width), Math.Max(0, folder.height)));
            // The closed folder, around the middle of its picture.
            double icon = Theme.Look.tileSize, wide = Math.Max(92, icon + 20);
            Rect box = new Rect(origin.X - wide / 2, origin.Y - icon / 2 - 6, wide, icon + (Theme.Look.labels == true ? 47 : 12));
            // Where the user moved it, it stays.
            Point at = moved ? Inside(new Point(Left + Edge, Top + Edge), size, work)
                : PanelPlace(size, origin, box, work, Theme.Look.openAt == "center");
            Left = at.X - Edge;
            Top = at.Y - Edge;
            SetSize(size);
        }

        void SetSize(Size size)
        {
            Width = size.Width + 2 * Margins;
            Height = size.Height + 2 * Margins;
            double side = Full ? SideOf(size.Width) : 0;
            stack.Margin = new Thickness(side, Full ? Math.Round(size.Height * 0.05) : 0, side, Full ? Math.Round(size.Height * 0.04) : 0);
            content.Width = size.Width - ExtraW - 2 * side;
            title.MaxWidth = Math.Max(60, size.Width - 2 * side - 380);
            Layout(false);
        }

        // Takes the keyboard away from the text boxes. Focusing the window would give it back to the last one.
        void FocusPanel() { root.Focus(); }

        // ---- Building ----------------------------------------------------------------

        void Build()
        {
            // The shadow has its own element, behind the panel and cut away under it, so that the
            // panel stays as see-through as chosen and scrolling does not redraw the shadow.
            shade.Children.Add(new Border
            {
                Margin = new Thickness(Edge),
                CornerRadius = new CornerRadius(Theme.Look.corner),
                Background = Theme.Solid,
                Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = 0.35 }
            });
            shade.SizeChanged += delegate
            {
                Rect all = new Rect(shade.RenderSize);
                Rect hole = new Rect(Edge, Edge, Math.Max(0, all.Width - 2 * Edge), Math.Max(0, all.Height - 2 * Edge));
                double r = Theme.Look.corner;
                shade.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(hole, r, r));
            };

            panel.BorderBrush = Theme.Line;
            panel.Child = inside;
            inside.SizeChanged += delegate
            {
                double inner = Full ? 0 : Math.Max(0, Theme.Look.corner - 1);
                inside.Clip = new RectangleGeometry(new Rect(inside.RenderSize), inner, inner);
            };

            stack = new DockPanel();
            strip = new Rectangle { Height = StripH, Fill = Theme.Accent(folder) };
            DockPanel.SetDock(strip, Dock.Top);
            stack.Children.Add(strip);
            BuildHeader();
            DockPanel.SetDock(header, Dock.Top);
            stack.Children.Add(header);

            scroll.Margin = new Thickness(Pad + Gutter / 2, 0, Pad - Gutter / 2, Pad);
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.Focusable = false;
            scroll.Resources.Add(typeof(ScrollBar), ScrollStyle());
            content.Background = Theme.Hit;
            content.HorizontalAlignment = HorizontalAlignment.Left;
            content.VerticalAlignment = VerticalAlignment.Top;
            band.Fill = Theme.Selected(folder);
            band.Stroke = Theme.SelectedLine(folder);
            Panel.SetZIndex(band, 1);
            scroll.Content = content;
            // Empty space: start a selection rectangle.
            scroll.MouseLeftButtonDown += (s, e) => StartBand(e);
            empty.Foreground = Theme.Faint;
            empty.IsHitTestVisible = false;
            empty.TextWrapping = TextWrapping.Wrap;
            empty.TextAlignment = TextAlignment.Center;
            empty.Margin = new Thickness(20, 0, 20, 8);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            Grid body = new Grid();
            body.Children.Add(scroll);
            body.Children.Add(empty);
            stack.Children.Add(body);

            inside.Children.Add(stack);
            inside.Children.Add(overlay);

            panel.RenderTransform = settle;
            panel.RenderTransformOrigin = new Point(0.5, 0.5);
            root.ClipToBounds = true;
            root.Children.Add(backdrop);
            root.Children.Add(shade);
            root.Children.Add(panel);
            AddGrip(true, false, Cursors.SizeWE);
            AddGrip(false, true, Cursors.SizeNS);
            AddGrip(true, true, Cursors.SizeNWSE);
            var moves = new TransformGroup();
            moves.Children.Add(zoom);
            moves.Children.Add(slide);
            root.RenderTransform = moves;
            root.Focusable = true;
            root.FocusVisualStyle = null;
            Dress();
        }

        // The looks that differ between the small panel and the full screen.
        void Dress()
        {
            shade.Visibility = strip.Visibility = Full ? Visibility.Hidden : Visibility.Visible;
            foreach (Border grip in grips) grip.Visibility = Full ? Visibility.Collapsed : Visibility.Visible;
            panel.Margin = new Thickness(Margins);
            // Full screen: only a light tint over the blurred picture.
            panel.Background = Full ? Theme.Frozen(Theme.Alpha(((SolidColorBrush)Theme.Solid).Color, 140)) : Theme.Panel;
            panel.BorderThickness = new Thickness(Full ? 0 : 1);
            panel.CornerRadius = new CornerRadius(Full ? 0 : Theme.Look.corner);
            ((TextBlock)fullButton.Content).Text = Full ? "\uE73F" : "\uE740";
            fullButton.ToolTip = Full ? "Leave full screen (F11)" : "Full screen (F11)";
        }

        // Full screen: the old picture fades out, then a blurred picture of the screen fades in
        // while the apps settle into place. Back again the same way round.
        void SwitchFull()
        {
            if (closing || switching || mode != Drags.None) return;
            switching = true;
            StopScrolling();
            EndRename(true);
            root.IsHitTestVisible = false;
            if (Full)
            {
                Scale(1, 1.08, 160);
                Fade(0, 160);
            }
            else Fade(0, 90);
            // A moment longer than the fade, so that it is off the screen before the picture is taken.
            After(FadeMs == 0 ? 60 : Full ? 180 : 100, () =>
            {
                Full = !Full;
                moved = false;   // back beside its icon
                backdrop.Source = Full ? Snapshot() : null;
                backdrop.Visibility = Full ? Visibility.Visible : Visibility.Collapsed;
                Dress();
                zoom.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                zoom.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                zoom.ScaleX = zoom.ScaleY = 1;
                DesktopLayer.Raise(this, Full);
                Arrange();
                LoadIcons();
                // Once the window has its new size.
                After(20, () =>
                {
                    switching = false;
                    root.IsHitTestVisible = true;
                    if (Full)
                    {
                        Scale(1.12, 1, 380);
                        Fade(1, 260);
                    }
                    else if (FadeMs == 0) Fade(1, 0);
                    else Appear(new Point(Width / 2, Height / 2), 0.85, 0.85, 0, 0);
                });
            });
        }

        // The panel alone, around its middle: the blurred background stays where it is.
        void Scale(double from, double to, int ms)
        {
            if (FadeMs == 0) return;
            var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } };
            settle.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            settle.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        void Fade(double to, int ms)
        {
            root.BeginAnimation(OpacityProperty, Ease(to, FadeMs == 0 ? 0 : ms));
        }

        void After(int ms, Action what)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += delegate { timer.Stop(); if (!closing) what(); };
            timer.Start();
        }

        // The monitor the folder is on, the taskbar included.
        System.Drawing.Rectangle Monitor()
        {
            return Forms.Screen.FromPoint(new System.Drawing.Point((int)((work.Left + work.Width / 2) * scale), (int)((work.Top + work.Height / 2) * scale))).Bounds;
        }

        // What is on the monitor now, small and blurred. Stretched over it, it looks blurred all over.
        ImageSource Snapshot()
        {
            var all = Monitor();
            int w = Math.Max(1, all.Width / 8), h = Math.Max(1, all.Height / 8);
            try
            {
                using (var screen = new System.Drawing.Bitmap(all.Width, all.Height))
                using (var small = new System.Drawing.Bitmap(w, h))
                {
                    using (var g = System.Drawing.Graphics.FromImage(screen)) g.CopyFromScreen(all.Location, System.Drawing.Point.Empty, all.Size);
                    using (var g = System.Drawing.Graphics.FromImage(small))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                        g.DrawImage(screen, 0, 0, w, h);
                    }
                    IntPtr bitmap = small.GetHbitmap();
                    try
                    {
                        var image = new Image
                        {
                            Source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions()),
                            Effect = new BlurEffect { Radius = 7 }
                        };
                        image.Measure(new Size(w, h));
                        image.Arrange(new Rect(0, 0, w, h));
                        var blurred = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                        blurred.Render(image);
                        blurred.Freeze();
                        return blurred;
                    }
                    finally { DeleteObject(bitmap); }
                }
            }
            catch (System.ComponentModel.Win32Exception) { return null; }   // the screen is locked: the tint alone
        }

        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr thing);

        void BuildHeader()
        {
            header.Height = HeaderH;
            header.Background = Theme.Hit;
            header.Margin = new Thickness(12, 0, 8, 0);
            // Its empty space moves the panel.
            header.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                EndRename(true);
                FocusPanel();
                if (Full || closing || e.LeftButton != MouseButtonState.Pressed) return;
                double x = Left, y = Top;
                DragMove();
                if (Left == x && Top == y) return;
                moved = true;
                work = WorkArea(new System.Drawing.Point((int)((Left + Width / 2) * scale), (int)((Top + Height / 2) * scale)));
                Point at = Inside(new Point(Left + Edge, Top + Edge), PanelNow, work);
                Left = at.X - Edge;
                Top = at.Y - Edge;
            };

            Button more = Flat("\uE712", "More", "more", null);
            more.Click += delegate { Open(FolderMenu(), more); };
            Button add = Flat("\uE710", "Add files", "add", AddFiles);
            Button sort = Flat("\uE8CB", "Sort", "sort", null);
            sort.Click += delegate { Open(SortMenu(), sort); };
            viewButton = Flat("", "", "view", SwitchView);
            fullButton = Flat("", "", "full", SwitchFull);

            search.Background = Brushes.Transparent;
            search.BorderThickness = new Thickness(0);
            search.Foreground = Theme.Text;
            search.CaretBrush = Theme.Text;
            search.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(search, "search");
            TextBlock glass = Glyph("\uE721", 12, Theme.Faint);
            glass.Margin = new Thickness(7, 0, 2, 0);
            TextBlock prompt = new TextBlock { Text = "Search", Foreground = Theme.Faint, IsHitTestVisible = false, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            search.TextChanged += delegate
            {
                prompt.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (mode != Drags.None) CancelMouse();
                StopScrolling();
                scroll.ScrollToTop();
                Layout(false);
                LoadIcons();
            };
            DockPanel field = new DockPanel();
            field.Children.Add(glass);
            Grid typed = new Grid();
            typed.Children.Add(prompt);
            typed.Children.Add(search);
            field.Children.Add(typed);
            Border box = new Border { Width = 120, Height = 28, CornerRadius = new CornerRadius(6), Background = Theme.Raised, Margin = new Thickness(8, 0, 4, 0), Child = field };
            box.MouseLeftButtonDown += (s, e) => { e.Handled = true; EndRename(true); search.Focus(); };

            foreach (FrameworkElement e in new FrameworkElement[] { more, fullButton, add, sort, viewButton, box })
            {
                DockPanel.SetDock(e, Dock.Right);
                header.Children.Add(e);
            }

            // The Windows folder glyph does not look like one at this size.
            var mark = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0,2 Q0,0.5 1.5,0.5 H5.5 L7.5,2.5 H14.5 Q16,2.5 16,4 V11.5 Q16,13 14.5,13 H1.5 Q0,13 0,11.5 Z"),
                Fill = Theme.Accent(folder),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(1, 1, 9, 0)
            };
            header.Children.Add(mark);

            title.FontSize = 15.5;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = Theme.Text;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.VerticalAlignment = VerticalAlignment.Center;
            title.Cursor = Cursors.IBeam;
            title.ToolTip = "Click to rename";
            title.ContextMenu = FolderMenu();
            title.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginRename(); };
            titleBox.FontSize = 15;
            titleBox.FontWeight = FontWeights.SemiBold;
            titleBox.Foreground = Theme.Text;
            titleBox.CaretBrush = Theme.Text;
            titleBox.Background = Theme.Raised;
            titleBox.BorderThickness = new Thickness(0);
            titleBox.MaxLength = 60;
            titleBox.Width = 140;
            titleBox.VerticalAlignment = VerticalAlignment.Center;
            titleBox.Visibility = Visibility.Collapsed;
            titleBox.LostKeyboardFocus += delegate { EndRename(true); };
            count.Foreground = Theme.Faint;
            count.FontSize = 12;
            count.Margin = new Thickness(8, 1, 0, 0);
            count.VerticalAlignment = VerticalAlignment.Center;
            count.IsHitTestVisible = false;
            StackPanel names = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            names.Children.Add(title);
            names.Children.Add(titleBox);
            names.Children.Add(count);
            header.Children.Add(names);
        }

        static TextBlock Glyph(string text, double size, Brush colour)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = size,
                Foreground = colour,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        static string Hex(Brush b) { return ((SolidColorBrush)b).Color.ToString(); }

        const string Xmlns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

        Button Flat(string glyph, string tip, string id, Action action)
        {
            var template = (ControlTemplate)XamlReader.Parse(
                "<ControlTemplate " + Xmlns + " TargetType='Button'>" +
                "<Border x:Name='b' CornerRadius='6' Background='Transparent'><ContentPresenter/></Border>" +
                "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'>" +
                "<Setter TargetName='b' Property='Background' Value='" + Hex(Theme.Hover) + "'/>" +
                "</Trigger></ControlTemplate.Triggers></ControlTemplate>");
            Button b = new Button
            {
                Template = template,
                Width = 29,
                Height = 29,
                Focusable = false,
                ToolTip = tip,
                VerticalAlignment = VerticalAlignment.Center,
                Content = Glyph(glyph, 14, Theme.Text)
            };
            AutomationProperties.SetAutomationId(b, id);
            // A button ends a rename first.
            b.PreviewMouseLeftButtonDown += delegate { EndRename(true); FocusPanel(); };
            if (action != null) b.Click += delegate { action(); };
            return b;
        }

        static Style ScrollStyle()
        {
            string page = "<RepeatButton Focusable='False' Opacity='0' Command='ScrollBar.";
            return (Style)XamlReader.Parse(
                "<Style " + Xmlns + " TargetType='ScrollBar'>" +
                "<Setter Property='Width' Value='10'/><Setter Property='MinWidth' Value='10'/>" +
                "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>" +
                "<Grid Background='Transparent'><Track x:Name='PART_Track' IsDirectionReversed='True'>" +
                "<Track.DecreaseRepeatButton>" + page + "PageUpCommand'/></Track.DecreaseRepeatButton>" +
                "<Track.IncreaseRepeatButton>" + page + "PageDownCommand'/></Track.IncreaseRepeatButton>" +
                "<Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>" +
                "<Border x:Name='t' CornerRadius='2' Margin='3,0' Background='" + Hex(Theme.Faint) + "' Opacity='0.4'/>" +
                "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='t' Property='Opacity' Value='0.8'/></Trigger></ControlTemplate.Triggers>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "</Track></Grid></ControlTemplate></Setter.Value></Setter></Style>");
        }

        // The right edge, the bottom edge and the corner resize the panel.
        void AddGrip(bool x, bool y, Cursor cursor)
        {
            Border grip = new Border
            {
                Background = Theme.Hit,
                Cursor = cursor,
                HorizontalAlignment = x ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
                VerticalAlignment = y ? VerticalAlignment.Bottom : VerticalAlignment.Stretch,
                Margin = new Thickness(x ? 0 : Edge, y ? 0 : Edge, x ? Edge - 4 : Edge, y ? Edge - 4 : Edge)
            };
            if (x) grip.Width = x && y ? 14 : 8;
            if (y) grip.Height = x && y ? 14 : 8;
            grip.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                EndRename(true);
                FocusPanel();
                if (closing) return;
                resizeX = x;
                resizeY = y;
                resizeFrom = Forms.Cursor.Position;
                resizeStart = PanelNow;
                mode = Drags.Resize;
                CaptureMouse();
            };
            grips.Add(grip);
            root.Children.Add(grip);
        }

        void Resize()
        {
            var now = Forms.Cursor.Position;
            Size size = resizeStart;
            double minW = MinWidthOf(IsList, cellW), minH = (IsList ? RowH : cellH) + ExtraH;
            if (resizeX) size.Width = Math.Round(Math.Max(minW, Math.Min(work.Right - Left - Edge, size.Width + (now.X - resizeFrom.X) / scale)));
            if (resizeY) size.Height = Math.Round(Math.Max(minH, Math.Min(work.Bottom - Top - Edge, size.Height + (now.Y - resizeFrom.Y) / scale)));
            SetSize(size);
        }

        // ---- Menus ---------------------------------------------------------------------

        static void Open(ContextMenu menu, UIElement under)
        {
            menu.PlacementTarget = under;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        ContextMenu FolderMenu()
        {
            ContextMenu menu = new ContextMenu();
            menu.Items.Add(Ui.Item("Customize...", Customize));
            menu.Items.Add(Ui.Item("Rename", () => Later(BeginRename)));
            menu.Items.Add(Ui.Item("Add files", AddFiles));
            menu.Items.Add(Ui.Item("Reset size", () =>
            {
                folder.width = folder.height = 0;
                owner.SaveSoon();
                moved = false;
                Arrange();
            }));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Item("New folder", () => CloseThen(() => owner.NewFolder())));
            menu.Items.Add(Ui.Item("Remove folder (its icons return to the desktop)", () => CloseThen(() => owner.RemoveFolder(folder))));
            return menu;
        }

        ContextMenu SortMenu()
        {
            ContextMenu menu = new ContextMenu();
            string[] names = { "My order", "Name", "Type" };
            for (int i = 0; i < names.Length; i++)
            {
                string value = Look.Sorts[i];
                MenuItem item = Ui.Item(names[i], () =>
                {
                    folder.sort = value;
                    owner.SaveSoon();
                    Layout(false);
                    LoadIcons();
                });
                item.IsChecked = Sorting == value;
                menu.Items.Add(item);
            }
            return menu;
        }

        void Customize() { Later(() => owner.OpenSettings(folder)); }

        void SwitchView()
        {
            folder.view = IsList ? "grid" : "list";
            owner.ApplyLook();
            Fill();
        }

        // ---- The apps ------------------------------------------------------------------

        // Makes the apps anew from the folder.
        void Fill()
        {
            title.Text = folder.name;
            bool list = IsList;
            int icon = Theme.Look.iconSize;
            cellW = list ? ListColumn : icon + 52;
            cellH = list ? RowH : icon + 50;
            ((TextBlock)viewButton.Content).Text = list ? "\uF0E2" : "\uE8FD";
            viewButton.ToolTip = list ? "Show as a grid" : "Show as a list";
            selected.Clear();
            anchor = current = null;
            content.Children.Clear();
            content.Children.Add(band);
            cells.Clear();
            foreach (string app in folder.apps)
            {
                Cell c = new Cell(app, folder, list, icon);
                Attach(c);
                cells.Add(c);
                content.Children.Add(c);
            }
            Arrange();
            LoadIcons();
        }

        // After files were added, moved or renamed behind our back.
        public void Sync()
        {
            if (!closing && mode == Drags.None && !cells.Select(c => c.App).SequenceEqual(folder.apps)) Fill();
        }

        // The icon and name of a file on the network came in.
        public void IconLoaded(string path)
        {
            foreach (Cell c in cells.Where(c => c.App == path && !c.IsRenaming)) c.SetApp(path);
            LoadIcons();
        }

        // Icons are slow the first time, so they come after the window, a few at a time.
        void LoadIcons()
        {
            if (!rendered || gone) return;
            int round = ++loading, at = 0;
            double top = scroll.VerticalOffset, bottom = top + PanelNow.Height;
            var waiting = cells.Where(c => !c.HasIcon)
                .OrderBy(c =>
                {
                    int i = shown.IndexOf(c);
                    if (i < 0) return 2;
                    double y = i / columns * cellH;
                    return y + cellH > top && y < bottom ? 0 : 1;
                }).ToList();
            Action next = null;
            next = () =>
            {
                if (round != loading) return;
                for (int n = 0; n < 6 && at < waiting.Count; n++) waiting[at++].LoadIcon(scale);
                if (at < waiting.Count) Later(next);
            };
            Later(next);
        }

        void Attach(Cell c)
        {
            c.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                EndRename(true);
                if (c.IsRenaming || closing) return;
                FocusPanel();   // ends the renaming of another file
                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                if (e.ClickCount == 2 && !ctrl && !shift) { Launch(new List<Cell> { c }); return; }
                current = c;
                if (shift && anchor != null && shown.Contains(anchor))
                {
                    int a = shown.IndexOf(anchor), b = shown.IndexOf(c);
                    if (!ctrl) SelectOnly(null);
                    foreach (Cell x in shown.GetRange(Math.Min(a, b), Math.Abs(a - b) + 1)) Mark(x, true);
                    return;
                }
                anchor = c;
                if (ctrl) Mark(c, !selected.Contains(c));
                else if (!selected.Contains(c)) SelectOnly(c);
                pressed = c;
                pressedAt = e.GetPosition(this);
                mode = Drags.Press;
                CaptureMouse();
            };
            Action pick = () =>
            {
                if (!selected.Contains(c)) SelectOnly(c);
                anchor = current = c;
            };
            c.MouseRightButtonDown += (s, e) => pick();
            c.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                pick();     // the press is not seen if it closed the menu of another file
                if (!c.IsRenaming && mode == Drags.None) Later(() => ShowMenu(c));
            };
            c.Renamed += name =>
            {
                string now = owner.RenameFile(c.App, name);
                if (now == null) return;
                c.SetApp(now);
                c.LoadIcon(scale);
                Later(() => { if (!closing && mode == Drags.None) Layout(true); });
            };
        }

        void AddFiles()
        {
            if (closing) return;
            busy = true;
            bool added;
            try { added = owner.Pick(folder, this); }
            finally { busy = false; }
            if (closing) return;
            Activate();
            if (!added) return;
            Added();
        }

        void Added()
        {
            search.Text = "";
            Fill();
            if (Sorting == "manual") Later(scroll.ScrollToBottom);
        }

        void ShowMenu(Cell c)
        {
            if (closing || !cells.Contains(c)) return;
            List<Cell> chosen = Chosen();
            if (chosen.Count == 0) return;
            bool desktop = chosen.All(x => DesktopFiles.OnDesktop(x.App));
            var menu = new ShellMenu();
            menu.Add("\uE7F4", desktop ? "Move back to the desktop" : "Remove from folder", () => TakeOut(chosen, null));
            if (chosen.Count == 1)
                menu.Add("\uE838", "Show in Explorer", () => CloseThen(() => Process.Start("explorer.exe", "/select,\"" + c.App + "\"")));
            menu.Add("\uE771", "Customize folder", Customize);
            menu.Instead["delete"] = DeleteFiles;
            menu.Instead["rename"] = () => Later(RenameChosen);
            if (chosen.Count > 1) menu.Without.Add("rename");
            // Files elsewhere, such as Windows programs, can only be taken out of the folder.
            if (!desktop) menu.Without.UnionWith(new[] { "delete", "rename", "cut" });
            else if (chosen.Any(x => IsShared(x.App))) menu.DeleteText = SharedDelete;

            var cursor = Forms.Cursor.Position;
            bool shownByWindows;
            busy = true;
            try
            {
                shownByWindows = menu.Show(HwndSource.FromHwnd(new WindowInteropHelper(this).Handle), chosen.Select(x => x.App).ToList(),
                    cursor.X, cursor.Y, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            }
            finally { busy = false; }
            if (closing) return;
            if (!shownByWindows)
            {
                // Missing files, network paths, or files from different places: a simple menu of our own.
                ContextMenu simple = MenuFor(c);
                simple.PlacementTarget = c;
                simple.IsOpen = true;
                return;
            }
            if (!DesktopLayer.Focused) { Leave(null, false); return; }   // the command opened something
            Later(() => { owner.FollowFiles(); Sync(); });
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
            menu.Items.Add(Ui.Item("Customize folder", Customize));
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
        List<Cell> Chosen() { return shown.Where(c => selected.Contains(c)).ToList(); }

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
            if (chosen.Count == 0 || closing) return;
            if (!chosen.All(c => DesktopFiles.OnDesktop(c.App)))
                owner.Tell("Only files from the desktop can be deleted here. Others can be removed from the folder.");
            busy = true;   // Windows may ask something, which takes the focus away
            List<string> deleted;
            try { deleted = owner.Delete(folder, chosen.Select(c => c.App).ToList(), new WindowInteropHelper(this).Handle); }
            finally { busy = false; }
            Activate();
            foreach (Cell c in chosen.Where(c => deleted.Contains(c.App))) Forget(c);
            if (cells.Count == 0) CloseThen(() => owner.RemoveFolder(folder));
            else if (deleted.Count > 0) Arrange();
        }

        void Forget(Cell c)
        {
            Mark(c, false);
            if (anchor == c) anchor = null;
            if (current == c) current = null;
            cells.Remove(c);
            shown.Remove(c);
            content.Children.Remove(c);
        }

        void TakeOut(List<Cell> chosen, System.Drawing.Point? dropPx)
        {
            List<string> apps = chosen.Select(c => c.App).ToList();
            foreach (Cell c in chosen) Forget(c);
            bool last = cells.Count == 0;
            // A folder goes away when its last app leaves.
            Action take = () => { owner.RemoveApps(folder, apps, dropPx); if (last) owner.RemoveFolder(folder); };
            if (closing) { Later(take); return; }
            // Show the desktop again after something was dropped on it.
            if (last || dropPx != null) { Layout(true); CloseThen(take); }
            else { Arrange(); Later(take); }
        }

        // Redrawing the folder's icon takes a moment; let the animation start first.
        void Later(Action a) { Dispatcher.BeginInvoke(a, DispatcherPriority.Background); }

        void BeginRename()
        {
            if (renaming || closing) return;
            renaming = true;
            titleBox.Text = folder.name;
            title.Visibility = count.Visibility = Visibility.Collapsed;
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
            title.Visibility = count.Visibility = Visibility.Visible;
            if (!keep || name.Length == 0 || name == folder.name) return;
            title.Text = Title = name;
            Later(() => owner.Rename(folder, name));
        }

        // ---- Layout ------------------------------------------------------------------------

        // Sorts and filters the apps and puts them in their places.
        void Layout(bool animate)
        {
            string text = search.Text, sorting = Sorting;
            IEnumerable<Cell> order = cells;
            if (sorting == "name") order = cells.OrderBy(c => c.Caption, StringComparer.CurrentCultureIgnoreCase);
            else if (sorting == "type")
                order = cells.OrderBy(c => c.Kind, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Caption, StringComparer.CurrentCultureIgnoreCase);
            shown = order.Where(c => text.Length == 0 || c.Caption.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            // Nothing that cannot be seen stays selected.
            foreach (Cell c in selected.Where(c => !shown.Contains(c) && !group.Contains(c)).ToList()) Mark(c, false);
            if (!shown.Contains(anchor)) anchor = null;
            if (!shown.Contains(current)) current = null;

            bool list = IsList;
            double width = Math.Max(1, content.Width);
            columns = ColumnsIn(width, list, cellW);
            // Full screen has room for more columns of a list, and a few apps belong in the middle.
            if (Full) columns = list ? Math.Max(1, (int)(width / (ListColumn + 40))) : Math.Max(1, Math.Min(columns, shown.Count));
            double w = list ? Math.Floor(width / columns) : cellW;
            left = list ? 0 : Math.Max(0, Math.Floor((width - columns * cellW) / 2));
            foreach (Cell c in cells) c.Visibility = shown.Contains(c) ? Visibility.Visible : Visibility.Hidden;
            for (int i = 0; i < shown.Count; i++)
            {
                Cell c = shown[i];
                c.Width = w;
                c.Height = cellH;
                Move(c, left + i % columns * w, i / columns * cellH, animate);
            }
            content.Height = (shown.Count + columns - 1) / columns * cellH;
            empty.Text = text.Trim().Length > 0 ? "Not in this folder. Press Enter to search everywhere."
                : cells.Count == 0 ? "No apps yet. Press + or drop files here." : "Nothing found";
            empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            int all = cells.Count + (mode == Drags.Drag && CanReorder ? group.Count : 0);
            count.Text = text.Length > 0 ? shown.Count + " of " + all : all == 1 ? "1 item" : all + " items";
        }

        // Where an app belongs, also while it is still on its way there.
        Rect PlaceOf(int i)
        {
            double w = shown[i].Width;
            return new Rect(left + i % columns * w, i / columns * cellH, w, cellH);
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
            e.BeginAnimation(Canvas.LeftProperty, Ease(x, 180));
            e.BeginAnimation(Canvas.TopProperty, Ease(y, 180));
        }

        static DoubleAnimation Ease(double to, int ms)
        {
            return new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        }

        // ---- Scrolling ---------------------------------------------------------------------

        void StopScrolling()
        {
            if (!scrolling) return;
            scrolling = false;
            scrolls++;
            double at = scroll.VerticalOffset;
            BeginAnimation(ScrollProperty, null);
            scroll.ScrollToVerticalOffset(at);
        }

        void ScrollBy(double by)
        {
            double from = scroll.VerticalOffset;
            double to = Math.Max(0, Math.Min(scroll.ScrollableHeight, (scrolling ? scrollTarget : from) + by));
            if (!motion) { scroll.ScrollToVerticalOffset(to); return; }
            scrollTarget = to;
            scrolling = true;
            var a = Ease(to, 140);
            a.From = from;
            int number = ++scrolls;
            a.Completed += delegate
            {
                if (number != scrolls) return;
                scrolling = false;
                SetValue(ScrollProperty, to);
                BeginAnimation(ScrollProperty, null);
            };
            BeginAnimation(ScrollProperty, a);
        }

        void ScrollTo(Cell c)
        {
            int i = shown.IndexOf(c);
            if (i < 0) return;
            StopScrolling();
            Rect r = PlaceOf(i);
            if (r.Top < scroll.VerticalOffset) scroll.ScrollToVerticalOffset(r.Top);
            else if (r.Bottom > scroll.VerticalOffset + scroll.ViewportHeight) scroll.ScrollToVerticalOffset(r.Bottom - scroll.ViewportHeight);
        }

        // Scrolls while something is dragged near the top or bottom edge.
        void EdgeScroll()
        {
            if (mode != Drags.Drag && mode != Drags.Band) return;
            Point p = Mouse.GetPosition(this);
            if (mode == Drags.Drag && !InPanel(p)) return;
            double y = TranslatePoint(p, scroll).Y;
            int way = y < 24 ? -1 : y > scroll.ActualHeight - 24 ? 1 : 0;
            if (way == 0 || way < 0 && scroll.VerticalOffset <= 0 || way > 0 && scroll.VerticalOffset >= scroll.ScrollableHeight) return;
            StopScrolling();
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + way * 12);
            scroll.UpdateLayout();
            if (mode == Drags.Drag) PlaceDragged(p);
            else StretchBand(p);
        }

        // ---- Opening and closing ---------------------------------------------------------

        int FadeMs { get { return motion ? Theme.Look.fadeMs : 0; } }

        int ZoomMs { get { return FadeMs * 3 / 2; } }

        // The point of the window nearest to the folder's icon. Never outside the window, which
        // would cut the panel off while it grows.
        Point IconSide()
        {
            return new Point(Math.Max(0, Math.Min(Width, origin.X - Left)), Math.Max(0, Math.Min(Height, origin.Y - Top)));
        }

        // Fades in while growing and moving from the given shape into its own.
        void Appear(Point centre, double scaleX, double scaleY, double dx, double dy)
        {
            if (closing || FadeMs == 0) return;
            zoom.CenterX = centre.X;
            zoom.CenterY = centre.Y;
            Run(zoom, ScaleTransform.ScaleXProperty, scaleX, 1);
            Run(zoom, ScaleTransform.ScaleYProperty, scaleY, 1);
            Run(slide, TranslateTransform.XProperty, dx, 0);
            Run(slide, TranslateTransform.YProperty, dy, 0);
            var fade = Ease(1, FadeMs);
            fade.From = 0;
            root.BeginAnimation(OpacityProperty, fade);
        }

        void Run(Animatable what, DependencyProperty property, double from, double to)
        {
            var a = Ease(to, ZoomMs);
            a.From = from;
            what.BeginAnimation(property, a);
        }

        // Out of the folder's icon.
        void AnimateOpen() { Appear(IconSide(), 0.4, 0.4, 0, 0); }

        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        public void Dismiss() { CloseThen(null); }

        void CloseThen(Action next) { Leave(next, true); }

        // Fades out, does what is left to do and closes. back: hand the focus to the desktop.
        void Leave(Action next, bool back)
        {
            if (closing) return;
            EndRename(true);
            if (mode != Drags.None) CancelMouse();
            if (closing) return;
            closing = true;
            pending = next;
            handBack = back;
            loading++;
            root.IsHitTestVisible = false;
            if (FadeMs == 0 || !rendered) { Finish(); return; }
            // Back the way it came. In full screen only the panel moves, or the background would show its edges.
            if (Full) Scale(1, 1.06, FadeMs * 3);
            else
            {
                Point centre = IconSide();
                zoom.CenterX = centre.X;
                zoom.CenterY = centre.Y;
                zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Ease(0.7, FadeMs));
                zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Ease(0.7, FadeMs));
            }
            var fade = Ease(0, FadeMs);
            fade.Completed += delegate { Finish(); };
            root.BeginAnimation(OpacityProperty, fade);
        }

        void Finish()
        {
            if (finished) return;
            finished = true;
            Action next = pending;
            pending = null;
            if (handBack) AllowSetForegroundWindow(-1);   // lets a launched app come to the front
            try { if (next != null) next(); }
            finally
            {
                if (handBack) DesktopLayer.ReturnFocus();
                if (!gone) Close();   // also if that failed, or an unseen window would stay
            }
        }

        void Launch(List<Cell> chosen)
        {
            if (chosen.Count > 0) CloseThen(() => { foreach (Cell c in chosen) owner.Launch(c.App); });
        }

        // ---- Mouse and keyboard ------------------------------------------------------------

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            bool close = Full && Idle;
            EndRename(true);
            FocusPanel();   // ends the renaming of a file
            // Around the apps of a full-screen folder is "outside" it.
            if (close) Dismiss();
            else if (Full) SelectOnly(null);
        }

        // Nothing is going on that a click on empty space would first end.
        bool Idle { get { return !renaming && selected.Count == 0 && search.Text.Length == 0 && !cells.Any(c => c.IsRenaming); } }

        void StartBand(MouseButtonEventArgs e)
        {
            // Not on the scroll bar.
            if (closing || mode != Drags.None || e.GetPosition(scroll).X > content.Width) return;
            e.Handled = true;
            emptyPress = Full && Idle;
            EndRename(true);
            FocusPanel();
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) SelectOnly(null);
            banded = selected.ToList();
            pressedAt = e.GetPosition(content);
            mode = Drags.Band;
            CaptureMouse();
            edgeTimer.Start();
        }

        void StretchBand(Point p)
        {
            Point q = TranslatePoint(p, content);
            q.X = Math.Max(0, Math.Min(content.Width, q.X));
            q.Y = Math.Max(0, Math.Min(Math.Max(content.ActualHeight, scroll.ViewportHeight), q.Y));
            Rect r = new Rect(pressedAt, q);
            if (band.Visibility != Visibility.Visible && r.Width < 4 && r.Height < 4) return;
            band.Visibility = Visibility.Visible;
            Canvas.SetLeft(band, r.X);
            Canvas.SetTop(band, r.Y);
            band.Width = r.Width;
            band.Height = r.Height;
            for (int i = 0; i < shown.Count; i++)
            {
                Rect at = PlaceOf(i);
                at.Inflate(-4, -4);
                Mark(shown[i], banded.Contains(shown[i]) || r.IntersectsWith(at));
                if (selected.Contains(shown[i])) current = anchor = shown[i];
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point p = e.GetPosition(this);
            if (mode == Drags.Press && (p - pressedAt).Length > 6) BeginDrag(p);
            else if (mode == Drags.Drag) PlaceDragged(p);
            else if (mode == Drags.Band) StretchBand(p);
            else if (mode == Drags.Resize) Resize();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            Drags was = mode;
            Cell clicked = pressed;
            bool away = was == Drags.Band && emptyPress && band.Visibility != Visibility.Visible;
            if (was == Drags.Drag) { Release(e.GetPosition(this)); return; }
            mode = Drags.None;
            pressed = null;
            band.Visibility = Visibility.Collapsed;
            edgeTimer.Stop();
            ReleaseMouseCapture();
            if (away) Dismiss();
            else if (was == Drags.Press && clicked != null)
            {
                // A plain click on one of several selected apps leaves only that one selected.
                if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == 0) SelectOnly(clicked);
            }
            else if (was == Drags.Resize)
            {
                Size size = PanelNow;
                if (size == resizeStart) return;
                if (resizeX) folder.width = size.Width;
                if (resizeY) folder.height = size.Height;
                owner.SaveSoon();
            }
        }

        // Something took the mouse away: undo what it was doing.
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (e.OriginalSource == this && mode != Drags.None) CancelMouse();
        }

        void CancelMouse()
        {
            Drags was = mode;
            Cell held = pressed;
            mode = Drags.None;
            pressed = null;
            edgeTimer.Stop();
            band.Visibility = Visibility.Collapsed;
            if (was == Drags.Drag)
            {
                EndDrag(held, false);
                Layout(true);
            }
            else if (was == Drags.Resize) SetSize(resizeStart);
            ReleaseMouseCapture();
        }

        // Read from Windows directly: WPF drops the wheel until the mouse has moved over a new window.
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook((IntPtr h, int message, IntPtr wp, IntPtr lp, ref bool handled) =>
            {
                if (message != 0x20A /* WM_MOUSEWHEEL */) return IntPtr.Zero;
                handled = true;
                if (!closing) ScrollBy(-(short)(wp.ToInt64() >> 16) / 120.0 * (IsList ? 3 * RowH : cellH * 0.8));
                return IntPtr.Zero;
            });
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (closing) return;
            if (renaming)
            {
                if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                EndRename(e.Key == Key.Enter);
                FocusPanel();
                e.Handled = true;
                return;
            }
            if (cells.Any(c => c.IsRenaming)) return;   // the text box handles its own keys
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool typing = search.IsKeyboardFocused;     // then the other keys edit the search text
            if (e.Key == Key.Escape)
            {
                if (mode != Drags.None) CancelMouse();
                else if (search.Text.Length > 0) { search.Text = ""; FocusPanel(); }
                else Dismiss();
            }
            else if (mode != Drags.None) return;
            else if (e.Key == Key.F11) SwitchFull();
            else if (e.Key == Key.Enter)
            {
                List<Cell> chosen = Chosen();
                if (chosen.Count == 0 && search.Text.Length > 0) chosen = shown.Take(1).ToList();
                if (chosen.Count == 0 && search.Text.Trim().Length > 0) owner.OpenSearch(search.Text);   // this one closes by itself
                else Launch(chosen);
            }
            else if (e.Key == Key.Right) Step(1);
            else if (e.Key == Key.Left) Step(-1);
            else if (e.Key == Key.Down) Step(columns);
            else if (e.Key == Key.Up) Step(-columns);
            else if (e.Key == Key.PageDown) ScrollBy(scroll.ViewportHeight);
            else if (e.Key == Key.PageUp) ScrollBy(-scroll.ViewportHeight);
            else if (typing) return;
            else if (e.Key == Key.Back && search.Text.Length > 0) Type(search.Text.Substring(0, search.Text.Length - 1));
            else if (e.Key == Key.Delete) DeleteFiles();
            else if (e.Key == Key.F2) RenameChosen();
            else if (e.Key == Key.A && ctrl) foreach (Cell c in shown) Mark(c, true);
            else if (e.Key == Key.C && ctrl) CopyFiles();
            else return;
            e.Handled = true;
        }

        // Typing anywhere searches.
        protected override void OnPreviewTextInput(TextCompositionEventArgs e)
        {
            if (closing || renaming || mode != Drags.None || search.IsKeyboardFocused || cells.Any(c => c.IsRenaming)) return;
            if (e.Text.Length == 0 || e.Text.Any(char.IsControl) || search.Text.Length == 0 && e.Text.Trim().Length == 0) return;
            Type(search.Text + e.Text);
            e.Handled = true;
        }

        void Type(string text)
        {
            search.Focus();
            search.Text = text;
            search.CaretIndex = text.Length;
        }

        // Moves the selection with the arrow keys.
        void Step(int by)
        {
            if (shown.Count == 0) return;
            int at = current == null ? -1 : shown.IndexOf(current);
            int next = at < 0 ? 0 : at + by;
            if (next < 0 || next >= shown.Count) return;
            FocusPanel();   // Delete and F2 now mean the file
            current = anchor = shown[next];
            SelectOnly(current);
            ScrollTo(current);
        }

        // F2: the selected file, or the folder if nothing is selected.
        void RenameChosen()
        {
            List<Cell> chosen = Chosen();
            if (chosen.Count == 0) BeginRename();
            else if (chosen.Count == 1 && DesktopFiles.OnDesktop(chosen[0].App)) { ScrollTo(chosen[0]); chosen[0].BeginRename(); }
            else if (chosen.Count == 1) owner.Tell("Only files from the desktop can be renamed here.");
        }

        // ---- Dragging an app -----------------------------------------------------------------
        // This is our own drag, not a Windows file drag, so Explorer can never move or copy the file.

        void BeginDrag(Point p)
        {
            Cell held = pressed;
            if (!selected.Contains(held)) SelectOnly(held);
            mode = Drags.Drag;
            before = cells.ToList();
            group = Chosen().Where(c => c != held).ToList();
            foreach (Cell c in group) c.Opacity = 0.35;
            held.Opacity = 0.35;
            dragCount = group.Count + 1;
            if (CanReorder)
            {
                // The others leave a single gap and follow the one that is held.
                foreach (Cell c in group)
                {
                    cells.Remove(c);
                    c.Visibility = Visibility.Hidden;
                }
                Layout(true);
            }
            else group.Clear();

            picture = DragPicture(held);
            overlay.Children.Add(picture);
            StackPanel stack = new StackPanel();
            FrameworkElement outer = DragPicture(held);
            outer.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(outer);
            dragHint = new TextBlock { Foreground = Theme.Text, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            stack.Children.Add(new Border
            {
                Background = Theme.Solid,
                BorderBrush = Theme.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 4),
                Margin = new Thickness(0, 4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = dragHint
            });
            dragWindow = new Window { Width = 240, Height = 120, Content = stack, IsHitTestVisible = false, ShowActivated = false };
            Ui.Setup(dragWindow);
            dragWindow.SourceInitialized += (s, e) =>
            {
                IntPtr h = new WindowInteropHelper((Window)s).Handle;
                // Clicks and WindowFromPoint pass through it.
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x20 /* TRANSPARENT */ | 0x08000000 /* NOACTIVATE */);
            };
            edgeTimer.Start();
            PlaceDragged(p);
        }

        FrameworkElement DragPicture(Cell held)
        {
            double size = IsList ? 24 : Theme.Look.iconSize;
            Grid g = new Grid { Width = size + 16, Height = size + 8, Opacity = 0.92 };
            g.Children.Add(new Image { Source = held.Icon(scale), Width = size, Height = size });
            if (dragCount > 1)
                g.Children.Add(new Border
                {
                    MinWidth = 20,
                    Height = 20,
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(5, 0, 5, 1),
                    Background = new SolidColorBrush(Theme.AccentOf(folder)),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = dragCount.ToString(), Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                });
            return g;
        }

        bool InPanel(Point p)
        {
            return new Rect(panel.RenderSize).Contains(TranslatePoint(p, panel));
        }

        void PlaceDragged(Point p)
        {
            bool within = InPanel(p);
            picture.Visibility = within ? Visibility.Visible : Visibility.Hidden;
            if (!within)
            {
                var px = Forms.Cursor.Position;
                Folder target = owner.FolderAt(px);
                if (target == folder) target = null;
                owner.ShowDropTarget(target);
                dragHint.Text = target != null ? "Move to " + target.name
                    : owner.Widgets.AppTakerAt(px) != null ? "Add to the launcher" : "Put on the desktop";
                dragWindow.Left = px.X / scale - dragWindow.Width / 2;
                dragWindow.Top = px.Y / scale - picture.Height / 2;
                if (!dragWindow.IsVisible)
                {
                    DesktopLayer.Place(dragWindow);
                    dragWindow.Show();
                }
                return;
            }
            owner.ShowDropTarget(null);
            dragWindow.Hide();
            Point o = TranslatePoint(p, overlay);
            Canvas.SetLeft(picture, o.X - picture.Width / 2);
            Canvas.SetTop(picture, o.Y - picture.Height / 2);

            double y = TranslatePoint(p, scroll).Y;
            if (!CanReorder || pressed == null || y < 0 || y > scroll.ActualHeight || shown.Count == 0) return;
            Point q = TranslatePoint(p, content);
            double w = pressed.Width;
            int column = Math.Max(0, Math.Min(columns - 1, (int)((q.X - left) / w)));
            int row = Math.Max(0, (int)(q.Y / cellH));
            int index = Math.Min(cells.Count - 1, row * columns + column);
            if (cells.IndexOf(pressed) == index) return;
            cells.Remove(pressed);
            cells.Insert(index, pressed);
            Layout(true);
        }

        // Ends the drag. keep: with the new order, else the one from before.
        void EndDrag(Cell held, bool keep)
        {
            edgeTimer.Stop();
            owner.ShowDropTarget(null);
            overlay.Children.Clear();
            picture = null;
            if (dragWindow != null) dragWindow.Close();
            dragWindow = null;
            foreach (Cell c in before) c.Opacity = 1;
            if (!keep)
            {
                cells.Clear();
                cells.AddRange(before);
            }
            // Apps that moved along go right after the one that was held.
            else cells.InsertRange(cells.IndexOf(held) + 1, group);
            group = new List<Cell>();
            before = null;
        }

        void Release(Point p)
        {
            bool within = InPanel(p), reorder = CanReorder;
            Cell held = pressed;
            // Those that follow along are not in the list while reordering, but still selected.
            List<Cell> movers = before.Where(c => c == held || group.Contains(c) || selected.Contains(c)).ToList();
            mode = Drags.None;
            pressed = null;
            EndDrag(held, within && reorder);
            ReleaseMouseCapture();
            Layout(true);
            if (within)
            {
                List<string> order = cells.Select(x => x.App).ToList();
                if (reorder && !order.SequenceEqual(folder.apps)) Later(() => owner.Reorder(folder, order));
                return;
            }
            var px = Forms.Cursor.Position;
            Folder target = owner.FolderAt(px);
            // A launcher only points at them, so they stay in this folder.
            WidgetView launcher = target == null ? owner.Widgets.AppTakerAt(px) : null;
            if (launcher != null)
            {
                string[] apps = movers.Select(c => c.App).ToArray();
                Later(() => launcher.Dropped(apps));
                return;
            }
            if (target == null || target == folder) { TakeOut(movers, px); return; }
            owner.MoveApps(folder, movers.Select(c => c.App).ToList(), target);
            foreach (Cell c in movers) Forget(c);
            if (cells.Count == 0) CloseThen(() => owner.RemoveFolder(folder));
            else Arrange();
        }

        // ---- Files dragged in from Explorer ----------------------------------------------

        // Pressing the mouse outside may be the start of dragging something in here, so the panel
        // only closes once the button is let go somewhere else.
        readonly DispatcherTimer dropTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(30) };
        readonly Stopwatch letGo = new Stopwatch();
        bool buttonWas, draggedOver, dropped;

        static bool ButtonDown { get { return Native.GetAsyncKeyState(1) < 0 || Native.GetAsyncKeyState(2) < 0; } }

        void FollowDrag()
        {
            if (closing || IsActive) { dropTimer.Stop(); return; }
            if (ButtonDown) { buttonWas = true; letGo.Reset(); return; }
            if (!buttonWas) return;   // Windows refused the focus after a drop: wait for the next click
            letGo.Start();
            var at = Forms.Cursor.Position;
            if (draggedOver && new Rect(Left, Top, Width, Height).Contains(at.X / scale, at.Y / scale))
            {
                // The drop arrives a moment after the button is let go.
                if (!dropped && letGo.ElapsedMilliseconds < 1000) return;
                buttonWas = draggedOver = dropped = false;
                Activate();
                FocusPanel();
                return;
            }
            dropTimer.Stop();
            Leave(null, false);
        }

        protected override void OnPreviewDragOver(DragEventArgs e)
        {
            // Never "Move": Explorer would delete the dragged file.
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
                ? e.AllowedEffects & (DragDropEffects.Link | DragDropEffects.Copy)
                : DragDropEffects.None;
            e.Handled = true;
            draggedOver = true;
            owner.KeepAlive();
        }

        protected override void OnPreviewDrop(DragEventArgs e)
        {
            e.Handled = true;
            dropped = true;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) { e.Effects = DragDropEffects.None; return; }
            e.Effects = e.AllowedEffects & (DragDropEffects.Link | DragDropEffects.Copy);
            // Explorer waits for this call, so let it finish first.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!owner.Config.folders.Contains(folder)) return;
                owner.AddApps(folder, files);
                if (closing) return;
                if (mode != Drags.None) CancelMouse();
                Added();
            }));
        }

        // ---- One app ---------------------------------------------------------------------------

        class Cell : Border
        {
            public string App { get; private set; }
            public string Caption { get; private set; }
            public string Kind { get; private set; }
            public bool HasIcon { get; private set; }
            public event Action<string> Renamed;
            public bool IsRenaming { get { return box != null; } }
            readonly Folder folder;
            readonly bool list;
            readonly double iconSize;
            readonly Image image;
            readonly TextBlock label, kind;
            readonly Grid grid = new Grid();
            TextBox box;
            bool marked;

            public Cell(string app, Folder folder, bool list, int size)
            {
                this.folder = folder;
                this.list = list;
                iconSize = list ? 22 : size;
                CornerRadius = new CornerRadius(6);
                BorderThickness = new Thickness(1);
                Child = grid;
                image = new Image { Width = iconSize, Height = iconSize };
                label = new TextBlock { Foreground = Theme.Text, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
                kind = new TextBlock { Foreground = Theme.Faint, FontSize = 11.5 };
                if (list)
                {
                    image.Margin = new Thickness(8, 0, 9, 0);
                    label.FontSize = 13;
                    label.VerticalAlignment = kind.VerticalAlignment = VerticalAlignment.Center;
                    kind.Margin = new Thickness(10, 0, 9, 0);
                    foreach (GridLength width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
                        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
                    Grid.SetColumn(label, 1);
                    Grid.SetColumn(kind, 2);
                    grid.Children.Add(kind);
                }
                else
                {
                    image.VerticalAlignment = VerticalAlignment.Top;
                    image.Margin = new Thickness(0, 7, 0, 0);
                    label.TextWrapping = TextWrapping.Wrap;
                    label.TextAlignment = TextAlignment.Center;
                    label.LineHeight = 15;
                    label.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                    label.MaxHeight = 30;
                    label.VerticalAlignment = VerticalAlignment.Top;
                    label.Margin = new Thickness(3, iconSize + 11, 3, 0);
                }
                grid.Children.Add(image);
                grid.Children.Add(label);
                SetApp(app);
                Highlight(false);
                MouseEnter += delegate { Paint(); };
                MouseLeave += delegate { Paint(); };
            }

            public void SetApp(string app)
            {
                App = app;
                ToolTip = app;
                label.Text = Caption = Icons.NameOf(app);
                kind.Text = Kind = KindOf(app);
                HasIcon = false;
            }

            static string KindOf(string app)
            {
                try
                {
                    if (Icons.IsFolder(app)) return "Folder";
                    string ext = System.IO.Path.GetExtension(app).ToLowerInvariant();
                    if (ext == ".exe") return "App";
                    if (ext == ".lnk") return "Shortcut";
                    if (ext == ".url") return "Web link";
                    return ext.Length > 1 ? ext.Substring(1).ToUpperInvariant() + " file" : "File";
                }
                catch (ArgumentException) { return "File"; }
            }

            public ImageSource Icon(double scale)
            {
                LoadIcon(scale);
                return image.Source;
            }

            public void LoadIcon(double scale)
            {
                if (HasIcon) return;
                image.Source = Icons.Get(App, (int)Math.Ceiling(iconSize * scale));
                HasIcon = true;
            }

            public void Highlight(bool on)
            {
                marked = on;
                Paint();
            }

            void Paint()
            {
                Background = marked ? Theme.Selected(folder) : IsMouseOver ? Theme.Hover : Theme.Hit;
                BorderBrush = marked ? Theme.SelectedLine(folder) : Brushes.Transparent;
            }

            // Edits the file name in place of the label. Enter keeps it, Esc does not.
            public void BeginRename()
            {
                if (box != null) return;
                string old = System.IO.Directory.Exists(App) ? System.IO.Path.GetFileName(App) : System.IO.Path.GetFileNameWithoutExtension(App);
                box = new TextBox
                {
                    Text = old,
                    FontSize = 12,
                    Foreground = Theme.Text,
                    CaretBrush = Theme.Text,
                    Background = Theme.Solid,
                    BorderBrush = Theme.Line
                };
                if (list)
                {
                    box.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(box, 1);
                }
                else
                {
                    box.TextAlignment = TextAlignment.Center;
                    box.VerticalAlignment = VerticalAlignment.Top;
                    box.Margin = new Thickness(0, iconSize + 10, 0, 0);
                }
                Action<bool> end = keep =>
                {
                    if (box == null) return;
                    string name = box.Text.Trim();
                    TextBox b = box;
                    box = null;
                    grid.Children.Remove(b);
                    label.Visibility = Visibility.Visible;
                    if (keep && name.Length > 0 && name != old && Renamed != null) Renamed(name);
                };
                box.PreviewKeyDown += (s, e) =>
                {
                    if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                    e.Handled = true;
                    Window w = Window.GetWindow(this);
                    end(e.Key == Key.Enter);   // before the focus moves, because losing it means "keep"
                    ((UIElement)w.Content).Focus();
                };
                box.LostKeyboardFocus += delegate { end(true); };
                box.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
                label.Visibility = Visibility.Hidden;
                grid.Children.Add(box);
                box.Focus();
                box.SelectAll();
            }
        }
    }
}
