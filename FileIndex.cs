// The names of almost all files on this PC, for a search that starts with "!". They are read from the drives when they are
// first needed, with ordinary rights, and forgotten some minutes after the last search. Nothing is saved.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace NeatWindows
{
    static class FileIndex
    {
        [StructLayout(LayoutKind.Sequential, Pack = 4, CharSet = CharSet.Unicode)]
        struct Entry
        {
            public int Attributes;
            public long Created, Read, Written;
            public int SizeHigh, SizeLow, Tag, Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Short;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindFirstFileExW(string path, int level, out Entry entry, int kind, IntPtr filter, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool FindNextFileW(IntPtr find, out Entry entry);
        [DllImport("kernel32.dll")] static extern bool SetThreadErrorMode(int mode, out int before);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr find);

        // One folder. The names in it are one text, which takes far less memory than a million small ones. After each name
        // comes a sign that no name can have: \ after a folder, | after a file.
        class Place
        {
            public Place Parent;
            public string Name;        // of a drive: C:\
            public string Names = "";
            public int Depth;
            public bool Low;           // belongs to Windows or a program, so it comes after the user's own files

            public string Path { get { return Parent == null ? Name : Parent.Path + Name + "\\"; } }
        }

        class Drive
        {
            public string Root;
            public readonly List<Place> Found = new List<Place>();   // lock it
            public volatile Place[] All;       // once everything was read
            public Place[] Before;             // from the time before, used until then
            public int ReadAt;                 // when that was, as Environment.TickCount
            public volatile bool Stop;
        }

        public class Result
        {
            public List<StartApp> Files = new List<StartApp>();
            public bool More;                  // drives are still being read
        }

        class Hit { public Place In; public int Start, Length; public long Order; }

        const int Most = 100, Readers = 3 /* threads for each drive */, Old = 60000, Keep = 5 * 60000 /* milliseconds */;

        static readonly object door = new object();
        static List<Drive> drives;
        static readonly Timer forget = new Timer(delegate { Forget(); });

        // ---- Reading the drives ----

        // Starts reading if that was not done yet, or too long ago. What was read before is used until then.
        static List<Drive> Drives()
        {
            lock (door)
            {
                forget.Change(Keep, Timeout.Infinite);
                if (drives != null && !drives.All(d => d.All != null && unchecked(Environment.TickCount - d.ReadAt) > Old)) return drives;
                List<Drive> before = drives ?? new List<Drive>();
                drives = new List<Drive>();
                // Not those on the network: reading one can take hours, and its server can be off.
                foreach (DriveInfo d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable))
                {
                    Drive old = before.FirstOrDefault(b => b.Root == d.Name);
                    var drive = new Drive { Root = d.Name, Before = old == null ? null : old.All };
                    drives.Add(drive);
                    // A thread for each, so that a slow drive does not hold up the others.
                    Background(() => Read(drive));
                }
                return drives;
            }
        }

        static void Forget()
        {
            lock (door)
            {
                if (drives != null) foreach (Drive d in drives) d.Stop = true;
                drives = null;
            }
            GC.Collect();   // else the memory can stay in use for hours, because the program does so little
        }

        static Thread Background(Action work)
        {
            var t = new Thread(() =>
            {
                int before;
                SetThreadErrorMode(1, out before);   // else Windows asks for a disk if a card reader is empty
                // An error on this thread would end the program and leave its files hidden.
                try { work(); }
                catch (Exception) { }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Names of all files" };
            t.Start();
            return t;
        }

        static void Read(Drive drive)
        {
            var todo = new Stack<Place>();
            todo.Push(new Place { Name = drive.Root });
            int busy = 0;
            Action reader = () =>
            {
                for (;;)
                {
                    Place place;
                    lock (todo)
                    {
                        while (todo.Count == 0 && busy > 0) Monitor.Wait(todo);
                        if (todo.Count == 0 || drive.Stop) return;
                        place = todo.Pop();
                        busy++;
                    }
                    var inside = new List<Place>();
                    try { ReadOne(place, inside); }
                    catch (Exception) { }
                    lock (drive.Found) drive.Found.Add(place);
                    lock (todo)
                    {
                        foreach (Place p in inside) todo.Push(p);
                        busy--;
                        Monitor.PulseAll(todo);
                    }
                }
            };
            foreach (Thread t in Enumerable.Range(0, Readers).Select(i => Background(reader)).ToList()) t.Join();
            drive.ReadAt = Environment.TickCount;
            lock (drive.Found) drive.All = drive.Found.ToArray();
            drive.Before = null;
        }

        static void ReadOne(Place place, List<Place> inside)
        {
            Entry e;
            IntPtr find = FindFirstFileExW(@"\\?\" + place.Path + "*", 1 /* no short names */, out e, 0, IntPtr.Zero, 2 /* many at a time */);
            if (find == new IntPtr(-1)) return;   // no right to look in it, or gone
            var names = new StringBuilder();
            try
            {
                do
                {
                    if (e.Name == "." || e.Name == "..") continue;
                    bool folder = (e.Attributes & 0x10) != 0;
                    names.Append(e.Name).Append(folder ? '\\' : '|');
                    // A link to another folder is listed but not followed: that one is read in its own place, and links can
                    // go round in circles. A folder of OneDrive has the first mark too, but not the second.
                    if (!folder || (e.Attributes & 0x400) != 0 && (e.Tag & 0x20000000) != 0 || Skipped(place, e.Name)) continue;
                    inside.Add(new Place { Parent = place, Name = e.Name, Depth = place.Depth + 1, Low = place.Low || IsLow(e.Name) });
                }
                while (FindNextFileW(find, out e));
            }
            finally { FindClose(find); }
            place.Names = names.ToString();
        }

        static bool Is(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        // The Recycle Bin has made-up names, and WinSxS is Windows' store of spare copies of its own files.
        static bool Skipped(Place place, string name)
        {
            return place.Depth == 0 && Is(name, "$Recycle.Bin") || place.Depth == 1 && Is(name, "WinSxS") && Is(place.Name, "Windows");
        }

        static bool IsLow(string name)
        {
            return Is(name, "Windows") || Is(name, "ProgramData") || Is(name, "AppData") || Is(name, "Program Files")
                || Is(name, "Program Files (x86)") || Is(name, "node_modules") || name[0] == '$' || name[0] == '.';
        }

        // ---- Finding names ----

        static readonly char[] plain = Plain();

        // For each letter the small one without accent, so that e finds É. Far faster than comparing by the rules of a language.
        static char[] Plain()
        {
            var all = new char[65536];
            for (int i = 0; i < all.Length; i++)
            {
                char c = char.ToLowerInvariant((char)i);
                if (c > 127 && char.IsLetter(c))
                {
                    string parts = c.ToString().Normalize(NormalizationForm.FormD);
                    if (parts.Length > 1 && char.GetUnicodeCategory(parts[1]) == UnicodeCategory.NonSpacingMark) c = parts[0];
                }
                all[i] = c;
            }
            return all;
        }

        // What was typed: words of the name, and what narrows the search down.
        public class Wish
        {
            public string[] Words;
            public string Under;               // only in this drive or folder: E:\ or E:\Photos\2. Null for everywhere
            public bool Folders;               // only folders

            // e:\ or e:\photos looks only there, in quotes if it has spaces. A \ after a word finds only folders.
            public Wish(string typed)
            {
                var words = new List<string>();
                var word = new StringBuilder();
                bool quoted = false;
                foreach (char c in typed.Replace('/', '\\') + " ")
                {
                    if (c == '"') { quoted = !quoted; continue; }
                    if (c != ' ' || quoted) { word.Append(c); continue; }
                    Take(word.ToString(), words);
                    word.Clear();
                }
                Take(word.ToString().Trim(), words);   // a quote that was not closed yet
                Words = words.ToArray();
            }

            void Take(string word, List<string> words)
            {
                if (word.Length > 1 && word[1] == ':' && char.IsLetter(word[0]))
                {
                    Under = word.Length == 2 ? word + "\\" : word;
                    return;
                }
                if (word.EndsWith("\\")) Folders = true;
                word = word.Trim('\\', '*');   // *.pdf is .pdf
                if (word.Length > 0) words.Add(new string(word.Select(c => plain[c]).ToArray()));
            }

            public bool On(string root) { return Under == null || Under.StartsWith(root, StringComparison.OrdinalIgnoreCase); }
        }

        // Is it the folder, or somewhere in it? Path is the names from the drive down. Of the last one the start is enough,
        // unless a \ came after it: so it already works while it is typed.
        static bool IsIn(Place place, string[] path, bool closed)
        {
            if (place.Depth < path.Length) return false;
            while (place.Depth > path.Length) place = place.Parent;
            for (int i = path.Length - 1; i >= 0; i--, place = place.Parent)
                if (closed || i < path.Length - 1 ? !Is(place.Name, path[i]) : !place.Name.StartsWith(path[i], StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        // The best files and folders whose name fits. Takes a moment, so not on the window thread. Null if it was given up.
        public static Result Find(string wanted, Func<bool> givenUp)
        {
            var places = new List<Place[]>();
            var result = new Result();
            var wish = new Wish(wanted);
            foreach (Drive d in Drives().Where(d => wish.On(d.Root)))
            {
                Place[] all = d.All;
                if (all == null)
                {
                    result.More = true;
                    all = d.Before;
                    if (all == null) lock (d.Found) all = d.Found.ToArray();
                }
                places.Add(all);
            }
            result.Files = Best(places, wish, givenUp);
            return result.Files == null ? null : result;
        }

        static List<StartApp> Best(List<Place[]> places, Wish wish, Func<bool> givenUp)
        {
            string[] words = wish.Words;
            string whole = string.Join(" ", words);
            var hits = new List<Hit>();
            if (words.Length == 0) return new List<StartApp>();
            long limit = long.MaxValue;
            foreach (Place[] some in places)
            {
                if (some.Length == 0) continue;
                Place root = some[0];
                while (root.Parent != null) root = root.Parent;
                if (!wish.On(root.Name)) continue;
                string[] path = wish.Under == null ? new string[0]
                    : wish.Under.Substring(root.Name.Length).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
                bool closed = wish.Under != null && wish.Under.EndsWith("\\");
                for (int n = 0; n < some.Length; n++)
                {
                    if ((n & 1023) == 0 && givenUp()) return null;
                    Place place = some[n];
                    if (path.Length > 0 && !IsIn(place, path, closed)) continue;
                    string names = place.Names;
                    for (int start = 0, end; start < names.Length; start = end + 1)
                    {
                        end = start;
                        while (names[end] != '\\' && names[end] != '|') end++;
                        if (wish.Folders && names[end] != '\\') continue;
                        int rank = Rank(names, start, end, whole, words);
                        if (rank < 0) continue;
                        // Then the shorter name, and the one that is less deep.
                        long order = ((rank + (place.Low ? 3L : 0L)) * 1000 + (end - start)) * 100000 + place.Depth;
                        if (order > limit) continue;
                        hits.Add(new Hit { In = place, Start = start, Length = end - start, Order = order });
                        if (hits.Count < 20 * Most) continue;
                        hits = hits.OrderBy(h => h.Order).Take(Most).ToList();
                        limit = hits[Most - 1].Order;
                    }
                }
            }
            return hits.Select(h => new { h.Order, App = Make(h) }).OrderBy(h => h.Order).ThenBy(h => h.App.Path, StringComparer.OrdinalIgnoreCase)
                .Take(Most).Select(h => h.App).ToList();
        }

        static StartApp Make(Hit h)
        {
            string name = h.In.Names.Substring(h.Start, h.Length), where = h.In.Path;
            bool folder = h.In.Names[h.Start + h.Length] == '\\';
            int dot = name.LastIndexOf('.');
            return new StartApp { Name = name, Path = where + name, Place = where, Kind = folder ? "\\" : dot < 0 ? "." : name.Substring(dot).ToLowerInvariant() };
        }

        // How well the name between start and end fits: 0 is best, -1 does not fit. As in Finder.Rank, but without first
        // letters: among a million names those always fit something.
        static int Rank(string names, int start, int end, string whole, string[] words)
        {
            int worst = 0;
            foreach (string w in words)
            {
                int at = At(names, start, end, w);
                if (at < 0) return -1;
                worst = Math.Max(worst, at);
            }
            int all = words.Length == 1 ? worst : At(names, start, end, whole);
            if (all < 0) return worst < 2 ? 3 : 4;
            if (all > 0) return all + 1;
            int after = start + whole.Length;   // is it the whole name, or all of it before the extension?
            return after == end || names[after] == '.' && names.IndexOf('.', after + 1, end - after - 1) < 0 ? 0 : 1;
        }

        // 0 if the name starts with it, 1 if a word in it does, 2 if it is somewhere else, -1 if it is not there.
        static int At(string names, int start, int end, string wanted)
        {
            int best = -1;
            char first = wanted[0];
            for (int i = start; i <= end - wanted.Length; i++)
            {
                if (plain[names[i]] != first) continue;
                int k = 1;
                while (k < wanted.Length && plain[names[i + k]] == wanted[k]) k++;
                if (k < wanted.Length) continue;
                if (i == start) return 0;
                char c = names[i], before = names[i - 1];
                if (!char.IsLetterOrDigit(before) || char.IsUpper(c) && char.IsLower(before) || char.IsDigit(c) && !char.IsDigit(before)) return 1;
                best = 2;
            }
            return best;
        }
    }
}
