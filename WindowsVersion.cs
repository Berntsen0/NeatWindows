// Which Windows this PC runs. Each build of NeatWindows is for one of them: build.ps1 adds
// win10\Platform.cs or win11\Platform.cs, which hold what the two do differently.
namespace NeatWindows
{
    static class WindowsVersion
    {
        // Asked of the registry: a program without a manifest is told it runs on an older Windows.
        public static readonly int Build = Read();
        public static int Running { get { return Build >= 22000 ? 11 : 10; } }

        // What to say when this build is on the other Windows, or null.
        public static string Mismatch
        {
            get
            {
                return Build == 0 || Running == Platform.Windows ? null
                    : "This is NeatWindows for Windows " + Platform.Windows + ", but this PC runs Windows " + Running
                        + ". Get NeatWindows for Windows " + Running + ".";
            }
        }

        static int Read()
        {
            using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                int build;
                return key != null && int.TryParse(key.GetValue("CurrentBuildNumber") as string, out build) ? build : 0;
            }
        }
    }
}
