// What NeatWindows does its own way on Windows 10.
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace NeatWindows
{
    static class Platform
    {
        public const int Windows = 10;

        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int max);

        // Is this click, on the window "under", a click on the Start button?
        public static bool IsStartButton(IntPtr under, int x, int y)
        {
            if (ClassOf(under) != "Start") return false;
            string parent = ClassOf(GetParent(under));
            return parent == "Shell_TrayWnd" || parent == "Shell_SecondaryTrayWnd";
        }

        // The Start button is at the left end of the taskbar.
        public static bool StartInMiddle { get { return false; } }

        // Windows 10 needs nothing special for these: Taskbar.cs does it.
        public static bool DressTaskbar(string style) { return false; }
        public static bool UndressTaskbar() { return false; }
        public static string TaskbarProblem { get { return null; } }
        public static void RemoveTaskbarFiles() { }

        public static bool IsTrayOverflow(string cls) { return cls == "NotifyIconOverflowWindow"; }

        // Does Windows forget where the user put the second icon of a program by the clock?
        public static bool ForgetsIcons { get { return true; } }

        static string ClassOf(IntPtr h)
        {
            var name = new StringBuilder(64);
            GetClassName(h, name, 64);
            return name.ToString();
        }
    }
}
