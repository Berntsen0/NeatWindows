// The closed folders on the desktop, and the picture shown while Explorer has yet to show a dropped file.
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NeatWindows
{
    // The closed folder on the desktop. Drawn by NeatWindows, because Explorer takes about 2 seconds
    // to show an icon. Works like a desktop icon: click selects, double-click opens, dragging moves it.
    class Tile : Window
    {
        public readonly Folder Folder;
        readonly Controller owner;
        readonly UniformGrid preview = new UniformGrid { Rows = 3, Columns = 3, Margin = new Thickness(8) };
        readonly TextBlock label = new TextBlock { Foreground = Brushes.White, MaxWidth = 78, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly Border frame;
        Point pressedAt;
        bool pressed;

        public Tile(Folder folder, Controller owner)
        {
            Folder = folder;
            this.owner = owner;
            Ui.Setup(this);
            ShowActivated = false;
            AllowDrop = true;
            Width = 92;
            Height = 106;
            Left = folder.x;
            Top = folder.y;

            StackPanel stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(new Border
            {
                Width = 72,
                Height = 72,
                CornerRadius = new CornerRadius(16),
                Background = Ui.Panel,
                BorderBrush = Ui.Edge,
                BorderThickness = new Thickness(1),
                Child = preview
            });
            stack.Children.Add(new Border
            {
                Background = Ui.Panel,
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(0, 4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(6, 1, 6, 2),
                Child = label
            });
            // Almost invisible, so that the whole square can be clicked.
            Content = frame = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = stack };
            Select(false);
            RefreshPreview();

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
            frame.Background = on ? Ui.Selected : Ui.Hit;
            frame.BorderBrush = on ? Ui.SelectedEdge : Brushes.Transparent;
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
            DesktopLayer.Place(this);
            Show();
            BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(Theme.Look.fadeMs)));
        }

        public void FadeOut()
        {
            Select(false);
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(Theme.Look.fadeMs));
            fade.Completed += delegate { if (!owner.Visible) Hide(); };
            BeginAnimation(OpacityProperty, fade);
        }

        // Draws it again after the look or the folder's own colour changed.
        public void Restyle() { RefreshPreview(); }

        // Pulls the tile back if its monitor is gone.
        public void KeepOnScreen()
        {
            Rect area = Ui.WorkAreaAt(this, new Point(Left + Width / 2, Top + Height / 2));
            Left = Math.Max(area.Left, Math.Min(Left, area.Right - Width));
            Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
        }

        public void RefreshPreview()
        {
            label.Text = Folder.name;
            preview.Children.Clear();
            foreach (string app in Folder.apps.Take(9))
                preview.Children.Add(new Image { Source = Icons.Get(app, 32), Margin = new Thickness(2) });
        }

        void Open()
        {
            Point middle = PointToScreen(new Point(Width / 2, 42));
            owner.OpenView(Folder, new System.Drawing.Point((int)middle.X, (int)middle.Y));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            owner.SelectTile(this);
            if (e.ClickCount == 2)
            {
                pressed = false;
                Open();
                return;
            }
            pressed = true;
            pressedAt = e.GetPosition(this);
            CaptureMouse();
        }

        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            owner.SelectTile(this);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
            Point p = e.GetPosition(this);
            if (Math.Abs(p.X - pressedAt.X) < 5 && Math.Abs(p.Y - pressedAt.Y) < 5) return;
            pressed = false;
            ReleaseMouseCapture();
            DragMove();
            KeepOnScreen();
            Folder.x = Left;
            Folder.y = Top;
            owner.Save();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            pressed = false;
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            pressed = false;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Enter) Open();
        }

        protected override void OnDeactivated(EventArgs e)
        {
            base.OnDeactivated(e);
            Select(false);
        }

        protected override void OnDragEnter(DragEventArgs e) { Select(true); }
        protected override void OnDragLeave(DragEventArgs e) { Select(false); }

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
            Select(false);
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
