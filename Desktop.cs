// The empty desktop: telling where it is, our own right-click menu there, and the grid folders snap to.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    // Is a place on the screen bare desktop, with no window and no icon there?
    static class DesktopHit
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint message, IntPtr wp, IntPtr lp, uint flags, uint ms, out IntPtr result);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr at, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr process, IntPtr at, int[] data, UIntPtr size, IntPtr written);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        static readonly object gate = new object();   // asked from the mouse hook's thread too
        static uint owner;
        static IntPtr process, memory;

        public static bool Blank(int x, int y)
        {
            var at = new DesktopView.POINT { x = x, y = y };
            IntPtr under = DesktopView.WindowFromPoint(at);
            IntPtr list = DesktopView.List();
            if (under == IntPtr.Zero || list == IntPtr.Zero) return false;
            // With the desktop icons turned off, the list is hidden and its parent is hit.
            if (under != list) return FindWindowEx(under, IntPtr.Zero, "SysListView32", null) == list;
            lock (gate) return ItemAt(list, DesktopView.ToList(at)) < 0;
        }

        // LVM_HITTEST reads a structure in the memory of the program that owns the list, so it is put there.
        static int ItemAt(IntPtr list, DesktopView.POINT at)
        {
            uint pid;
            GetWindowThreadProcessId(list, out pid);
            if (pid != owner)   // the first time, or Explorer was restarted
            {
                if (process != IntPtr.Zero) CloseHandle(process);
                process = OpenProcess(0x38 /* VM_OPERATION | VM_READ | VM_WRITE */, false, pid);
                memory = process == IntPtr.Zero ? IntPtr.Zero
                    : VirtualAllocEx(process, IntPtr.Zero, new UIntPtr(64), 0x3000 /* COMMIT | RESERVE */, 4 /* READWRITE */);
                owner = memory == IntPtr.Zero ? 0 : pid;
            }
            // Unknown counts as "on an icon", so that nothing is taken away from Explorer.
            if (memory == IntPtr.Zero) return 0;
            // LVHITTESTINFO: x, y, flags, item, subitem, group
            if (!WriteProcessMemory(process, memory, new[] { at.x, at.y, 0, -1, 0, 0 }, new UIntPtr(24), IntPtr.Zero)) return 0;
            IntPtr item;
            if (SendMessageTimeout(list, 0x1012 /* LVM_HITTEST */, IntPtr.Zero, memory, 2 /* ABORTIFHUNG */, 100, out item) == IntPtr.Zero) return 0;
            return (int)item.ToInt64();
        }
    }

    // The selection rectangle. Explorer draws one itself, but not while the desktop icons are turned off.
    class Band : Window
    {
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);

        public static bool Needed { get { return !IsWindowVisible(DesktopView.List()); } }

        public Band()
        {
            Ui.Setup(this);
            ShowActivated = false;
            IsHitTestVisible = false;
            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x20 /* WS_EX_TRANSPARENT */);
            };
            Color accent = Theme.AccentOf(null);
            Content = new Border
            {
                Background = Theme.Frozen(Theme.Alpha(accent, 50)),
                BorderBrush = Theme.Frozen(Theme.Alpha(accent, 210)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3)
            };
        }

        // In screen pixels.
        public void Cover(Rect px)
        {
            DesktopLayer.Place(this);
            Matrix back = PresentationSource.FromVisual(this) == null ? Matrix.Identity
                : PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
            Point from = back.Transform(px.TopLeft), to = back.Transform(px.BottomRight);
            Left = from.X;
            Top = from.Y;
            Width = to.X - from.X;
            Height = to.Y - from.Y;
            Show();
        }
    }

    // Watches the mouse, to show our menu instead of Explorer's when the bare desktop is right-clicked.
    // Shift+right-click still gives the Windows menu.
    class MouseWatch : IDisposable
    {
        delegate IntPtr HookProc(int code, IntPtr wp, IntPtr lp);
        [StructLayout(LayoutKind.Sequential)]
        struct MouseInfo { public DesktopView.POINT at; public uint data, flags, time; public IntPtr extra; }

        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int type, HookProc hook, IntPtr module, int thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wp, IntPtr lp);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);

        static readonly IntPtr Ours = new IntPtr(0x4E57);   // marks the click we send ourselves
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        readonly Action<int, int> rightClick;
        readonly Action<int, int, bool, uint> pressed;   // place, primary button, time
        readonly HookProc proc;
        IntPtr hook;
        bool swallowed;

        // Both are called on the calling thread: rightClick instead of Explorer's menu, pressed for any button.
        public MouseWatch(Action<int, int> rightClick, Action<int, int, bool, uint> pressed)
        {
            this.rightClick = rightClick;
            this.pressed = pressed;
            proc = Seen;
            // A thread of its own, so that the mouse never waits while the program is busy.
            var thread = new Thread(() =>
            {
                hook = SetWindowsHookEx(14 /* WH_MOUSE_LL */, proc, GetModuleHandle(null), 0);
                Forms.Application.Run();
            });
            thread.IsBackground = true;
            thread.Start();
        }

        IntPtr Seen(int code, IntPtr wp, IntPtr lp)
        {
            int message = (int)wp;
            // Button messages only: left, right and middle down, and the two ups. Moves pass at once.
            if (code >= 0 && (message == 0x201 || message == 0x202 || message == 0x204 || message == 0x205 || message == 0x207))
            {
                var info = (MouseInfo)Marshal.PtrToStructure(lp, typeof(MouseInfo));
                if (info.extra != Ours)
                {
                    bool swapped = Forms.SystemInformation.MouseButtonsSwapped;
                    int down = swapped ? 0x201 : 0x204, up = down + 1;
                    DesktopView.POINT at = DesktopView.FromReal(info.at);
                    int x = at.x, y = at.y;
                    uint time = info.time;
                    bool primary = message == (swapped ? 0x204 : 0x201);
                    if (message == down)
                    {
                        swallowed = (Native.GetAsyncKeyState(0x10) & 0x8000) == 0 && DesktopHit.Blank(x, y);
                        ui.BeginInvoke(new Action(() => pressed(x, y, false, time)));
                        if (swallowed) return new IntPtr(1);
                    }
                    else if (message == up && swallowed)
                    {
                        swallowed = false;
                        ui.BeginInvoke(new Action(() => rightClick(x, y)));
                        return new IntPtr(1);
                    }
                    else if (message == 0x201 || message == 0x204 || message == 0x207) ui.BeginInvoke(new Action(() => pressed(x, y, primary, time)));
                }
            }
            return CallNextHookEx(hook, code, wp, lp);
        }

        // Right-clicks there after all, which gives the Windows menu.
        public static void WindowsMenu(int x, int y)
        {
            uint down = Forms.SystemInformation.MouseButtonsSwapped ? 2u /* LEFTDOWN */ : 8u /* RIGHTDOWN */;
            var mark = new UIntPtr((uint)Ours.ToInt32());
            SetCursorPos(x, y);
            mouse_event(down, 0, 0, 0, mark);
            mouse_event(down * 2, 0, 0, 0, mark);
        }

        public void Dispose()
        {
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }
    }

    // The grid that closed folders snap to when they are moved: cells a little larger than a folder,
    // starting at the top left of each monitor's work area.
    static class DeskGrid
    {
        const double Gap = 4;

        public static Point Snap(Point at, Size size, Rect area)
        {
            double w = size.Width + Gap, h = size.Height + Gap;
            int columns = Math.Max(1, (int)(area.Width / w)), rows = Math.Max(1, (int)(area.Height / h));
            int column = Math.Max(0, Math.Min(columns - 1, (int)Math.Round((at.X - area.Left) / w)));
            int row = Math.Max(0, Math.Min(rows - 1, (int)Math.Round((at.Y - area.Top) / h)));
            return new Point(area.Left + column * w, area.Top + row * h);
        }

        // For things of other sizes, such as widgets: the same grid, with the whole thing on the screen.
        public static Point Snap(Point at, Size size, Size cell, Rect area)
        {
            double x = area.Left + Math.Max(0, Math.Round((at.X - area.Left) / cell.Width)) * cell.Width;
            double y = area.Top + Math.Max(0, Math.Round((at.Y - area.Top) / cell.Height)) * cell.Height;
            while (x + size.Width > area.Right && x - cell.Width >= area.Left) x -= cell.Width;
            while (y + size.Height > area.Bottom && y - cell.Height >= area.Top) y -= cell.Height;
            return new Point(x, y);
        }

        // Is a window somewhere else than its saved place? Windows rounds that to whole pixels.
        public static bool Away(Window w, double x, double y)
        {
            return Math.Abs(w.Left - x) > 1 || Math.Abs(w.Top - y) > 1;
        }

        // Does it lie on one of these? Neighbours may touch.
        public static bool Taken(Rect box, IEnumerable<Rect> placed)
        {
            box.Inflate(-1, -1);
            return placed.Any(p => p.IntersectsWith(box));
        }

        // The free cell closest to a place; the snapped place itself if every cell is taken.
        public static Point Free(Point at, Size size, Rect area, Func<Rect, bool> taken)
        {
            return Free(at, size, new Size(size.Width + Gap, size.Height + Gap), area, taken, Snap(at, size, area));
        }

        public static Point Free(Point at, Size size, Size cell, Rect area, Func<Rect, bool> taken)
        {
            return Free(at, size, cell, area, taken, Snap(at, size, cell, area));
        }

        static Point Free(Point at, Size size, Size cell, Rect area, Func<Rect, bool> taken, Point best)
        {
            double closest = double.MaxValue;
            for (double y = area.Top; y + size.Height <= area.Bottom; y += cell.Height)
                for (double x = area.Left; x + size.Width <= area.Right; x += cell.Width)
                {
                    double d = (x - at.X) * (x - at.X) + (y - at.Y) * (y - at.Y);
                    if (d >= closest || taken(new Rect(new Point(x, y), size))) continue;
                    closest = d;
                    best = new Point(x, y);
                }
            return best;
        }
    }
}
