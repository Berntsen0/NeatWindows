// Windows refuses drops from Explorer on a program that has more rights than Explorer, and nothing in the
// program can allow them. So a copy that was run as administrator starts itself again with Explorer's
// rights. Programs opened from a folder then do not get administrator rights by accident either.
using System;
using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace NeatWindows
{
    static class Rights
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct StartupInfo
        {
            public int Size;
            public string Reserved, Desktop, Title;
            public int X, Y, Width, Height, CharsX, CharsY, Fill, Flags;
            public short Show, Reserved2Size;
            public IntPtr Reserved2, Input, Output, Error;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ProcessInfo { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int id);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int what, IntPtr info, int size, out int needed);
        [DllImport("advapi32.dll")] static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
        [DllImport("advapi32.dll")] static extern IntPtr GetSidSubAuthority(IntPtr sid, int index);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr security, int level, int type, out IntPtr copy);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateProcessWithTokenW(IntPtr token, int logon, string program, StringBuilder command, int flags,
            IntPtr environment, string folder, ref StartupInfo start, out ProcessInfo made);

        const uint QueryLimited = 0x1000, Duplicate = 2, Query = 8;
        const int High = 0x3000;   // the integrity level of a program run as administrator

        // Set for the second copy, so that it never starts a third one.
        const string Mark = "NEATWINDOWS_RESTARTED", Compat = "__COMPAT_LAYER";

        const string Refused = "NeatWindows runs as administrator, so Windows does not let you drop icons on folders. ";

        // Why files cannot be dropped, or null.
        public static string Problem { get; private set; }

        // True if a copy with Explorer's rights was started, so this one has to leave.
        public static bool Restarted(string config)
        {
            bool second = Environment.GetEnvironmentVariable(Mark) != null;
            if (second)
            {
                // Not for the programs that are opened from here.
                Environment.SetEnvironmentVariable(Mark, null);
                Environment.SetEnvironmentVariable(Compat, null);
            }
            IntPtr token = IntPtr.Zero;
            try
            {
                int shell;
                GetWindowThreadProcessId(GetShellWindow(), out shell);
                int own = OwnLevel();
                if (shell == 0 || own < High) return false;
                token = TokenOf(shell);
                // The same rights: Windows' administrator question is off, or this is its own Administrator account.
                if (LevelOf(token) >= own) return false;
                if (second) throw new InvalidOperationException("It still has administrator rights after starting again.");
                if (!CanWrite(token, config))
                {
                    Problem = Refused + "Move it to a folder of your own: only administrators can change " + Path.GetDirectoryName(config);
                    return false;
                }
                Start(token);
                return true;
            }
            catch (Exception ex)
            {
                Problem = Refused + "Exit it and start it normally. (" + ex.Message + ")";
                return false;
            }
            finally { if (token != IntPtr.Zero) CloseHandle(token); }
        }

        // Is this user an administrator who runs this without those rights? Then the administrator question only asks for
        // a yes. Others have to sign in as somebody else, and what is started then has that person's Recycle Bin.
        public static bool OwnAdministrator
        {
            get
            {
                IntPtr token, info = Marshal.AllocHGlobal(4);
                int size;
                if (!OpenProcessToken(GetCurrentProcess(), Query, out token)) { Marshal.FreeHGlobal(info); return false; }
                try { return GetTokenInformation(token, 18 /* TokenElevationType */, info, 4, out size) && Marshal.ReadInt32(info) == 3 /* limited */; }
                finally { Marshal.FreeHGlobal(info); CloseHandle(token); }
            }
        }

        static int OwnLevel()
        {
            IntPtr token;
            if (!OpenProcessToken(GetCurrentProcess(), Query, out token)) throw new Win32Exception();
            try { return LevelOf(token); }
            finally { CloseHandle(token); }
        }

        static IntPtr TokenOf(int id)
        {
            IntPtr process = OpenProcess(QueryLimited, false, id), token;
            if (process == IntPtr.Zero) throw new Win32Exception();
            try
            {
                if (!OpenProcessToken(process, Query | Duplicate, out token)) throw new Win32Exception();
                return token;
            }
            finally { CloseHandle(process); }
        }

        static int LevelOf(IntPtr token)
        {
            int size;
            GetTokenInformation(token, 25 /* TokenIntegrityLevel */, IntPtr.Zero, 0, out size);
            IntPtr info = Marshal.AllocHGlobal(size);
            try
            {
                if (!GetTokenInformation(token, 25, info, size, out size)) throw new Win32Exception();
                IntPtr sid = Marshal.ReadIntPtr(info);
                return Marshal.ReadInt32(GetSidSubAuthority(sid, Marshal.ReadByte(GetSidSubAuthorityCount(sid)) - 1));
            }
            finally { Marshal.FreeHGlobal(info); }
        }

        // Would a copy with these rights be able to save its settings?
        static bool CanWrite(IntPtr token, string config)
        {
            using (var user = new WindowsIdentity(token))
            using (user.Impersonate())
                try
                {
                    string test = Path.Combine(Path.GetDirectoryName(config), Guid.NewGuid().ToString("N") + ".tmp");
                    using (new FileStream(test, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                    if (File.Exists(config)) using (new FileStream(config, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) { }
                    return true;
                }
                catch (UnauthorizedAccessException) { return false; }
        }

        static void Start(IntPtr shell)
        {
            IntPtr token, block = IntPtr.Zero;
            // 0x18B: assign, duplicate, query, and change the defaults and session: what the call below needs.
            if (!DuplicateTokenEx(shell, 0x18B, IntPtr.Zero, 2 /* SecurityImpersonation */, 1 /* TokenPrimary */, out token)) throw new Win32Exception();
            try
            {
                block = Marshal.StringToHGlobalUni(EnvironmentFor(token));
                var start = new StartupInfo();
                start.Size = Marshal.SizeOf(typeof(StartupInfo));
                ProcessInfo made;
                // The command line goes on as it came, so every argument stays the same.
                if (!CreateProcessWithTokenW(token, 0, Process.GetCurrentProcess().MainModule.FileName, new StringBuilder(Environment.CommandLine),
                        0x400 /* CREATE_UNICODE_ENVIRONMENT */, block, Environment.CurrentDirectory, ref start, out made))
                    throw new Win32Exception();
                CloseHandle(made.Process);
                CloseHandle(made.Thread);
            }
            finally
            {
                if (block != IntPtr.Zero) Marshal.FreeHGlobal(block);
                CloseHandle(token);
            }
        }

        [DllImport("userenv.dll", SetLastError = true)] static extern bool CreateEnvironmentBlock(out IntPtr block, IntPtr token, bool inherit);
        [DllImport("userenv.dll")] static extern bool DestroyEnvironmentBlock(IntPtr block);

        // The variables of Explorer's user, who can be another one than the administrator.
        static string EnvironmentFor(IntPtr token)
        {
            IntPtr block;
            if (!CreateEnvironmentBlock(out block, token, false)) throw new Win32Exception();
            try
            {
                var all = new SortedList(StringComparer.OrdinalIgnoreCase);
                for (IntPtr at = block; ; )
                {
                    string line = Marshal.PtrToStringUni(at);
                    if (line.Length == 0) break;
                    int name = line.IndexOf('=', 1);   // some names start with =
                    if (name > 0) all[line.Substring(0, name)] = line.Substring(name + 1);
                    at = IntPtr.Add(at, (line.Length + 1) * 2);
                }
                all[Mark] = "1";
                // Otherwise "Run this program as administrator" in the file's properties stops the start.
                all[Compat] = "RunAsInvoker";
                var text = new StringBuilder();
                foreach (DictionaryEntry e in all) text.Append(e.Key).Append('=').Append(e.Value).Append('\0');
                return text.Append('\0').ToString();
            }
            finally { DestroyEnvironmentBlock(block); }
        }
    }
}
