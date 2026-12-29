// Tests for Naming.cs. Build from the root folder:
// csc /out:experiments\naming-test\t.exe /r:System.dll /r:System.Core.dll /r:Microsoft.CSharp.dll Naming.cs experiments\naming-test\NamingTest.cs
// "t.exe" runs the checks (fixtures go in %TEMP%); "t.exe list" reads the machine's Start Menu.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NeatWindows;

namespace NeatWindows
{
    // What Naming asks of Network.cs, which needs the whole program.
    static class Network { public static bool Away(string path) { return path.StartsWith(@"\\") || path.StartsWith("//"); } }
}

static class NamingTest
{
    static int failed, passed;
    static string dir;

    static void Is(string expected, string label, params string[] paths)
    {
        string got = Naming.Suggest(paths);
        if (got == expected) passed++;
        else { failed++; Console.WriteLine("FAIL " + label + ": expected " + expected + ", got " + got); }
    }

    static string Put(string name, string text)
    {
        string path = Path.Combine(dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
        return path;
    }

    static string Link(string name, string target, string arguments)
    {
        string path = Path.Combine(dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        // WScript.Shell cannot save non-ANSI names, so save plain and then rename.
        string plain = Path.Combine(dir, "tmp.lnk");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link = shell.CreateShortcut(plain);
        link.TargetPath = target;
        link.Arguments = arguments;
        link.Save();
        File.Move(plain, path);
        return path;
    }

    // A tiny program with the given version info; it is never run.
    static string Program1(string name, string company, string product)
    {
        var options = new System.CodeDom.Compiler.CompilerParameters { GenerateExecutable = true, OutputAssembly = Path.Combine(dir, name) };
        var result = new Microsoft.CSharp.CSharpCodeProvider().CompileAssemblyFromSource(options,
            "[assembly: System.Reflection.AssemblyCompany(\"" + company + "\")]" +
            "[assembly: System.Reflection.AssemblyProduct(\"" + product + "\")]" +
            "class P { static void Main() { } }");
        if (result.Errors.HasErrors) throw new Exception(result.Errors[0].ToString());
        return options.OutputAssembly;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0) { List1(); return 0; }
        dir = Path.Combine(Path.GetTempPath(), "naming-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { Checks(); }
        finally { Directory.Delete(dir, true); }
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed;
    }

    static void Checks()
    {
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        // URL files
        Is("Games", "steam url", Put("a.url", "[InternetShortcut]\r\nURL=steam://rungameid/440\r\n"));
        Is("Games", "epic url", Put("b.url", "[InternetShortcut]\r\nURL=com.epicgames.launcher://apps/x\r\n"));
        Is("Internet", "web url", Put("c.url", "[InternetShortcut]\r\nURL=https://example.com/\r\n"));
        Is("Folder", "empty url", Put("d.url", ""));
        // game paths, targets missing
        Is("Games", "steamapps", @"Z:\x\steamapps\common\Foo\foo.exe");
        Is("Games", "gog lnk", Link("g.lnk", @"C:\GOG Games\Foo\foo.exe", ""));
        Is("Development", "unreal engine", @"C:\Program Files\Epic Games\UE_5.3\Engine\x.exe");
        // exe names
        Is("Development", "names with + and space", @"C:\nope\notepad++.exe", @"C:\nope\Docker Desktop.exe");
        Is("Internet", "browsers", @"C:\nope\chrome.exe", @"C:\nope\firefox.exe");
        Is("Office", "office", @"C:\nope\WINWORD.EXE", @"C:\nope\soffice.exe");
        Is("Development", "dev", @"C:\nope\Code.exe", Link("n.lnk", win + @"\System32\cmd.exe", "/k x"));
        Is("Music", "music", @"C:\nope\Spotify.exe");
        Is("Video", "video", @"C:\nope\vlc.exe");
        Is("Photos", "photos", @"C:\nope\Photoshop.exe");
        Is("Social", "squirrel", Link("s.lnk", @"C:\nope\Update.exe", "--processStart Discord.exe"));
        Is("Games", "applaunch", Link("al.lnk", @"C:\nope\x.exe", "-applaunch 440"));
        Is("Utilities", "windows tools", Link("r.lnk", win + @"\regedit.exe", ""), win + @"\System32\services.msc", win + @"\System32\dxdiag.exe");
        Is("Folder", "unknown exe", @"C:\nope\zzz.exe");
        // version info
        Is("Games", "company name", Program1("zzz1.exe", "Electronic Arts", "Foo"));
        Is("Office", "product name", Program1("zzz2.exe", "Someone", "LibreOffice"));
        Is("Folder", "Microsoft alone says nothing", Program1("zzz3.exe", "Microsoft Corporation", "Foo"));
        // Windows' own list of games, if this PC has one: a program on it that nothing else knows
        using (var all = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children"))
        {
            var exes = all == null ? new string[0] : all.GetSubKeyNames().Select(n => { using (var key = all.OpenSubKey(n)) return key.GetValue("MatchedExeFullPath") as string; }).Where(x => x != null).ToArray();
            Console.WriteLine("on Windows' list of games: " + exes.Length + ", named Games: " + exes.Count(x => Naming.Suggest(new[] { x }) == "Games"));
            if (exes.Any(x => Naming.Suggest(new[] { x }) == "Folder")) { failed++; Console.WriteLine("FAIL a program on Windows' list of games gets no name"); } else passed++;
        }
        // documents, directories
        Is("Documents", "documents", @"C:\nope\a.PDF", Put("b.docx", ""), Link("t.lnk", Put("c.txt", ""), ""));
        Is("Photos", "images", "a.jpg", "b.png");
        Is("Music", "mp3", "a.mp3");
        Is("Video", "mp4", "a.mp4");
        Is("Archives", "zip", "a.zip");
        Directory.CreateDirectory(Path.Combine(dir, "x.zip"));
        Is("Folders", "directories", Path.Combine(dir, "x.zip"), dir, Link("dl.lnk", dir, ""));
        // voting
        Is("Games", "half is enough", @"C:\steamapps\common\a.exe", @"C:\nope\zzz.exe");
        Is("Folder", "below half", "a.mp3", "b.qqq", "c.qqq");
        Is("Music", "tie, first wins", "a.mp3", "a.mp4");
        Is("Video", "tie, order swapped", "a.mp4", "a.mp3");
        Is("Video", "majority", "a.mp3", "a.mp4", "b.mp4");
        // Start Menu fallback
        string menu = @"C:\nope\Start Menu\Programs\";
        Is("Acme", "start menu", menu + @"Acme\one.lnk", menu + @"Acme\Sub\two.lnk");
        Is("Folder", "start menu differs", menu + @"Acme\one.lnk", menu + @"Other\two.lnk");
        Is("Folder", "start menu root", menu + "one.lnk");
        // shortcuts with nothing to go on, odd input
        Is("Folder", "missing target", Link("m.lnk", @"Q:\gone\zzz.exe", ""));
        Is("Internet", "unicode lnk", Link("\u00e9\u65e5 [1] & %x%.lnk", @"C:\nope\chrome.exe", ""));
        Is("Music", "unicode file", Put("\u00fc\u4e2d #{}.mp3", ""));
        Is("Folder", "corrupt lnk", Put("bad.lnk", "junk"));
        Is("Music", "bad path does not spoil", "<>|\"*?", "a.mp3");
        Is("Folder", "empty");
        Is("Folder", "nulls", null, "", "  ");
        Is("Music", "nulls skipped", null, null, "a.mp3");
        if (Naming.Suggest(null) == "Folder") passed++; else { failed++; Console.WriteLine("FAIL null list"); }
        string net = Link("net.lnk", @"\\no-such-host-zz\s\c.pdf", "");
        Stopwatch w = Stopwatch.StartNew();
        Is("Documents", "network", @"\\no-such-host-zz\s\a.pdf", "//no-such-host-zz/s/b.pdf", net);
        Console.WriteLine("network paths: " + w.ElapsedMilliseconds + " ms");
    }

    static void List1()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
        string[] all = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".lnk") || f.EndsWith(".url")).ToArray();
        Stopwatch w = Stopwatch.StartNew();
        string first = Naming.Suggest(all.Where((f, i) => i % Math.Max(1, all.Length / 20) == 0).Take(20));
        Console.WriteLine("first call, 20 files: " + w.ElapsedMilliseconds + " ms -> " + first);
        foreach (string f in all) Console.WriteLine(Naming.Suggest(new[] { f }).PadRight(16) + f.Substring(root.Length + 1));
        foreach (var g in all.GroupBy(f => Path.GetDirectoryName(f)).Where(g => g.Count() > 1))
            Console.WriteLine("GROUP " + Naming.Suggest(g).PadRight(16) + g.Key.Substring(root.Length));
    }
}
