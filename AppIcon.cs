// The NeatWindows picture for the tray and windows, drawn in code so that no image file is needed.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace NeatWindows
{
    static class AppIcon
    {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        public static Icon Tray(int size)
        {
            using (Bitmap b = Draw(size))
            {
                IntPtr h = b.GetHicon();
                try { using (Icon i = Icon.FromHandle(h)) return (Icon)i.Clone(); }
                finally { DestroyIcon(h); }
            }
        }

        public static Bitmap Draw(int size)
        {
            var b = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillRectangle(Brushes.Teal, size / 8f, size / 4f, size * 3 / 4f, size * 5 / 8f);
            }
            return b;
        }
    }
}
