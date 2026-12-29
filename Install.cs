// Installing for one user, without administrator rights, and uninstalling again.
// NeatWindows-Setup-Windows10.exe or -Windows11.exe (setup\Setup.cs) unpacks the program and runs it with --install. Windows'
// list of apps runs the installed program with --uninstall.
//
//   --install   [--to folder] [--quiet] [--no-start] [--no-autostart] [--update]
//   --uninstall [--quiet] [--remove-settings]
//
// With --quiet nothing is asked, and messages go to %TEMP%\NeatWindows-setup.log.
// --update is for Updates.cs, also that of older versions: nothing is asked, but what goes wrong is shown.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using Microsoft.Win32;

namespace NeatWindows
{
    static class Installer
    {
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NeatWindows";
        const string ExeName = "NeatWindows.exe", Title = "NeatWindows";

        static bool quiet, updating;
        static string stopped;   // the program file of the copy that was closed for the new one

        static string DefaultFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "NeatWindows"); }
        }

        static string StartMenuLink
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "NeatWindows.lnk"); }
        }

        static string Self { get { return Process.GetCurrentProcess().MainModule.FileName; } }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        // Returns the exit code.
        public static int Run(string[] args)
        {
            updating = args.Contains("--update");
            quiet = updating || args.Contains("--quiet");
            try { return args[0] == "--install" ? Install(args) : Uninstall(args); }
            catch (Exception ex)
            {
                if (updating) quiet = false;
                // The program file is replaced in one go, so this is the old one or the new one, but whole.
                if (stopped != null && File.Exists(stopped))
                    Process.Start(new ProcessStartInfo(stopped) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(stopped) });
                Say((args[0] == "--install" ? "Not installed: " : "Not uninstalled: ") + ex.Message);
                return 1;
            }
        }

        static void Say(string message)
        {
            if (!quiet) MessageBox.Show(message, Title);
            else File.AppendAllText(Path.Combine(Path.GetTempPath(), "NeatWindows-setup.log"), DateTime.Now + " " + message + "\r\n");
        }

        // In quiet mode the answer is the given one.
        static bool Ask(string question, bool otherwise)
        {
            if (quiet) return otherwise;
            return MessageBox.Show(question, Title, MessageBoxButton.YesNo, MessageBoxImage.Question,
                otherwise ? MessageBoxResult.Yes : MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        static string InstalledFolder()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey))
                return key == null ? null : key.GetValue("InstallLocation") as string;
        }

        // Is this the installed copy?
        public static bool IsInstalled
        {
            get
            {
                string folder = InstalledFolder();
                return folder != null && Same(folder.TrimEnd('\\'), Path.GetDirectoryName(Self));
            }
        }

        // ---- Install -----------------------------------------------------------------------------

        static int Install(string[] args)
        {
            // Only installing is refused. Restoring and uninstalling must always work: they give files back.
            if (WindowsVersion.Mismatch != null) throw new InvalidOperationException(WindowsVersion.Mismatch);
            int to = Array.IndexOf(args, "--to");
            string installed = InstalledFolder();
            string folder = Path.GetFullPath(to >= 0 && to + 1 < args.Length ? args[to + 1] : installed ?? DefaultFolder).TrimEnd('\\');
            if (installed != null && !Same(installed, folder))
                throw new InvalidOperationException("NeatWindows is already installed in " + installed + ". Uninstall that first.");
            string exe = Path.Combine(folder, ExeName), config = Path.Combine(folder, "config.json");
            bool update = File.Exists(exe);
            string version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            if (!Ask((update ? "Update NeatWindows to version " : "Install NeatWindows ") + version + " in\n" + folder + "?", true)) return 2;

            // A copy that runs from somewhere else would fight with this one, and it may have files hidden.
            // A quiet install leaves it alone, as nobody is there to agree: then nothing is started.
            // An update comes from the installed copy itself, so another one does not matter.
            string other = updating ? null : OtherCopy(exe);
            bool aside = quiet && other != null;
            if (aside)
            {
                Say("Another copy of NeatWindows is in use, so it is left in charge: " + other);
                other = null;
            }
            bool move = false;
            if (other != null)
            {
                move = !File.Exists(config) && File.Exists(Beside(other, "config.json"));
                if (!Ask("Another copy of NeatWindows is in use:\n" + other + "\n\n"
                    + (move ? "Close it and move its settings and folders to the installed one?" : "Close it and go on? The installed one keeps its own settings."), true))
                    return 2;
                Stop(Beside(other, "config.json"));
            }

            bool autostart = !aside && !args.Contains("--no-autostart");
            // An update keeps the choice made before.
            autostart = autostart && (update ? Autostart.PointsTo(exe) || (other != null && Autostart.PointsTo(other))
                : Ask("Start NeatWindows when you sign in to Windows?", true));

            // Settings that an uninstall kept.
            bool kept = !update && File.Exists(config);
            if (IsRunning(Program.IdFor(config))) stopped = exe;
            Stop(config);
            Directory.CreateDirectory(folder);
            if (!Same(Self, exe)) Copy(Self, exe);
            if (move) MoveSettings(other, folder);
            if (kept) HideFiled(config);

            if (autostart) Autostart.Set(exe);
            else if (other != null && Autostart.PointsTo(other)) Autostart.Remove();
            string icon = Path.Combine(folder, "program.ico");
            File.WriteAllBytes(icon, AppIcon.File());
            Shortcuts.WriteStartMenu(StartMenuLink, exe, icon);
            Register(folder, exe, icon, version);

            if (!aside && !args.Contains("--no-start"))
                Process.Start(new ProcessStartInfo(exe, updating ? "--updated" : "") { UseShellExecute = false, WorkingDirectory = folder });
            stopped = null;
            Say((update ? "NeatWindows is updated." : "NeatWindows is installed. Its icon is by the clock.") + HookNote(other, exe));
            return 0;
        }

        // The uninstall showed the files in folders on the desktop again.
        static void HideFiled(string config)
        {
            Config c = Config.Load(config);
            Action save = () => c.Save(config);
            List<string> refused = c.folders.SelectMany(f => f.apps).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                .Where(app => !DesktopFiles.Hide(c, app, save) && DesktopFiles.CanAsk(app, true)).ToList();
            if (!quiet && refused.Count > 0)
            {
                DesktopFiles.Record(c, refused);
                save();
                DesktopFiles.Ask(true, refused);
                DesktopFiles.Settle(c, refused);
            }
            save();
        }

        static string Beside(string exe, string file) { return Path.Combine(Path.GetDirectoryName(exe), file); }

        // The program file of a copy that runs, or starts with Windows, from somewhere else. Or null.
        static string OtherCopy(string exe)
        {
            foreach (string path in Running().Concat(new[] { Autostart.Target() }))
                if (path != null && !Same(path, exe) && !Same(path, Self) && File.Exists(path)
                    && Same(Path.GetFileName(path), ExeName) && File.Exists(Beside(path, "config.json")))
                    return path;
            return null;
        }

        static IEnumerable<string> Running()
        {
            foreach (Process p in Process.GetProcessesByName("NeatWindows"))
            {
                string path = null;
                try { if (p.Id != Process.GetCurrentProcess().Id) path = p.MainModule.FileName; }
                catch (System.ComponentModel.Win32Exception) { }   // another user's, or run as administrator
                catch (InvalidOperationException) { }              // gone already
                if (path != null) yield return path;
            }
        }

        // The copy that was just told to exit can take a moment to be gone.
        static bool OthersRun()
        {
            for (int attempt = 0; attempt < 30; attempt++)
            {
                if (!Running().Any()) return false;
                Thread.Sleep(100);
            }
            return true;
        }

        // Asks the copy that uses this settings file to exit, and waits until it has.
        static void Stop(string config)
        {
            string id = Program.IdFor(config);
            if (!IsRunning(id)) return;
            Program.Send(id, new[] { "--exit" });
            var clock = Stopwatch.StartNew();
            while (IsRunning(id))
            {
                if (clock.ElapsedMilliseconds > 15000) throw new TimeoutException("NeatWindows did not exit. Exit it from its icon by the clock, then try again.");
                Thread.Sleep(100);
            }
        }

        static bool IsRunning(string id)
        {
            Mutex m;
            if (!Mutex.TryOpenExisting(id, out m)) return false;
            m.Dispose();
            return true;
        }

        // Never leaves half a program: the new file is written beside the old one and then takes its place.
        static void Copy(string from, string to)
        {
            string part = to + ".new";
            try
            {
                File.Copy(from, part, true);
                // The program file stays locked for a moment after it exits.
                for (int attempt = 0; ; attempt++)
                    try
                    {
                        if (File.Exists(to)) File.Replace(part, to, null);
                        else File.Move(part, to);
                        return;
                    }
                    catch (Exception ex)
                    {
                        if (attempt == 50 || !(ex is IOException || ex is UnauthorizedAccessException)) throw;
                        Thread.Sleep(100);
                    }
            }
            finally { Delete(part); }
        }

        // The old copy keeps its files, so that nothing is lost if this goes wrong.
        static void MoveSettings(string oldExe, string folder)
        {
            string oldConfig = Beside(oldExe, "config.json");
            Config c = Config.Load(oldConfig);
            // Its folder shortcuts open the old copy. The installed one makes new ones.
            Shortcuts.ConfigPath = oldConfig;
            foreach (Folder f in c.folders) Shortcuts.Delete(f);
            string backups = Beside(oldExe, "backups");
            if (Directory.Exists(backups))
            {
                Directory.CreateDirectory(Path.Combine(folder, "backups"));
                foreach (string file in Directory.GetFiles(backups, "config-*.json"))
                    File.Copy(file, Path.Combine(folder, "backups", Path.GetFileName(file)), true);
            }
            c.Save(Path.Combine(folder, "config.json"));
        }

        static void Register(string folder, string exe, string icon, string version)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", "NeatWindows");
                key.SetValue("DisplayVersion", version);
                key.SetValue("DisplayIcon", icon);
                key.SetValue("InstallLocation", folder);
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                key.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
                key.SetValue("QuietUninstallString", "\"" + exe + "\" --uninstall --quiet");
                key.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        // Claude Code's hooks name the program by its path. They are the user's to change.
        static string HookNote(string oldExe, string newExe)
        {
            if (oldExe == null || !HooksName(oldExe)) return "";
            return "\n\nClaude Code's hooks still run the old copy. In %USERPROFILE%\\.claude\\settings.json, change\n"
                // As that file writes them: single backslashes would break it.
                + oldExe.Replace('\\', '/') + "\nto\n" + newExe.Replace('\\', '/');
        }

        static bool HooksName(string exe)
        {
            try
            {
                string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");
                if (!File.Exists(file)) return false;
                // In JSON a backslash is written twice.
                string text = File.ReadAllText(file).Replace(@"\\", "/").Replace('\\', '/');
                return text.IndexOf(exe.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        // ---- Uninstall ---------------------------------------------------------------------------

        static int Uninstall(string[] args)
        {
            string folder = Path.GetDirectoryName(Self), installed = InstalledFolder();
            // Never delete anything around a copy that was not installed.
            if (installed == null || !Same(installed, folder))
                throw new InvalidOperationException("This copy of NeatWindows was not installed, so there is nothing to uninstall.");
            if (!Ask("Uninstall NeatWindows?\n\nFiles that it hid on your desktop will be shown again.", true)) return 2;
            bool remove = args.Contains("--remove-settings")
                || Ask("Also delete your settings, folders and widgets?\n\nWith No they are kept for a later install.", false);

            string config = Path.Combine(folder, "config.json");
            Stop(config);

            // What a normal exit puts back is put back here too, in case it did not get to exit.
            var missing = new List<string>();
            Shortcuts.ConfigPath = config;
            if (File.Exists(config))
            {
                Config c = Config.Load(config);   // an unreadable file stops here: it says what is hidden
                missing = quiet ? DesktopFiles.RestoreAll(c) : DesktopFiles.RestoreAllAsking(c);
                c.Save(config);
                if (c.notifications.bannersBefore.Count > 0)
                {
                    WindowsNotes.Restore(c.notifications.bannersBefore);
                    c.notifications.bannersBefore.Clear();
                }
                WindowsNotes.Unmute(c.notifications);
                if (c.taskbar.lockedLayout != 0) KeyboardLock.Stop(c.taskbar.shortcutsBefore);
                bool realIcons = c.realIcons;
                c.realIcons = false;
                Shortcuts.Clean(c);   // removes the folder shortcuts
                c.realIcons = realIcons;
                c.Save(config);
            }

            Shortcuts.RemoveFromMenus(Self);
            Shortcuts.RemoveStartMenu(StartMenuLink, Self);
            if (Autostart.PointsTo(Self)) Autostart.Remove();

            // Shared by all copies, so only when no other one is running.
            if (!OthersRun()) Platform.RemoveTaskbarFiles();

            // The only record of what is still hidden is never deleted.
            bool keep = !remove || missing.Count > 0;
            if (!keep) DeleteSettings(folder);
            Delete(Path.Combine(folder, "program.ico"));
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);

            string message = "NeatWindows is uninstalled.";
            if (keep) message += "\n\nYour settings are still in " + folder;
            if (missing.Count > 0)
                message += "\n\nThese files were not found or could not be shown again, so they may still be hidden:\n" + string.Join("\n", missing.ToArray());
            if (HooksName(Self)) message += "\n\nClaude Code's hooks still name the program. Remove them from %USERPROFILE%\\.claude\\settings.json";
            Say(message);
            DeleteSelf(folder);
            return 0;
        }

        static void Delete(string file)
        {
            if (!File.Exists(file)) return;
            File.SetAttributes(file, FileAttributes.Normal);
            File.Delete(file);
        }

        // Only what NeatWindows made, by name. Anything else in the folder stays.
        static void DeleteSettings(string folder)
        {
            foreach (string name in new[] { "config.json", "config.json.bak", "config.json.tmp", "config.json.errors.log" })
                Delete(Path.Combine(folder, name));
            DeleteIn(Path.Combine(folder, "icons"), "*.ico");
            DeleteIn(Path.Combine(folder, "icons"), "*.tmp");
            DeleteIn(Path.Combine(folder, "backups"), "config-*.json");
            // Shared by all copies, so only when no other one is running.
            if (OthersRun()) return;
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeatWindows");
            Delete(Path.Combine(data, "discord.token"));
            Delete(Path.Combine(data, "ai.keys"));
            Delete(Path.Combine(data, "AGENTS.md"));
            Delete(Path.Combine(data, "AGENTS.old.md"));
            foreach (Pack pack in new[] { VoicePack.Files, NorwegianVoice.Small, NorwegianVoice.Large, SpeechPack.Norwegian, SpeechPack.English })
                try { pack.Remove(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            DeleteIn(Path.Combine(data, "agents"), "*.txt");
            RemoveEmpty(Path.Combine(data, "agents"));
            RemoveEmpty(data);
        }

        static void DeleteIn(string folder, string pattern)
        {
            if (Directory.Exists(folder))
                foreach (string file in Directory.GetFiles(folder, pattern)) Delete(file);
        }

        static void RemoveEmpty(string folder)
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }

        // A running program cannot delete itself, so a command does it once this one has ended.
        // rd without /s removes a folder only if it is empty.
        static void DeleteSelf(string folder)
        {
            string command = "ping -n 4 127.0.0.1 >nul & del /f /q \"" + Self + "\" & rd \"" + Path.Combine(folder, "icons")
                + "\" & rd \"" + Path.Combine(folder, "backups") + "\" & rd \"" + folder + "\"";
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/s /c \"" + command + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath()
            });
        }
    }
}
