// Makes the Windows taskbar see-through. Uses an undocumented Windows call; Explorer undoes it now and
// then (when Start opens, after a restart), so it is applied again and again. Newer versions of
// Windows 11 need another way: see win11\ExplorerTaskbar.cs.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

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
