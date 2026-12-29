// The closed folders on the desktop, and the picture shown while Explorer has yet to show a dropped file.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NeatWindows
{
    // The picture of a closed folder, in the style the user chose. The settings window shows it too.
    static class TileArt
    {
        // A size x size element. For the folder style its Tag is the front flap, which opens on a drop.
        public static FrameworkElement Make(Folder folder, Look look, double size)
        {
            var art = new Canvas { Width = size, Height = size, SnapsToDevicePixels = true };
            Color accent = Theme.Parse(folder.color) ?? Theme.Parse(look.accent) ?? Theme.AccentOf(folder);
            List<string> apps = folder.apps ?? new List<string>();
            switch (look.tileStyle)
            {
                case "stack": Stack(art, apps, accent, size / 100); break;
                case "card": Card(art, apps, accent, size); break;
                case "minimal": Minimal(art, apps, folder.name, accent, size / 100); break;
                default: Shape(art, apps, accent, size / 100); break;
            }
            return art;
        }

        // The folder: tab and back, up to three icons, then the front. u is one hundredth of the size.
        static void Shape(Canvas art, List<string> apps, Color accent, double u)
        {
            Brush edge = Theme.Frozen(Color.FromArgb(110, 0, 0, 0));
            art.Children.Add(Draw("M5,18 Q5,11 12,11 L36,11 Q40,11 43,14 L49,20 L88,20 Q95,20 95,27 L95,83 Q95,90 88,90 L12,90 Q5,90 5,83 Z",
                Theme.Frozen(Theme.Mix(accent, Colors.Black, 0.3)), edge, u));

            int n = Math.Min(3, apps.Count);
            if (n == 1) Icon(art, apps[0], 32, 17, 36, 0, u);
            if (n == 2)
            {
                Icon(art, apps[0], 17, 20, 32, -6, u);
                Icon(art, apps[1], 51, 20, 32, 6, u);
            }
            if (n == 3)
            {
                Icon(art, apps[0], 10, 23, 30, -9, u);
                Icon(art, apps[2], 60, 23, 30, 9, u);
                Icon(art, apps[1], 33, 16, 34, 0, u);
            }

            var fill = new LinearGradientBrush(Theme.Mix(accent, Colors.White, 0.16), accent, 90);
            fill.Freeze();
            var front = new Canvas { Width = 100 * u, Height = 100 * u, RenderTransformOrigin = new Point(0.5, 0.9) };
            front.Children.Add(Draw("M5,55 Q5,48 12,48 L88,48 Q95,48 95,55 L95,83 Q95,90 88,90 L12,90 Q5,90 5,83 Z", fill, edge, u));
            front.Children.Add(Draw("M11,50 L89,50", null, Theme.Frozen(Color.FromArgb(80, 255, 255, 255)), u));
            art.Children.Add(front);
            art.Tag = front;
        }

        // A small pile of icons on an accent line.
        static void Stack(Canvas art, List<string> apps, Color accent, double u)
        {
            Brush edge = Theme.Frozen(Color.FromArgb(110, 0, 0, 0));
            int n = Math.Min(3, apps.Count);
            if (n == 0)
            {
                var hole = new Rectangle
                {
                    Width = 52 * u, Height = 52 * u, RadiusX = 8 * u, RadiusY = 8 * u,
                    Fill = Theme.Frozen(Theme.Alpha(accent, 50)), Stroke = Theme.Frozen(accent),
                    StrokeThickness = Math.Max(1, 2.5 * u), StrokeDashArray = new DoubleCollection { 3, 2 }
                };
                Put(art, hole, 24 * u, 24 * u);
            }
            if (n == 1) Icon(art, apps[0], 18, 16, 64, 0, u);
            if (n == 2)
            {
                Icon(art, apps[1], 38, 18, 52, 10, u);
                Icon(art, apps[0], 10, 24, 56, -5, u);
            }
            if (n == 3)
            {
                Icon(art, apps[1], 1, 27, 44, -14, u);
                Icon(art, apps[2], 55, 27, 44, 14, u);
                Icon(art, apps[0], 23, 19, 54, 0, u);
            }
            var line = new Rectangle
            {
                Width = 80 * u, Height = Math.Max(3, 6 * u), RadiusX = 3 * u, RadiusY = 3 * u,
                Fill = Theme.Frozen(accent), Stroke = edge, StrokeThickness = 0.5
            };
            Put(art, line, 10 * u, 85 * u);
        }

        // A flat card: accent strip, up to four icons and how many there are.
        static void Card(Canvas art, List<string> apps, Color accent, double size)
        {
            double u = size / 100;
            double w = size, h = Math.Round(size * 0.74), y = Math.Round((size - h) / 2);
            Color solid = ((SolidColorBrush)Theme.Solid).Color;
            Put(art, new Rectangle { Width = w, Height = h, RadiusX = 6, RadiusY = 6, Fill = Theme.Frozen(Theme.Alpha(solid, 230)) }, 0, y);
            Put(art, new Rectangle
            {
                Width = w, Height = h, Fill = Theme.Frozen(accent),
                Clip = Frozen(new RectangleGeometry(new Rect(0, 0, Math.Max(3, Math.Round(5 * u)), h))),
                RadiusX = 6, RadiusY = 6
            }, 0, y);
            Put(art, new Rectangle { Width = w, Height = h, RadiusX = 6, RadiusY = 6, Stroke = Theme.Line, StrokeThickness = 1 }, 0, y);

            int n = Math.Min(4, apps.Count);
            if (n == 1) Icon(art, apps[0], 18, 28, 44, 0, u);
            else
                for (int i = 0; i < n; i++)
                    Icon(art, apps[i], 11 + 31 * (i % 2), n == 2 ? 36 : 20.5 + 31 * (i / 2), 28, 0, u);

            var count = new TextBlock
            {
                Text = apps.Count.ToString(), Width = 24 * u, TextAlignment = TextAlignment.Center,
                FontSize = Math.Max(10, 17 * u), FontWeight = FontWeights.SemiBold, Foreground = Theme.Faint
            };
            // With no icons the number goes in the middle.
            if (n == 0) count.FontSize = 28 * u;
            count.Measure(new Size(count.Width, double.PositiveInfinity));
            Put(art, count, n == 0 ? 40 * u : 73 * u, (size - count.DesiredSize.Height) / 2);
        }

        // One flat square with the first letter of the name, or else the first icon.
        static void Minimal(Canvas art, List<string> apps, string name, Color accent, double u)
        {
            Put(art, new Rectangle
            {
                Width = 84 * u, Height = 84 * u, RadiusX = 4, RadiusY = 4, Fill = Theme.Frozen(accent),
                Stroke = Theme.Frozen(Color.FromArgb(90, 0, 0, 0)), StrokeThickness = 1
            }, 8 * u, 8 * u);
            name = (name ?? "").Trim();
            if (name.Length == 0)
            {
                if (apps.Count > 0) Icon(art, apps[0], 24, 24, 52, 0, u);
                return;
            }
            bool pale = 0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B > 165;
            var letter = new TextBlock
            {
                Text = StringInfo.GetNextTextElement(name).ToUpper(), Width = 100 * u, TextAlignment = TextAlignment.Center,
                FontSize = 46 * u, FontWeight = FontWeights.SemiBold,
                Foreground = pale ? Theme.Frozen(Color.FromRgb(28, 30, 35)) : Brushes.White
            };
            letter.Measure(new Size(letter.Width, double.PositiveInfinity));
            Put(art, letter, 0, (100 * u - letter.DesiredSize.Height) / 2);
        }

        // Path data is in hundredths of the size.
        static Path Draw(string data, Brush fill, Brush stroke, double u)
        {
            Geometry g = Geometry.Parse(data).Clone();
            g.Transform = new ScaleTransform(u, u);
            return new Path { Data = Frozen(g), Fill = fill, Stroke = stroke, StrokeThickness = 1 };
        }

        static Geometry Frozen(Geometry g)
        {
            g.Freeze();
            return g;
        }

        static void Icon(Canvas art, string app, double x, double y, double side, double angle, double u)
        {
            double s = side * u;
            // A few fixed sizes, so that moving the size slider does not load every icon again.
            var image = new Image { Source = Icons.Get(app, s <= 24 ? 32 : s <= 40 ? 48 : 64), Width = s, Height = s };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            if (angle != 0) image.RenderTransform = new RotateTransform(angle, s / 2, s / 2);
            Put(art, image, x * u, y * u);
        }

        static void Put(Canvas art, UIElement e, double x, double y)
        {
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            art.Children.Add(e);
        }
    }

    // The closed folder on the desktop. Drawn by NeatWindows, because Explorer takes about 2 seconds
    // to show an icon. Works like a desktop icon: click selects, double-click opens, dragging moves it.
    class Tile : Window
    {
        const double Above = 6;   // room over the picture for the hover lift and the outline

        public readonly Folder Folder;
        readonly Controller owner;
        readonly Decorator picture = new Decorator { RenderTransformOrigin = new Point(0.5, 0.5) };
        readonly TextBlock label = new TextBlock
        {
            Foreground = Brushes.White,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            LineHeight = 16,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            MaxHeight = 32
        };
        readonly Border plate;
        readonly Border frame;
        readonly TranslateTransform lift = new TranslateTransform();
        readonly ScaleTransform grow = new ScaleTransform();
        ScaleTransform flap;   // the front of the folder style, or null
        bool selected, hovered, dropping;
        int fades;             // counts fades, so that an old one cannot hide the tile
        Point pressedAt;       // on the screen, because the window moves under the mouse
        bool pressed, dragging;

        public bool Selected { get { return selected; } }

        // Where the middle of the picture is, from the window's top left.
        public static Point PictureMiddle(Look look)
        {
            return new Point(WidthFor(look) / 2, Above + look.tileSize / 2.0);
        }

        static double WidthFor(Look look) { return Math.Max(92, look.tileSize + 20); }

        // The size of a closed folder's window.
        public static Size SizeFor(Look look) { return new Size(WidthFor(look), Above + look.tileSize + (look.labels == true ? 41 : Above)); }

        public Tile(Folder folder, Controller owner)
        {
            Folder = folder;
            this.owner = owner;
            Ui.Setup(this);
            ShowActivated = false;
            AllowDrop = true;
            Left = folder.x;
            Top = folder.y;

            var move = new TransformGroup();
            move.Children.Add(grow);
            move.Children.Add(lift);
            picture.RenderTransform = move;
            picture.HorizontalAlignment = HorizontalAlignment.Center;
            plate = new Border
            {
                Background = Theme.Plate,
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(2, 3, 2, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(5, 1, 5, 2),
                Child = label
            };
            // Not hit themselves, so that dragging over them does not leave and enter again.
            StackPanel stack = new StackPanel { Margin = new Thickness(0, Above - 2, 0, 0), IsHitTestVisible = false };
            stack.Children.Add(picture);
            stack.Children.Add(plate);
            // Almost invisible, so that the whole window can be clicked.
            Content = frame = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2), Child = stack };
            Restyle();

            ContextMenu menu = new ContextMenu();
            menu.Items.Add(Ui.Item("Open", Open));
            menu.Items.Add(Ui.Item("Add app...", () => owner.PickApp(folder)));
            menu.Items.Add(Ui.Item("Customize...", () => owner.OpenSettings(folder)));
            menu.Items.Add(Ui.Item("Remove folder (its icons return to the desktop)", () => owner.RemoveFolder(folder)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Item("New folder", () => owner.NewFolder()));
            menu.Items.Add(Ui.Item("Settings...", () => owner.OpenSettings(null)));
            menu.Items.Add(Ui.Item("Exit NeatWindows", () => Application.Current.Shutdown()));
            ContextMenu = menu;
        }

        public void Select(bool on)
        {
            selected = on;
            Paint();
        }

        // Also used while an app is dragged from an opened folder.
        public void ShowDropTarget(bool on)
        {
            if (dropping == on) return;
            dropping = on;
            Paint();
        }

        // Shows the selected, hover and drop states.
        void Paint()
        {
            Color accent = Theme.AccentOf(Folder);
            frame.Background = dropping ? Theme.Frozen(Theme.Alpha(accent, 180))
                : selected ? Theme.Selected(Folder)
                : hovered ? Theme.Frozen(Color.FromArgb(34, 255, 255, 255))
                : Theme.Hit;
            frame.BorderBrush = dropping ? Theme.Frozen(Theme.Mix(accent, Colors.White, 0.75))
                : selected ? Theme.SelectedLine(Folder)
                : Brushes.Transparent;
            Animate(lift, TranslateTransform.YProperty, hovered && !dropping ? -2 : 0);
            Animate(grow, ScaleTransform.ScaleXProperty, dropping ? 1.06 : 1);
            Animate(grow, ScaleTransform.ScaleYProperty, dropping ? 1.06 : 1);
            if (flap != null) Animate(flap, ScaleTransform.ScaleYProperty, dropping ? 0.78 : 1);
        }

        // Is all animation off?
        static bool Still { get { return Theme.Look.fadeMs == 0 || !SystemParameters.ClientAreaAnimation; } }

        static void Animate(Animatable what, DependencyProperty property, double to)
        {
            if (Still)
            {
                what.BeginAnimation(property, null);
                what.SetValue(property, to);
            }
            else if (what.HasAnimatedProperties || (double)what.GetValue(property) != to)
                what.BeginAnimation(property, new DoubleAnimation(to, TimeSpan.FromMilliseconds(100)));
        }

        // Draws the window once while it cannot be seen, so that the first reveal is instant too.
        public void WarmUp()
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 0;
            Show();
            KeepOnScreen();
            Dispatcher.BeginInvoke(new Action(() => { if (!owner.Visible) Hide(); }), DispatcherPriority.ContextIdle);
        }

        // Fades from whatever it looks like now, so a reveal during a fade-out just turns around.
        public void FadeIn()
        {
            fades++;
            DesktopLayer.Place(this);
            if (Still)
            {
                BeginAnimation(OpacityProperty, null);
                Opacity = 1;
                Show();
                return;
            }
            Show();
            BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(Theme.Look.fadeMs)));
        }

        public void FadeOut()
        {
            selected = hovered = dropping = false;
            Paint();
            int number = ++fades;
            if (Still)
            {
                BeginAnimation(OpacityProperty, null);
                Opacity = 0;
                Hide();
                return;
            }
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(Theme.Look.fadeMs));
            fade.Completed += delegate { if (number == fades && !owner.Visible) Hide(); };
            BeginAnimation(OpacityProperty, fade);
        }

        // Builds it again after the look or the folder's own colour changed. The saved place stays.
        public void Restyle()
        {
            Width = SizeFor(Theme.Look).Width;
            Height = SizeFor(Theme.Look).Height;
            ToSavedPlace();
            RefreshPreview();
        }

        public void ToSavedPlace()
        {
            Left = Folder.x;
            Top = Folder.y;
            if (PresentationSource.FromVisual(this) != null) KeepOnScreen();
        }

        public Rect Box { get { return new Rect(Left, Top, Width, Height); } }

        public void MoveTo(Point at)
        {
            Left = at.X;
            Top = at.Y;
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
            bool labels = Theme.Look.labels == true;
            label.Text = Folder.name;
            plate.Visibility = labels ? Visibility.Visible : Visibility.Collapsed;
            frame.ToolTip = labels ? null : Folder.name;
            FrameworkElement art = TileArt.Make(Folder, Theme.Look, Theme.Look.tileSize);
            picture.Child = art;
            var front = art.Tag as FrameworkElement;
            flap = front == null ? null : new ScaleTransform();
            if (front != null) front.RenderTransform = flap;
            Paint();
            // Changed while hidden: draw it now, so that the next reveal stays instant.
            if (IsLoaded && !IsVisible && !owner.Visible) WarmUp();
        }

        public void Open()
        {
            Point middle = PointToScreen(PictureMiddle(Theme.Look));
            owner.OpenView(Folder, new System.Drawing.Point((int)middle.X, (int)middle.Y));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            // When the search closes, Windows can make this the active window of the program while the desktop is in front.
            // It then does not see this click as a change, and gives no window the keyboard.
            if (!IsKeyboardFocused) Focus();
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (ctrl && e.ClickCount == 1)
            {
                Select(!selected);
                if (!selected) return;
            }
            // Pressing one of a selected group keeps the group, so that it can be dragged.
            else if (!selected) owner.SelectTile(this);
            if (e.ClickCount == 2)
            {
                pressed = false;
                Open();
                return;
            }
            pressed = true;
            pressedAt = MouseOnScreen(e);
            CaptureMouse();
        }

        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            if (!selected) owner.SelectTile(this);
        }

        // In the units of Left and Top.
        Point MouseOnScreen(MouseEventArgs e)
        {
            Point px = PointToScreen(e.GetPosition(this));
            return PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice.Transform(px);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
            Vector by = MouseOnScreen(e) - pressedAt;
            if (!dragging)
            {
                if (Math.Abs(by.X) < 5 && Math.Abs(by.Y) < 5) return;
                dragging = true;
                owner.StartDrag();
            }
            owner.Drag(by);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            // A plain click on one of a group selects just that one.
            if (pressed && !dragging && (Keyboard.Modifiers & ModifierKeys.Control) == 0) owner.SelectTile(this);
            pressed = false;
            ReleaseMouseCapture();
            EndMove();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            pressed = false;
            EndMove();
        }

        void EndMove()
        {
            if (!dragging) return;
            dragging = false;
            owner.EndDrag();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Enter) Open();
        }

        // Typing at a folder searches them all, as at the desktop.
        protected override void OnTextInput(TextCompositionEventArgs e)
        {
            if (owner.Config.typeToSearch && e.Text.Trim().Length > 0 && !char.IsControl(e.Text[0])) owner.OpenSearch(e.Text);
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            hovered = true;
            Paint();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            hovered = false;
            Paint();
        }

        protected override void OnDragEnter(DragEventArgs e) { ShowDropTarget(e.Data.GetDataPresent(DataFormats.FileDrop)); }
        protected override void OnDragLeave(DragEventArgs e) { ShowDropTarget(false); }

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
            ShowDropTarget(false);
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
}
