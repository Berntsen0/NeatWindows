// What NeatWindows does its own way on Windows 11.
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace NeatWindows
{
    static class Platform
    {
        public const int Windows = 11;

        [StructLayout(LayoutKind.Sequential)] struct Box { public int left, top, right, bottom; }
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint what);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box box);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int max);

        // Is this click, on the window "under", a click on the Start button? Windows 11 draws its own
        // button, but keeps the old window of class Start, unseen, in the same place.
        public static bool IsStartButton(IntPtr under, int x, int y)
        {
            IntPtr bar = GetAncestor(under, 2 /* GA_ROOT */);
            var name = new StringBuilder(64);
            GetClassName(bar, name, 64);
            if (name.ToString() != "Shell_TrayWnd" && name.ToString() != "Shell_SecondaryTrayWnd") return false;
            IntPtr start = FindWindowEx(bar, IntPtr.Zero, "Start", null);
            Box b;
            return start != IntPtr.Zero && GetWindowRect(start, out b)
                && x >= b.left && x < b.right && y >= b.top && y < b.bottom;
        }

        // In the middle of the taskbar, unless the user chose the left in Windows' settings.
        public static bool StartInMiddle
        {
            get
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"))
                    return key == null || !0.Equals(key.GetValue("TaskbarAl"));
            }
        }

        // From build 22621 Windows draws its own background over the taskbar, so the way of Taskbar.cs does
        // nothing. These say whether they did it.
        static bool DrawnByXaml { get { return WindowsVersion.Build >= 22621; } }

        public static bool DressTaskbar(string style)
        {
            if (DrawnByXaml) ExplorerTaskbar.Apply(style);
            return DrawnByXaml;
        }

        public static bool UndressTaskbar()
        {
            if (DrawnByXaml) ExplorerTaskbar.Restore();
            return DrawnByXaml;
        }

        public static string TaskbarProblem { get { return ExplorerTaskbar.Problem; } }

        public static void RemoveTaskbarFiles() { ExplorerTaskbar.RemoveFiles(); }

        public static bool IsTrayOverflow(string cls) { return cls == "TopLevelWindowForOverflowXamlIsland"; }

        // Does Windows forget where the user put the second icon of a program by the clock?
        public static bool ForgetsIcons { get { return false; } }
    }
}
