// Contact sheet and leak check for Icons.cs. Build and run with agent-test\test.ps1.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NeatWindows
{
    static class IconsTest
    {
        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int flags);

        class Item
        {
            public string Path, Label;
            public Item(string path, string label) { Path = path; Label = label; }
        }

        static string dir;

        // An .ico holding a single 32 bit bitmap of the given size: a disc in a black square outline.
        static void WriteIco(string file, int s)
        {
            using (BinaryWriter w = new BinaryWriter(File.Create(file)))
            {
                int mask = ((s + 31) / 32) * 4 * s;
                w.Write((short)0); w.Write((short)1); w.Write((short)1);
                w.Write((byte)s); w.Write((byte)s); w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32); w.Write(40 + s * s * 4 + mask); w.Write(22);
                w.Write(40); w.Write(s); w.Write(s * 2); w.Write((short)1); w.Write((short)32);
                w.Write(new byte[24]);
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        bool edge = x == 0 || y == 0 || x == s - 1 || y == s - 1;
                        double d = Math.Sqrt(Math.Pow(x - s / 2.0, 2) + Math.Pow(y - s / 2.0, 2));
                        if (edge) w.Write(0xFF000000u);
                        else if (d < s * 0.4) w.Write(0xFFE07020u);
                        else w.Write(0u);
                    }
                w.Write(new byte[mask]);
            }
        }

        static void Link(string file, string target, string icon)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = shell.CreateShortcut(file);
            link.TargetPath = target;
            if (icon != null) link.IconLocation = icon;
            link.Save();
        }

        static List<string> Find(string root, string pattern)
        {
            List<string> found = new List<string>();
            try
            {
                found.AddRange(Directory.GetFiles(root, pattern));
                foreach (string d in Directory.GetDirectories(root)) found.AddRange(Find(d, pattern));
            }
            catch (Exception) { }
            return found;
        }

        static string Env(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }

        [STAThread]
        static int Main()
        {
            dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
            Directory.CreateDirectory(dir);
            Func<string, string> at = n => System.IO.Path.Combine(dir, n);
            string sys = Env(Environment.SpecialFolder.System), win = Env(Environment.SpecialFolder.Windows);
            foreach (int s in new int[] { 32, 48, 64 })
            {
                WriteIco(at("only" + s + ".ico"), s);
                string exe = at("only" + s + ".exe");
                if (!File.Exists(exe))
                {
                    File.WriteAllText(at("stub.cs"), "class P { static void Main() {} }");
                    var p = Process.Start(new ProcessStartInfo(
                        System.IO.Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "csc.exe"),
                        "/nologo /out:\"" + exe + "\" /win32icon:\"" + at("only" + s + ".ico") + "\" \"" + at("stub.cs") + "\"") { UseShellExecute = false });
                    p.WaitForExit();
                }
                Link(at("link to only" + s + ".lnk"), exe, null);
            }
            Link(at("custom.lnk"), System.IO.Path.Combine(sys, "notepad.exe"), System.IO.Path.Combine(sys, "shell32.dll") + ",43");
            Link(at("negative.lnk"), System.IO.Path.Combine(sys, "notepad.exe"), System.IO.Path.Combine(sys, "imageres.dll") + ",-1024");
            Link(at("custom32.lnk"), System.IO.Path.Combine(sys, "notepad.exe"), at("only32.ico") + ",0");
            Link(at("store calc.lnk"), "shell:AppsFolder\\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", null);
            Link(at("store photos.lnk"), "shell:AppsFolder\\Microsoft.Windows.Photos_8wekyb3d8bbwe!App", null);
            Link(at("store settings.lnk"), "shell:AppsFolder\\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel", null);
            Link(at("folder.lnk"), win, null);
            Link(at("broken.lnk"), at("does not exist.exe"), null);
            File.WriteAllText(at("game.url"), "[InternetShortcut]\r\nURL=steam://rungameid/1\r\nIconFile=" + at("only48.ico") + "\r\nIconIndex=0\r\n");
            File.WriteAllText(at("web.url"), "[InternetShortcut]\r\nURL=https://example.com/\r\n");
            File.WriteAllText(at("document.txt"), "x");
            string hidden = at("hidden file.txt");
            if (!File.Exists(hidden)) File.WriteAllText(hidden, "x");
            File.SetAttributes(hidden, FileAttributes.Hidden);

            List<Item> items = new List<Item>();
            Action<string> add = p => items.Add(new Item(p, null));
            add(System.IO.Path.Combine(sys, "notepad.exe"));
            add(System.IO.Path.Combine(sys, "calc.exe"));
            add(System.IO.Path.Combine(sys, "mspaint.exe"));
            add(System.IO.Path.Combine(sys, "cmd.exe"));
            add(System.IO.Path.Combine(win, "explorer.exe"));
            add(win);
            foreach (string n in new string[] { "only32.exe", "only48.exe", "only64.exe", "link to only32.lnk", "link to only48.lnk", "link to only64.lnk", "only32.ico",
                "custom.lnk", "negative.lnk", "custom32.lnk", "store calc.lnk", "store photos.lnk", "store settings.lnk", "folder.lnk", "broken.lnk", "game.url", "web.url",
                "document.txt", "hidden file.txt", "missing thing.exe" }) add(at(n));
            List<string> menu = Find(System.IO.Path.Combine(Env(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\Start Menu\Programs"), "*.lnk");
            for (int i = 0; i < menu.Count; i += Math.Max(1, menu.Count / 16)) add(menu[i]);
            // Desktop items are only read, and labelled without their names.
            string[] desks = { Env(Environment.SpecialFolder.DesktopDirectory), Env(Environment.SpecialFolder.CommonDesktopDirectory) };
            foreach (string kind in new string[] { "lnk", "url" })
            {
                int n = 0;
                foreach (string p in desks.SelectMany(d => Directory.GetFiles(d, "*." + kind)).Take(kind == "lnk" ? 14 : 6))
                    items.Add(new Item(p, "desk " + kind + " " + ++n));
                Console.WriteLine("desktop ." + kind + " shown: " + n);
            }

            int failures = 0;
            foreach (int px in new int[] { 90, 180 })
                Sheet(items, px, System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sheet" + px + ".png"), ref failures);

            foreach (string n in new string[] { "notepad.exe", "calc.exe", "explorer.exe", "mspaint.exe" })
                Console.WriteLine(n + " -> " + Icons.NameOf(System.IO.Path.Combine(n == "explorer.exe" ? win : sys, n)));

            // Cache and invalidation.
            string ico = at("change.ico");
            WriteIco(ico, 32);
            ImageSource a = Icons.Get(ico, 90);
            Console.WriteLine("cached: " + (a == Icons.Get(ico, 90)));
            WriteIco(ico, 48);
            File.SetLastWriteTimeUtc(ico, DateTime.UtcNow.AddMinutes(1));
            ImageSource b = Icons.Get(ico, 90);
            Console.WriteLine("reloaded after change: " + (a != b) + " " + a.Width + " -> " + b.Width);
            Console.WriteLine("case-insensitive forget: " + Forgets(ico));
            Icons.Get(null, 90); Icons.Get("<bad|path>", 90); Icons.NameOf(null); Icons.NameOf("<bad|path>"); Icons.NameOf(@"C:\");

            // Leaks. Warm up first, then 2000 uncached calls.
            Loop(items, 300);
            IntPtr me = new IntPtr(-1);   // pseudo handle of this process
            Collect();
            int gdi = GetGuiResources(me, 0), user = GetGuiResources(me, 1), handles = Handles();
            Stopwatch t = Stopwatch.StartNew();
            Loop(items, 2000);
            long ms = t.ElapsedMilliseconds;
            Collect();
            Console.WriteLine("2000 uncached calls: " + ms + " ms; GDI " + gdi + " -> " + GetGuiResources(me, 0) +
                ", USER " + user + " -> " + GetGuiResources(me, 1) + ", handles " + handles + " -> " + Handles());
            t = Stopwatch.StartNew();
            for (int i = 0; i < 2000; i++) Icons.Get(items[i % items.Count].Path, 90);
            Console.WriteLine("2000 mostly cached calls: " + t.ElapsedMilliseconds + " ms");
            return failures;
        }

        static bool Forgets(string p)
        {
            ImageSource a = Icons.Get(p, 90);
            Icons.Forget(p.ToUpperInvariant());
            return a != Icons.Get(p, 90);
        }

        static int Handles() { Process p = Process.GetCurrentProcess(); p.Refresh(); return p.HandleCount; }

        static void Collect() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }

        static void Loop(List<Item> items, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Item item = items[i % items.Count];
                Icons.Forget(item.Path);
                Icons.Get(item.Path, 90);
            }
        }

        static void Sheet(List<Item> items, int px, string file, ref int failures)
        {
            int columns = 8, cw = px + 30, ch = px + 30;
            int rows = (items.Count + columns - 1) / columns;
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE)), null, new Rect(0, 0, columns * cw, rows * ch));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x2C)), null, new Rect(columns * cw / 2, 0, columns * cw / 2, rows * ch));
                for (int i = 0; i < items.Count; i++)
                {
                    int x = (i % columns) * cw, y = (i / columns) * ch;
                    bool dark = i % columns >= columns / 2;
                    Stopwatch t = Stopwatch.StartNew();
                    ImageSource img = Icons.Get(items[i].Path, px);
                    long ms = t.ElapsedMilliseconds;
                    BitmapSource bitmap = img as BitmapSource;
                    if (!img.IsFrozen) failures++;
                    // Drawn filling the box, as the app will, so small sources show as such.
                    dc.DrawImage(img, new Rect(x + 15, y + 4, px, px));
                    string label = items[i].Label ?? Icons.NameOf(items[i].Path);
                    if (label.Length > 18) label = label.Substring(0, 18);
                    label += " " + (bitmap == null ? "ph" : bitmap.PixelWidth.ToString());
                    dc.DrawText(new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI"), 11, dark ? Brushes.White : Brushes.Black), new Point(x + 4, y + px + 10));
                    if (px == 90 && ms > 40) Console.WriteLine("slow first call: item " + i + " " + ms + " ms");
                }
            }
            RenderTargetBitmap target = new RenderTargetBitmap(columns * cw, rows * ch, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            PngBitmapEncoder png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(target));
            using (FileStream s = File.Create(file)) png.Save(s);
        }
    }
}
