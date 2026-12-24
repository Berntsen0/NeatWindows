// Keeps NeatWindows on the desktop: directly above the wallpaper and icons, and below every app.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace NeatWindows
{
    static class DesktopLayer
    {
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int size);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint which);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);

        const int WM_WINDOWPOSCHANGING = 0x46, WM_WINDOWPOSCHANGED = 0x47;
        const uint NoSize = 1, NoMove = 2, NoZOrder = 4, NoActivate = 0x10;

        static readonly HashSet<IntPtr> ours = new HashSet<IntPtr>();
        static IntPtr host;
        static IntPtr front;   // the opened folder: above our other windows

        // The top-level window that holds the desktop icons. Changes when Explorer restarts.
        static IntPtr Host()
        {
            if (host != IntPtr.Zero && FindWindowEx(host, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return host;
            host = IntPtr.Zero;
            EnumWindows((h, l) =>
            {
                if (FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero) return true;
                host = h;
                return false;
            }, IntPtr.Zero);
            return host;
        }

        static bool IsDesktop(IntPtr h)
        {
            var name = new StringBuilder(32);
            GetClassName(h, name, name.Capacity);
            if (name.ToString() != "Progman" && name.ToString() != "WorkerW") return false;
            uint shell, pid;
            GetWindowThreadProcessId(GetShellWindow(), out shell);
            GetWindowThreadProcessId(h, out pid);
            return pid == shell;
        }

        // Is the user at the desktop: is it, or one of our folders, the window in use?
        public static bool Focused
        {
            get
            {
                IntPtr h = GetForegroundWindow();
                // A window can keep the focus after it is minimized; then no app is in use either.
                return h == IntPtr.Zero || ours.Contains(h) || IsDesktop(h) || IsIconic(h);
            }
        }

        // Hands the focus back to the desktop, if one of our windows has it. Otherwise Windows would
        // activate some other app when that window closes.
        public static void ReturnFocus()
        {
            if (ours.Contains(GetForegroundWindow())) SetForegroundWindow(Host());
        }

        // Pins a window to the desktop, whatever tries to raise it.
        public static void Pin(Window w, bool inFront = false)
        {
            IntPtr handle = IntPtr.Zero;
            w.SourceInitialized += delegate
            {
                handle = new WindowInteropHelper(w).Handle;
                ours.Add(handle);
                if (inFront) front = handle;
                HwndSource.FromHwnd(handle).AddHook((IntPtr h, int message, IntPtr wp, IntPtr lp, ref bool handled) =>
                {
                    if (message != WM_WINDOWPOSCHANGING && message != WM_WINDOWPOSCHANGED) return IntPtr.Zero;
                    // WINDOWPOS: hwnd, hwndInsertAfter, x, y, cx, cy, flags
                    if ((Marshal.ReadInt32(lp, 2 * IntPtr.Size + 16) & NoZOrder) != 0) return IntPtr.Zero;
                    if (message == WM_WINDOWPOSCHANGING) Marshal.WriteIntPtr(lp, IntPtr.Size, Above(h));
                    // Hidden windows of other programs can end up between ours, so this needs saying explicitly.
                    else if (inFront)
                        foreach (IntPtr other in ours)
                            if (other != h) SetWindowPos(other, h, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
                    return IntPtr.Zero;
                });
            };
            w.Closed += delegate { ours.Remove(handle); if (front == handle) front = IntPtr.Zero; };
        }

        // The window to be placed under: the opened folder, or else the lowest one above the desktop that is not ours.
        static IntPtr Above(IntPtr self)
        {
            IntPtr at = Host();
            if (at == IntPtr.Zero) return new IntPtr(1);   // HWND_BOTTOM
            do at = GetWindow(at, 3 /* GW_HWNDPREV */);
            while (at != IntPtr.Zero && (at == self || (ours.Contains(at) && at != front)));
            return at;   // zero is HWND_TOP: the desktop itself is in front
        }

        // Needed before showing: "Show desktop" (Win+D) moves the desktop above other windows.
        public static void Place(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).EnsureHandle();
            SetWindowPos(h, Above(h), 0, 0, 0, 0, NoSize | NoMove | NoActivate);
        }

        // A small picture of only the wallpaper and icons on one monitor, without any apps. Null if that fails.
        public static Bitmap Picture(Rectangle screen, int width, int height)
        {
            var layers = new List<IntPtr>();   // from top to bottom
            EnumWindows((h, l) =>
            {
                RECT r;
                if (IsWindowVisible(h) && IsDesktop(h) && GetWindowRect(h, out r) && r.Right - r.Left >= screen.Width) layers.Add(h);
                return true;
            }, IntPtr.Zero);
            if (layers.Count == 0) return null;
            layers.Reverse();

            var result = new Bitmap(width, height, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(result))
            using (var key = new ImageAttributes())
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                key.SetColorKey(Color.Black, Color.Black);   // what a layer does not paint is black
                foreach (IntPtr h in layers)
                {
                    RECT r;
                    GetWindowRect(h, out r);
                    using (var whole = new Bitmap(r.Right - r.Left, r.Bottom - r.Top, PixelFormat.Format32bppRgb))
                    {
                        using (var wg = Graphics.FromImage(whole))
                        {
                            IntPtr dc = wg.GetHdc();
                            bool ok = PrintWindow(h, dc, 2 /* PW_RENDERFULLCONTENT */);
                            wg.ReleaseHdc(dc);
                            if (!ok) { result.Dispose(); return null; }
                        }
                        g.DrawImage(whole, new Rectangle(0, 0, width, height), screen.Left - r.Left, screen.Top - r.Top,
                            screen.Width, screen.Height, GraphicsUnit.Pixel, key);
                    }
                }
            }
            return result;
        }
    }
}
