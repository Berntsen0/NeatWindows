// Hiding, restoring and keeping track of files that were put in a folder.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace NeatWindows
{
    // Finds a file again after it was moved or renamed, through its NTFS file ID.
    static class FileIds
    {
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct FileIdDescriptor
        {
            [FieldOffset(0)] public int Size;
            [FieldOffset(4)] public int Type;
            [FieldOffset(8)] public ulong Id;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle h, [Out] byte[] info);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern SafeFileHandle OpenFileById(SafeFileHandle volume, ref FileIdDescriptor id, uint access, uint share, IntPtr security, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle h, StringBuilder path, uint size, uint flags);

        const uint ReadAttributes = 0x80, ShareAll = 7, OpenExisting = 3;
        const uint BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;

        static bool Query(string path, out uint volume, out ulong index)
        {
            volume = 0;
            index = 0;
            using (SafeFileHandle h = CreateFile(path, ReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero))
            {
                byte[] info = new byte[52];   // BY_HANDLE_FILE_INFORMATION
                if (h.IsInvalid || !GetFileInformationByHandle(h, info)) return false;
                volume = BitConverter.ToUInt32(info, 28);
                index = ((ulong)BitConverter.ToUInt32(info, 44) << 32) | BitConverter.ToUInt32(info, 48);
                return true;
            }
        }

        // "C:\|volume serial|file index", or null when the file has no usable ID.
        public static string Of(string path)
        {
            if (path.StartsWith(@"\\")) return null;   // network paths could block, and have no stable ID
            uint volume;
            ulong index;
            if (!Query(path, out volume, out index) || index == 0) return null;
            return Path.GetPathRoot(path) + "|" + volume.ToString("x8") + "|" + index.ToString("x16");
        }

        // Where the file is now, or null. Can be a path inside the Recycle Bin.
        public static string Find(string id)
        {
            string[] p = (id ?? "").Split('|');
            uint volume;
            ulong unused, index;
            if (p.Length != 3 || !ulong.TryParse(p[2], System.Globalization.NumberStyles.HexNumber, null, out index)) return null;
            if (!Query(p[0], out volume, out unused) || volume.ToString("x8") != p[1]) return null;
            using (SafeFileHandle root = CreateFile(p[0], ReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero))
            {
                if (root.IsInvalid) return null;
                FileIdDescriptor d = new FileIdDescriptor { Size = 24, Type = 0, Id = index };
                using (SafeFileHandle h = OpenFileById(root, ref d, ReadAttributes, ShareAll, IntPtr.Zero, BackupSemantics | OpenReparsePoint))
                {
                    if (h.IsInvalid) return null;
                    StringBuilder b = new StringBuilder(1024);
                    uint n = GetFinalPathNameByHandle(h, b, (uint)b.Capacity, 0);
                    if (n == 0 || n >= b.Capacity) return null;
                    string s = b.ToString();
                    return s.StartsWith(@"\\?\") ? s.Substring(4) : s;
                }
            }
        }
    }

    // Hides and restores single desktop files. Files are never moved or deleted.
    static class DesktopFiles
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern void SHChangeNotify(int ev, uint flags, string path, string newPath);

        public static readonly string UserDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        public static readonly string PublicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        public static bool Exists(string path) { return File.Exists(path) || Directory.Exists(path); }

        public static bool OnDesktop(string path)
        {
            string dir;
            try { dir = Path.GetDirectoryName(path); }
            catch (ArgumentException) { return false; }
            catch (PathTooLongException) { return false; }
            return Same(dir, UserDesktop) || Same(dir, PublicDesktop);
        }

        public static bool IsHidden(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.Hidden) != 0;
        }

        public static void Refresh(string path)
        {
            SHChangeNotify(0x2000 /* UPDATEITEM */, 0x1005 /* PATHW | FLUSH */, path, null);
        }

        // Without the notice, Explorer gives the renamed icon another place on the desktop.
        public static void Rename(string path, string newPath)
        {
            File.Move(path, newPath);
            SHChangeNotify(1 /* RENAMEITEM */, 0x1005, path, newPath);
        }

        public static void SetHidden(string path, bool hide)
        {
            FileAttributes a = File.GetAttributes(path);
            FileAttributes wanted = hide ? a | FileAttributes.Hidden : a & ~FileAttributes.Hidden;
            if (a == wanted) return;
            File.SetAttributes(path, wanted);
            Refresh(path);
        }

        static bool TrySetHidden(string path, bool hide)
        {
            try { SetHidden(path, hide); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool aborted;
            public IntPtr mappings;
            [MarshalAs(UnmanagedType.LPWStr)] public string title;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        // To the Recycle Bin; Windows warns if the file would be deleted for good instead. A shortcut
        // is deleted itself, never what it points to. True if the file is gone.
        public static bool Recycle(string path, IntPtr window)
        {
            if (!OnDesktop(path) || !Exists(path)) return false;
            var op = new SHFILEOPSTRUCT
            {
                hwnd = window,
                wFunc = 3 /* FO_DELETE */,
                pFrom = path + "\0\0",
                fFlags = 0x40 | 0x10 | 0x4000 /* ALLOWUNDO | NOCONFIRMATION | WANTNUKEWARNING */
            };
            return SHFileOperation(ref op) == 0 && !op.aborted && !Exists(path);
        }

        // Renames a file and keeps the folders and records pointing at it.
        public static void Move(Config c, string path, string target)
        {
            if (Directory.Exists(path)) Directory.Move(path, target);
            else File.Move(path, target);
            Moved(c, path, target);
        }

        static void Moved(Config c, string path, string now)
        {
            foreach (Folder f in c.folders)
            {
                int i = f.apps.FindIndex(a => Same(a, path));
                if (i < 0) continue;
                if (f.apps.Any(a => Same(a, now)) && !Same(path, now)) f.apps.RemoveAt(i);
                else f.apps[i] = now;
            }
            string id;
            c.ids.TryGetValue(path, out id);
            c.ids.Remove(path);
            c.ids[now] = id;
            if (c.hidden.RemoveAll(h => Same(h, path)) == 0) return;
            // Only desktop files need hiding. If unhiding fails, keep it on record.
            if (OnDesktop(now) || !TrySetHidden(now, false)) c.hidden.Add(now);
        }

        // False if the file is on a desktop but could not be hidden (no rights to the Public Desktop).
        public static bool Hide(Config c, string path, Action save)
        {
            if (!OnDesktop(path) || !Exists(path) || IsHidden(path)) return true;   // already hidden: not ours to restore
            c.hidden.RemoveAll(h => Same(h, path));
            c.hidden.Add(path);
            c.ids[path] = FileIds.Of(path);
            save();   // record first, so a crash cannot lose track of the file
            if (TrySetHidden(path, true)) return true;
            c.hidden.RemoveAll(h => Same(h, path));
            save();
            return false;
        }

        // False if the file could not be found or changed; it then stays on record.
        public static bool Unhide(Config c, string path)
        {
            if (!c.hidden.Any(h => Same(h, path))) return true;
            bool done = Exists(path) && TrySetHidden(path, false);

            // The original may have been moved, even if another file took its place. In the
            // Recycle Bin it is unhidden too, so that it is visible if it is ever restored.
            string id;
            c.ids.TryGetValue(path, out id);
            string now = FileIds.Find(id);
            if (now != null && !Same(now, path) && Exists(now)) done = TrySetHidden(now, false) || done;

            if (done) c.hidden.RemoveAll(h => Same(h, path));
            return done;
        }

        // Returns the files that could not be found.
        public static List<string> RestoreAll(Config c)
        {
            return c.hidden.ToList().Where(p => !Unhide(c, p)).ToList();
        }

        // ---- Icons for all users of the PC. Only an administrator can change those, so Windows is asked to run
        // a second copy as administrator, which does nothing else: NeatWindows.exe --hide|--show|--recycle files...

        static bool ForAll(string path)
        {
            try { return Same(Path.GetDirectoryName(path), PublicDesktop); }
            catch (ArgumentException) { return false; }
            catch (PathTooLongException) { return false; }
        }

        // A deleted file keeps its rights in the Recycle Bin, as C:\$Recycle.Bin\<user>\$R<something>.
        static bool InBin(string path)
        {
            return path.IndexOf(@":\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase) == 1 && path.LastIndexOf(@"\$R", StringComparison.OrdinalIgnoreCase) > 14;
        }

        // Could an administrator still hide (or show) this file?
        public static bool CanAsk(string path, bool hide)
        {
            return (ForAll(path) || !hide && InBin(path)) && Exists(path) && IsHidden(path) != hide;
        }

        // What that second copy does.
        public static void AsAdministrator(string[] args)
        {
            foreach (string path in args.Skip(1).Where(Exists))
                if (args[0] == "--show" && InBin(path)) TrySetHidden(path, false);
                else if (!ForAll(path)) continue;
                else if (args[0] != "--recycle") TrySetHidden(path, args[0] == "--hide");
                else
                {
                    // Shown first, so that it is not hidden when somebody restores it from the bin.
                    bool hidden = IsHidden(path);
                    if (TrySetHidden(path, false) && !Recycle(path, IntPtr.Zero) && hidden) TrySetHidden(path, true);
                }
        }

        // Asks once for all of them, and waits for the answer. Look at the files to see what came of it.
        public static void Ask(bool hide, IEnumerable<string> paths)
        {
            List<string> some = paths.Where(p => CanAsk(p, hide)).ToList();
            Start(hide ? "--hide" : "--show", some, 30000);
            foreach (string path in some.Where(p => !CanAsk(p, hide))) Refresh(path);
        }

        // Deletes hidden icons for all users, with one question.
        public static void AskToRecycle(List<string> paths) { Start("--recycle", paths, 120000); }

        static void Start(string what, List<string> paths, int wait)
        {
            if (paths.Count == 0) return;
            try
            {
                using (Process p = Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,
                    what + string.Concat(paths.Select(s => " \"" + s + "\"").ToArray())) { UseShellExecute = true, Verb = "runas" }))
                    if (p != null) p.WaitForExit(wait);
            }
            catch (Win32Exception) { }   // the answer was no
        }

        // Before asking to hide files: a crash must not lose track of them.
        public static void Record(Config c, IEnumerable<string> paths)
        {
            foreach (string path in paths)
            {
                c.hidden.RemoveAll(h => Same(h, path));
                c.hidden.Add(path);
                c.ids[path] = FileIds.Of(path);
            }
        }

        // Afterwards: forgets the ones that were not hidden, and returns them.
        public static List<string> Settle(Config c, IEnumerable<string> paths)
        {
            List<string> refused = paths.Where(p => CanAsk(p, true)).ToList();
            c.hidden.RemoveAll(h => refused.Any(p => Same(h, p)));
            return refused;
        }

        // RestoreAll, and asks for the ones that need an administrator.
        public static List<string> RestoreAllAsking(Config c)
        {
            List<string> failed = RestoreAll(c);
            if (!failed.Any(p => CanAsk(p, false))) return failed;
            Ask(false, failed);
            return RestoreAll(c);
        }

        // Follows files that were moved or renamed since the last look. True if the config changed.
        // Files on a server that does not answer now are left as they are. If it does after all, later runs, on another thread.
        public static bool Reconcile(Config c, Action later = null)
        {
            bool changed = false;
            List<string> all = c.folders.SelectMany(f => f.apps).Concat(c.hidden).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(p => !p.StartsWith(@"\\")).ToList();
            var unknown = new HashSet<string>(all.Where(p => !Network.Answers(p)));
            if (later != null) foreach (string path in unknown) Network.Do(path, later);
            foreach (string path in all.Where(p => !unknown.Contains(p)))
            {
                string known;
                c.ids.TryGetValue(path, out known);
                bool filed = c.hidden.Any(h => Same(h, path));

                if (Exists(path))
                {
                    string id = FileIds.Of(path);
                    if (id == null || id == known) continue;
                    // A different file is here now, for example a shortcut remade by an updater.
                    if (filed)
                    {
                        string original = FileIds.Find(known);
                        if (original != null && !Same(original, path) && Exists(original)) TrySetHidden(original, false);
                        TrySetHidden(path, true);
                    }
                    c.ids[path] = id;
                    changed = true;
                    continue;
                }

                string now = FileIds.Find(known);
                if (now == null || now.IndexOf(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                Moved(c, path, now);
                changed = true;
            }

            // Forget IDs of files that are no longer used.
            foreach (string path in c.ids.Keys.ToList())
                if (!c.hidden.Any(h => Same(h, path)) && !c.folders.Any(f => f.apps.Any(a => Same(a, path))))
                    changed = c.ids.Remove(path) || changed;
            return changed;
        }
    }
}
