// The kinds of file Windows offers under "New", read from the registry, and making one.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NeatWindows
{
    class NewFileKind
    {
        public string Name, Extension;
        public byte[] Data;         // what a new file holds, or
        public string Template;     // the file it is a copy of; neither for an empty file

        // Makes one in a folder, under a name that is free, and returns its path.
        public string Make(string folder)
        {
            string path = Path.Combine(folder, "New " + Name + Extension);
            for (int n = 2; Directory.Exists(path) || File.Exists(path); n++)
                path = Path.Combine(folder, "New " + Name + " (" + n + ")" + Extension);
            if (Template != null) File.Copy(Template, path);
            else using (var file = new FileStream(path, FileMode.CreateNew))
                if (Data != null) file.Write(Data, 0, Data.Length);
            return path;
        }
    }

    static class NewFiles
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileInfo
        {
            public IntPtr Icon;
            public int Index;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string path, uint attributes, ref FileInfo info, int size, uint flags);

        // A text document and whatever installed programs add, by name.
        public static List<NewFileKind> All()
        {
            var kinds = new List<NewFileKind> { new NewFileKind { Name = TypeName(".txt"), Extension = ".txt" } };
            foreach (string extension in Registry.ClassesRoot.GetSubKeyNames())
            {
                // Shortcuts and libraries are made by wizards, not from a file.
                if (!extension.StartsWith(".") || extension == ".txt" || extension == ".lnk" || extension == ".library-ms") continue;
                try
                {
                    NewFileKind kind = Read(extension);
                    if (kind != null) kinds.Add(kind);
                }
                catch (System.Security.SecurityException) { }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
            return kinds.Take(1).Concat(kinds.Skip(1).OrderBy(k => k.Name)).ToList();
        }

        // The entry is under the extension itself or, as Office does it, under its program's name below that.
        static NewFileKind Read(string extension)
        {
            using (var key = Registry.ClassesRoot.OpenSubKey(extension))
            {
                if (key == null) return null;
                foreach (string at in new[] { "ShellNew" }.Concat(key.GetSubKeyNames().Select(n => n + @"\ShellNew")))
                    using (var entry = key.OpenSubKey(at))
                    {
                        if (entry == null) continue;
                        var kind = new NewFileKind { Name = TypeName(extension), Extension = extension };
                        var template = entry.GetValue("FileName") as string;
                        kind.Data = entry.GetValue("Data") as byte[];
                        if (template != null)
                        {
                            kind.Template = Find(template);
                            if (kind.Template != null) return kind;
                        }
                        else if (kind.Data != null || entry.GetValue("NullFile") != null) return kind;
                    }
                return null;
            }
        }

        static string Find(string template)
        {
            return new[]
            {
                "", Environment.GetFolderPath(Environment.SpecialFolder.Templates),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonTemplates),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ShellNew")
            }
            .Select(folder => Path.Combine(folder, template)).FirstOrDefault(p => Path.IsPathRooted(p) && File.Exists(p));
        }

        // Windows' own name for the kind, such as "Text Document".
        static string TypeName(string extension)
        {
            var info = new FileInfo();
            SHGetFileInfo(extension, 0x80 /* NORMAL */, ref info, Marshal.SizeOf(info), 0x410 /* TYPENAME | USEFILEATTRIBUTES */);
            string name = string.IsNullOrEmpty(info.Type) ? extension.Substring(1).ToUpperInvariant() + " file" : info.Type;
            return string.Join("", name.Split(Path.GetInvalidFileNameChars()));
        }
    }
}
