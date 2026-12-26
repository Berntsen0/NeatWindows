// NeatWindows-Setup-Windows10.exe and -Windows11.exe: each carries the program inside it, unpacks it and runs its installer.
// Built by build-setup.ps1. The arguments are those of --install (see Install.cs).
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("NeatWindows Setup")]
[assembly: AssemblyProduct("NeatWindows")]

static class Setup
{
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
