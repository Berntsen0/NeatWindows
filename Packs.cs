// Large parts that are only downloaded when the user asks for them: the natural voices and the speech recognition of the AI
// assistant. And the second, unseen copy of this program that such a part runs in: an error in code that is not
// ours would end the program and leave its files hidden.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace NeatWindows
{
    // Each file has to be exactly the one that was tried with this version.
    class PackPart
    {
        public string Name, Address, Sum;
        public int Size;
        public string From;            // its place in the package that brings it
        public PackPart[] Holds;       // of a package: what is taken out of it. The package itself is not kept
    }

    class Pack
    {
        // Packs with the same folder share what has the same name, such as the engine of two languages.
        static readonly List<Pack> all = new List<Pack>();

        readonly PackPart[] parts, files;
        readonly string folder;
        volatile bool busy, cancelled;
        int percent;

        public Pack(string folder, params PackPart[] parts)
        {
            this.folder = folder;
            this.parts = parts;
            files = parts.SelectMany(p => p.Holds ?? new[] { p }).ToArray();
            lock (all) all.Add(this);
        }

        // Files that its program makes there while it runs.
        public string[] Scratch = { };

        public string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeatWindows", folder); } }

        public bool Busy { get { return busy; } }
        public int Percent { get { return percent; } }
        public string Problem { get; private set; }
        // What is still to be downloaded.
        public int Megabytes { get { return (int)Math.Ceiling(parts.Where(p => !Here(p)).Sum(p => (long)p.Size) / 1e6); } }

        // On the thread that started it: it came further, is complete, or failed.
        public event Action Changed;

        string Place(PackPart p) { return Path.Combine(Folder, p.Name); }

        bool Here(PackPart p)
        {
            if (p.Holds != null) return p.Holds.All(Here);
            var file = new FileInfo(Place(p));
            return file.Exists && file.Length == p.Size;
        }

        public bool Installed { get { return files.All(Here); } }

        // The DLLs that were taken out of packages, looked at before they are loaded. In: only what lies in this folder of the pack.
        public string[] Libraries(string within)
        {
            PackPart[] all = parts.Where(p => p.Holds != null).SelectMany(p => p.Holds).Where(p => (Path.GetDirectoryName(p.Name) ?? "") == within).ToArray();
            foreach (PackPart p in all)
                using (var file = File.OpenRead(Place(p)))
                    if (SumOf(file) != p.Sum) throw new InvalidDataException(p.Name + " is not the right file.");
            return all.Select(Place).ToArray();
        }

        static string SumOf(Stream s) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").ToLowerInvariant(); }

        public void Download()
        {
            if (busy) return;
            busy = true;
            cancelled = false;
            percent = 0;
            Problem = null;
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            Action tell = () => ui.BeginInvoke(new Action(() => { if (Changed != null) Changed(); }));
            new Thread(() =>
            {
                // An error on this thread would end the program and leave its files hidden.
                try { lock (string.Intern("NeatWindows pack " + folder)) Fetch(tell); }   // another one may be getting the same file
                catch (Exception ex) { if (!cancelled) Problem = "Not downloaded: " + ex.Message; }
                busy = false;
                tell();
            }) { IsBackground = true, Name = "Download" }.Start();
            tell();
        }

        public void Cancel() { cancelled = true; }

        void Fetch(Action tell)
        {
            Directory.CreateDirectory(Folder);
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            // What came in before a failure is kept.
            PackPart[] missing = parts.Where(p => !Here(p)).ToArray();
            long all = missing.Sum(p => (long)p.Size), done = 0;
            foreach (PackPart p in missing)
            {
                string to = Place(p), part = to + ".part";
                try
                {
                    var request = (HttpWebRequest)WebRequest.Create(p.Address);
                    request.UserAgent = "NeatWindows";
                    request.Timeout = request.ReadWriteTimeout = 60000;
                    using (var answer = request.GetResponse())
                    using (Stream from = answer.GetResponseStream())
                    using (var file = File.Create(part))
                    {
                        var piece = new byte[1 << 17];
                        for (int n; (n = from.Read(piece, 0, piece.Length)) > 0;)
                        {
                            if (cancelled) throw new OperationCanceledException();
                            if (file.Length + n > p.Size) throw new InvalidDataException(p.Name + " is not the right file.");
                            file.Write(piece, 0, n);
                            done += n;
                            int now = (int)(done * 100 / all);
                            if (now != percent) { percent = now; tell(); }
                        }
                        file.Position = 0;
                        if (SumOf(file) != p.Sum) throw new InvalidDataException(p.Name + " did not arrive complete, or is not the right file.");
                    }
                    if (p.Holds != null) Unpack(part, p.Holds);
                    else { File.Delete(to); File.Move(part, to); }
                }
                finally { File.Delete(part); }
            }
        }

        void Unpack(string package, PackPart[] holds)
        {
            using (var zip = new ZipArchive(File.OpenRead(package)))
                foreach (PackPart p in holds)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Place(p)));
                    using (Stream from = zip.GetEntry(p.From).Open())
                    using (var file = File.Create(Place(p))) from.CopyTo(file);
                }
        }

        // Windows holds on to a DLL for a moment after its program has ended. Waits for that, so not for the window thread.
        public void Remove()
        {
            for (int i = 0; ; i++)
                try { Delete(); return; }
                catch (Exception) { if (i == 20) throw; Thread.Sleep(100); }
        }

        // Only what is ours, and what no other one needs.
        void Delete()
        {
            if (!Directory.Exists(Folder)) return;
            Pack[] others;
            lock (all) others = all.Where(p => p != this && p.folder == folder && (p.busy || p.Installed)).ToArray();
            var kept = new HashSet<string>(others.SelectMany(p => p.parts.Concat(p.files)).Select(p => p.Name));
            foreach (string name in parts.Concat(files).Select(p => p.Name).Concat(Scratch).Where(n => !kept.Contains(n)))
                foreach (string end in new[] { "", ".part" })
                    if (File.Exists(Path.Combine(Folder, name) + end)) File.Delete(Path.Combine(Folder, name) + end);
            var folders = new HashSet<string> { Folder };   // also those with only folders in them
            foreach (PackPart part in files)
                for (string at = Path.GetDirectoryName(Place(part)); at.Length > Folder.Length; at = Path.GetDirectoryName(at)) folders.Add(at);
            foreach (string at in folders.OrderByDescending(d => d.Length))
                if (Directory.Exists(at) && !Directory.EnumerateFileSystemEntries(at).Any()) Directory.Delete(at);
        }
    }

    // The side that asks. The copy is started when it is first needed and ends after some minutes without work, because it
    // holds a lot in memory. What waits for an answer fails when the copy ends or takes too long, and never waits for ever.
    abstract class SecondCopy
    {
        const int Rest = 180000;       // milliseconds

        protected readonly object gate = new object();
        readonly Timer rest;
        volatile Process helper;

        protected SecondCopy() { rest = new Timer(delegate { if (Monitor.TryEnter(gate)) try { Close(); } finally { Monitor.Exit(gate); } }); }

        protected abstract string Arguments { get; }
        protected abstract int Longest { get; }                       // for one answer, or to start; milliseconds
        protected abstract bool Ready(int first);                     // the number that it says when it has started

        // So that the first answer comes sooner. Returns at once.
        public void Prepare()
        {
            ThreadPool.QueueUserWorkItem(delegate { try { lock (gate) Warm(); } catch (Exception) { } });
        }

        // The first that it is sent. Where Windows uses UTF-8 for consoles, .NET sends three bytes of its own before this.
        protected virtual void Greet() { }

        // It ended by itself.
        protected virtual void Died() { }

        protected virtual void Warm() { Start(); }

        // The gate has to be held for this and the next ones.
        protected virtual void Start()
        {
            Busy();
            if (helper != null)
            {
                if (!helper.HasExited) return;
                Died();
            }
            ProcessStartInfo program = Program();
            program.UseShellExecute = false;
            program.CreateNoWindow = program.RedirectStandardInput = program.RedirectStandardOutput = true;
            var p = new Process { StartInfo = program };
            p.Start();
            helper = p;
            Hello();
        }

        protected virtual ProcessStartInfo Program() { return new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, Arguments); }

        protected virtual void Hello()
        {
            if (!Ready(Number())) { Close(); throw new Exception("It could not be loaded."); }
            Greet();
        }

        protected void Busy() { rest.Change(Rest, Timeout.Infinite); }

        protected void Write(byte[] bytes)
        {
            Stream to = Asked().StandardInput.BaseStream;
            to.Write(bytes, 0, bytes.Length);
            to.Flush();
        }

        protected int Number() { return BitConverter.ToInt32(Read(4), 0); }

        protected byte[] Read(int size)
        {
            Process p = Asked();
            using (new Timer(delegate { End(p); }, null, Longest, Timeout.Infinite))
            {
                var bytes = new byte[size];
                for (int at = 0, n; at < size; at += n)
                    if ((n = p.StandardOutput.BaseStream.Read(bytes, at, size - at)) == 0) throw new EndOfStreamException();
                return bytes;
            }
        }

        Process Asked()
        {
            Process p = helper;
            if (p == null) throw new EndOfStreamException();   // closed meanwhile
            return p;
        }

        static void End(Process p) { try { p.Kill(); } catch (Exception) { } }

        // From any thread. What waits for it then fails.
        public void Close()
        {
            Process p = helper;
            helper = null;
            if (p != null) End(p);
        }

        // ---- For the copy itself

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);

        protected static void NoErrorWindows() { SetErrorMode(0x8003); }

        // By their full path, because Windows or another program can have files with the same names. Later ones find the earlier by name.
        protected static void Load(IEnumerable<string> libraries)
        {
            foreach (string path in libraries)
                if (LoadLibraryEx(path, IntPtr.Zero, 8 /* what it needs is beside it */) == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        }

        protected static void Answer(Stream output, byte[] bytes)
        {
            output.Write(bytes, 0, bytes.Length);
            output.Flush();
        }

        protected static void Answer(Stream output, int number) { Answer(output, BitConverter.GetBytes(number)); }

        protected static IntPtr Utf8(string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s + "\0");
            IntPtr p = Marshal.AllocHGlobal(b.Length);
            Marshal.Copy(b, 0, p, b.Length);
            return p;
        }
    }
}
