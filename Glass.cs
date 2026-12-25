// "Liquid glass": a picture of what is behind a window, frosted in the middle, bent along the
// edges like a lens, with light on the rim. The picture is still: it is taken before the window opens.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace NeatWindows
{
    static class Glass
    {
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

        public const double Spill = 40;   // take this much more on every side, so the blur has no pale rim

        // The screen inside this rectangle (WPF units), or null if it cannot be read, as when locked.
        public static BitmapSource Capture(Rect area)
        {
            double scale = Scale();
            try
            {
                using (var bitmap = new System.Drawing.Bitmap((int)(area.Width * scale), (int)(area.Height * scale)))
                {
                    using (var g = System.Drawing.Graphics.FromImage(bitmap))
                        g.CopyFromScreen((int)(area.X * scale), (int)(area.Y * scale), 0, 0, bitmap.Size);
                    IntPtr h = bitmap.GetHbitmap();
                    try
                    {
                        BitmapSource picture = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        picture.Freeze();
                        return picture;
                    }
                    finally { DeleteObject(h); }
                }
            }
            catch (System.ComponentModel.Win32Exception) { return null; }
        }

        // Pixels for each WPF unit.
        public static double Scale()
        {
            using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96.0;
        }

        // Fills the holder. captured is where the picture was taken, pane where the glass is, both on screen.
        public static void Paint(Grid holder, BitmapSource behind, Rect captured, Rect pane, double round, Color tint)
        {
            holder.Children.Clear();
            if (pane.Width <= 0 || pane.Height <= 0) return;
            var whole = new RectangleGeometry(new Rect(0, 0, pane.Width, pane.Height), round, round);
            holder.Clip = whole;
            if (behind != null)
            {
                holder.Children.Add(Picture(behind, captured, pane, 34, 1.04));
                var rim = new Grid
                {
                    Clip = new CombinedGeometry(GeometryCombineMode.Exclude, whole,
                        new RectangleGeometry(new Rect(11, 11, Math.Max(0, pane.Width - 22), Math.Max(0, pane.Height - 22)),
                            Math.Max(0, round - 11), Math.Max(0, round - 11)))
                };
                rim.Children.Add(Picture(behind, captured, pane, 7, 1.13));
                holder.Children.Add(rim);
            }
            else tint.A = 255;
            holder.Children.Add(new Border { Background = Theme.Frozen(tint) });
            holder.Children.Add(new Border { Background = Shine(45, 0, 0.45, 0) });
            holder.Children.Add(new Border { CornerRadius = new CornerRadius(round), BorderThickness = new Thickness(1.4), BorderBrush = Shine(170, 22, 0.5, 90) });
        }

        // The picture, blurred, placed so that it lines up with the real screen. zoom bends it like a lens.
        static UIElement Picture(BitmapSource behind, Rect captured, Rect pane, double blur, double zoom)
        {
            var image = new Image { Source = behind, Width = captured.Width, Height = captured.Height, Stretch = Stretch.Fill };
            image.Effect = new BlurEffect { Radius = blur, KernelType = KernelType.Gaussian };
            image.RenderTransform = new ScaleTransform(zoom, zoom,
                pane.Left - captured.Left + pane.Width / 2, pane.Top - captured.Top + pane.Height / 2);
            var canvas = new Canvas();
            Canvas.SetLeft(image, captured.Left - pane.Left);
            Canvas.SetTop(image, captured.Top - pane.Top);
            canvas.Children.Add(image);
            return canvas;
        }

        // Light from a corner: white, strongest at the start, weak in the middle.
        public static LinearGradientBrush Shine(byte start, byte middle, double at, byte end)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(start, 255, 255, 255), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(middle, 255, 255, 255), at));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(end, 255, 255, 255), 1));
            return brush;
        }
    }
}
