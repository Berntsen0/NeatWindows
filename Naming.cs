// Suggests a name for a new folder from what is put in it, as phones do ("Games", "Office").
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NeatWindows
{
    static class Naming
    {
        // Each row: a category, then what belongs to it.
        static readonly Dictionary<string, string> Exes = Table(
            "Games:steam epicgameslauncher galaxyclient battle.net battle.net~launcher riotclientservices leagueclient eadesktop ealauncher origin upc ubisoftconnect robloxplayerbeta robloxplayerlauncher minecraftlauncher playnite.desktopapp",
            "Internet:chrome chrome_proxy msedge msedge_proxy firefox brave opera vivaldi iexplore tor qbittorrent thunderbird outlook.live",
            "Office:winword excel powerpnt outlook onenote msaccess mspub visio winproj soffice swriter scalc simpress sdraw sbase smath acrobat acrord32 foxitpdfreader obsidian notion",
            "Development:code devenv idea64 pycharm64 webstorm64 clion64 rider64 studio64 eclipse notepad++ sublime_text atom git git-bash git-cmd git-gui windowsterminal wt cmd powershell powershell_ise pwsh putty winscp node python pythonw docker docker~desktop postman githubdesktop cursor unity unity~hub unrealeditor robloxstudiobeta",
            "Music:spotify itunes foobar2000 winamp musicbee audacity fl64 fl ableton tidal deezer aimp",
            "Video:vlc wmplayer mpv mpc-hc mpc-hc64 potplayer potplayermini64 obs64 obs32 kodi plex handbrake resolve adobe~premiere~pro afterfx",
            "Photos:photoshop lightroom gimp gimp-2.10 krita mspaint paintdotnet inkscape illustrator irfanview i_view64 darktable xnview",
            "Social:discord telegram whatsapp signal slack teams ms-teams zoom skype messenger viber element",
            "Utilities:7zfm winrar taskmgr regedit mmc control explorer notepad calc snippingtool mstsc charmap msconfig msinfo32 cleanmgr perfmon resmon dfrgui eventvwr write wordpad quickassist psr");

        static readonly Dictionary<string, string> Extensions = Table(
            "Documents:.pdf .doc .docx .odt .rtf .txt .md .xls .xlsx .ods .csv .ppt .pptx .odp .epub",
            "Photos:.jpg .jpeg .png .gif .bmp .tif .tiff .webp .heic .svg .psd .raw",
            "Music:.mp3 .wav .flac .m4a .aac .ogg .wma",
            "Video:.mp4 .mkv .avi .mov .wmv .webm .m4v",
            "Archives:.zip .rar .7z .tar .gz .iso",
            "Utilities:.msc .cpl");

        // Whole words looked for in a program's CompanyName and ProductName (not "Microsoft Corporation": too broad).
        static readonly string[][] Vendors = {
            Row("Games", "Valve|Steam|Epic Games|Riot Games|Blizzard|Electronic Arts|Ubisoft|GOG|Roblox|Mojang|Rockstar Games"),
            Row("Office", "Microsoft Office|LibreOffice|OpenOffice|WPS Office"),
            Row("Development", "Visual Studio|JetBrains|Git|Node\\.js|Python|Android Studio"),
            Row("Internet", "Firefox|Google Chrome|Microsoft Edge|Brave|Opera"),
            Row("Music", "Spotify|Image-Line|Audacity"),
            Row("Video", "VideoLAN|OBS Studio|Blackmagic"),
            Row("Photos", "Photoshop|Lightroom|GIMP|Krita"),
            Row("Social", "Discord|Telegram|WhatsApp|Slack|Zoom|Skype") };

        static readonly Regex GamePath = new Regex(@"\\(steamapps\\common|Epic Games|GOG Games|GOG Galaxy\\Games|Riot Games|XboxGames|EA Games|Ubisoft Game Launcher\\games)\\", RegexOptions.IgnoreCase);
        static readonly Regex GameUrl = new Regex(@"^(steam|com\.epicgames\.launcher|goggalaxy|uplay|origin2?|battlenet|riotclient|roblox(-player)?):|^https?://(store\.steampowered|store\.epicgames|www\.gog|www\.roblox)\.com", RegexOptions.IgnoreCase);

        static string[] Row(string category, string words) { return new[] { category, @"\b(" + words + @")\b" }; }

        static Dictionary<string, string> Table(params string[] rows)
        {
            var table = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string row in rows)
            {
                int colon = row.IndexOf(':');
                // '~' stands for a space inside a name.
                foreach (string key in row.Substring(colon + 1).Split(' ')) table[key.Replace('~', ' ')] = row.Substring(0, colon);
            }
            return table;
        }

        // A short folder name for these files, e.g. "Games". Never throws, never returns null or empty.
        public static string Suggest(IEnumerable<string> paths)
        {
            try
            {
                games = null;
                List<string> files = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
                // GroupBy keeps first-seen order and OrderByDescending is stable, so a tie goes to the earlier file.
                var best = files.Select(p => Safe(() => Category(p))).Where(c => c != null)
                    .GroupBy(c => c).OrderByDescending(g => g.Count()).FirstOrDefault();
                if (best != null && best.Count() * 2 >= files.Count) return best.Key;
                List<string> menus = files.Select(p => Safe(() => StartMenuFolder(p))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return menus.Count == 1 && menus[0] != null ? menus[0] : "Folder";
            }
            catch (Exception) { return "Folder"; }
        }

        static string Safe(Func<string> get)
        {
            try { return get(); }
            catch (Exception) { return null; }   // one bad path must not spoil the others
        }

        // Network paths are judged by their text only: touching them can hang for many seconds.
        static bool Local(string path) { return !Network.Away(path); }

        static string Category(string path)
        {
            if (Local(path) && File.Exists(path))
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".url") return UrlCategory(path);
                if (ext == ".lnk") return LinkCategory(path);
            }
            return TargetCategory(path);
        }

        static string UrlCategory(string path)
        {
            string line = File.ReadLines(path).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase));
            if (line == null) return null;
            string url = line.Substring(4).Trim();
            if (GameUrl.IsMatch(url)) return "Games";
            return url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "Internet" : null;
        }

        static string LinkCategory(string path)
        {
            string target, arguments;
            ReadLink(path, out target, out arguments);
            // Squirrel apps (Discord, Slack...) start through Update.exe.
            Match squirrel = Regex.Match(arguments, @"--processStart[ =]""?([^"" ]+\.exe)", RegexOptions.IgnoreCase);
            if (squirrel.Success) target = squirrel.Groups[1].Value;
            // Steam and others can also be started with a URL as an argument.
            if (Regex.IsMatch(arguments, @"-applaunch |steam://|--launch-product=", RegexOptions.IgnoreCase)) return "Games";

            string found = target.Length == 0 ? null : TargetCategory(target);
            if (found != null) return found;
            // No usable target (Store apps, MSI "advertised" shortcuts): go by the shortcut's own name.
            if (target.Length > 0 && target.IndexOf(@"\Windows\Installer\", StringComparison.OrdinalIgnoreCase) < 0) return null;
            string name = Path.GetFileNameWithoutExtension(path);
            return Lookup(Exes, name) ?? Vendor(name);
        }

        static string TargetCategory(string path)
        {
            if (path.IndexOf(@"\Epic Games\UE_", StringComparison.OrdinalIgnoreCase) >= 0) return "Development";
            if (GamePath.IsMatch(path)) return "Games";
            bool local = Local(path);
            if (local && Directory.Exists(path)) return "Folders";
            string ext = Path.GetExtension(path);
            if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)) return Lookup(Extensions, ext);

            string found = Lookup(Exes, Path.GetFileNameWithoutExtension(path));
            if (found == null && local && File.Exists(path))
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
                found = Vendor(info.CompanyName + " | " + info.ProductName);
            }
            if (found != null) return found;
            if (IsGame(path)) return "Games";
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\";
            bool ownTool = path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)
                && !path.StartsWith(windows + @"Installer\", StringComparison.OrdinalIgnoreCase);
            return ownTool ? "Utilities" : null;
        }

        static HashSet<string> games;

        // Windows keeps a list of the programs that it takes for games, wherever they are.
        static bool IsGame(string path)
        {
            if (games == null)
            {
                games = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (RegistryKey all = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children"))
                    foreach (string name in all == null ? new string[0] : all.GetSubKeyNames())
                        using (RegistryKey one = all.OpenSubKey(name))
                            games.Add(one == null ? "" : one.GetValue("MatchedExeFullPath") as string ?? "");
            }
            return games.Contains(path);
        }

        static string Lookup(Dictionary<string, string> table, string key)
        {
            string value;
            return table.TryGetValue(key, out value) ? value : null;
        }

        static string Vendor(string text)
        {
            string[] row = Vendors.FirstOrDefault(v => Regex.IsMatch(text, v[1], RegexOptions.IgnoreCase));
            return row == null ? null : row[0];
        }

        // The first folder below a Start Menu's Programs folder, or null.
        static string StartMenuFolder(string path)
        {
            Match m = Regex.Match(path, @"\\Start Menu\\Programs\\([^\\]+)\\", RegexOptions.IgnoreCase);
            return m.Success && !m.Groups[1].Value.Equals("Startup", StringComparison.OrdinalIgnoreCase) && !m.Groups[1].Value.StartsWith("(") ? m.Groups[1].Value : null;
        }

        // Reads a .lnk as stored. Resolve is never called, so no search for a missing target and no dialogs.
        static void ReadLink(string path, out string target, out string arguments)
        {
            object link = new ShellLink();
            try
            {
                ((IPersistFile)link).Load(path, 0);
                var file = new StringBuilder(1024);
                var args = new StringBuilder(1024);
                ((IShellLinkW)link).GetPath(file, file.Capacity, IntPtr.Zero, 4);   // 4 = SLGP_RAWPATH
                ((IShellLinkW)link).GetArguments(args, args.Capacity);
                target = Environment.ExpandEnvironmentVariables(file.ToString());
                arguments = args.ToString();
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        // Methods must stay in the order of the COM interface; the unused ones are only placeholders.
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, IntPtr findData, int flags);
            void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription();
            void GetWorkingDirectory(); void SetWorkingDirectory();
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int length);
        }
    }
}
