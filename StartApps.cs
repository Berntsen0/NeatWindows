// The apps for our Start menu: the shortcuts in the two Start Menu folders, with their
// folders, and the Store apps, which have no shortcut there.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace NeatWindows
{
    class StartApp
    {
        public string Name;
        public string Path;           // a shortcut or a folder; for a Store app its ID
        public bool Store;
        public bool Program;          // starts a program, not a help file or web page; only filled for new ones
        public DateTime Added;
        public List<StartApp> Children;   // null for an app
        public Folder Folder;         // the folder on the desktop it is in, or null for an installed app
        public string Place;          // only of a file found anywhere on the PC (FileIndex): the path it is in,
        public string Kind;           // and its extension, or \ for a folder

        // The heading it is listed under, as in Windows: & for signs, # for digits.
        public string Letter
        {
            get
            {
                char c = Name.Length == 0 ? '&' : char.ToUpper(Name[0]);
                return char.IsLetter(c) ? c.ToString() : char.IsDigit(c) ? "#" : "&";
            }
        }

        public static int Order(StartApp a, StartApp b)
        {
            int group = Group(a).CompareTo(Group(b));
            return group != 0 ? group : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        }

        static int Group(StartApp a) { return a.Letter == "&" ? 0 : a.Letter == "#" ? 1 : 2; }
    }

    static class StartApps
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileInfoW
        {
            public IntPtr Icon;
            public int Index;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref FileInfoW info, int size, uint flags);

        static volatile List<StartApp> all;
        static readonly object gate = new object();
        static bool loading;
        static Action waiting;

        // Reads the list again in the background, so that nothing waits for it. Then calls done, on that thread.
        public static void Refresh(Action done = null)
        {
            lock (gate)
            {
                waiting += done;
                if (loading) return;
                loading = true;
            }
            var thread = new Thread(() =>
            {
                try { all = Read(); }
                catch (Exception) { }
                Action tell;
                lock (gate)
                {
                    loading = false;
                    tell = waiting;
                    waiting = null;
                }
                if (tell != null) tell();
            });
            thread.SetApartmentState(ApartmentState.STA);   // the shell asks for it
            thread.IsBackground = true;
            thread.Start();
        }

        // The last list read; empty if there is none yet.
        public static List<StartApp> Known { get { return all ?? new List<StartApp>(); } }

        // The same, but waits for the first one.
        public static List<StartApp> All
        {
            get
            {
                for (int i = 0; all == null && i < 300; i++)
                {
                    Refresh();
                    Thread.Sleep(10);
                }
                return Known;
            }
        }

        // Every app, those in folders too.
        public static IEnumerable<StartApp> Flat(IEnumerable<StartApp> list)
        {
            foreach (StartApp a in list)
                if (a.Children == null) yield return a;
                else foreach (StartApp child in Flat(a.Children)) yield return child;
        }

        static List<StartApp> Read()
        {
            var top = new List<StartApp>();
            Add(top, Environment.GetFolderPath(Environment.SpecialFolder.Programs));
            Add(top, Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms));
            try { AddStoreApps(top); }
            catch (Exception) { }   // without them the menu still works
            Sort(top);
            MarkPrograms(top);
            return top;
        }

        static void Add(List<StartApp> into, string dir)
        {
            if (!Directory.Exists(dir)) return;
            try
            {
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    string name = DisplayName(sub);
                    StartApp folder = into.FirstOrDefault(a => a.Children != null && Same(a.Name, name));
                    if (folder == null) folder = new StartApp { Name = name, Path = sub, Children = new List<StartApp>() };
                    Add(folder.Children, sub);
                    if (folder.Children.Count > 0 && !into.Contains(folder)) into.Add(folder);
                }
                foreach (string file in Directory.GetFiles(dir))
                {
                    string ext = System.IO.Path.GetExtension(file).ToLowerInvariant();
                    if (ext != ".lnk" && ext != ".url" && ext != ".appref-ms") continue;
                    string name = DisplayName(file);
                    if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - ext.Length);
                    if (into.Any(a => a.Children == null && Same(a.Name, name))) continue;   // in both Start Menu folders
                    into.Add(new StartApp { Name = name, Path = file, Added = File.GetCreationTime(file) });
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static void AddStoreApps(List<StartApp> top)
        {
            var named = new HashSet<string>(Flat(top).Select(a => a.Name), StringComparer.CurrentCultureIgnoreCase);
            // Only this thread may use this class and the one in MarkPrograms with dynamic. If the window thread did so first,
            // each call here would wait until that thread has nothing to do.
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
            {
                string id = item.Path, name = item.Name;
                // Only Store apps have a ! in their ID; the others are the shortcuts read above.
                if (id.IndexOf('!') < 0 || !named.Add(name)) continue;
                top.Add(new StartApp { Name = name, Path = id, Store = true });
            }
        }

        static void MarkPrograms(List<StartApp> top)
        {
            DateTime since = DateTime.Now.AddDays(-7);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            foreach (StartApp a in Flat(top).Where(a => !a.Store && a.Added > since && a.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)))
                try
                {
                    string target = shell.CreateShortcut(a.Path).TargetPath;
                    a.Program = target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception) { }
        }

        static void Sort(List<StartApp> list)
        {
            list.Sort(StartApp.Order);
            foreach (StartApp a in list) if (a.Children != null) Sort(a.Children);
        }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase); }

        // The name Explorer shows, which may be translated.
        static string DisplayName(string path)
        {
            var info = new FileInfoW();
            SHGetFileInfoW(path, 0, ref info, Marshal.SizeOf(typeof(FileInfoW)), 0x200 /* SHGFI_DISPLAYNAME */);
            return string.IsNullOrEmpty(info.Name) ? System.IO.Path.GetFileName(path) : info.Name;
        }
    }
}
