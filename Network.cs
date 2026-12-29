// Files on other computers: shared folders and mapped drives. A server that is off makes every question about its files
// wait for 20 seconds or more. So those are asked on a thread of their own, one for each server or drive.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace NeatWindows
{
    static class Network
    {
        class Place
        {
            public readonly Queue<Action> Work = new Queue<Action>();
            public bool Running, Asked, Answers;
            public int At;             // when it was last asked, as Environment.TickCount

            public bool Fresh { get { return Asked && unchecked(Environment.TickCount - At) < 10000; } }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint GetDriveType(string root);

        static readonly Dictionary<string, Place> places = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);
        [ThreadStatic] static bool mayWait;

        // Is it on another computer, and is this a thread that must not wait for one?
        public static bool Away(string path) { return !mayWait && Root(path) != null; }

        // The shared folder (\\server\share) or mapped drive (Z:\) it is on. Null for a file of this PC.
        static string Root(string path)
        {
            if (path == null || path.Length < 3) return null;
            path = path.Replace('/', '\\');
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path.Substring(8);
            else if (path.StartsWith(@"\\?\")) path = path.Substring(4);
            if (path.StartsWith(@"\\"))
            {
                int server = path.IndexOf('\\', 2), share = server < 0 ? -1 : path.IndexOf('\\', server + 1);
                return share < 0 ? path : path.Substring(0, share);
            }
            if (path.Length < 2 || path[1] != ':') return null;
            string root = path.Substring(0, 2) + "\\";
            return GetDriveType(root) == 4 /* DRIVE_REMOTE */ ? root : null;
        }

        // Did its server answer in the last seconds, so that looking at the file does not take long? False says nothing
        // about the file: it may well be there. True for files of this PC. Takes no longer than wait, in milliseconds.
        public static bool Answers(string path, int wait = 0)
        {
            string root = Root(path);
            if (root == null) return true;
            bool? last = Last(root);
            if (last == null && wait > 0)
            {
                var done = new ManualResetEvent(false);
                Do(path, () => done.Set());
                done.WaitOne(wait);
                last = Last(root);
            }
            return last == true;
        }

        // Did it answer in the last seconds? Null if it was not asked then.
        static bool? Last(string root)
        {
            lock (places)
            {
                Place p;
                return places.TryGetValue(root, out p) && p.Fresh ? p.Answers : (bool?)null;
            }
        }

        // Runs work on the thread for the place that a file is on, which may wait. Not at all if that place does not answer.
        public static void Do(string path, Action work)
        {
            string root = Root(path);
            if (root == null) { work(); return; }
            lock (places)
            {
                Place p;
                if (!places.TryGetValue(root, out p)) places[root] = p = new Place();
                if (p.Fresh && !p.Answers || p.Work.Contains(work)) return;
                p.Work.Enqueue(work);
                if (p.Running) return;
                p.Running = true;
                var t = new Thread(() => Run(root, p)) { IsBackground = true, Name = "Files on " + root };
                t.SetApartmentState(ApartmentState.STA);   // Windows' own code for icons needs that
                t.Start();
            }
        }

        // Starts a file, and then says on this thread how that went: null, or what went wrong. If it is on the network and
        // its server is off, Windows tries for up to a minute. That is left to another thread after one second, which is
        // enough for a server that is on. Until then this one waits: the new program gets the front from the window that has it.
        public static void Start(ProcessStartInfo info, Action<Exception> then)
        {
            Func<Exception> start = () =>
            {
                try
                {
                    // Some games need this. It fails if the settings file was edited by hand and this is no path at all.
                    if (Path.IsPathRooted(info.FileName)) info.WorkingDirectory = Path.GetDirectoryName(info.FileName);
                    Process.Start(info);
                    return null;
                }
                catch (Exception ex) { return ex; }
            };
            if (!Icons.Away(info.FileName)) { then(start()); return; }
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            var other = new Thread(() => { Exception wrong = start(); ui.BeginInvoke(new Action(() => then(wrong))); }) { IsBackground = true };
            other.SetApartmentState(ApartmentState.STA);
            other.Start();
            other.Join(1000);
        }

        static void Run(string root, Place p)
        {
            mayWait = true;
            for (;;)
            {
                // Again after ten seconds: it can go away while there is still work.
                if (!p.Fresh)
                {
                    bool answers = Directory.Exists(root);
                    lock (places)
                    {
                        p.Answers = answers;
                        p.At = Environment.TickCount;
                        p.Asked = true;
                    }
                }
                Action work;
                lock (places)
                {
                    if (!p.Answers) p.Work.Clear();
                    if (p.Work.Count == 0) { p.Running = false; return; }
                    work = p.Work.Dequeue();
                }
                // An error on this thread would end the program and leave its files hidden.
                try { work(); }
                catch (Exception) { }
            }
        }
    }
}
