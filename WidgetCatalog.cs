// The kinds of widget, what can be chosen for each, and the ready-made presets.
// A new kind needs a view in WidgetViews.cs and an entry here; the settings page follows by itself.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;

namespace NeatWindows
{
    enum Setting { Toggle, Choice, Number, Text, Date, File, Folder, Color }

    // One thing that can be chosen for a kind of widget, saved in its options.
    class WidgetSetting
    {
        public Setting Type;
        public string Key, Name, Explain, Default = "";
        public string[] Values, Labels;          // of a choice
        public int Min, Max, Step = 1;           // of a number
        public string Unit = "";

        public static WidgetSetting Toggle(string key, string name, string explain, bool on)
        {
            return new WidgetSetting { Type = Setting.Toggle, Key = key, Name = name, Explain = explain, Default = on.ToString() };
        }

        // options: value, label, value, label... The first is the default.
        public static WidgetSetting Choice(string key, string name, string explain, params string[] options)
        {
            return new WidgetSetting
            {
                Type = Setting.Choice, Key = key, Name = name, Explain = explain, Default = options[0],
                Values = options.Where((s, i) => i % 2 == 0).ToArray(), Labels = options.Where((s, i) => i % 2 == 1).ToArray()
            };
        }

        public static WidgetSetting Number(string key, string name, string explain, int usual, int min, int max, int step, string unit)
        {
            return new WidgetSetting
            {
                Type = Setting.Number, Key = key, Name = name, Explain = explain,
                Default = usual.ToString(CultureInfo.InvariantCulture), Min = min, Max = max, Step = step, Unit = unit
            };
        }

        public static WidgetSetting Field(Setting type, string key, string name, string explain, string usual = "")
        {
            return new WidgetSetting { Type = type, Key = key, Name = name, Explain = explain, Default = usual };
        }
    }

    class WidgetKind
    {
        public string Id, Name, Explain;
        public string Keywords = "";             // other words a search finds it by
        public string Category = "Other";       // the group under Add widgets; one of WidgetCatalog.Categories
        public char Glyph;                       // from Segoe MDL2 Assets
        public Size Size;                        // the usual size, before scaling
        public bool Resizable;
        public Size MinSize = new Size(120, 90);
        public Func<WidgetView> NewView;
        public Func<Widget, Size> Fit;           // a size that depends on the choices, or null
        public WidgetSetting[] Settings = new WidgetSetting[0];

        public Size SizeOf(Widget w) { return Fit == null ? Size : Fit(w); }
    }

    // A ready-made widget: a kind with choices already made.
    class Preset
    {
        public string Name, Explain, Kind;
        public string Show = "always", Back = "card", Color;
        public int Scale = 100;
        public double Width, Height;
        public string[] Options = new string[0];   // key, value, key, value...

        public Widget Make()
        {
            var w = new Widget { id = Config.NewId(), kind = Kind, show = Show, back = Back, color = Color, scale = Scale, width = Width, height = Height };
            w.Check();
            for (int i = 0; i + 1 < Options.Length; i += 2) w.options[Options[i]] = Options[i + 1];
            // A countdown needs a date ahead of the day it is made.
            if (w.Get("date") == "newyear") w.options["date"] = (DateTime.Today.Year + 1) + "-01-01";
            return w;
        }
    }

    // Several presets added together.
    class PresetSet
    {
        public string Name, Explain;
        public string[] Presets;
    }

    static class WidgetCatalog
    {
        static readonly WidgetSetting Hours = WidgetSetting.Choice("hours", "Clock", "How the time is written.", "24", "24 hour", "12", "12 hour");

        // In the order they are listed under Add widgets.
        public static readonly string[] Categories = { "Time", "Weather", "Performance", "Notes", "Media", "Apps and messages", "Other" };

        public static readonly WidgetKind[] Kinds =
        {
            new WidgetKind
            {
                Id = "clock", Keywords = "time watch", Category = "Time", Name = "Clock", Glyph = '\uE823', Explain = "The time, digital or with hands.", Size = new Size(220, 110),
                Fit = w => w.Get("face") == "analog" ? new Size(180, 196) : new Size(w.Flag("seconds", false) ? 260 : 220, w.Flag("date", true) ? 112 : 90),
                NewView = () => new ClockView(),
                Settings = new[]
                {
                    WidgetSetting.Choice("face", "Face", "Numbers or hands.", "digital", "Digital", "analog", "Analog"), Hours,
                    WidgetSetting.Toggle("seconds", "Seconds", "Count the seconds too.", false),
                    WidgetSetting.Toggle("date", "Date", "Write the date under the time.", true)
                }
            },
            new WidgetKind
            {
                Id = "worldclock", Keywords = "timezone", Category = "Time", Name = "World clock", Glyph = '\uE774', Explain = "The time in other cities.", Size = new Size(220, 120),
                Fit = w => new Size(220, 30 + 33 * Math.Max(1, WorldClockView.Names(w.Get("cities", WorldClockView.Usual)).Length)),
                NewView = () => new WorldClockView(),
                Settings = new[]
                {
                    WidgetSetting.Field(Setting.Text, "cities", "Cities", "Up to 8, with commas between. Large cities such as Oslo, Dubai or Sydney.", WorldClockView.Usual),
                    Hours
                }
            },
            new WidgetKind
            {
                Id = "date", Category = "Time", Name = "Date", Glyph = '\uE787', Explain = "Today in large figures.", Size = new Size(170, 150),
                Fit = w => new Size(170, w.Flag("week", false) ? 166 : 150),
                NewView = () => new DateView(),
                Settings = new[] { WidgetSetting.Toggle("week", "Week number", "Add the number of the week.", false) }
            },
            new WidgetKind
            {
                Id = "calendar", Category = "Time", Name = "Calendar", Glyph = '\uE8BF', Explain = "A month, with arrows to the others.", Size = new Size(240, 210),
                Fit = w => new Size(w.Flag("weeks", false) ? 268 : 240, 212),
                NewView = () => new CalendarView(),
                Settings = new[]
                {
                    WidgetSetting.Choice("first", "First day of the week", "", "system", "As Windows", "monday", "Monday", "sunday", "Sunday"),
                    WidgetSetting.Toggle("weeks", "Week numbers", "Number each row.", false)
                }
            },
            new WidgetKind
            {
                Id = "countdown", Keywords = "birthday", Category = "Time", Name = "Countdown", Glyph = '\uE916', Explain = "Days left until a date.", Size = new Size(190, 140),
                NewView = () => new CountdownView(),
                Settings = new[]
                {
                    WidgetSetting.Field(Setting.Text, "title", "Title", "What is being waited for."),
                    WidgetSetting.Field(Setting.Date, "date", "Date", "As 2027-06-01, or 2027-06-01 18:00."),
                    WidgetSetting.Toggle("yearly", "Every year", "For birthdays and holidays.", false)
                }
            },
            new WidgetKind
            {
                Id = "timer", Keywords = "pomodoro alarm", Category = "Time", Name = "Timer", Glyph = '\uE917', Explain = "Countdown, stopwatch or work timer.", Size = new Size(200, 140),
                NewView = () => new TimerView(),
                Settings = new[]
                {
                    WidgetSetting.Choice("mode", "Kind", "The work timer takes turns between work and breaks.", "timer", "Timer", "stopwatch", "Stopwatch", "work", "Work timer"),
                    WidgetSetting.Field(Setting.Text, "title", "Title", "Of a timer, also said when it is done.", "Timer"),
                    WidgetSetting.Number("minutes", "Minutes", "Of a timer or a work period.", 25, 1, 180, 1, " min"),
                    WidgetSetting.Number("break", "Break", "Of the work timer.", 5, 1, 60, 1, " min"),
                    WidgetSetting.Toggle("sound", "Sound", "Play a sound when time is up.", true)
                }
            },
            new WidgetKind
            {
                Id = "greeting", Category = "Other", Name = "Greeting", Glyph = '\uE76E', Explain = "Good morning, with your name or a message.", Size = new Size(340, 100),
                Resizable = true, MinSize = new Size(180, 80),
                NewView = () => new GreetingView(),
                Settings = new[]
                {
                    WidgetSetting.Field(Setting.Text, "name", "Name", "Who is greeted.", Environment.UserName),
                    WidgetSetting.Field(Setting.Text, "message", "Message", "Shown under the greeting. Empty shows the date.")
                }
            },
            new WidgetKind
            {
                Id = "weather", Keywords = "forecast temperature", Category = "Weather", Name = "Weather", Glyph = '\uE753', Explain = "Now and the days ahead, from open-meteo.com.", Size = new Size(250, 90),
                Fit = w => new Size(w.Number("days", 0, 0, 5) > 3 ? 290 : 250,
                    86 + (w.Flag("details", false) ? 18 : 0) + (w.Number("days", 0, 0, 5) > 0 ? 88 : 0)),
                NewView = () => new WeatherView(),
                Settings = new[]
                {
                    WidgetSetting.Field(Setting.Text, "city", "City", "The name is sent to open-meteo.com."),
                    WidgetSetting.Choice("units", "Units", "", "c", "\u00B0C and m/s", "f", "\u00B0F and mph"),
                    WidgetSetting.Number("days", "Forecast", "Days after today.", 0, 0, 5, 1, " days"),
                    WidgetSetting.Toggle("details", "Details", "How it feels, and the wind.", false)
                }
            },
            new WidgetKind
            {
                Id = "system", Keywords = "cpu ram processor memory performance", Category = "Performance", Name = "System", Glyph = '\uE950', Explain = "Processor, memory, disks, battery and network.", Size = new Size(230, 90),
                Fit = w => new Size(230, 26 + 32 * Math.Max(1, SystemView.RowsOf(w))),
                NewView = () => new SystemView(),
                Settings = new[]
                {
                    WidgetSetting.Toggle("cpu", "Processor", "How busy it is.", true),
                    WidgetSetting.Toggle("memory", "Memory", "How much is in use.", true),
                    WidgetSetting.Toggle("disks", "Disks", "Free room on each built-in drive.", false),
                    WidgetSetting.Toggle("battery", "Battery", "Charge of a laptop.", false),
                    WidgetSetting.Toggle("network", "Network speed", "What is coming in and going out.", false),
                    WidgetSetting.Toggle("uptime", "Uptime", "Time since Windows started.", false)
                }
            },
            new WidgetKind
            {
                Id = "note", Keywords = "memo text", Category = "Notes", Name = "Note", Glyph = '\uE70B', Explain = "Write straight on the desktop.", Size = new Size(230, 180),
                Resizable = true,
                NewView = () => new NoteView(),
                Settings = new[]
                {
                    WidgetSetting.Choice("paper", "Paper", "A colour like a sticky note.", "none", "None", "yellow", "Yellow", "pink", "Pink", "green", "Green", "blue", "Blue"),
                    WidgetSetting.Number("font", "Text size", "", 14, 10, 32, 1, " pt")
                }
            },
            new WidgetKind
            {
                Id = "todo", Keywords = "todo tasks checklist", Category = "Notes", Name = "To-do list", Glyph = '\uE9D5', Explain = "Tasks to tick off.", Size = new Size(250, 240),
                Resizable = true, MinSize = new Size(160, 120),
                NewView = () => new TodoView(),
                Settings = new[] { WidgetSetting.Field(Setting.Text, "title", "Title", "Above the list.", "To do") }
            },
            new WidgetKind
            {
                Id = "launcher", Keywords = "shortcuts apps dock", Category = "Apps and messages", Name = "Launcher", Glyph = '\uE71D', Explain = "Apps and files, one click away.", Size = new Size(260, 120),
                Resizable = true, MinSize = new Size(90, 70),
                NewView = () => new LauncherView(),
                Settings = new[]
                {
                    WidgetSetting.Toggle("names", "Names", "Under each icon.", true),
                    WidgetSetting.Number("icons", "Icon size", "", 32, 24, 64, 8, " px")
                }
            },
            new WidgetKind
            {
                Id = "photos", Keywords = "pictures images slideshow", Category = "Media", Name = "Photo frame", Glyph = '\uE91B', Explain = "The pictures of a folder, one after another.", Size = new Size(260, 190),
                Resizable = true,
                NewView = () => new PhotosView(),
                Settings = new[]
                {
                    WidgetSetting.Field(Setting.Folder, "folder", "Folder", "Also: drop a folder on the widget."),
                    WidgetSetting.Number("seconds", "Each picture", "A click goes to the next one.", 30, 5, 600, 5, " s"),
                    WidgetSetting.Choice("fit", "Fit", "", "fill", "Fill the frame", "fit", "Whole picture"),
                    WidgetSetting.Toggle("shuffle", "Shuffle", "In no particular order.", true)
                }
            },
            new WidgetKind
            {
                Id = "media", Keywords = "music audio sound", Category = "Media", Name = "Media controls", Glyph = '\uE768', Explain = "Play, pause, skip and volume.", Size = new Size(230, 100),
                Fit = w => new Size(230, w.Flag("volume", true) ? 100 : 60),
                NewView = () => new MediaView(),
                Settings = new[] { WidgetSetting.Toggle("volume", "Volume", "A slider and a mute button.", true) }
            },
            new WidgetKind
            {
                Id = "spotify", Keywords = "music songs", Category = "Media", Name = "Spotify", Glyph = '\uE8D6', Explain = "The song, its cover and the buttons.", Size = new Size(320, 110),
                Fit = w => w.Get("layout") == "large" ? new Size(220, w.Flag("progress", true) ? 312 : 294) : new Size(320, 110),
                NewView = () => new SpotifyView(),
                Settings = new[]
                {
                    WidgetSetting.Choice("layout", "Layout", "A small cover beside the words, or a large one above.", "row", "Row", "large", "Large cover"),
                    WidgetSetting.Toggle("progress", "Progress", "A bar to see and change the position.", true)
                }
            },
            new WidgetKind
            {
                Id = "discord", Keywords = "chat calls", Category = "Apps and messages", Name = "Discord", Glyph = '\uE8BD', Explain = "Messages and calls from people you choose.", Size = new Size(260, 160),
                Resizable = true,
                NewView = () => new DiscordView(),
                Settings = new[]
                {
                    WidgetSetting.Field(Setting.Text, "app", "Application ID", "Of your own application in the Discord Developer Portal."),
                    WidgetSetting.Field(Setting.Text, "people", "People", "Whose messages and calls show."),
                    WidgetSetting.Toggle("text", "Message text", "Show the latest message, not only the number.", true)
                }
            },
            new WidgetKind
            {
                Id = "assistant", Keywords = "ai chat claude codex gemini gpt chatbox", Category = "Apps and messages", Name = "AI assistant", Glyph = '\uE8F2',
                Explain = "A chat with your own AI. Connect it on the AI assistant page.", Size = new Size(340, 380), MinSize = new Size(240, 200),
                Resizable = true,
                NewView = () => new AssistantView(),
                Settings = new[] { WidgetSetting.Number("font", "Text size", "", 13, 10, 28, 1, " pt") }
            },
            new WidgetKind
            {
                Id = "script", Keywords = "powershell", Category = "Other", Name = "Script", Glyph = '\uE756', Explain = "What a script of yours writes out.", Size = new Size(300, 200),
                Resizable = true,
                NewView = () => new ScriptView(),
                Settings = new[]
                {
                    WidgetSetting.Field(Setting.File, "script", "Script", "A .ps1, .bat or .cmd file. It runs unseen with your rights, so choose only scripts you trust."),
                    WidgetSetting.Field(Setting.Text, "title", "Title", "Empty shows the file's name."),
                    WidgetSetting.Number("seconds", "Run every", "While the widget shows.", 60, 5, 600, 5, " s"),
                    WidgetSetting.Number("font", "Text size", "", 12, 8, 28, 1, " pt"),
                    WidgetSetting.Toggle("mono", "Even-width letters", "For tables.", true)
                }
            },
            new WidgetKind
            {
                Id = "textfile", Category = "Notes", Name = "Text file", Glyph = '\uE8A5', Explain = "Shows a text file and follows its changes.", Size = new Size(300, 220),
                Resizable = true,
                NewView = () => new TextFileView(),
                Settings = new[]
                {
                    WidgetSetting.Field(Setting.File, "path", "File", "Also: drop a file on the widget."),
                    WidgetSetting.Choice("part", "Show", "Which end of a long file.", "start", "The start", "end", "The end"),
                    WidgetSetting.Number("lines", "Lines", "At most.", 30, 5, 200, 5, ""),
                    WidgetSetting.Number("font", "Text size", "", 12, 8, 28, 1, " pt"),
                    WidgetSetting.Toggle("mono", "Even-width letters", "For logs and tables.", false)
                }
            }
        };

        public static WidgetKind Of(string id)
        {
            return Kinds.FirstOrDefault(k => k.Id == id);
        }

        public static readonly Preset[] Presets =
        {
            new Preset { Name = "Digital clock", Kind = "clock", Explain = "Time and date." },
            new Preset { Name = "Big clock", Kind = "clock", Explain = "Large figures straight on the wallpaper.", Back = "none", Scale = 200 },
            new Preset { Name = "Analog clock", Kind = "clock", Explain = "A face with hands.", Options = new[] { "face", "analog", "seconds", "True" } },
            new Preset { Name = "World clocks", Kind = "worldclock", Explain = "London, New York and Tokyo." },
            new Preset { Name = "Today", Kind = "date", Explain = "Weekday, date and week.", Options = new[] { "week", "True" } },
            new Preset { Name = "Month calendar", Kind = "calendar", Explain = "This month." },
            new Preset { Name = "Week calendar", Kind = "calendar", Explain = "From Monday, with week numbers.", Options = new[] { "weeks", "True", "first", "monday" } },
            new Preset { Name = "New Year countdown", Kind = "countdown", Explain = "Days left of the year.", Options = new[] { "title", "New Year", "date", "newyear", "yearly", "True" } },
            new Preset { Name = "Five minute timer", Kind = "timer", Explain = "Start, pause, reset.", Options = new[] { "minutes", "5" } },
            new Preset { Name = "Work timer", Kind = "timer", Explain = "25 minutes of work, 5 of break.", Color = "#D0604C", Options = new[] { "mode", "work", "minutes", "25" } },
            new Preset { Name = "Stopwatch", Kind = "timer", Explain = "Counts up.", Options = new[] { "mode", "stopwatch" } },
            new Preset { Name = "Greeting", Kind = "greeting", Explain = "Good morning, on the wallpaper.", Back = "none", Scale = 130 },
            new Preset { Name = "Weather now", Kind = "weather", Explain = "Temperature and sky." },
            new Preset { Name = "Weather forecast", Kind = "weather", Explain = "With five days ahead.", Options = new[] { "days", "5", "details", "True" } },
            new Preset { Name = "Performance", Kind = "system", Explain = "Processor and memory." },
            new Preset { Name = "Whole computer", Kind = "system", Explain = "Everything it can show.", Options = new[] { "disks", "True", "network", "True", "battery", "True", "uptime", "True" } },
            new Preset { Name = "Network speed", Kind = "system", Explain = "Download and upload.", Options = new[] { "cpu", "False", "memory", "False", "network", "True" } },
            new Preset { Name = "Sticky note", Kind = "note", Explain = "Yellow, like the paper one.", Options = new[] { "paper", "yellow" } },
            new Preset { Name = "Plain note", Kind = "note", Explain = "In the colours of the theme." },
            new Preset { Name = "To-do list", Kind = "todo", Explain = "Tasks to tick off." },
            new Preset { Name = "Shopping list", Kind = "todo", Explain = "The same, for the shop.", Color = "#5FA35A", Options = new[] { "title", "Shopping" } },
            new Preset { Name = "Quick launch", Kind = "launcher", Explain = "Drop apps on it." },
            new Preset { Name = "Icon dock", Kind = "launcher", Explain = "A row of large icons, no names.", Width = 420, Height = 80, Options = new[] { "names", "False", "icons", "48" } },
            new Preset { Name = "Photo frame", Kind = "photos", Explain = "Pictures of a folder you choose." },
            new Preset { Name = "Media controls", Kind = "media", Explain = "Music keys and volume." },
            new Preset { Name = "Spotify", Kind = "spotify", Explain = "What is playing, with buttons." },
            new Preset { Name = "Spotify cover", Kind = "spotify", Explain = "With a large album cover.", Options = new[] { "layout", "large" } },
            new Preset { Name = "Discord", Kind = "discord", Explain = "Unread messages and calls from chosen people." },
            new Preset { Name = "AI assistant", Kind = "assistant", Explain = "Ask your own AI, or let it do things on the PC." },
            new Preset { Name = "Script output", Kind = "script", Explain = "Anything a script of yours can write." },
            new Preset { Name = "Log viewer", Kind = "textfile", Explain = "The end of a file, in even-width letters.", Width = 420, Height = 220, Options = new[] { "part", "end", "mono", "True" } },
            new Preset { Name = "Text on the desktop", Kind = "textfile", Explain = "A file's words, without a box.", Back = "none" }
        };

        public static readonly PresetSet[] Sets =
        {
            new PresetSet { Name = "Everyday", Explain = "Clock, weather and calendar.", Presets = new[] { "Digital clock", "Weather forecast", "Month calendar" } },
            new PresetSet { Name = "Focus", Explain = "Work timer, to-do list and a note.", Presets = new[] { "Work timer", "To-do list", "Sticky note" } },
            new PresetSet { Name = "Computer", Explain = "Everything about the PC, and media keys.", Presets = new[] { "Whole computer", "Media controls" } },
            new PresetSet { Name = "Calm", Explain = "A greeting and a clock on the bare wallpaper.", Presets = new[] { "Greeting", "Big clock" } }
        };

        public static Preset Named(string name) { return Presets.First(p => p.Name == name); }
    }
}
