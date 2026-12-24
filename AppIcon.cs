// The NeatWindows picture for the tray and windows, drawn in code so that no image file is needed.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace NeatWindows
{
    static class AppIcon
    {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        public static Icon Tray(int size) { return ToIcon(Draw(size)); }

        // For the quick panel: three sliders on a teal square.
        public static Icon Panel(int size) { return ToIcon(DrawPanel(size)); }

        static Bitmap DrawPanel(int size)
        {
            var b = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                float u = size / 16f;
                using (var back = new SolidBrush(Color.FromArgb(0x3F, 0xA7, 0xA0)))
                using (GraphicsPath square = Round(0, 0, size, size, (int)Math.Round(3.5f * u)))
                    g.FillPath(back, square);
                using (var line = new Pen(Color.White, Math.Max(1f, 1.2f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    float[] knobs = { 10.5f, 5.5f, 9f };
                    for (int i = 0; i < 3; i++)
                    {
                        float y = (4.25f + 3.75f * i) * u;
                        g.DrawLine(line, 3 * u, y, 13 * u, y);
                        g.FillEllipse(Brushes.White, knobs[i] * u - 1.7f * u, y - 1.7f * u, 3.4f * u, 3.4f * u);
                    }
                }
            }
            return b;
        }

        static Icon ToIcon(Bitmap drawn)
        {
            using (Bitmap b = drawn)
            {
                IntPtr h = b.GetHicon();
                try { using (Icon i = Icon.FromHandle(h)) return (Icon)i.Clone(); }
                finally { DestroyIcon(h); }
            }
        }

        // For Window.Icon: every size in one picture, so that Windows takes the one that fits.
        public static System.Windows.Media.ImageSource Window()
        {
            var frame = System.Windows.Media.Imaging.BitmapFrame.Create(new MemoryStream(File()),
                System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            if (frame.CanFreeze) frame.Freeze();
            return frame;
        }

        // The picture as the contents of an .ico file.
        public static byte[] File()
        {
            int[] sizes = { 16, 20, 24, 32, 48, 256 };
            var images = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
                using (Bitmap b = Draw(sizes[i]))
                using (var png = new MemoryStream())
                {
                    b.Save(png, ImageFormat.Png);
                    images[i] = png.ToArray();
                }

            // A header, a list of the pictures, then the pictures.
            var ico = new MemoryStream();
            var w = new BinaryWriter(ico);
            w.Write((short)0);
            w.Write((short)1);
            w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)sizes[i]);   // 256 is written as 0
                w.Write((byte)sizes[i]);
                w.Write((short)0);
                w.Write((short)1);
                w.Write((short)32);
                w.Write(images[i].Length);
                w.Write(offset);
                offset += images[i].Length;
            }
            foreach (byte[] image in images) w.Write(image);
            return ico.ToArray();
        }

        // A teal folder with three squares in a row. All edges are on whole pixels.
        public static Bitmap Draw(int size)
        {
            var b = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                Func<double, int> at = v => (int)Math.Round(v * size / 16.0);
                Color teal = Color.FromArgb(0x3F, 0xA7, 0xA0);
                int left = at(1), right = size - at(1), radius = Math.Max(1, at(1));

                using (var back = new SolidBrush(Color.FromArgb(0x2A, 0x74, 0x70)))
                {
                    using (GraphicsPath tab = Round(left, at(2), at(6), at(4), radius)) g.FillPath(back, tab);
                    using (GraphicsPath body = Round(left, at(4), right - left, at(6), radius)) g.FillPath(back, body);
                }
                var area = new Rectangle(left, at(6), right - left, at(14) - at(6));
                using (GraphicsPath front = Round(area.X, area.Y, area.Width, area.Height, radius))
                using (Brush fill = size < 48 ? (Brush)new SolidBrush(teal)
                    : new LinearGradientBrush(area, Lighter(teal, 30), teal, 90f))
                    g.FillPath(fill, front);

                // The side is even, so that the row sits exactly in the middle.
                int side = size == 20 ? 4 : 2 * (int)(size / 16.0 + 0.5);
                int gap = size == 20 ? 1 : size == 24 ? 2 : side;
                int x = (size - 3 * side - 2 * gap) / 2, y = area.Y + (area.Height - side + 1) / 2;
                for (int i = 0; i < 3; i++)
                    using (GraphicsPath square = Round(x + i * (side + gap), y, side, side, size < 48 ? 0 : side / 6))
                        g.FillPath(Brushes.White, square);
            }
            return b;
        }

        // A lighter shade.
        static Color Lighter(Color c, int by)
        {
            return Color.FromArgb(Math.Min(255, c.R + by), Math.Min(255, c.G + by), Math.Min(255, c.B + by));
        }

        static GraphicsPath Round(int x, int y, int w, int h, int r)
        {
            var path = new GraphicsPath();
            if (r <= 0)
            {
                path.AddRectangle(new Rectangle(x, y, w, h));
                return path;
            }
            int d = 2 * r;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
