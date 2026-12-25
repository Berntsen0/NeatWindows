// Opens our Start menu instead of Windows' own: for the Windows key tapped by itself, and for a
// click on the Start button. Shortcuts such as Win+E work as before. Windows running as
// administrator do not let us see their keys, so there the usual Start menu opens.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    static class StartKeys
    {
        delegate IntPtr Hook(int code, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct KeyInfo { public int vk, scan, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct Spot { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct MouseInfo { public Spot at; public uint data, flags, time; public IntPtr extra; }

        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int type, Hook hook, IntPtr module, int thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Spot p);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int max);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        static readonly IntPtr Ours = new IntPtr(0x4E58);   // marks the keys we send ourselves
        static readonly Hook keyHook = OnKey, mouseHook = OnMouse;   // kept, so that they are not collected
        static IntPtr keys, mouse;
        static Dispatcher ui;
        static Action<bool> toggle;      // true when it was the mouse
        static Action outside;           // a click on a window that is not ours
        static volatile bool on;
        static uint self;

        static bool winDown, lone, buttonDown;
        static int downAt;

        // Both actions run on the calling thread.
        public static void Start(Action<bool> toggleMenu, Action clickOutside)
        {
            toggle = toggleMenu;
            outside = clickOutside;
            ui = Dispatcher.CurrentDispatcher;
            on = true;
            if (self != 0) return;
            self = (uint)Process.GetCurrentProcess().Id;
            // A thread of its own, so that keys and the mouse never wait while the program is busy.
            var thread = new Thread(() =>
            {
                IntPtr module = GetModuleHandle(null);
                keys = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, keyHook, module, 0);
                mouse = SetWindowsHookEx(14 /* WH_MOUSE_LL */, mouseHook, module, 0);
                Forms.Application.Run();
            });
            thread.IsBackground = true;
            thread.Start();
        }

        // The hooks stay, but let everything through.
        public static void Stop() { on = false; }

        public static void Dispose()
        {
            on = false;
            if (keys != IntPtr.Zero) UnhookWindowsHookEx(keys);
            if (mouse != IntPtr.Zero) UnhookWindowsHookEx(mouse);
            keys = mouse = IntPtr.Zero;
        }

        static IntPtr OnKey(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && on)
            {
                var info = (KeyInfo)Marshal.PtrToStructure(l, typeof(KeyInfo));
                if (info.extra != Ours)
                {
                    bool up = ((int)w & 1) != 0;   // WM_KEYUP 0x101, WM_SYSKEYUP 0x105
                    if (info.vk != 0x5B && info.vk != 0x5C) lone = false;
                    else if (!up)
                    {
                        // Held keys repeat. A long silence means the last release was never seen, as after Win+L.
                        if (!winDown || info.time - downAt > 2000)
                        {
                            winDown = true;
                            lone = !Held(0x10) && !Held(0x11) && !Held(0x12);
                        }
                        downAt = info.time;
                    }
                    else
                    {
                        bool open = winDown && lone;
                        winDown = lone = false;
                        if (open)
                        {
                            // Windows opens its own Start when Win goes down and up with nothing between.
                            // So this release is swallowed, and sent again after an unused key.
                            Send(0xFF, 0);
                            Send(0xFF, 2);
                            Send((byte)info.vk, 3 /* released, extended key */);
                            ui.BeginInvoke(new Action(() => toggle(false)));
                            return new IntPtr(1);
                        }
                    }
                }
            }
            return CallNextHookEx(keys, code, w, l);
        }

        static bool Held(int key) { return (Native.GetAsyncKeyState(key) & 0x8000) != 0; }

        static void Send(byte key, int flags) { keybd_event(key, 0, flags, Ours); }

        static IntPtr OnMouse(int code, IntPtr w, IntPtr l)
        {
            int message = (int)w;
            if (code >= 0 && on && (message == 0x201 || message == 0x202 || message == 0x204 || message == 0x205 || message == 0x207))
            {
                var info = (MouseInfo)Marshal.PtrToStructure(l, typeof(MouseInfo));
                bool swapped = Forms.SystemInformation.MouseButtonsSwapped;
                int down = swapped ? 0x204 : 0x201;
                if (message == down + 1 && buttonDown)
                {
                    buttonDown = false;
                    return new IntPtr(1);
                }
                if (message == 0x201 || message == 0x204 || message == 0x207)
                {
                    lone = false;   // Win+click is not a tap
                    IntPtr under = WindowFromPoint(info.at);
                    if (message == down && IsStartButton(under))
                    {
                        buttonDown = true;
                        // Without input of our own Windows may not let the menu take the keyboard.
                        Send(0xFF, 2);
                        ui.BeginInvoke(new Action(() => toggle(true)));
                        return new IntPtr(1);
                    }
                    uint pid;
                    GetWindowThreadProcessId(under, out pid);
                    if (pid != self) ui.BeginInvoke(outside);
                }
            }
            return CallNextHookEx(mouse, code, w, l);
        }

        static bool IsStartButton(IntPtr h)
        {
            if (ClassOf(h) != "Start") return false;
            string parent = ClassOf(GetParent(h));
            return parent == "Shell_TrayWnd" || parent == "Shell_SecondaryTrayWnd";
        }

        static string ClassOf(IntPtr h)
        {
            var name = new StringBuilder(64);
            GetClassName(h, name, 64);
            return name.ToString();
        }
    }
}
