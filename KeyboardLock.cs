// Holds the keyboard layout. Windows has no such setting, so three things work together:
// its switching shortcuts are turned off, Win+Space is swallowed, and any window that
// still changes layout is told to change back.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NeatWindows
{
    static class KeyboardLock
    {
        delegate IntPtr Hook(int code, IntPtr w, IntPtr l);

        [StructLayout(LayoutKind.Sequential)]
        struct ThreadInfo
        {
            public int Size, Flags;
            public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int type, Hook hook, IntPtr module, int thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, IntPtr id);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(int thread, ref ThreadInfo info);
        [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(int thread);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int param, IntPtr value, int flags);

        const string ToggleKey = @"Keyboard Layout\Toggle";
        static readonly string[] Names = { "Hotkey", "Language Hotkey", "Layout Hotkey" };

        static readonly Hook hook = OnKey;   // kept, so that it is not collected while Windows uses it
        static IntPtr installed;
        static long asked;

        // What the shortcuts are now, to put back later. An empty text means not set.
        public static Dictionary<string, string> ReadShortcuts()
        {
            var values = new Dictionary<string, string>();
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(ToggleKey))
                foreach (string name in Names)
                    values[name] = key == null ? "" : key.GetValue(name) as string ?? "";
            return values;
        }

        public static void Start()
        {
            var off = new Dictionary<string, string>();
            foreach (string name in Names) off[name] = "3";   // 3 = no shortcut
            WriteShortcuts(off);
            if (installed == IntPtr.Zero)
                installed = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, hook, GetModuleHandle(null), 0);
        }

        public static void Stop(Dictionary<string, string> before)
        {
            if (installed != IntPtr.Zero) UnhookWindowsHookEx(installed);
            installed = IntPtr.Zero;
            if (before != null) WriteShortcuts(before);
        }

        static void WriteShortcuts(Dictionary<string, string> values)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(ToggleKey))
                foreach (var v in values)
                    if (v.Value.Length == 0) key.DeleteValue(v.Key, false);
                    else key.SetValue(v.Key, v.Value);
            SystemParametersInfo(0x005B /* SPI_SETLANGTOGGLE: read them again */, 0, IntPtr.Zero, 2);
        }

        static IntPtr OnKey(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && Marshal.ReadInt32(l) == 0x20 /* Space */
                && ((GetAsyncKeyState(0x5B) | GetAsyncKeyState(0x5C)) & 0x8000) != 0)
            {
                keybd_event(0xFF, 0, 2, IntPtr.Zero);   // an unused key, so that letting go of Win does not open Start
                return (IntPtr)1;
            }
            return CallNextHookEx(installed, code, w, l);
        }

        // Call often: puts the layout back in the window being typed in.
        public static void Keep(IntPtr layout)
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero) return;
            var info = new ThreadInfo { Size = Marshal.SizeOf(typeof(ThreadInfo)) };
            if (GetGUIThreadInfo(GetWindowThreadProcessId(window, IntPtr.Zero), ref info) && info.Focus != IntPtr.Zero)
                window = info.Focus;   // store apps type in another thread than their frame
            IntPtr now = GetKeyboardLayout(GetWindowThreadProcessId(window, IntPtr.Zero));
            if (now == IntPtr.Zero || now == layout || DateTime.UtcNow.Ticks - asked < TimeSpan.TicksPerMillisecond * 50) return;
            asked = DateTime.UtcNow.Ticks;
            PostMessage(window, 0x0050 /* WM_INPUTLANGCHANGEREQUEST */, IntPtr.Zero, layout);
        }
    }
}
