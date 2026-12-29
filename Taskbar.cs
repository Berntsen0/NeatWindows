// Makes the Windows taskbar see-through. Uses an undocumented Windows call; Explorer undoes it now and
// then (when Start opens, after a restart), so it is applied again and again. Newer versions of
// Windows 11 need another way: see win11\ExplorerTaskbar.cs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    public class TaskbarOptions
    {
        public static readonly string[] Styles = { "normal", "clear", "blur" };

        public string style { get; set; }   // one of Styles
        public bool panel { get; set; }     // the quick panel icon by the clock
        public string start { get; set; }   // the Start menu: one of StartMenu.Styles
        public string city { get; set; }    // for the weather in that panel; empty means no weather
        public long lockedLayout { get; set; }   // keyboard layout handle; 0 means not locked
        public Dictionary<string, string> shortcutsBefore { get; set; }   // Windows' switching keys before the lock

        public TaskbarOptions Check()
        {
            style = Look.OneOf(Styles, style);
            start = Look.OneOf(StartMenu.Styles, start);
            city = (city ?? "").Trim();
            return this;
        }
    }

    static class Taskbar
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Accent { public int State, Flags; public uint Color; public int Animation; }

        [StructLayout(LayoutKind.Sequential)]
        struct Data { public int Attribute; public IntPtr Value; public int Size; }

        [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr window, ref Data data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern bool SendNotifyMessage(IntPtr window, int message, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Box box);

        static bool changed;   // only undo what this copy did

        public static void Apply(string style)
        {
            if (style == "normal") { Restore(); return; }
            changed = true;
            if (Platform.DressTaskbar(style)) return;
            var accent = new Accent { State = style == "blur" ? 3 : 2, Flags = 2, Color = 0x01000000 };
            ForEach(h => Set(h, accent));
        }

        public static void Restore()
        {
            if (!changed) return;
            changed = false;
            if (Platform.UndressTaskbar()) return;
            ForEach(h =>
            {
                Set(h, new Accent());
                SendNotifyMessage(h, 0x031A /* WM_THEMECHANGED: the taskbar repaints as usual */, IntPtr.Zero, IntPtr.Zero);
            });
        }

        // Where our windows beside the taskbar can be on a monitor, in WPF units. Windows leaves a taskbar out of the work area,
        // but not one that hides itself. This leaves out what is on screen of such a one now, or it would be covered.
        public static System.Windows.Rect Room(Forms.Screen screen)
        {
            Rectangle all = screen.Bounds, work = screen.WorkingArea;
            int left = work.Left, top = work.Top, right = work.Right, bottom = work.Bottom;
            ForEach(h =>
            {
                Box b;
                if (!GetWindowRect(h, out b)) return;
                Rectangle bar = Rectangle.Intersect(all, Rectangle.FromLTRB(b.Left, b.Top, b.Right, b.Bottom));
                if (bar.Width <= 8 || bar.Height <= 8) return;   // on another monitor, or hidden: 2 pixels of it stay
                if (bar.Width > bar.Height)
                {
                    if (bar.Top <= all.Top) top = Math.Max(top, bar.Bottom);
                    else bottom = Math.Min(bottom, bar.Top);
                }
                else if (bar.Left <= all.Left) left = Math.Max(left, bar.Right);
                else right = Math.Min(right, bar.Left);
            });
            double scale = Glass.Scale();
            return new System.Windows.Rect(left / scale, top / scale, (right - left) / scale, (bottom - top) / scale);
        }

        static void ForEach(Action<IntPtr> act)
        {
            foreach (string cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })   // main screen, other screens
                for (IntPtr h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, cls, null); h != IntPtr.Zero; h = FindWindowEx(IntPtr.Zero, h, cls, null))
                    act(h);
        }

        static void Set(IntPtr window, Accent accent)
        {
            IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Accent)));
            try
            {
                Marshal.StructureToPtr(accent, p, false);
                var data = new Data { Attribute = 19 /* WCA_ACCENT_POLICY */, Value = p, Size = Marshal.SizeOf(typeof(Accent)) };
                SetWindowCompositionAttribute(window, ref data);
            }
            finally { Marshal.FreeHGlobal(p); }
        }
    }
}
