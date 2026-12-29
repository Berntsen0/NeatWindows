// Sharp icons and names for files, shortcuts and folders (C# 5).
// Called on the window thread, and works there, except for what is on the network: that is looked at on another thread
// (Network), and until then there is a letter in place of the icon.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NeatWindows
{
    static class Icons
    {
        class Entry
        {
            public ImageSource Image;
            public List<string> Sources;    // files whose change makes the entry stale
            public List<DateTime> Stamps;   // empty until they were looked at
            public string Away;             // the file, or what a shortcut points to, is on the network
            public int Asked;               // when that was last looked at, as Environment.TickCount
        }

        // What was found out about a file on the network.
        class Known { public string Name; public bool Folder; }

        // Something on the network is needed, on a thread that must not wait for it.
        class AwayException : Exception
        {
            public readonly string File;
            public AwayException(string file) { File = file; }
        }

        static readonly Dictionary<string, Dictionary<int, Entry>> cache =
            new Dictionary<string, Dictionary<int, Entry>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Known> known = new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase);

        // The icon and name of a file on the network came in, or changed.
        public static event Action<string> Loaded;

        // Sharp icon, frozen, premultiplied alpha, without the shortcut arrow. Cached. Never throws.
        // The bitmap is at most pixels square; it is smaller when the file has no larger icon.
        public static ImageSource Get(string path, int pixels)
        {
            try
            {
                if (path == null) path = "";
                pixels = Math.Max(8, Math.Min(256, pixels));
                Dictionary<int, Entry> sizes;
                if (!cache.TryGetValue(path, out sizes)) cache[path] = sizes = new Dictionary<int, Entry>();
                Entry e;
                if (!sizes.TryGetValue(pixels, out e) || e.Away == null && !Fresh(e))
                {
                    // Of a file on the network, another size will do until this one is there.
                    Entry other = sizes.Values.Where(o => o.Away != null && o.Stamps.Count > 0).OrderBy(o => o.Image.Width).LastOrDefault();
                    sizes[pixels] = e = Make(path, pixels);
                    if (e.Away != null && other != null) e.Image = other.Image;
                }
                if (e.Away != null) LookThere(path, pixels, e);
                return e.Image;
            }
            catch (Exception) { return Placeholder(path, pixels); }
        }

        static Entry Make(string path, int pixels)
        {
            var e = new Entry { Sources = new List<string> { path }, Stamps = new List<DateTime>() };
            try { e.Image = Load(path, pixels, e.Sources); }
            catch (AwayException x) { e.Away = x.File; }
            catch (Exception) { }
            if (e.Image == null) e.Image = Placeholder(path, pixels);
            if (e.Away == null) foreach (string s in e.Sources) e.Stamps.Add(Stamp(s));
            return e;
        }

        // Loads an icon from the network, or again if it changed. At most every ten seconds; what is there now stays until then.
        static void LookThere(string path, int pixels, Entry old)
        {
            int now = Environment.TickCount;
            if (old.Asked != 0 && unchecked(now - old.Asked) < 10000) return;
            old.Asked = now;
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            Network.Do(old.Away, () =>
            {
                // On this thread the network may be waited for.
                if (old.Stamps.Count > 0 && Fresh(old)) return;
                Entry e = Make(path, pixels);
                e.Away = old.Away;
                e.Asked = now;
                var found = new Known { Name = NameOf(path), Folder = Directory.Exists(path) };
                ui.BeginInvoke(new Action(() =>
                {
                    Dictionary<int, Entry> sizes;
                    if (!cache.TryGetValue(path, out sizes)) return;   // forgotten in the meantime
                    sizes[pixels] = e;
                    if (Network.Away(path)) known[path] = found;
                    if (Loaded != null) Loaded(path);
                }));
            });
        }

        // Tries again to load the icons that have never been reached.
        public static void LookAgain()
        {
            foreach (var sizes in cache.ToList())
                foreach (var one in sizes.Value.ToList())
                    if (one.Value.Away != null && one.Value.Stamps.Count == 0) LookThere(sizes.Key, one.Key, one.Value);
        }

        // Is the file, or what a shortcut points to, on the network? Of a shortcut that is known once its icon was asked for.
        public static bool Away(string path)
        {
            Dictionary<int, Entry> sizes;
            return Network.Away(path) || cache.TryGetValue(path, out sizes) && sizes.Values.Any(e => e.Away != null);
        }

        // When a file whose icon came in from the network was last changed, in ticks. 0 for any other file.
        public static long Seen(string path)
        {
            Dictionary<int, Entry> sizes;
            if (!cache.TryGetValue(path, out sizes)) return 0;
            return sizes.Values.Where(e => e.Away != null).SelectMany(e => e.Stamps).Select(s => s.Ticks).DefaultIfEmpty(0).Max();
        }

        public static bool IsFolder(string path)
        {
            Known k;
            return Network.Away(path) ? known.TryGetValue(path, out k) && k.Folder : Directory.Exists(path);
        }

        static readonly Dictionary<string, ImageSource> apps = new Dictionary<string, ImageSource>();

        // The icon of a Store app, which has no file of its own. Never throws.
        public static ImageSource OfApp(string id, int pixels)
        {
            ImageSource image;
            if (apps.TryGetValue(pixels + id, out image)) return image;
            try { image = FromShell("shell:AppsFolder\\" + id, pixels); }
            catch (Exception) { }
            return apps[pixels + id] = image ?? Placeholder(id, pixels);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct KindInfo
        {
            public IntPtr Icon;
            public int Index, Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfoW(string path, int attributes, ref KindInfo info, int size, int flags);

        static readonly Dictionary<string, ImageSource> kinds = new Dictionary<string, ImageSource>();

        // The icon of all files with this extension, or of folders for "\\". Looks at no file, so it never waits for a drive.
        public static ImageSource OfKind(string kind)
        {
            ImageSource image;
            if (kinds.TryGetValue(kind, out image)) return image;
            var info = new KindInfo();
            try
            {
                SHGetFileInfoW(kind == "\\" ? "folder" : "file" + kind, kind == "\\" ? 0x10 : 0x80, ref info, Marshal.SizeOf(info), 0x110 /* the icon, by name only */);
                if (info.Icon != IntPtr.Zero)
                {
                    image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    image.Freeze();
                }
            }
            catch (Exception) { }
            finally { if (info.Icon != IntPtr.Zero) DestroyIcon(info.Icon); }
            return kinds[kind] = image ?? Placeholder("file" + kind, 32);
        }

        // Name to show under an icon. Never throws.
        public static string NameOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try
            {
                string trimmed = path.TrimEnd('\\', '/');
                string file = trimmed.Substring(trimmed.LastIndexOfAny(new char[] { '\\', '/' }) + 1);
                if (file.Length == 0 || file.EndsWith(":")) return path;
                bool away = Network.Away(path);
                Known k;
                if (away && known.TryGetValue(path, out k)) return k.Name;
                if (!away && Directory.Exists(path)) return file;
                string ext = Extension(file);
                if (ext != ".lnk" && ext != ".url" && ext != ".exe") return file;
                string bare = file.Substring(0, file.Length - ext.Length);
                if (ext == ".exe" && !away && File.Exists(path))
                {
                    try
                    {
                        string d = (FileVersionInfo.GetVersionInfo(path).FileDescription ?? "").Trim();
                        if (Sensible(d)) return d;
                    }
                    catch (Exception) { }
                }
                return bare.Length > 0 ? bare : file;
            }
            catch (Exception) { return path; }
        }

        // Drop from the cache (all sizes).
        public static void Forget(string path)
        {
            if (path != null) cache.Remove(path);
        }

        static bool Sensible(string d)
        {
            if (d.Length < 2 || d.Length > 40) return false;
            if (d.IndexOfAny(new char[] { '\r', '\n', '\t', '\\' }) >= 0) return false;
            string e = Extension(d);
            return e != ".exe" && e != ".dll";
        }

        static string Extension(string name)
        {
            int dot = name.LastIndexOf('.');
            return dot < 0 ? "" : name.Substring(dot).ToLowerInvariant();
        }

        static bool Fresh(Entry e)
        {
            for (int i = 0; i < e.Sources.Count; i++)
                if (Stamp(e.Sources[i]) != e.Stamps[i]) return false;
            return true;
        }

        // Last write time of a file or folder; a fixed value when it does not exist.
        static DateTime Stamp(string path)
        {
            try { return File.GetLastWriteTimeUtc(path); }
            catch (Exception) { return DateTime.MinValue; }
        }

        // Call before looking at a file that can be anywhere.
        static void Reach(string file) { if (Network.Away(file)) throw new AwayException(file); }

        // ---- choosing where the picture comes from ----

        static BitmapSource Load(string path, int pixels, List<string> sources)
        {
            if (path.Length == 0) return null;
            path = Path.GetFullPath(path);
            Reach(path);
            bool folder = Directory.Exists(path);
            if (!folder && !File.Exists(path)) return null;
            if (!folder)
            {
                string ext = Extension(path);
                if (ext == ".lnk") return FromLink(path, pixels, sources);
                if (ext == ".url") return FromUrl(path, pixels, sources);
                if (ext == ".ico") return FromLocation(path, 0, pixels, sources) ?? FromShell(path, pixels);
            }
            return FromFile(path, pixels, sources);
        }

        static BitmapSource FromFile(string path, int pixels, List<string> sources)
        {
            return SmallExe(path, pixels, sources) ?? FromShell(path, pixels);
        }

        // The shell stretches a 32 px program icon to 48, and frames small ones on a large canvas.
        // Programs with nothing bigger than 64 px are therefore read directly, at their real size.
        static BitmapSource SmallExe(string path, int pixels, List<string> sources)
        {
            if (Extension(path) != ".exe" || !File.Exists(path)) return null;
            int largest = LargestIn(path, 0);
            return largest > 0 && largest <= 64 ? FromLocation(path, 0, pixels, sources) : null;
        }

        static BitmapSource FromLink(string path, int pixels, List<string> sources)
        {
            string iconFile = null, target = null;
            int index = 0;
            IntPtr pidl = IntPtr.Zero;
            object link = null;
            try
            {
                try
                {
                    link = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
                    ((IPersistFile)link).Load(path, 0 /* STGM_READ */);
                    IShellLinkW l = (IShellLinkW)link;   // Resolve is never called: no UI, no searching
                    StringBuilder b = new StringBuilder(1024);
                    if (l.GetIconLocation(b, b.Capacity, out index) >= 0) iconFile = b.ToString();
                    b = new StringBuilder(1024);
                    if (l.GetPath(b, b.Capacity, IntPtr.Zero, 4 /* SLGP_RAWPATH */) >= 0) target = Expand(b.ToString());
                    if (l.GetIDList(out pidl) < 0) pidl = IntPtr.Zero;
                }
                catch (Exception) { }   // damaged shortcut: the shell may still know it

                if (!string.IsNullOrEmpty(target)) { Reach(target); sources.Add(target); }

                // 1. The shortcut's own icon. An index without a file refers to the target.
                string own = string.IsNullOrEmpty(iconFile) ? (index != 0 ? target : null) : Expand(iconFile);
                BitmapSource img = null;
                if (!string.IsNullOrEmpty(own)) img = FromLocation(own, index, pixels, sources);
                // 2. The target, by ID list (also covers Store apps, which have no file path).
                if (img == null && !string.IsNullOrEmpty(target)) img = SmallExe(target, pixels, sources);
                if (img == null && pidl != IntPtr.Zero) img = FromPidl(pidl, pixels, string.IsNullOrEmpty(target));
                if (img == null && !string.IsNullOrEmpty(target) && (File.Exists(target) || Directory.Exists(target)))
                    img = FromShell(target, pixels);
                // A dead target usually still has an ID list, and then shows the generic program icon.
                // With nothing at all, the caller draws the placeholder.
                return img;
            }
            finally
            {
                if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
                if (link != null) Marshal.FinalReleaseComObject(link);
            }
        }

        static BitmapSource FromUrl(string path, int pixels, List<string> sources)
        {
            string url = "", iconFile = "", section = "";
            int index = 0;
            foreach (string raw in File.ReadAllLines(path, Encoding.Default))
            {
                string line = raw.Trim();
                if (line.StartsWith("[")) { section = line.ToLowerInvariant(); continue; }
                int eq = line.IndexOf('=');
                if (eq < 0 || section != "[internetshortcut]") continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string value = line.Substring(eq + 1).Trim();
                if (key == "url") url = value;
                else if (key == "iconfile") iconFile = value;
                else if (key == "iconindex") int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out index);
            }
            BitmapSource img = null;
            if (iconFile.Length > 0 && iconFile.IndexOf("://", StringComparison.Ordinal) < 0)
                img = FromLocation(Expand(iconFile), index, pixels, sources);
            if (img != null) return img;

            // Otherwise the icon of whatever opens this kind of address (no arrow).
            int colon = url.IndexOf(':');
            if (colon < 2) return null;
            StringBuilder b = new StringBuilder(1024);
            int length = b.Capacity;
            if (AssocQueryString(0, 15 /* ASSOCSTR_DEFAULTICON */, url.Substring(0, colon), null, b, ref length) != 0) return null;
            string location = b.ToString();
            int comma = location.LastIndexOf(',');
            index = 0;
            if (comma > 0 && int.TryParse(location.Substring(comma + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out index))
                location = location.Substring(0, comma);
            return FromLocation(Expand(location.Trim('"')), index, pixels, sources);
        }

        static string Expand(string s)
        {
            string result = Environment.ExpandEnvironmentVariables(s.Trim('"'));
            // Shortcuts made by 32-bit installers mean the x86 folder by %ProgramFiles%.
            if (s.StartsWith("%ProgramFiles%", StringComparison.OrdinalIgnoreCase) && !File.Exists(result) && !Directory.Exists(result))
            {
                string x86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
                if (x86 != null) result = x86 + s.Substring("%ProgramFiles%".Length);
            }
            return result;
        }

        // ---- "file,index" icons ----

        static BitmapSource FromLocation(string file, int index, int pixels, List<string> sources)
        {
            Reach(file);
            try
            {
                if (!Path.IsPathRooted(file))
                    file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), file);
                if (!File.Exists(file)) return null;
                if (!sources.Contains(file)) sources.Add(file);
                // The extractor stretches small icons to the size asked for, so never ask for
                // more than the file really has.
                int largest = LargestIn(file, index);
                int size = largest > 0 ? Math.Min(largest, 256) : pixels;
                IntPtr large = IntPtr.Zero, small = IntPtr.Zero;
                try
                {
                    int hr = SHDefExtractIcon(file, index, 0, out large, out small, (16 << 16) | size);
                    if (hr != 0 || large == IntPtr.Zero) return null;
                    BitmapSource img = Imaging.CreateBitmapSourceFromHIcon(large, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    FormatConvertedBitmap converted = new FormatConvertedBitmap(img, PixelFormats.Pbgra32, null, 0);
                    int w = converted.PixelWidth, h = converted.PixelHeight;
                    byte[] data = new byte[w * h * 4];
                    converted.CopyPixels(data, w * 4, 0);
                    return Finish(data, w, h, pixels);
                }
                finally
                {
                    if (large != IntPtr.Zero) DestroyIcon(large);
                    if (small != IntPtr.Zero) DestroyIcon(small);
                }
            }
            catch (Exception) { return null; }
        }

        // Largest picture size in an .ico file or in an icon group of an exe/dll; 0 if unknown.
        static int LargestIn(string file, int index)
        {
            try
            {
                if (Extension(file) == ".ico")
                {
                    using (FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        byte[] head = new byte[6 + 16 * 64];
                        int n = s.Read(head, 0, head.Length);
                        return LargestEntry(head, n, 16);
                    }
                }
                IntPtr module = LoadLibraryEx(file, IntPtr.Zero, 0x22 /* as data and image resource */);
                if (module == IntPtr.Zero) return 0;
                try
                {
                    IntPtr res = IntPtr.Zero;
                    if (index < 0) res = FindResource(module, (IntPtr)(-index), (IntPtr)14 /* RT_GROUP_ICON */);
                    else
                    {
                        int i = 0;
                        // The name is only valid inside the callback, so the lookup happens there.
                        EnumResourceNames(module, (IntPtr)14, delegate(IntPtr m, IntPtr type, IntPtr name, IntPtr p)
                        {
                            if (i++ != index) return true;
                            res = FindResource(m, name, type);
                            return false;
                        }, IntPtr.Zero);
                    }
                    if (res == IntPtr.Zero) return 0;
                    int size = SizeofResource(module, res);
                    IntPtr p0 = LockResource(LoadResource(module, res));
                    if (p0 == IntPtr.Zero || size < 6) return 0;
                    byte[] group = new byte[size];
                    Marshal.Copy(p0, group, 0, size);
                    return LargestEntry(group, size, 14);
                }
                finally { FreeLibrary(module); }
            }
            catch (Exception) { return 0; }
        }

        static int LargestEntry(byte[] dir, int length, int entrySize)
        {
            if (length < 6) return 0;
            int count = dir[4] | (dir[5] << 8), best = 0;
            for (int i = 0; i < count && 6 + (i + 1) * entrySize <= length; i++)
            {
                int width = dir[6 + i * entrySize];
                best = Math.Max(best, width == 0 ? 256 : width);
            }
            return best;
        }

        // ---- shell items ----

        static BitmapSource FromShell(string path, int pixels)
        {
            Guid iid = typeof(IShellItemImageFactory).GUID;
            IShellItemImageFactory factory;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory) != 0 || factory == null) return null;
            return FromFactory(factory, pixels, false);
        }

        static BitmapSource FromPidl(IntPtr pidl, int pixels, bool app)
        {
            Guid iid = typeof(IShellItemImageFactory).GUID;
            IShellItemImageFactory factory;
            if (SHCreateItemFromIDList(pidl, ref iid, out factory) != 0 || factory == null) return null;
            return FromFactory(factory, pixels, app);
        }

        static BitmapSource FromFactory(IShellItemImageFactory factory, int pixels, bool app)
        {
            IntPtr bitmap = IntPtr.Zero;
            try
            {
                // Above 48 px always take the 256 canvas, so that tiny icons are recognisable.
                int ask = pixels > 48 ? 256 : pixels;
                SIZE size = new SIZE { cx = ask, cy = ask };
                if (factory.GetImage(size, 0x4 /* SIIGBF_ICONONLY */, out bitmap) != 0 || bitmap == IntPtr.Zero) return null;
                int w, h;
                byte[] data = Read(bitmap, out w, out h);
                if (data == null) return null;
                if (w >= 96 && w == h) data = app ? CropPlate(data, ref w, ref h) : CropTiny(data, ref w, ref h);
                return Finish(data, w, h, pixels);
            }
            finally
            {
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                Marshal.FinalReleaseComObject(factory);
            }
        }

        // The bits of a 32 bit HBITMAP, top row first, as premultiplied BGRA.
        static byte[] Read(IntPtr bitmap, out int w, out int h)
        {
            w = h = 0;
            BITMAP info = new BITMAP();
            if (GetObject(bitmap, Marshal.SizeOf(typeof(BITMAP)), ref info) == 0) return null;
            w = info.bmWidth;
            h = Math.Abs(info.bmHeight);
            BITMAPINFO header = new BITMAPINFO { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            byte[] data = new byte[w * h * 4];
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                if (GetDIBits(dc, bitmap, 0, (uint)h, data, ref header, 0) == 0) return null;
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }

            bool anyAlpha = false, straight = false;
            for (int i = 0; i < data.Length; i += 4)
            {
                byte a = data[i + 3];
                if (a != 0) anyAlpha = true;
                if (data[i] > a || data[i + 1] > a || data[i + 2] > a) straight = true;
            }
            for (int i = 0; i < data.Length; i += 4)
            {
                if (!anyAlpha) data[i + 3] = 255;           // no alpha channel at all
                else if (straight)
                    for (int c = 0; c < 3; c++) data[i + c] = (byte)(data[i + c] * data[i + 3] / 255);
            }
            return data;
        }

        // An icon that only exists at 48 px or less comes back small on a large empty canvas.
        // Cut out the standard square it was drawn in.
        static byte[] CropTiny(byte[] data, ref int w, ref int h)
        {
            // For such icons the shell usually also draws a faint frame along the canvas edge: skip it.
            bool framed = data[(w + w / 2) * 4 + 3] != 0 && data[(12 * w + w / 2) * 4 + 3] == 0 &&
                data[(h / 2 * w + 1) * 4 + 3] != 0 && data[(h / 2 * w + 12) * 4 + 3] == 0;
            int edge = framed ? 6 : 0;
            int left = w, top = h, right = -1, bottom = -1;
            for (int y = edge; y < h - edge; y++)
                for (int x = edge; x < w - edge; x++)
                    if (data[(y * w + x) * 4 + 3] > 8)
                    {
                        left = Math.Min(left, x); right = Math.Max(right, x);
                        top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                    }
            if (right < 0 || right - left >= 48 || bottom - top >= 48) return data;

            int extent = Math.Max(right - left, bottom - top) + 1;
            int side = extent <= 16 ? 16 : extent <= 32 ? 32 : 48;
            int x0, y0;
            if (right < side && bottom < side) { x0 = 0; y0 = 0; }                   // drawn in the corner
            else
            {
                x0 = (w - side) / 2; y0 = (h - side) / 2;                             // drawn in the middle
                if (left < x0 || top < y0 || right >= x0 + side || bottom >= y0 + side)
                {
                    x0 = Math.Max(0, Math.Min(w - side, (left + right + 1 - side) / 2));
                    y0 = Math.Max(0, Math.Min(h - side, (top + bottom + 1 - side) / 2));
                }
            }
            return Cut(data, ref w, ref h, x0, y0, side);
        }

        // Store apps come back as a small logo on a large plain plate. Trim the plate, keeping its
        // colour, until the logo fills about as much of it as it does at small shell sizes.
        static byte[] CropPlate(byte[] data, ref int w, ref int h)
        {
            if (data[3] != 255) return CropTiny(data, ref w, ref h);   // no plate
            int left = w, top = h, right = -1, bottom = -1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4, difference = 0;
                    for (int c = 0; c < 4; c++) difference += Math.Abs(data[i + c] - data[c]);
                    if (difference <= 24) continue;
                    left = Math.Min(left, x); right = Math.Max(right, x);
                    top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                }
            if (right < 0) return data;
            int side = (int)(Math.Max(right - left + 1, bottom - top + 1) / 0.7);
            if (side >= w) return data;
            int x0 = Math.Max(0, Math.Min(w - side, (left + right + 1 - side) / 2));
            int y0 = Math.Max(0, Math.Min(h - side, (top + bottom + 1 - side) / 2));
            return Cut(data, ref w, ref h, x0, y0, side);
        }

        static byte[] Cut(byte[] data, ref int w, ref int h, int x0, int y0, int side)
        {
            byte[] cut = new byte[side * side * 4];
            for (int y = 0; y < side; y++) Buffer.BlockCopy(data, ((y0 + y) * w + x0) * 4, cut, y * side * 4, side * 4);
            w = h = side;
            return cut;
        }

        // Shrinks (never enlarges) by area averaging, which is clean on premultiplied pixels.
        static BitmapSource Finish(byte[] data, int w, int h, int pixels)
        {
            if (Math.Max(w, h) > pixels)
            {
                double step = Math.Max(w, h) / (double)pixels;
                int nw = Math.Max(1, (int)Math.Round(w / step)), nh = Math.Max(1, (int)Math.Round(h / step));
                double sx = w / (double)nw, sy = h / (double)nh;
                byte[] small = new byte[nw * nh * 4];
                double[] sum = new double[4];
                for (int y = 0; y < nh; y++)
                    for (int x = 0; x < nw; x++)
                    {
                        Array.Clear(sum, 0, 4);
                        double x0 = x * sx, x1 = x0 + sx, y0 = y * sy, y1 = y0 + sy;
                        for (int v = (int)y0; v < y1 && v < h; v++)
                        {
                            double fy = Math.Min(y1, v + 1) - Math.Max(y0, v);
                            for (int u = (int)x0; u < x1 && u < w; u++)
                            {
                                double f = fy * (Math.Min(x1, u + 1) - Math.Max(x0, u));
                                for (int c = 0; c < 4; c++) sum[c] += data[(v * w + u) * 4 + c] * f;
                            }
                        }
                        for (int c = 0; c < 4; c++)
                            small[(y * nw + x) * 4 + c] = (byte)Math.Min(255, sum[c] / (sx * sy) + 0.5);
                    }
                data = small; w = nw; h = nh;
            }
            BitmapSource result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, data, w * 4);
            result.Freeze();
            return result;
        }

        static ImageSource Placeholder(string path, int pixels)
        {
            string letter = "?";
            try
            {
                foreach (char c in NameOf(path))
                    if (char.IsLetterOrDigit(c)) { letter = char.ToUpper(c).ToString(); break; }
            }
            catch (Exception) { }
            DrawingGroup group = new DrawingGroup();
            using (DrawingContext dc = group.Open())
            {
                double s = Math.Max(8, pixels);
                // The transparent square keeps the same margin as a real icon.
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, s, s));
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)), null,
                    new Rect(s * 0.06, s * 0.06, s * 0.88, s * 0.88), s * 0.18, s * 0.18);
#pragma warning disable 618   // the newer overload needs .NET 4.6.2
                FormattedText text = new FormattedText(letter, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), s * 0.5, Brushes.White);
#pragma warning restore 618
                dc.DrawText(text, new Point((s - text.Width) / 2, (s - text.Height) / 2));
            }
            DrawingImage image = new DrawingImage(group);
            image.Freeze();
            return image;
        }

        // ---- interop ----

        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAP
        {
            public int bmType, bmWidth, bmHeight, bmWidthBytes;
            public ushort bmPlanes, bmBitsPixel;
            public IntPtr bmBits;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFO
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
            public int color0;
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap);
        }

        // Only the first methods of the vtable that are used need real signatures.
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
            [PreserveSig] int GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription(IntPtr name, int max);
            void SetDescription(IntPtr name);
            void GetWorkingDirectory(IntPtr dir, int max);
            void SetWorkingDirectory(IntPtr dir);
            void GetArguments(IntPtr args, int max);
            void SetArguments(IntPtr args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, out int index);
        }

        delegate bool ResourceName(IntPtr module, IntPtr type, IntPtr name, IntPtr param);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid iid, out IShellItemImageFactory item);
        [DllImport("shell32.dll")]
        static extern int SHCreateItemFromIDList(IntPtr pidl, ref Guid iid, out IShellItemImageFactory item);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHDefExtractIcon(string file, int index, uint flags, out IntPtr large, out IntPtr small, int sizes);
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int AssocQueryString(int flags, int str, string assoc, string extra, StringBuilder result, ref int length);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] static extern int GetObject(IntPtr obj, int size, ref BITMAP info);
        [DllImport("gdi32.dll")]
        static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFO info, uint usage);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
        [DllImport("kernel32.dll", EntryPoint = "FindResourceW")] static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);
        [DllImport("kernel32.dll")] static extern IntPtr LoadResource(IntPtr module, IntPtr resource);
        [DllImport("kernel32.dll")] static extern IntPtr LockResource(IntPtr data);
        [DllImport("kernel32.dll")] static extern int SizeofResource(IntPtr module, IntPtr resource);
        [DllImport("kernel32.dll", EntryPoint = "EnumResourceNamesW")]
        static extern bool EnumResourceNames(IntPtr module, IntPtr type, ResourceName callback, IntPtr param);
    }
}
