// NeatWindows-Setup-Windows10.exe and -Windows11.exe: each carries the program inside it, unpacks it and runs its installer.
// Built by build-setup.ps1. The arguments are those of --install (see Install.cs).
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("NeatWindows Setup")]
[assembly: AssemblyProduct("NeatWindows")]

static class Setup
{
    const int Blocked = 4551;   // ERROR_SYSTEM_INTEGRITY_POLICY_VIOLATION: "An Application Control policy has blocked this file"

    // Windows' own words do not say what blocks it, or that nothing is wrong with the download.
    static string WhyBlocked(bool update)
    {
        object state = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\CI\Policy", "VerifiedAndReputablePolicyState", null);
        bool smart = state is int && (int)state == 1;
        return (update ? "NeatWindows was not updated. The version you have stays as it is.\n\n" : "NeatWindows was not installed.\n\n")
            + (smart
                ? "Smart App Control, a part of Windows 11, blocked it. It blocks programs that are not signed by a company Windows knows, "
                    + "and NeatWindows is not signed yet. Windows has no way to allow just one program.\n\n"
                    + "We do not advise turning Smart App Control off for this: it protects your whole PC."
                : "A rule on this PC decides which programs may run, and it blocked NeatWindows. "
                    + "If the PC belongs to a school or company, ask the people who manage it.")
            + "\n\nNothing on your PC was changed.";
    }

    [STAThread]
    static int Main(string[] args)
    {
        string folder = Path.Combine(Path.GetTempPath(), "NeatWindows-setup-" + Guid.NewGuid().ToString("N"));
        string exe = Path.Combine(folder, "NeatWindows.exe");
        try
        {
            Directory.CreateDirectory(folder);
            using (Stream packed = Assembly.GetExecutingAssembly().GetManifestResourceStream("NeatWindows.exe"))
            using (FileStream file = File.Create(exe))
                packed.CopyTo(file);
            string passed = string.Join(" ", args.Select(a => "\"" + a.TrimEnd('\\') + "\"").ToArray());
            using (Process p = Process.Start(new ProcessStartInfo(exe, "--install " + passed) { UseShellExecute = false }))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        catch (Win32Exception ex)
        {
            MessageBox.Show(ex.NativeErrorCode == Blocked ? WhyBlocked(args.Contains("--update")) : "Not installed: " + ex.Message, "NeatWindows");
            return 1;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Not installed: " + ex.Message, "NeatWindows");
            return 1;
        }
        finally
        {
            try { Directory.Delete(folder, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
