// The clear or blurred taskbar on Windows 11 from build 22621 (22H2). It can only be changed from inside
// Explorer, so a small DLL (explorer\Inside.cs and Door.il) is loaded there through Windows' XAML
// diagnostics, and told by a window message which look to use. Explorer cannot unload it: it stays,
// doing nothing, until Explorer restarts.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;

namespace NeatWindows
{
    static class ExplorerTaskbar
    {
        const string WindowClass = "NeatWindowsTaskbar1";   // these two as in Inside.cs
        const uint SetLook = 0x8001;
        const string Resource = "NeatWindowsTaskbar.dll";

        [DllImport("Windows.UI.Xaml.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int InitializeXamlDiagnosticsEx(string endPoint, uint process, string diagnostics, string dll, Guid clsid, string data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr w, IntPtr l, int flags, int milliseconds, out IntPtr result);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();

        const int MostTries = 12;

        static IntPtr told;            // the window in Explorer that knows the look...
        static int toldLook;           // ...and which
        static long next;              // not before this tick count
        static uint explorer;          // the Explorer it was last loaded into
        static int tries;              // in that Explorer
        static long tried;             // when that was last tried, or 0
        static int crashes;
        static volatile bool loading;

        // Why it does not work, for the settings window. Or null.
        public static volatile string Problem;

        static long Now { get { return (long)(uint)Environment.TickCount; } }

        static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeatWindows", "taskbar"); }
        }

        static IntPtr Inside() { return FindWindowEx(new IntPtr(-3), IntPtr.Zero, WindowClass, null); }

        // Called ten times a second while a look is on, so it does nothing when all is well.
        public static void Apply(string style)
        {
            int look = Array.IndexOf(TaskbarOptions.Styles, style);
            IntPtr inside = Inside();
            if (inside != IntPtr.Zero && inside == told && look == toldLook) return;
            if (Now < next && next - Now < 60000) return;
            if (inside != IntPtr.Zero)
            {
                if (Tell(inside, look, 1000))
                {
                    told = inside;
                    toldLook = look;
                    Problem = null;
                }
                else next = Now + 1000;
            }
            else if (!loading) Load();
        }

        public static void Restore()
        {
            IntPtr inside = Inside();
            if (inside != IntPtr.Zero) Tell(inside, 0, 3000);
            told = IntPtr.Zero;
            next = 0;
            tries = 0;   // choosing a look again tries again
            crashes = 0;
        }

        static bool Tell(IntPtr window, int look, int milliseconds)
        {
            IntPtr answer;
            return SendMessageTimeout(window, SetLook, new IntPtr(look), new IntPtr(GetCurrentProcessId()), 2 /* not if it hangs */, milliseconds, out answer) != IntPtr.Zero
                && answer.ToInt64() == 1;
        }

        static void Load()
        {
            uint process;
            GetWindowThreadProcessId(FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null), out process);
            next = Now + 2000;
            if (process == 0) return;   // Explorer is starting
            if (process != explorer)
            {
                // Explorer restarted. If that keeps happening soon after loading this, or during it, this may be why.
                if (tried != 0) crashes = Now - tried < 60000 ? crashes + 1 : 0;
                explorer = process;
                tries = 0;
                tried = 0;
            }
            if (crashes >= 2)
            {
                Problem = "Turned off: Windows Explorer restarted twice right after its taskbar was changed.";
                return;
            }
            if (tries >= MostTries) return;
            tries++;
            tried = Math.Max(1, Now);
            next = Now + Math.Min(30000, 2000 * tries);
            loading = true;
            // It can take seconds.
            new Thread(() =>
            {
                try
                {
                    int code = Load(process);
                    if (tries >= MostTries)
                        Problem = code >= 0 ? "This version of Windows draws its taskbar in a way that NeatWindows does not know."
                            : "Windows did not allow it (0x" + code.ToString("X8") + ").";
                }
                catch (Exception ex) { Problem = ex.Message; }
                finally { loading = false; }
            }) { IsBackground = true }.Start();
        }

        static int Load(uint process)
        {
            string dll = Unpack();
            int code = 0;
            // Another program, such as TranslucentTB, may use the first names.
            for (int i = 1; i <= 10; i++)
            {
                code = InitializeXamlDiagnosticsEx("VisualDiagConnection" + i, process, null, dll, new Guid("5E1B7C64-3C0A-4B7E-9C55-0D2D3F6A9B11"), null);
                if (code >= 0) break;
            }
            return code;
        }

        // Named after what is in it, as the file of an earlier version may still be in use by Explorer.
        static string Unpack()
        {
            byte[] bytes;
            using (Stream packed = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource))
            using (var memory = new MemoryStream())
            {
                packed.CopyTo(memory);
                bytes = memory.ToArray();
            }
            string name;
            using (var sha = SHA256.Create()) name = BitConverter.ToString(sha.ComputeHash(bytes), 0, 8).Replace("-", "") + ".dll";
            string file = Path.Combine(Folder, name);
            Directory.CreateDirectory(Folder);
            foreach (string old in Directory.GetFiles(Folder, "*.dll"))
                if (!string.Equals(old, file, StringComparison.OrdinalIgnoreCase)) TryDelete(old);
            if (!File.Exists(file) || !File.ReadAllBytes(file).SequenceEqual(bytes)) File.WriteAllBytes(file, bytes);
            return file;
        }

        static bool TryDelete(string file)
        {
            try { File.Delete(file); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        // For uninstalling. A DLL that Explorer still uses cannot be deleted, but it can be moved to the
        // temporary folder, which Windows cleans up.
        public static void RemoveFiles()
        {
            if (!Directory.Exists(Folder)) return;
            foreach (string file in Directory.GetFiles(Folder, "*.dll"))
                if (!TryDelete(file))
                    try { File.Move(file, Path.Combine(Path.GetTempPath(), "NeatWindows-" + Guid.NewGuid().ToString("N") + ".tmp")); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
            TryDelete(Path.Combine(Folder, "errors.log"));
            if (!Directory.EnumerateFileSystemEntries(Folder).Any()) Directory.Delete(Folder);
        }
    }
}
