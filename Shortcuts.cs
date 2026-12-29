// A folder as a real desktop shortcut. Explorer passes files dropped on it as arguments.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NeatWindows
{
    static class Shortcuts
    {
        const string Marker = "NeatWindows folder", SendToMarker = "NeatWindows new folder";
        public static string ConfigPath;   // set once at start-up

        static string IconDir { get { return Path.Combine(Path.GetDirectoryName(ConfigPath), "icons"); } }

        static string Clean(string name)
        {
            string s = string.Join("_", name.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
            return s.Length == 0 ? "Folder" : s;
        }

        static bool NameFits(string path, string name)
        {
            return Regex.IsMatch(Path.GetFileNameWithoutExtension(path), "^" + Regex.Escape(Clean(name)) + @"( \(\d+\))?$", RegexOptions.IgnoreCase);
        }

        static string FreePath(string name)
        {
            string stem = Path.Combine(DesktopFiles.UserDesktop, Clean(name)), path = stem + ".lnk";
            for (int n = 2; File.Exists(path) || Directory.Exists(path); n++) path = stem + " (" + n + ").lnk";
            return path;
        }

        class Link { public string Target, Arguments, Description, Icon; }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, IntPtr data, uint flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr window, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }

        static object NewLink()
        {
            return Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
        }

        // Description and arguments of a shortcut, or null if it cannot be read.
        static Link Read(string path)
        {
            if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return null;
            object o = NewLink();
            try
            {
                ((IPersistFile)o).Load(path, 0);
                var description = new StringBuilder(1024);
                var arguments = new StringBuilder(4096);
                ((IShellLinkW)o).GetDescription(description, description.Capacity);
                ((IShellLinkW)o).GetArguments(arguments, arguments.Capacity);
                return new Link { Description = description.ToString(), Arguments = arguments.ToString() };
            }
            catch (COMException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            finally { Marshal.FinalReleaseComObject(o); }
        }

        static void Save(string path, Link link)
        {
            object o = NewLink();
            try
            {
                var l = (IShellLinkW)o;
                l.SetPath(link.Target);
                l.SetArguments(link.Arguments);
                l.SetDescription(link.Description);
                if (link.Icon != null) l.SetIconLocation(link.Icon, 0);
                ((IPersistFile)o).Save(path, true);
            }
            finally { Marshal.FinalReleaseComObject(o); }
        }

        // The folder ID (or, from older versions, name) that a shortcut opens. Null if it is
        // not one of ours, or belongs to a NeatWindows with another config file.
        static string KeyOf(string path)
        {
            Link link = Read(path);
            string start = "\"" + ConfigPath + "\" --folder \"";
            if (link == null || link.Description != Marker || !link.Arguments.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return null;
            return link.Arguments.Substring(start.Length).TrimEnd('"');
        }

        // Any NeatWindows folder, also one of another config: never put inside a folder.
        public static bool IsFolder(string path)
        {
            Link link = Read(path);
            return link != null && link.Description == Marker;
        }

        // "Send to > New NeatWindows folder" in Explorer's right-click menu. Explorer cannot make a
        // folder when one icon is dropped on another, so this is how selected icons become one.
        public static void WriteSendTo(bool on)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), "New NeatWindows folder.lnk");
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            if (File.Exists(path))
            {
                Link old = Read(path);
                if (old == null || old.Description != SendToMarker) return;   // not ours
            }
            if (on) Save(path, new Link { Target = exe, Arguments = "\"" + ConfigPath + "\" --new", Description = SendToMarker, Icon = exe });
            else if (File.Exists(path)) File.Delete(path);
        }

        // "New NeatWindows folder" in the right-click menu of the empty desktop, for this user only.
        public static void WriteDesktopMenu()
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            // The program file has no icon of its own, so the menu gets one from a file.
            string icon = Path.Combine(IconDir, "neatwindows.ico");
            try
            {
                Directory.CreateDirectory(IconDir);
                File.WriteAllBytes(icon, AppIcon.File());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\DesktopBackground\Shell\NeatWindows"))
            {
                key.SetValue("MUIVerb", "New NeatWindows folder");
                key.SetValue("Icon", "\"" + icon + "\"");
                using (var command = key.CreateSubKey("command"))
                    command.SetValue("", "\"" + exe + "\" \"" + ConfigPath + "\" --new");
            }
        }

        // ---- For Install.cs ----------------------------------------------------------------------

        public static void WriteStartMenu(string path, string exe, string icon)
        {
            Save(path, new Link { Target = exe, Arguments = "", Description = StartMenuMarker(exe), Icon = icon });
        }

        public static void RemoveStartMenu(string path, string exe)
        {
            Link link = Read(path);
            if (link != null && string.Equals(link.Description, StartMenuMarker(exe), StringComparison.OrdinalIgnoreCase)) File.Delete(path);
        }

        static string StartMenuMarker(string exe) { return "NeatWindows in " + Path.GetDirectoryName(exe); }

        // The Send to entry and the desktop menu entry, if they are those of this settings file and program.
        public static void RemoveFromMenus(string exe)
        {
            string sendTo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), "New NeatWindows folder.lnk");
            Link link = Read(sendTo);
            if (link != null && link.Description == SendToMarker && link.Arguments.StartsWith("\"" + ConfigPath + "\"", StringComparison.OrdinalIgnoreCase))
                File.Delete(sendTo);

            const string menu = @"Software\Classes\DesktopBackground\Shell\NeatWindows";
            bool ours;
            using (var command = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(menu + @"\command"))
                ours = command != null && ((command.GetValue("") as string) ?? "").StartsWith("\"" + exe + "\"", StringComparison.OrdinalIgnoreCase);
            if (ours) Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(menu, false);
        }

        static bool Opens(string key, Folder f) { return key != null && (key == f.id || key == f.name); }

        // Finds the folder's shortcut. If it was renamed in Explorer, the folder takes the new name.
        static string Locate(Folder f)
        {
            if (f.shortcut != null && Opens(KeyOf(f.shortcut), f)) return f.shortcut;
            string found = Directory.GetFiles(DesktopFiles.UserDesktop, "*.lnk").FirstOrDefault(p => Opens(KeyOf(p), f));
            if (found != null && !NameFits(found, f.name)) f.name = Path.GetFileNameWithoutExtension(found);
            f.shortcut = found;
            return found;
        }

        // For a file that is somewhere else: puts a shortcut to it on the desktop, or a copy if it is
        // a shortcut itself. Returns the new path.
        public static string PutOnDesktop(string file)
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".lnk")
            {
                string copy = FreePath(Path.GetFileNameWithoutExtension(file));
                File.Copy(file, copy);
                File.SetAttributes(copy, FileAttributes.Normal);
                return copy;
            }
            string path = FreePath(Icons.NameOf(file));
            Save(path, new Link { Target = file, Arguments = "", Description = "", Icon = null });
            return path;
        }

        // Creates or updates the shortcut, and renames it if the folder has a new name.
        public static void Write(Folder f, bool show)
        {
            string path = Locate(f);
            if (path == null) path = FreePath(f.name);
            else if (!NameFits(path, f.name))
            {
                string renamed = FreePath(f.name);
                DesktopFiles.Rename(path, renamed);
                path = renamed;
            }
            f.shortcut = path;
            if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
            Save(path, new Link
            {
                Target = Process.GetCurrentProcess().MainModule.FileName,
                Arguments = "\"" + ConfigPath + "\" --folder \"" + f.id + "\"",
                Description = Marker,
                Icon = IconFile(f)
            });
            if (!show) File.SetAttributes(path, FileAttributes.Hidden);
            DesktopFiles.Refresh(path);
        }

        public static void SetVisible(Folder f, bool show)
        {
            string path = Locate(f);
            if (path == null) Write(f, show);
            else DesktopFiles.SetHidden(path, !show);
        }

        public static void Delete(Folder f)
        {
            string path = Locate(f);
            if (path == null) return;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
            f.shortcut = null;
        }

        // Removes shortcuts of folders that no longer exist, and icon files nothing uses.
        public static void Clean(Config c)
        {
            foreach (string path in Directory.GetFiles(DesktopFiles.UserDesktop, "*.lnk"))
            {
                string key = KeyOf(path);
                if (key == null || (c.realIcons && c.folders.Any(f => Opens(key, f)))) continue;
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
            if (!c.realIcons) foreach (Folder f in c.folders) f.shortcut = null;

            if (!Directory.Exists(IconDir)) return;
            var used = new HashSet<string>(c.realIcons ? c.folders.Select(f => IconName(f)) : new string[0], StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(IconDir, "*.ico"))
                if (Regex.IsMatch(Path.GetFileName(file), "^[0-9a-f]{8}\\.ico$") && !used.Contains(Path.GetFileName(file)))
                    try { File.Delete(file); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
        }

        // A new name when the contents change, so Explorer's icon cache is not stale.
        static string IconName(Folder f)
        {
            uint hash = 2166136261;
            string contents = "v2|" + f.id;
            foreach (string app in f.apps.Take(9))
            {
                long written = 0;
                // Not every entry in a hand-edited settings file is a usable path.
                try { if (!Network.Away(app)) written = File.GetLastWriteTimeUtc(app).Ticks; }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
                written += Icons.Seen(app);   // until then there is a letter in its place
                contents += "|" + app + (written == 0 ? "" : written.ToString());
            }
            foreach (char ch in contents) hash = unchecked((hash ^ ch) * 16777619);
            return hash.ToString("x8") + ".ico";
        }

        // Draws the first nine app icons into an .ico file (a PNG inside an icon header).
        static string IconFile(Folder f)
        {
            string file = Path.Combine(IconDir, IconName(f));
            if (File.Exists(file)) return file;   // same contents; Explorer may be reading it right now
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRoundedRectangle(Ui.Panel, new Pen(Ui.Edge, 3), new Rect(8, 8, 240, 240), 48, 48);
                int i = 0;
                foreach (string app in f.apps.Take(9))
                {
                    dc.DrawImage(Icons.Get(app, 64), new Rect(33 + (i % 3) * 66, 33 + (i / 3) * 66, 58, 58));
                    i++;
                }
            }
            var bitmap = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            var data = new MemoryStream();
            png.Save(data);

            Directory.CreateDirectory(IconDir);
            string temp = file + ".tmp";
            using (var w = new BinaryWriter(File.Create(temp)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)1);
                w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write((int)data.Length); w.Write(22);
                w.Write(data.ToArray());
            }
            File.Move(temp, file);
            return file;
        }
    }
}
