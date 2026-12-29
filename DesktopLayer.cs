// Keeps NeatWindows on the desktop: directly above the wallpaper and icons, and below every app.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace NeatWindows
{
    static class DesktopLayer
    {
        delegate bool EnumProc(IntPtr h, IntPtr l);

        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int size);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint which);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);

        const int WM_WINDOWPOSCHANGING = 0x46, WM_WINDOWPOSCHANGED = 0x47;
        const uint NoSize = 1, NoMove = 2, NoZOrder = 4, NoActivate = 0x10;

        static readonly HashSet<IntPtr> ours = new HashSet<IntPtr>();
        static IntPtr host;
        static IntPtr front;   // the opened folder: above our other windows
        static IntPtr raised;  // a full-screen folder: above everything instead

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

        static string ClassOf(IntPtr h)
        {
            var name = new StringBuilder(32);
            GetClassName(h, name, name.Capacity);
            return name.ToString();
        }

        static bool IsDesktop(IntPtr h)
        {
            string name = ClassOf(h);
            if (name != "Progman" && name != "WorkerW") return false;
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

        static bool IsTaskbar(IntPtr h)
        {
            string name = ClassOf(h);
            return name == "Shell_TrayWnd" || name == "Shell_SecondaryTrayWnd";
        }

        // Is no program in use, so that the hotkey is meant for the folders? When the last window is closed or minimized,
        // Windows gives the front to the taskbar or to a notification that is on screen, and not to the desktop.
        // On Windows 11 the menu of an icon has it too, and can keep it when nothing of that menu is to be seen any more. Its
        // window belongs to the desktop's own thread.
        public static bool Free
        {
            get
            {
                if (Focused) return true;
                IntPtr h = GetForegroundWindow();
                uint pid, shell, thread = GetWindowThreadProcessId(h, out pid);
                return IsTaskbar(h) || thread != 0 && thread == GetWindowThreadProcessId(GetShellWindow(), out shell)
                    || ClassOf(h) == "Windows.UI.Core.CoreWindow" && Native.ProgramOf(pid) == "ShellExperienceHost";
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct GuiInfo { public int Size, Flags; public IntPtr Active, Focus, Capture, Menu, MoveSize, Caret; public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);

        // Is the desktop itself in use, or the taskbar, with nothing there that takes text: no icon being renamed and no menu.
        // Can be asked on any thread.
        public static bool Bare
        {
            get
            {
                IntPtr h = GetForegroundWindow();
                uint pid;
                if (h == IntPtr.Zero || !IsDesktop(h) && !IsTaskbar(h)) return false;
                var info = new GuiInfo { Size = Marshal.SizeOf(typeof(GuiInfo)) };
                if (!GetGUIThreadInfo(GetWindowThreadProcessId(h, out pid), ref info) || (info.Flags & 0x1C /* a menu is open */) != 0) return false;
                return ClassOf(info.Focus) != "Edit";
            }
        }

        // Hands the focus back to the desktop, if one of our windows has it. Otherwise Windows would
        // activate some other app when that window closes.
        public static void ReturnFocus()
        {
            if (ours.Contains(GetForegroundWindow())) SetForegroundWindow(Host());
        }

        // Call this before closing a window that was opened to start something. The one that was in front before gets the front
        // back, or the desktop if that was a folder or the taskbar. If it is left to Windows, a notification on screen gets it, and
        // then no program that was just started can come to the front.
        public static void GiveBack(Window from, IntPtr before)
        {
            if (GetForegroundWindow() != new WindowInteropHelper(from).Handle) return;   // another one has it already
            AllowSetForegroundWindow(-1);   // any program
            if (ours.Contains(before) || IsTaskbar(before) || !SetForegroundWindow(before)) SetForegroundWindow(Host());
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
                    if (h == raised) return IntPtr.Zero;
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
            w.Closed += delegate
            {
                ours.Remove(handle);
                if (front == handle) front = IntPtr.Zero;
                if (raised == handle) raised = IntPtr.Zero;
            };
        }

        // The window to be placed under: the opened folder, or else the lowest one above the desktop that is not ours.
        static IntPtr Above(IntPtr self)
        {
            IntPtr at = Host();
            if (at == IntPtr.Zero) return new IntPtr(1);   // HWND_BOTTOM
            do at = GetWindow(at, 3 /* GW_HWNDPREV */);
            while (at != IntPtr.Zero && (at == self || (ours.Contains(at) && at != front)));
            // Going under a topmost window (as after Win+D) would make ours topmost too.
            if (at != IntPtr.Zero && (GetWindowLong(at, -20) & 8 /* WS_EX_TOPMOST */) != 0) return IntPtr.Zero;
            return at;   // zero is HWND_TOP: the desktop itself is in front
        }

        // Lifts a pinned window above all apps and the taskbar, or puts it back on the desktop.
        public static void Raise(Window w, bool on)
        {
            IntPtr h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero || on == (raised == h)) return;
            if (on) raised = h;
            SetWindowPos(h, new IntPtr(on ? -1 /* TOPMOST */ : -2 /* NOTOPMOST */), 0, 0, 0, 0, NoSize | NoMove | NoActivate);
            if (on) return;
            raised = IntPtr.Zero;
            Place(w);
        }

        // Is the desktop in front of one of our windows?
        public static bool Covered(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).Handle, at = Host();
            if (h == IntPtr.Zero || at == IntPtr.Zero || h == raised) return false;
            do at = GetWindow(at, 3 /* GW_HWNDPREV */);
            while (at != IntPtr.Zero && at != h);
            return at == IntPtr.Zero;
        }

        // Needed before showing: "Show desktop" (Win+D) moves the desktop above other windows.
        public static void Place(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).EnsureHandle(), above = Above(h), was = raised;
            if (h == raised) return;
            SetWindowPos(h, above, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
            if (above != IntPtr.Zero || !Covered(w)) return;
            // The desktop is in front of all apps. While another window has the focus, such as the menu of an icon on Windows 11,
            // Windows can leave ours beneath it. One that was topmost and no longer is always comes above it.
            raised = h;   // so that the hook lets it through
            foreach (int to in new[] { -1 /* TOPMOST */, -2 /* NOTOPMOST */ }) SetWindowPos(h, new IntPtr(to), 0, 0, 0, 0, NoSize | NoMove | NoActivate);
            raised = was;
        }
    }
}
