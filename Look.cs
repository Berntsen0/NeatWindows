// How NeatWindows looks: the user's choices (Look, saved in config.json) and the colours made from them (Theme).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace NeatWindows
{
    public class Look
    {
        public static readonly string[] Themes = { "system", "dark", "light" };
        public static readonly string[] TileStyles = { "folder", "stack", "card", "minimal" };
        public static readonly string[] Views = { "grid", "list" };
        public static readonly string[] Sorts = { "manual", "name", "type" };
        public static readonly string[] Places = { "icon", "center" };
        public static readonly int[] IconSizes = { 32, 48, 64 };

        public string theme { get; set; }        // one of Themes
        public string accent { get; set; }       // #RRGGBB, for folders without a colour of their own
        public int opacity { get; set; }         // of an opened folder, 40 to 100 percent
        public int corner { get; set; }          // rounding of an opened folder, 0 to 24
        public int iconSize { get; set; }        // in an opened folder, one of IconSizes
        public bool? labels { get; set; }        // names under the closed folders
        public string tileStyle { get; set; }    // closed folders, one of TileStyles
        public int tileSize { get; set; }        // closed folders, 48 to 112
        public string view { get; set; }         // opened folders, one of Views
        public string openAt { get; set; }       // one of Places
        public int fadeMs { get; set; }          // 0 to 600; -1 in the file means not set

        public Look() { fadeMs = -1; opacity = -1; corner = -1; }

        // Fills in what is missing or not valid, so older settings files keep working.
        public Look Check()
        {
            theme = OneOf(Themes, theme);
            tileStyle = OneOf(TileStyles, tileStyle);
            view = OneOf(Views, view);
            openAt = OneOf(Places, openAt);
            if (Theme.Parse(accent) == null) accent = "#3FA7A0";
            opacity = opacity < 0 ? 96 : Math.Max(40, Math.Min(100, opacity));
            corner = corner < 0 ? 10 : Math.Min(24, corner);
            if (!IconSizes.Contains(iconSize)) iconSize = 48;
            if (labels == null) labels = true;
            tileSize = tileSize <= 0 ? 72 : Math.Max(48, Math.Min(112, tileSize));
            fadeMs = fadeMs < 0 ? 160 : Math.Min(600, fadeMs);
            return this;
        }

        public static string OneOf(string[] allowed, string value)
        {
            return allowed.FirstOrDefault(a => a.Equals((value ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) ?? allowed[0];
        }
    }

    // Colours for everything NeatWindows draws. Changes when the user picks another look.
    static class Theme
    {
        public static bool Dark { get; private set; }
        public static Look Look { get; private set; }
        public static Brush Panel { get; private set; }         // opened folder; see-through as the user chose
        public static Brush Solid { get; private set; }         // same colour, not see-through
        public static Brush Raised { get; private set; }        // fields and buttons on the panel
        public static Brush Line { get; private set; }          // thin borders
        public static Brush Text { get; private set; }
        public static Brush Faint { get; private set; }         // less important text
        public static Brush Hover { get; private set; }
        // Unseen, but can be clicked. Black: white makes a dark wallpaper visibly lighter behind it.
        public static readonly Brush Hit = Frozen(Color.FromArgb(1, 0, 0, 0));
        public static readonly Brush Plate = Frozen(Color.FromArgb(170, 18, 20, 24));  // behind white names on the wallpaper

        // Suggested folder colours. Not the only ones allowed.
        public static readonly string[] Swatches =
            { "#3FA7A0", "#4C8DD9", "#7A6FD0", "#C0609A", "#D0604C", "#D9923B", "#B5A642", "#5FA35A", "#7C8794" };

        static Theme() { Use(new Look().Check()); }

        public static void Use(Look look)
        {
            Look = look;
            Dark = look.theme == "dark" || (look.theme == "system" && SystemIsDark());
            Color panel = Dark ? Color.FromRgb(30, 32, 37) : Color.FromRgb(246, 247, 249);
            Color ink = Dark ? Colors.White : Colors.Black;
            Panel = Frozen(Alpha(panel, (byte)(255 * look.opacity / 100)));
            Solid = Frozen(panel);
            Raised = Frozen(Alpha(ink, (byte)(Dark ? 24 : 14)));
            Hover = Frozen(Alpha(ink, (byte)(Dark ? 20 : 16)));
            Line = Frozen(Alpha(ink, (byte)(Dark ? 44 : 36)));
            Text = Frozen(Dark ? Color.FromRgb(240, 241, 243) : Color.FromRgb(28, 30, 35));
            Faint = Frozen(Dark ? Color.FromRgb(168, 173, 182) : Color.FromRgb(92, 98, 108));
            Menus.Apply();
        }

        public static Color AccentOf(Folder f) { return Parse(f == null ? null : f.color) ?? Parse(Look.accent).Value; }
        public static Brush Accent(Folder f) { return Frozen(AccentOf(f)); }
        public static Brush Selected(Folder f) { return Frozen(Alpha(AccentOf(f), 90)); }
        public static Brush SelectedLine(Folder f) { return Frozen(Alpha(AccentOf(f), 200)); }

        public static Color Alpha(Color c, byte a) { return Color.FromArgb(a, c.R, c.G, c.B); }

        // Mixes two colours: 0 gives a, 1 gives b.
        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        public static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        // A colour from #RRGGBB, or null.
        public static Color? Parse(string text)
        {
            int n;
            text = (text ?? "").Trim();
            if (text.Length != 7 || text[0] != '#'
                || !int.TryParse(text.Substring(1), System.Globalization.NumberStyles.AllowHexSpecifier, null, out n)) return null;
            return Color.FromRgb((byte)(n >> 16), (byte)(n >> 8), (byte)n);
        }

        static bool SystemIsDark()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return key != null && Equals(key.GetValue("AppsUseLightTheme"), 0);
            }
            catch (Exception) { return true; }
        }
    }
}
