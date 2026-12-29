// Watches the keys of the hotkey, on a thread of its own. The folders must come at once, so it looks about 60
// times a second, all day long. A timer on the window thread does that too, but costs twenty times as much.
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Threading;

namespace NeatWindows
{
    class HotkeyWatch : IDisposable
    {
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        readonly Func<int[]> keys;
        readonly Action<bool, int> changed;
        readonly Action always;
        volatile bool stopped;

        // changed runs on the window thread when the keys go down together (true) and when one is let go (false). It also gets
        // for how many milliseconds they were down, or -1 if another key was pressed with them.
        // always runs every time, on this thread: only for what is quick and needs no window.
        public HotkeyWatch(Func<int[]> keys, Action<bool, int> changed, Action always)
        {
            this.keys = keys;
            this.changed = changed;
            this.always = always;
            new Thread(Watch) { IsBackground = true, Name = "Hotkey" }.Start();
        }

        public static bool Held(int[] keys)
        {
            foreach (int key in keys)
                if ((Native.GetAsyncKeyState(key) & 0x8000) == 0) return false;
            return true;
        }

        // Is any other key down, so that these are part of another shortcut?
        public static bool OthersDown(int[] keys)
        {
            for (int k = 8; k < 255; k++)   // below 8 are mouse buttons
            {
                if ((Native.GetAsyncKeyState(k) & 0x8000) == 0) continue;
                // Shift, Ctrl and Alt also report a left or right key; treat those as the same key.
                int general = k == 0xA0 || k == 0xA1 ? 0x10 : k == 0xA2 || k == 0xA3 ? 0x11 : k == 0xA4 || k == 0xA5 ? 0x12 : k;
                bool ours = keys.Contains(k) || keys.Contains(general)
                    || (k == 0x10 && (keys.Contains(0xA0) || keys.Contains(0xA1)))
                    || (k == 0x11 && (keys.Contains(0xA2) || keys.Contains(0xA3)))
                    || (k == 0x12 && (keys.Contains(0xA4) || keys.Contains(0xA5)));
                if (!ours) return true;
            }
            return false;
        }

        void Watch()
        {
            var clock = Stopwatch.StartNew();
            long since = 0;
            bool was = false, alone = false;
            while (!stopped)
            {
                // An error on this thread would end the program and leave its files hidden.
                try
                {
                    int[] wanted = keys();
                    bool now = Held(wanted);
                    if (now && !was) { since = clock.ElapsedMilliseconds; alone = true; }
                    if (now && alone) alone = !OthersDown(wanted);
                    if (now != was) ui.BeginInvoke(DispatcherPriority.Input, changed, now, alone ? (int)(clock.ElapsedMilliseconds - since) : -1);
                    was = now;
                    always();   // last, so that the hotkey works even if this fails
                }
                catch (Exception) { }
                Thread.Sleep(10);
            }
        }

        public void Dispose() { stopped = true; }
    }
}
