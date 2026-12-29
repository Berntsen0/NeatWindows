// What each kind of widget shows. A view is made new whenever its widget is built, so everything
// that must last is kept in the widget's options.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    // What a view draws with, and can ask for.
    class WidgetContext
    {
        public Controller Owner;          // null in the pictures of the settings
        public Action Save = delegate { };
        public Action Rebuild = delegate { };
        public Color InkColor, AccentColor;
        public Color? Paper;              // a background of its own, such as a sticky note
        public Brush Ink, Faint, Accent, Soft, Line;

        public bool Preview { get { return Owner == null; } }

        public WidgetContext(Widget w)
        {
            AccentColor = Theme.Parse(w.color) ?? Theme.Parse(Theme.Look.accent).Value;
            string paper = w.kind == "note" ? w.Get("paper", "none") : "none";
            Paper = paper == "yellow" ? Color.FromRgb(253, 236, 138) : paper == "pink" ? Color.FromRgb(249, 190, 208)
                : paper == "green" ? Color.FromRgb(192, 232, 170) : paper == "blue" ? Color.FromRgb(180, 218, 246) : (Color?)null;
            // On a card the theme decides; straight on the wallpaper, white reads best.
            Color usual = Paper != null ? Color.FromRgb(36, 34, 28)
                : w.back == "none" ? Colors.White : ((SolidColorBrush)Theme.Text).Color;
            InkColor = w.ink == "white" ? Colors.White : w.ink == "black" ? Color.FromRgb(22, 24, 28) : usual;
            Ink = Theme.Frozen(InkColor);
            Faint = Theme.Frozen(Theme.Alpha(InkColor, 165));
            Soft = Theme.Frozen(Theme.Alpha(InkColor, 26));
            Line = Theme.Frozen(Theme.Alpha(InkColor, 60));
            Accent = Theme.Frozen(AccentColor);
        }
    }

    abstract class WidgetView
    {
        protected Widget W;
        protected WidgetContext C;

        public void Start(Widget widget, WidgetContext context)
        {
            W = widget;
            C = context;
        }

        public abstract FrameworkElement Build();
        public virtual void Tick(DateTime now) { }                        // once a second
        public virtual bool RunsHidden { get { return false; } }          // ticks while hidden too
        public virtual bool TakesFiles { get { return false; } }
        public virtual bool TakesApps { get { return false; } }           // from an opened folder too
        public virtual bool Clickable { get { return false; } }           // a plain click does something
        public virtual void Clicked() { }
        public virtual void Dropped(string[] files) { }
        public virtual void Menu(ContextMenu menu, DependencyObject clicked) { }
        public virtual void Close() { }
        public virtual void IconLoaded(string path) { }                  // the icon and name of a file on the network came in

        // The last part of a path. Never throws, unlike Path.GetFileName, so it takes anything typed in.
        public static string LastPart(string path)
        {
            path = (path ?? "").Trim().Trim('"').TrimEnd('\\', '/');
            return path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1);
        }

        // ---- Building blocks

        protected TextBlock Words(string text, double size, Brush brush = null)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = brush ?? C.Ink, TextTrimming = TextTrimming.CharacterEllipsis };
        }

        protected TextBlock Faint(string text, double size = 12) { return Words(text, size, C.Faint); }

        protected TextBlock Centered(string text, double size, Brush brush = null)
        {
            TextBlock t = Words(text, size, brush);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.TextAlignment = TextAlignment.Center;
            return t;
        }

        // Words in the middle, for a widget that has nothing to show yet.
        protected TextBlock Hint(string text)
        {
            TextBlock t = Centered(text, 12, C.Faint);
            t.TextWrapping = TextWrapping.Wrap;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        // A plain flat button. It keeps its click, so the widget is not dragged by it.
        protected Button Push(string name, object content, Action click)
        {
            var back = new FrameworkElementFactory(typeof(Border));
            back.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            back.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            var inside = new FrameworkElementFactory(typeof(ContentPresenter));
            inside.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            inside.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            inside.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
            back.AppendChild(inside);
            var b = new Button
            {
                Content = content, Background = C.Soft, Foreground = C.Ink, Cursor = Cursors.Hand,
                Padding = new Thickness(8, 4, 8, 4), Focusable = false, Template = new ControlTemplate(typeof(Button)) { VisualTree = back }
            };
            b.MouseEnter += delegate { b.Opacity = 0.75; };
            b.MouseLeave += delegate { b.Opacity = 1; };
            b.Click += delegate { click(); };
            AutomationProperties.SetName(b, name);
            return b;
        }

        protected static TextBlock Symbol(char glyph, double size)
        {
            return new TextBlock { Text = glyph.ToString(), FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size };
        }

        // A thin bar filled to a share of its width.
        protected Grid Bar(out ColumnDefinition full, out ColumnDefinition rest, Brush fill = null)
        {
            var bar = new Grid { Height = 6 };
            full = new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) };
            rest = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
            bar.ColumnDefinitions.Add(full);
            bar.ColumnDefinitions.Add(rest);
            var track = new Border { Background = C.Soft, CornerRadius = new CornerRadius(3) };
            Grid.SetColumnSpan(track, 2);
            bar.Children.Add(track);
            bar.Children.Add(new Border { Background = fill ?? C.Accent, CornerRadius = new CornerRadius(3) });
            return bar;
        }

        protected static void Share(ColumnDefinition full, ColumnDefinition rest, double share)
        {
            share = Math.Max(0, Math.Min(1, share));
            full.Width = new GridLength(share, GridUnitType.Star);
            rest.Width = new GridLength(1 - share, GridUnitType.Star);
        }

        protected ScrollViewer Scrolled(UIElement content)
        {
            return new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        }

        protected TextBox Entry(string text)
        {
            var back = new FrameworkElementFactory(typeof(ScrollViewer));
            back.Name = "PART_ContentHost";
            return new TextBox
            {
                ContextMenu = null,      // the widget's menu has the editing entries
                Text = text, Foreground = C.Ink, CaretBrush = C.Ink, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Template = new ControlTemplate(typeof(TextBox)) { VisualTree = back }
            };
        }
    }

    // ---- Time ------------------------------------------------------------------------

    class ClockView : WidgetView
    {
        TextBlock time, date;
        readonly RotateTransform hour = new RotateTransform(), minute = new RotateTransform(), second = new RotateTransform();
        bool seconds, twelve;

        public override FrameworkElement Build()
        {
            seconds = W.Flag("seconds", false);
            twelve = W.Get("hours", "24") == "12";
            var all = new DockPanel();
            if (W.Flag("date", true))
            {
                date = Centered("", 13, C.Faint);
                DockPanel.SetDock(date, Dock.Bottom);
                all.Children.Add(date);
            }
            if (W.Get("face", "digital") == "analog") all.Children.Add(new Viewbox { Child = Face() });
            else
            {
                time = Centered("", 48);
                time.FontWeight = FontWeights.Light;
                time.TextTrimming = TextTrimming.None;
                all.Children.Add(new Viewbox { Child = time });
            }
            return all;
        }

        Canvas Face()
        {
            var face = new Canvas { Width = 100, Height = 100 };
            face.Children.Add(new Ellipse { Width = 100, Height = 100, Stroke = C.Line, StrokeThickness = 1.5, Fill = C.Soft });
            for (int i = 0; i < 12; i++)
            {
                var mark = new Line { X1 = 50, Y1 = 4, X2 = 50, Y2 = i % 3 == 0 ? 12 : 8, Stroke = i % 3 == 0 ? C.Ink : C.Faint, StrokeThickness = i % 3 == 0 ? 2 : 1 };
                mark.RenderTransform = new RotateTransform(i * 30, 50, 50);
                face.Children.Add(mark);
            }
            Hand(face, hour, 26, 4, C.Ink);
            Hand(face, minute, 38, 2.5, C.Ink);
            if (seconds) Hand(face, second, 41, 1, C.Accent);
            var pin = new Ellipse { Width = 6, Height = 6, Fill = C.Accent };
            Canvas.SetLeft(pin, 47);
            Canvas.SetTop(pin, 47);
            face.Children.Add(pin);
            return face;
        }

        static void Hand(Canvas face, RotateTransform turn, double length, double width, Brush brush)
        {
            turn.CenterX = turn.CenterY = 50;
            face.Children.Add(new Line
            {
                X1 = 50, Y1 = 56, X2 = 50, Y2 = 50 - length, Stroke = brush, StrokeThickness = width,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, RenderTransform = turn
            });
        }

        public override void Tick(DateTime now)
        {
            if (time != null)
                time.Text = now.ToString(twelve ? (seconds ? "h:mm:ss tt" : "h:mm tt") : (seconds ? "HH:mm:ss" : "HH:mm"), CultureInfo.InvariantCulture);
            hour.Angle = (now.Hour % 12) * 30 + now.Minute * 0.5;
            minute.Angle = now.Minute * 6 + now.Second * 0.1;
            second.Angle = now.Second * 6;
            if (date != null) date.Text = now.ToString("dddd d MMMM", CultureInfo.CurrentCulture);
        }
    }

    class WorldClockView : WidgetView
    {
        // Name shown, and the Windows name of its time zone.
        static readonly string[,] Cities =
        {
            { "Honolulu", "Hawaiian Standard Time" }, { "Anchorage", "Alaskan Standard Time" }, { "Los Angeles", "Pacific Standard Time" },
            { "Denver", "Mountain Standard Time" }, { "Chicago", "Central Standard Time" }, { "Mexico City", "Central Standard Time (Mexico)" },
            { "New York", "Eastern Standard Time" }, { "Toronto", "Eastern Standard Time" }, { "Sao Paulo", "E. South America Standard Time" },
            { "Reykjavik", "Greenwich Standard Time" }, { "London", "GMT Standard Time" }, { "Lisbon", "GMT Standard Time" },
            { "Oslo", "W. Europe Standard Time" }, { "Stockholm", "W. Europe Standard Time" }, { "Berlin", "W. Europe Standard Time" },
            { "Paris", "Romance Standard Time" }, { "Madrid", "Romance Standard Time" }, { "Copenhagen", "Romance Standard Time" },
            { "Athens", "GTB Standard Time" }, { "Helsinki", "FLE Standard Time" }, { "Cairo", "Egypt Standard Time" },
            { "Johannesburg", "South Africa Standard Time" }, { "Istanbul", "Turkey Standard Time" }, { "Moscow", "Russian Standard Time" },
            { "Dubai", "Arabian Standard Time" }, { "Karachi", "Pakistan Standard Time" }, { "Delhi", "India Standard Time" },
            { "Mumbai", "India Standard Time" }, { "Bangkok", "SE Asia Standard Time" }, { "Jakarta", "SE Asia Standard Time" },
            { "Singapore", "Singapore Standard Time" }, { "Hong Kong", "China Standard Time" }, { "Beijing", "China Standard Time" },
            { "Perth", "W. Australia Standard Time" }, { "Tokyo", "Tokyo Standard Time" }, { "Seoul", "Korea Standard Time" },
            { "Sydney", "AUS Eastern Standard Time" }, { "Auckland", "New Zealand Standard Time" }, { "UTC", "UTC" },
            { "Rome", "W. Europe Standard Time" }, { "Amsterdam", "W. Europe Standard Time" }, { "Vienna", "W. Europe Standard Time" },
            { "Brussels", "Romance Standard Time" }, { "Prague", "Central Europe Standard Time" }, { "Warsaw", "Central European Standard Time" },
            { "Dublin", "GMT Standard Time" }, { "Kyiv", "FLE Standard Time" }, { "Jerusalem", "Israel Standard Time" },
            { "Bogota", "SA Pacific Standard Time" }, { "Buenos Aires", "Argentina Standard Time" }, { "San Francisco", "Pacific Standard Time" },
            { "Seattle", "Pacific Standard Time" }, { "Vancouver", "Pacific Standard Time" }, { "Boston", "Eastern Standard Time" },
            { "Miami", "Eastern Standard Time" }, { "Washington", "Eastern Standard Time" }, { "Shanghai", "China Standard Time" },
            { "Melbourne", "AUS Eastern Standard Time" }, { "Kolkata", "India Standard Time" }
        };

        public const string Usual = "London, New York, Tokyo";
        readonly List<KeyValuePair<TimeZoneInfo, TextBlock>> rows = new List<KeyValuePair<TimeZoneInfo, TextBlock>>();
        bool twelve;

        public static string[] Names(string text)
        {
            return text.Split(',').Select(n => n.Trim()).Where(n => n.Length > 0).Take(8).ToArray();
        }

        public override FrameworkElement Build()
        {
            twelve = W.Get("hours", "24") == "12";
            var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (string name in Names(W.Get("cities", Usual)))
            {
                TimeZoneInfo zone = null;
                string shown = name;
                for (int i = 0; i < Cities.GetLength(0); i++)
                    if (string.Equals(Cities[i, 0], name, StringComparison.OrdinalIgnoreCase))
                    {
                        shown = Cities[i, 0];
                        try { zone = TimeZoneInfo.FindSystemTimeZoneById(Cities[i, 1]); }
                        catch (TimeZoneNotFoundException) { }
                    }
                var line = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                TextBlock time = Words(zone == null ? "unknown" : "", zone == null ? 12 : 20, zone == null ? C.Faint : C.Ink);
                DockPanel.SetDock(time, Dock.Right);
                line.Children.Add(time);
                TextBlock city = Words(shown, 13, C.Faint);
                city.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(city);
                all.Children.Add(line);
                if (zone != null) rows.Add(new KeyValuePair<TimeZoneInfo, TextBlock>(zone, time));
            }
            return all;
        }

        public override void Tick(DateTime now)
        {
            foreach (var row in rows)
            {
                DateTime there = TimeZoneInfo.ConvertTime(now.ToUniversalTime(), TimeZoneInfo.Utc, row.Key);
                string day = there.Date > now.Date ? " +1" : there.Date < now.Date ? " -1" : "";
                row.Value.Text = there.ToString(twelve ? "h:mm tt" : "HH:mm", CultureInfo.InvariantCulture) + day;
            }
        }
    }

    class DateView : WidgetView
    {
        TextBlock weekday, day, month, number;
        bool week;

        public override FrameworkElement Build()
        {
            week = W.Flag("week", false);
            var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            weekday = Centered("", 14, C.Accent);
            weekday.FontWeight = FontWeights.SemiBold;
            day = Centered("", 56);
            day.FontWeight = FontWeights.Light;
            day.Margin = new Thickness(0, -6, 0, -6);
            month = Centered("", 13, C.Faint);
            all.Children.Add(weekday);
            all.Children.Add(day);
            all.Children.Add(month);
            if (week) all.Children.Add(number = Centered("", 12, C.Faint));
            return all;
        }

        public static int Week(DateTime d)
        {
            // ISO 8601: the week belongs to the year of its Thursday.
            int fromMonday = ((int)d.DayOfWeek + 6) % 7;
            DateTime thursday = d.AddDays(3 - fromMonday);
            return (thursday.DayOfYear - 1) / 7 + 1;
        }

        public override void Tick(DateTime now)
        {
            weekday.Text = now.ToString("dddd", CultureInfo.CurrentCulture);
            day.Text = now.Day.ToString();
            month.Text = now.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
            if (week) number.Text = "Week " + Week(now);
        }
    }

    class CalendarView : WidgetView
    {
        int offset;                        // months from this one
        DateTime today = DateTime.Today;
        DateTime used;                     // when the arrows were last used
        readonly StackPanel all = new StackPanel();

        public override FrameworkElement Build()
        {
            Draw();
            return all;
        }

        void Draw()
        {
            all.Children.Clear();
            string first = W.Get("first", "system");
            DayOfWeek start = first == "monday" ? DayOfWeek.Monday : first == "sunday" ? DayOfWeek.Sunday
                : CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            bool weeks = W.Flag("weeks", false);
            DateTime month = new DateTime(today.Year, today.Month, 1).AddMonths(offset);

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            Button next = Push("Next month", Symbol('\uE76C', 10), () => Turn(1));
            Button back = Push("Previous month", Symbol('\uE76B', 10), () => Turn(-1));
            next.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(next, Dock.Right);
            DockPanel.SetDock(back, Dock.Right);
            head.Children.Add(next);
            head.Children.Add(back);
            TextBlock title = Words(month.ToString("MMMM yyyy", CultureInfo.CurrentCulture), 14);
            title.FontWeight = FontWeights.SemiBold;
            title.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(title);
            all.Children.Add(head);

            var grid = new UniformGrid { Columns = weeks ? 8 : 7 };
            if (weeks) grid.Children.Add(Centered("", 11));
            for (int i = 0; i < 7; i++)
            {
                string name = CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)(((int)start + i) % 7));
                grid.Children.Add(Centered(name.Length > 2 ? name.Substring(0, 2) : name, 11, C.Faint));
            }
            DateTime day = month.AddDays(-(((int)month.DayOfWeek - (int)start + 7) % 7));
            for (int row = 0; row < 6; row++)
            {
                if (weeks) grid.Children.Add(Cell(DateView.Week(day.AddDays((8 - (int)start) % 7)).ToString(), C.Faint, null, 10));
                for (int i = 0; i < 7; i++, day = day.AddDays(1))
                {
                    bool now = day == today, inside = day.Month == month.Month;
                    Brush ink = now ? (C.AccentColor.R * 0.299 + C.AccentColor.G * 0.587 + C.AccentColor.B * 0.114 > 165 ? Brushes.Black : Brushes.White)
                        : inside ? C.Ink : C.Line;
                    grid.Children.Add(Cell(day.Day.ToString(), ink, now ? C.Accent : null, 12));
                }
            }
            all.Children.Add(grid);
        }

        Border Cell(string text, Brush ink, Brush back, double size)
        {
            TextBlock t = Centered(text, size, ink);
            t.VerticalAlignment = VerticalAlignment.Center;
            return new Border { Height = 22, CornerRadius = new CornerRadius(11), Background = back, Child = t };
        }

        void Turn(int by)
        {
            offset += by;
            used = DateTime.Now;
            Draw();
        }

        public override void Tick(DateTime now)
        {
            // Back to this month a minute after the arrows were last used.
            bool back = offset != 0 && now - used > TimeSpan.FromMinutes(1);
            if (!back && now.Date == today) return;
            if (back) offset = 0;
            today = now.Date;
            Draw();
        }
    }

    class CountdownView : WidgetView
    {
        TextBlock name, number, unit;

        // The date as written, or the next time it comes round. False if it cannot be read.
        public static bool Target(string text, bool yearly, DateTime now, out DateTime target)
        {
            text = (text ?? "").Trim();
            if (!DateTime.TryParseExact(text, new[] { "yyyy-MM-dd", "yyyy-MM-dd HH:mm", "d.M.yyyy", "d.M.yyyy HH:mm" },
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out target)) return false;
            if (!yearly) return true;
            DateTime first = target;
            for (int year = now.Year; year <= now.Year + 1 && year < 9999; year++)
            {
                target = new DateTime(year, first.Month, Math.Min(first.Day, DateTime.DaysInMonth(year, first.Month))).Add(first.TimeOfDay);
                if (target.Date >= now.Date) return true;
            }
            return true;
        }

        public override FrameworkElement Build()
        {
            var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            name = Centered(W.Get("title", ""), 13, C.Faint);
            number = Centered("", 44, C.Accent);
            number.FontWeight = FontWeights.Light;
            unit = Centered("", 12);
            unit.TextWrapping = TextWrapping.Wrap;
            all.Children.Add(name);
            all.Children.Add(number);
            all.Children.Add(unit);
            return all;
        }

        public override void Tick(DateTime now)
        {
            DateTime target;
            if (!Target(W.Get("date"), W.Flag("yearly", false), now, out target))
            {
                number.Text = "?";
                unit.Text = "Set a date as 2027-06-01 in the widget's settings";
                return;
            }
            int days = (target.Date - now.Date).Days;
            TimeSpan left = target - now;
            if (days == 0 && left <= TimeSpan.Zero) { number.Text = "Now"; unit.Text = "It is today"; }
            else if (left > TimeSpan.Zero && left < TimeSpan.FromDays(1) && target.TimeOfDay != TimeSpan.Zero || days == 1 && left < TimeSpan.FromHours(12))
            {
                number.Text = string.Format("{0:00}:{1:00}:{2:00}", (int)left.TotalHours, left.Minutes, left.Seconds);
                unit.Text = "to go";
            }
            else
            {
                number.Text = Math.Abs(days).ToString();
                unit.Text = (Math.Abs(days) == 1 ? "day " : "days ") + (days < 0 ? "ago" : "to go");
            }
        }
    }

    // Countdown, stopwatch and work timer. It goes on while hidden, and after a restart.
    class TimerView : WidgetView
    {
        TextBlock phase, number;
        Button go;
        ColumnDefinition full, rest;

        string Mode { get { return W.Get("mode", "timer"); } }
        // A run belongs to the kind of timer it was started as.
        string State { get { return W.Get("for", Mode) == Mode ? W.Get("state", "idle") : "idle"; } }
        bool OnBreak { get { return Mode == "work" && W.Get("phase") == "break"; } }
        double Length { get { return 60.0 * (OnBreak ? W.Number("break", 5, 1, 120) : W.Number("minutes", 25, 1, 600)); } }

        public override bool RunsHidden { get { return true; } }

        // A moment as saved: ticks of universal time.
        DateTime Moment(string key)
        {
            long ticks;
            return long.TryParse(W.Get(key), out ticks) && ticks >= 0 && ticks <= DateTime.MaxValue.Ticks ? new DateTime(ticks, DateTimeKind.Utc) : DateTime.UtcNow;
        }

        double Saved(string key)
        {
            double d;
            return double.TryParse(W.Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0 ? d : 0;
        }

        static string Text(double d) { return d.ToString("0.###", CultureInfo.InvariantCulture); }

        // Seconds left of a timer, or seconds counted by the stopwatch.
        double Now
        {
            get
            {
                if (Mode == "stopwatch") return Saved("counted") + (State == "running" ? (DateTime.UtcNow - Moment("since")).TotalSeconds : 0);
                if (State == "running") return (Moment("end") - DateTime.UtcNow).TotalSeconds;
                return State == "paused" ? Saved("left") : Length;
            }
        }

        public override FrameworkElement Build()
        {
            var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            phase = Centered("", 12, C.Faint);
            number = Centered("", 36);
            number.FontWeight = FontWeights.Light;
            all.Children.Add(phase);
            all.Children.Add(number);
            Grid bar = Bar(out full, out rest);
            bar.Margin = new Thickness(0, 0, 0, 10);
            if (Mode != "stopwatch") all.Children.Add(bar);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            go = Push("Start or pause", "", Toggle);
            go.MinWidth = 66;
            Button reset = Push("Reset", "Reset", Reset);
            reset.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(go);
            buttons.Children.Add(reset);
            all.Children.Add(buttons);
            return all;
        }

        void Toggle()
        {
            // What another kind of timer left behind.
            if (W.Get("for", Mode) != Mode)
                foreach (string key in new[] { "state", "end", "left", "since", "counted", "phase" }) W.Set(key, null);
            if (State == "running")
            {
                if (Mode == "stopwatch") W.Set("counted", Text(Now));
                else W.Set("left", Text(Math.Max(0, Now)));
                W.Set("state", "paused");
            }
            else
            {
                if (Mode == "stopwatch") W.Set("since", DateTime.UtcNow.Ticks.ToString());
                else W.Set("end", DateTime.UtcNow.AddSeconds(State == "paused" ? Saved("left") : Length).Ticks.ToString());
                W.Set("state", "running");
            }
            W.Set("for", Mode);
            C.Save();
            Show();
        }

        void Reset()
        {
            foreach (string key in new[] { "state", "end", "left", "since", "counted", "phase", "for" }) W.Set(key, null);
            C.Save();
            Show();
        }

        void Show()
        {
            double t = Math.Max(0, Now);
            var span = TimeSpan.FromSeconds(Mode == "stopwatch" ? Math.Floor(t) : Math.Ceiling(t - 0.05));
            number.Text = span.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)span.TotalHours, span.Minutes, span.Seconds)
                : string.Format("{0:00}:{1:00}", span.Minutes, span.Seconds);
            phase.Text = Mode == "stopwatch" ? "Stopwatch" : Mode == "work" ? (OnBreak ? "Break" : "Work") : W.Get("title", "Timer");
            go.Content = State == "running" ? "Pause" : State == "paused" ? "Resume" : "Start";
            Share(full, rest, 1 - t / Length);
        }

        public override void Tick(DateTime now)
        {
            if (!C.Preview && Mode != "stopwatch" && State == "running" && Now <= 0) Ring();
            Show();
        }

        void Ring()
        {
            string what = Mode == "work" ? (OnBreak ? "The break is over." : "Time for a break.") : W.Get("title", "Timer") + " is done.";
            bool toBreak = Mode == "work" && !OnBreak;
            foreach (string key in new[] { "state", "end", "left", "phase" }) W.Set(key, null);
            if (toBreak) W.Set("phase", "break");
            C.Save();
            if (W.Flag("sound", true)) System.Media.SystemSounds.Exclamation.Play();
            C.Owner.Tell(what);
        }
    }

    // ---- Words ------------------------------------------------------------------------

    class GreetingView : WidgetView
    {
        TextBlock hello, under;

        public override FrameworkElement Build()
        {
            var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            hello = Centered("", 30);
            hello.FontWeight = FontWeights.Light;
            under = Centered("", 13, C.Faint);
            under.TextWrapping = TextWrapping.Wrap;
            all.Children.Add(hello);
            all.Children.Add(under);
            return all;
        }

        public override void Tick(DateTime now)
        {
            string part = now.Hour < 5 ? "Good night" : now.Hour < 12 ? "Good morning" : now.Hour < 18 ? "Good afternoon" : "Good evening";
            string who = W.Get("name", Environment.UserName).Trim();
            hello.Text = who.Length == 0 ? part : part + ", " + who;
            string message = W.Get("message").Trim();
            under.Text = message.Length > 0 ? message : now.ToString("dddd d MMMM", CultureInfo.CurrentCulture);
        }
    }

    class NoteView : WidgetView
    {
        public override FrameworkElement Build()
        {
            var box = Entry(W.Get("text"));
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.FontSize = W.Number("font", 14, 10, 32);
            box.MaxLength = 20000;
            AutomationProperties.SetName(box, "Note text");
            var hint = Faint("Write here...", box.FontSize);
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(2, 0, 0, 0);
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += delegate
            {
                W.Set("text", box.Text);
                hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                C.Save();
            };
            var field = new Grid();
            field.Children.Add(box);
            field.Children.Add(hint);
            // A strip to hold it by: the text takes all other clicks.
            var strip = new Border { Height = 12, Margin = new Thickness(0, -10, 0, 2), Background = Theme.Hit, Cursor = Cursors.SizeAll,
                Child = new Border { Width = 36, Height = 3, CornerRadius = new CornerRadius(2), Background = C.Line } };
            var all = new DockPanel();
            DockPanel.SetDock(strip, Dock.Top);
            all.Children.Add(strip);
            all.Children.Add(field);
            return all;
        }
    }

    class TodoView : WidgetView
    {
        class Task
        {
            public bool Done;
            public string Text;
        }

        readonly StackPanel list = new StackPanel();
        TextBlock left;
        List<Task> tasks;

        // Saved as one line each, starting with 1 if done and 0 if not.
        static List<Task> Read(string text)
        {
            return text.Split('\n').Where(l => l.Length > 2).Select(l => new Task { Done = l[0] == '1', Text = l.Substring(2).TrimEnd('\r') }).ToList();
        }

        void Keep()
        {
            W.Set("items", string.Join("\n", tasks.Select(t => (t.Done ? "1 " : "0 ") + t.Text).ToArray()));
            C.Save();
            Draw();
        }

        public override FrameworkElement Build()
        {
            tasks = Read(W.Get("items"));
            var all = new DockPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            left = Faint("");
            left.VerticalAlignment = VerticalAlignment.Bottom;
            DockPanel.SetDock(left, Dock.Right);
            head.Children.Add(left);
            TextBlock title = Words(W.Get("title", "To do"), 14);
            title.FontWeight = FontWeights.SemiBold;
            head.Children.Add(title);
            DockPanel.SetDock(head, Dock.Top);
            all.Children.Add(head);

            var box = Entry("");
            AutomationProperties.SetName(box, "New task");
            box.MaxLength = 300;
            var hint = Faint("Add and press Enter", 13);
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(2, 0, 0, 0);
            box.TextChanged += delegate { hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            box.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter || box.Text.Trim().Length == 0) return;
                tasks.Add(new Task { Text = box.Text.Trim() });
                box.Text = "";
                Keep();
            };
            var field = new Grid();
            field.Children.Add(box);
            field.Children.Add(hint);
            var line = new Border { Child = field, BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = C.Line, Padding = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(line, Dock.Bottom);
            all.Children.Add(line);
            all.Children.Add(Scrolled(list));
            Draw();
            return all;
        }

        void Draw()
        {
            list.Children.Clear();
            foreach (Task task in tasks)
            {
                Task t = task;
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), Background = Theme.Hit };
                Button tick = Push("Done: " + t.Text, t.Done ? Symbol('\uE73E', 10) : null, () => { t.Done = !t.Done; Keep(); });
                tick.Width = tick.Height = 18;
                tick.Padding = new Thickness(0);
                tick.Background = t.Done ? C.Accent : C.Soft;
                tick.VerticalAlignment = VerticalAlignment.Top;
                tick.Margin = new Thickness(0, 0, 8, 0);
                row.Children.Add(tick);
                Button remove = Push("Remove: " + t.Text, Symbol('\uE711', 9), () => { tasks.Remove(t); Keep(); });
                remove.Background = Brushes.Transparent;
                remove.Padding = new Thickness(4);
                remove.Visibility = Visibility.Hidden;
                remove.VerticalAlignment = VerticalAlignment.Top;
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                TextBlock words = Words(t.Text, 13, t.Done ? C.Faint : C.Ink);
                words.TextWrapping = TextWrapping.Wrap;
                words.TextDecorations = t.Done ? TextDecorations.Strikethrough : null;
                row.Children.Add(words);
                row.MouseEnter += delegate { remove.Visibility = Visibility.Visible; };
                row.MouseLeave += delegate { remove.Visibility = Visibility.Hidden; };
                list.Children.Add(row);
            }
            int open = tasks.Count(t => !t.Done);
            left.Text = tasks.Count == 0 ? "" : open == 0 ? "All done" : open + " left";
        }

        public override void Menu(ContextMenu menu, DependencyObject clicked)
        {
            if (tasks.Any(t => t.Done)) menu.Items.Add(Ui.Item("Clear finished tasks", () => { tasks.RemoveAll(t => t.Done); Keep(); }));
        }
    }

    // The contents of a text file, followed as it changes. Any script can write to it.
    class TextFileView : WidgetView
    {
        TextBlock text, title;
        ScrollViewer scroll;
        DateTime seen = DateTime.MinValue;
        bool reading, closed;
        int ticks;

        public override FrameworkElement Build()
        {
            var all = new DockPanel();
            string path = W.Get("path").Trim();
            title = Words(path.Length == 0 ? "Text file" : LastPart(path), 12, C.Faint);
            title.Margin = new Thickness(0, 0, 0, 6);
            DockPanel.SetDock(title, Dock.Top);
            all.Children.Add(title);
            text = Words(path.Length == 0 ? "Choose a file in the widget's settings, or drop one here." : "", W.Number("font", 12, 8, 28));
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.None;
            if (W.Flag("mono", false)) text.FontFamily = new FontFamily("Consolas");
            scroll = Scrolled(text);
            all.Children.Add(scroll);
            return all;
        }

        public override bool TakesFiles { get { return true; } }

        public override void Dropped(string[] files)
        {
            W.Set("path", files[0]);
            C.Save();
            C.Rebuild();
        }

        public override void Menu(ContextMenu menu, DependencyObject clicked)
        {
            string path = W.Get("path").Trim();
            if (path.Length > 0) menu.Items.Add(Ui.Item("Open in Notepad", () => Process.Start("notepad.exe", "\"" + path + "\"")));
        }

        // The end of a long file, or its start, at most 64 KB and the chosen number of lines.
        static string Read(string path, bool end, int lines)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                const int Most = 65536;
                if (end && file.Length > Most) file.Seek(-Most, SeekOrigin.End);
                var buffer = new byte[Most];
                int got = 0, n;
                while (got < Most && (n = file.Read(buffer, got, Most - got)) > 0) got += n;
                string all;
                using (var reader = new StreamReader(new MemoryStream(buffer, 0, got), Encoding.UTF8, true)) all = reader.ReadToEnd();
                var split = all.Replace("\r", "").TrimEnd('\n').Split('\n');
                return string.Join("\n", (end ? split.Skip(Math.Max(0, split.Length - lines)) : split.Take(lines)).ToArray());
            }
        }

        public override void Tick(DateTime now)
        {
            string path = W.Get("path").Trim();
            if (C.Preview)
            {
                text.Text = "Shows a text file and follows its changes.\nGood for to-do files, logs and the output of scripts.";
                return;
            }
            if (path.Length == 0 || reading || ticks++ % 2 != 0) return;
            reading = true;
            bool end = W.Get("part", "start") == "end";
            int lines = W.Number("lines", 30, 1, 200);
            DateTime before = seen;
            var ui = Application.Current.Dispatcher;
            // Away from the window thread: the file can be on a slow or missing network drive.
            ThreadPool.QueueUserWorkItem(delegate
            {
                string result = null;
                DateTime written = DateTime.MinValue;
                try
                {
                    if (!File.Exists(path)) result = "The file is not there.";
                    else
                    {
                        DateTime time = File.GetLastWriteTimeUtc(path);
                        if (time != before) result = Read(path, end, lines);
                        written = time;   // only once it is read, so that a locked file is tried again
                    }
                }
                catch (Exception ex) { result = "Cannot read it: " + ex.Message; }
                ui.BeginInvoke(new Action(() =>
                {
                    reading = false;
                    seen = written;
                    if (closed || result == null) return;
                    text.Text = result;
                    if (end) scroll.ScrollToEnd();
                }));
            });
        }

        public override void Close() { closed = true; }
    }

    // ---- The computer ---------------------------------------------------------------

    class SystemView : WidgetView
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint length, load;
            public ulong total, free, totalPage, freePage, totalVirtual, freeVirtual, extended;
        }

        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        class Row
        {
            public TextBlock Value;
            public ColumnDefinition Full, Rest;
        }

        readonly StackPanel all = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
        long idleBefore, busyBefore, inBefore = -1, outBefore;
        DateTime netAt;
        int ticks;
        bool sampling;

        static string[] drives;
        static DateTime drivesAt;

        // Asked at most once a minute, as it is needed on the window thread.
        public static string[] Drives()
        {
            if (drives == null || DateTime.UtcNow - drivesAt > TimeSpan.FromMinutes(1))
            {
                drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name).ToArray();
                drivesAt = DateTime.UtcNow;
            }
            return drives;
        }

        public static int RowsOf(Widget w)
        {
            int n = 0;
            if (w.Flag("cpu", true)) n++;
            if (w.Flag("memory", true)) n++;
            if (w.Flag("disks", false)) n += Math.Max(1, Drives().Length);
            if (w.Flag("battery", false)) n++;
            if (w.Flag("network", false)) n += 2;
            if (w.Flag("uptime", false)) n++;
            return n;
        }

        void Add(string key, string name, bool bar)
        {
            var row = new Row { Value = Words("", 12, C.Faint) };
            var head = new DockPanel();
            DockPanel.SetDock(row.Value, Dock.Right);
            head.Children.Add(row.Value);
            head.Children.Add(Words(name, 12));
            var both = new StackPanel { Margin = new Thickness(0, 4, 0, 4), Height = 24 };
            both.Children.Add(head);
            if (bar)
            {
                Grid g = Bar(out row.Full, out row.Rest);
                g.Height = 4;
                g.Margin = new Thickness(0, 3, 0, 0);
                both.Children.Add(g);
            }
            rows[key] = row;
            all.Children.Add(both);
        }

        public override FrameworkElement Build()
        {
            if (W.Flag("cpu", true)) Add("cpu", "Processor", true);
            if (W.Flag("memory", true)) Add("memory", "Memory", true);
            if (W.Flag("disks", false)) foreach (string d in Drives()) Add(d, "Disk " + d.TrimEnd('\\'), true);
            if (W.Flag("battery", false)) Add("battery", "Battery", true);
            if (W.Flag("network", false)) { Add("down", "Download", false); Add("up", "Upload", false); }
            if (W.Flag("uptime", false)) Add("uptime", "Running for", false);
            if (rows.Count == 0) return Hint("Choose what to show in the widget's settings.");
            return all;
        }

        void Put(string key, string value, double share = 0)
        {
            Row row;
            if (!rows.TryGetValue(key, out row)) return;
            row.Value.Text = value;
            if (row.Full != null) Share(row.Full, row.Rest, share);
        }

        static string Gb(double bytes) { return (bytes / (1 << 30)).ToString(bytes >= 100L << 30 ? "0" : "0.0") + " GB"; }

        static string Rate(double bytes)
        {
            return bytes >= 1 << 20 ? (bytes / (1 << 20)).ToString("0.0") + " MB/s" : (bytes / 1024).ToString("0") + " kB/s";
        }

        public override void Tick(DateTime now)
        {
            long idle, kernel, user;
            if (rows.ContainsKey("cpu") && GetSystemTimes(out idle, out kernel, out user))
            {
                long busy = kernel + user - idle;   // the kernel's time includes the idle time
                double total = (idle - idleBefore) + (busy - busyBefore);
                double share = busyBefore == 0 || total <= 0 ? 0 : (busy - busyBefore) / total;
                Put("cpu", busyBefore == 0 ? "..." : (share * 100).ToString("0") + " %", share);
                idleBefore = idle;
                busyBefore = busy;
            }
            var memory = new MemoryStatus { length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (rows.ContainsKey("memory") && GlobalMemoryStatusEx(ref memory) && memory.total > 0)
                Put("memory", Gb(memory.total - memory.free) + " of " + Gb(memory.total), 1 - (double)memory.free / memory.total);
            if (rows.ContainsKey("battery"))
            {
                var power = Forms.SystemInformation.PowerStatus;
                if (power.BatteryChargeStatus.HasFlag(Forms.BatteryChargeStatus.NoSystemBattery)) Put("battery", "None");
                else Put("battery", (power.BatteryLifePercent * 100).ToString("0") + " %"
                    + (power.PowerLineStatus == Forms.PowerLineStatus.Online ? ", plugged in" : ""), power.BatteryLifePercent);
            }
            if (rows.ContainsKey("uptime"))
            {
                var up = TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount));
                Put("uptime", up.Days > 0 ? up.Days + " d " + up.Hours + " h" : up.Hours + " h " + up.Minutes + " min");
            }
            Sample(ticks++ % 30 == 0);   // disks change slowly
        }

        // Network adapters and disks can be slow to answer, so they are asked in the background.
        void Sample(bool disks)
        {
            bool network = rows.ContainsKey("down");
            var drives = disks ? rows.Keys.Where(k => k.EndsWith("\\")).ToList() : new List<string>();
            if (sampling || !network && drives.Count == 0) return;
            sampling = true;
            var ui = Application.Current.Dispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                long received = 0, sent = 0;
                var found = new List<Tuple<string, string, double>>();
                try
                {
                    if (network) Count(out received, out sent);
                    foreach (string name in drives)
                        try
                        {
                            var drive = new DriveInfo(name);
                            found.Add(drive.IsReady
                                ? Tuple.Create(name, Gb(drive.TotalFreeSpace) + " free", 1 - (double)drive.TotalFreeSpace / drive.TotalSize)
                                : Tuple.Create(name, "Not ready", 0.0));
                        }
                        catch (Exception) { found.Add(Tuple.Create(name, "Not ready", 0.0)); }
                }
                catch (Exception) { network = false; }   // tried again in a second
                ui.BeginInvoke(new Action(() =>
                {
                    sampling = false;
                    foreach (var d in found) Put(d.Item1, d.Item2, d.Item3);
                    if (network) Traffic(received, sent);
                }));
            });
        }

        static void Count(out long received, out long sent)
        {
            received = sent = 0;
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    // Only real links with a way out, so that virtual adapters do not count the same bytes again.
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback
                        || n.GetIPProperties().GatewayAddresses.Count == 0) continue;
                    var s = n.GetIPv4Statistics();
                    received += s.BytesReceived;
                    sent += s.BytesSent;
                }
                catch (NetworkInformationException) { }   // the adapter went away just now
            }
        }

        void Traffic(long received, long sent)
        {
            double seconds = (DateTime.UtcNow - netAt).TotalSeconds;
            bool known = inBefore >= 0 && seconds > 0.2 && received >= inBefore && sent >= outBefore;
            Put("down", known ? Rate((received - inBefore) / seconds) : "...");
            Put("up", known ? Rate((sent - outBefore) / seconds) : "...");
            inBefore = received;
            outBefore = sent;
            netAt = DateTime.UtcNow;
        }
    }

    // What a script writes out, run again every so often.
    class ScriptView : WidgetView
    {
        class Run
        {
            public string Path, Text = "Running...";
            public DateTime At = DateTime.MinValue;
            public bool Going, Again;
        }

        // Kept while the widget is made again, so that changing its looks does not start the script over.
        static readonly Dictionary<string, Run> runs = new Dictionary<string, Run>();
        TextBlock text;
        ScrollViewer scroll;

        public override FrameworkElement Build()
        {
            var all = new DockPanel();
            string path = W.Get("script").Trim();
            TextBlock title = Faint(W.Get("title").Trim().Length > 0 ? W.Get("title").Trim()
                : path.Length == 0 ? "Script" : LastPart(path));
            title.Margin = new Thickness(0, 0, 0, 6);
            DockPanel.SetDock(title, Dock.Top);
            all.Children.Add(title);
            text = Words("", W.Number("font", 12, 8, 28));
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.None;
            if (W.Flag("mono", true)) text.FontFamily = new FontFamily("Consolas");
            scroll = Scrolled(text);
            all.Children.Add(scroll);
            return all;
        }

        public override void Menu(ContextMenu menu, DependencyObject clicked)
        {
            menu.Items.Add(Ui.Item("Run now", () =>
            {
                Run run;
                if (!runs.TryGetValue(W.id, out run)) return;
                if (run.Going) run.Again = true;   // once more when this one is done
                else run.At = DateTime.MinValue;
            }));
        }

        public override void Tick(DateTime now)
        {
            string path = W.Get("script").Trim();
            if (C.Preview) { text.Text = "Shows what a script of yours writes out: anything you can script."; return; }
            if (path.Length == 0) { text.Text = "Choose a .ps1, .bat or .cmd file in the widget's settings."; return; }
            Run run;
            if (!runs.TryGetValue(W.id, out run) || run.Path != path) runs[W.id] = run = new Run { Path = path };
            if (text.Text != run.Text) text.Text = run.Text;
            if (run.Going || DateTime.UtcNow - run.At < TimeSpan.FromSeconds(W.Number("seconds", 60, 5, 3600))) return;
            run.Going = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string result;
                try { result = Output(path); }
                catch (Exception ex) { result = "Could not run it: " + ex.Message; }
                run.Text = result;
                run.At = run.Again ? DateTime.MinValue : DateTime.UtcNow;
                run.Again = run.Going = false;
            });
        }

        const int Most = 16000;

        [DllImport("kernel32.dll")] static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int what, byte[] info, int length);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] static extern int GetOEMCP();

        // A group that ends every process in it when its handle is closed: by us after a run, or by
        // Windows if NeatWindows ends first. It takes in what the script starts, too.
        static IntPtr Group()
        {
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            var limits = new byte[IntPtr.Size == 8 ? 144 : 112];   // JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            limits[17] = 0x20;                                      // LimitFlags: KILL_ON_JOB_CLOSE (0x2000)
            SetInformationJobObject(job, 9, limits, limits.Length);
            return job;
        }

        // Runs it unseen, for at most 20 seconds, and returns the first 16,000 characters it writes.
        static string Output(string path)
        {
            string type = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (type != ".ps1" && type != ".bat" && type != ".cmd") return "Only .ps1, .bat and .cmd files can be run.";
            if (!File.Exists(path)) return "The file is not there.";
            var start = type == ".ps1"
                ? new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + path + "\"")
                : new ProcessStartInfo("cmd.exe", "/d /c \"\"" + path + "\"\"");
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardOutput = start.RedirectStandardError = start.RedirectStandardInput = true;
            start.StandardOutputEncoding = start.StandardErrorEncoding = Encoding.GetEncoding(GetOEMCP());   // as a new console writes
            start.WorkingDirectory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            var got = new StringBuilder();
            var ended = new CountdownEvent(2);
            DataReceivedEventHandler line = (s, e) =>
            {
                if (e.Data == null) { ended.Signal(); return; }
                lock (got)
                    if (got.Length < Most) got.AppendLine(e.Data.Length > Most ? e.Data.Substring(0, Most) : e.Data);
            };
            IntPtr job = Group();
            try
            {
            using (var process = new Process { StartInfo = start })
            {
                process.OutputDataReceived += line;
                process.ErrorDataReceived += line;
                process.Start();
                AssignProcessToJobObject(job, process.Handle);
                process.StandardInput.Close();   // a script that asks something gets no answer, instead of waiting
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                bool done = process.WaitForExit(20000);
                if (!done)
                    try { process.Kill(); }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                ended.Wait(2000);
                string all;
                lock (got) all = got.ToString().TrimEnd();
                if (all.Length > Most) all = all.Substring(0, Most);
                return done ? all : all + "\n(stopped after 20 seconds)";
            }
            }
            finally { CloseHandle(job); }
        }
    }

    class WeatherView : WidgetView
    {
        readonly StackPanel all = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        string city;
        bool closed;
        WeatherData shown;

        public override FrameworkElement Build()
        {
            city = W.Get("city").Trim();
            return all;
        }

        public override void Tick(DateTime now)
        {
            if (C.Preview)   // the pictures in the settings ask nothing of the network
            {
                if (shown == null)
                {
                    var sample = new WeatherData { Place = "Oslo", Temperature = 18, Feels = 17, Wind = 9, Code = 2 };
                    for (int i = 0; i < 6; i++) sample.Days.Add(new WeatherDay { Date = now.Date.AddDays(i), Code = i % 3, Low = 10 + i % 2, High = 19 - i % 3 });
                    Draw(sample);
                }
                return;
            }
            if (city.Length == 0)
            {
                if (all.Children.Count == 0) all.Children.Add(Hint("Set a city in the widget's settings."));
                return;
            }
            if (all.Children.Count == 0) all.Children.Add(Hint("Loading..."));
            Weather.Get(city, data => { if (!closed && data != shown) Draw(data); });
        }

        string Degrees(double celsius)
        {
            return Math.Round(W.Get("units", "c") == "f" ? celsius * 9 / 5 + 32 : celsius) + "\u00B0";
        }

        TextBlock Picture(int code, double size)
        {
            TextBlock t = Centered(WeatherData.Glyph(code), size);
            t.FontFamily = new FontFamily("Segoe UI Symbol");
            return t;
        }

        void Draw(WeatherData data)
        {
            shown = data;
            all.Children.Clear();
            if (data.Error != null)
            {
                all.Children.Add(Hint(data.Error));
                return;
            }
            var top = new DockPanel();
            TextBlock picture = Picture(data.Code, 34);
            picture.Margin = new Thickness(0, 0, 12, 0);
            picture.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(picture);
            TextBlock now = Words(Degrees(data.Temperature), 36);
            now.FontWeight = FontWeights.Light;
            DockPanel.SetDock(now, Dock.Right);
            top.Children.Add(now);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock place = Words(data.Place, 14);
            place.FontWeight = FontWeights.SemiBold;
            words.Children.Add(place);
            words.Children.Add(Faint(WeatherData.Sky(data.Code)));
            top.Children.Add(words);
            all.Children.Add(top);
            if (W.Flag("details", false))
            {
                bool miles = W.Get("units", "c") == "f";
                all.Children.Add(Faint("Feels like " + Degrees(data.Feels) + "  \u00B7  wind " + Math.Round(miles ? data.Wind / 1.609 : data.Wind / 3.6)
                    + (miles ? " mph" : " m/s")));
            }
            int days = W.Number("days", 0, 0, 5);
            if (days == 0 || data.Days.Count < 2) return;
            var forecast = new UniformGrid { Rows = 1, Margin = new Thickness(0, 10, 0, 0) };
            foreach (WeatherDay d in data.Days.Skip(1).Take(days))
            {
                var one = new StackPanel();
                one.Children.Add(Centered(d.Date.ToString("ddd", CultureInfo.CurrentCulture), 11, C.Faint));
                one.Children.Add(Picture(d.Code, 18));
                one.Children.Add(Centered(Degrees(d.High), 12));
                one.Children.Add(Centered(Degrees(d.Low), 11, C.Faint));
                forecast.Children.Add(one);
            }
            all.Children.Add(forecast);
        }

        public override void Close() { closed = true; }
    }

    // Play, pause and skip for whatever is playing, and the computer's volume.
    class MediaView : WidgetView
    {
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);

        Audio audio;
        Slider level;
        Button mute;
        bool quiet;

        static void Send(byte key)
        {
            keybd_event(key, 0, 1, IntPtr.Zero);
            keybd_event(key, 0, 3, IntPtr.Zero);
        }

        public override FrameworkElement Build()
        {
            var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var keys = new UniformGrid { Rows = 1 };
            foreach (var k in new[] { new { n = "Previous", g = '\uE892', k = (byte)0xB1 }, new { n = "Play or pause", g = '\uE768', k = (byte)0xB3 }, new { n = "Next", g = '\uE893', k = (byte)0xB0 } })
            {
                byte key = k.k;
                Button b = Push(k.n, Symbol(k.g, 16), () => Send(key));
                b.Height = 34;
                b.Margin = new Thickness(3, 0, 3, 0);
                keys.Children.Add(b);
            }
            all.Children.Add(keys);
            if (W.Flag("volume", true))
            {
                var row = new DockPanel { Margin = new Thickness(3, 10, 3, 0) };
                mute = Push("Mute", Symbol('\uE767', 13), () =>
                {
                    if (audio == null) return;
                    try
                    {
                        bool on;
                        Guid none = Guid.Empty;
                        audio.GetMute(out on);
                        audio.SetMute(!on, ref none);
                        Read();
                    }
                    catch (COMException) { audio = null; }
                });
                mute.Margin = new Thickness(0, 0, 8, 0);
                row.Children.Add(mute);
                level = new Slider { Maximum = 100, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true, Focusable = false, Template = SliderLook() };
                AutomationProperties.SetName(level, "Volume");
                level.ValueChanged += delegate
                {
                    if (quiet || audio == null) return;
                    try
                    {
                        Guid none = Guid.Empty;
                        audio.SetMasterVolumeLevelScalar((float)(level.Value / 100), ref none);
                    }
                    catch (COMException) { audio = null; }
                };
                row.Children.Add(level);
                all.Children.Add(row);
            }
            return all;
        }

        // A thin line with a round knob, in the widget's colours.
        ControlTemplate SliderLook()
        {
            const string Xaml = @"<ControlTemplate TargetType='Slider' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Grid Background='Transparent' Height='18'>
    <Border Height='4' CornerRadius='2' VerticalAlignment='Center' Background='{track}'/>
    <Track x:Name='PART_Track'>
      <Track.DecreaseRepeatButton>
        <RepeatButton Command='Slider.DecreaseLarge' Focusable='False'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>
          <Grid Background='Transparent'><Border Height='4' CornerRadius='2' VerticalAlignment='Center' Background='{fill}'/></Grid>
        </ControlTemplate></RepeatButton.Template></RepeatButton>
      </Track.DecreaseRepeatButton>
      <Track.IncreaseRepeatButton>
        <RepeatButton Command='Slider.IncreaseLarge' Focusable='False' Opacity='0'/>
      </Track.IncreaseRepeatButton>
      <Track.Thumb>
        <Thumb Width='12' Height='12'><Thumb.Template><ControlTemplate TargetType='Thumb'><Ellipse Fill='{knob}'/></ControlTemplate></Thumb.Template></Thumb>
      </Track.Thumb>
    </Track>
  </Grid>
</ControlTemplate>";
            return (ControlTemplate)System.Windows.Markup.XamlReader.Parse(Xaml.Replace("{track}", C.Soft.ToString())
                .Replace("{fill}", C.Accent.ToString()).Replace("{knob}", C.Ink.ToString()));
        }

        void Read()
        {
            float now;
            bool muted;
            audio.GetMasterVolumeLevelScalar(out now);
            audio.GetMute(out muted);
            quiet = true;
            level.Value = now * 100;
            quiet = false;
            ((TextBlock)mute.Content).Text = muted ? "\uE74F" : "\uE767";
        }

        public override void Tick(DateTime now)
        {
            if (level == null || level.IsMouseCaptureWithin) return;
            try
            {
                if (audio == null || now.Second % 10 == 0) audio = AudioDevices.Default();   // the device can change
                Read();
            }
            catch (COMException) { audio = null; level.IsEnabled = false; return; }
            catch (InvalidCastException) { audio = null; level.IsEnabled = false; return; }
            level.IsEnabled = true;
        }
    }

    // What Spotify plays, with its cover. Only Spotify is shown and controlled.
    class SpotifyView : WidgetView
    {
        TextBlock title, artist, at, length;
        Image cover;
        TextBlock note;                 // in place of a missing cover
        Button play;
        ColumnDefinition full, rest;
        FrameworkElement timeline, playing, idle;
        SpotifyData shown;
        bool closed;

        public override FrameworkElement Build()
        {
            bool large = W.Get("layout", "row") == "large";

            // The picture, which also opens Spotify.
            var frame = new Grid { Background = C.Soft, Width = large ? 196 : 86, Height = large ? 196 : 86 };
            note = Symbol('\uE8D6', large ? 56 : 28);
            note.Foreground = C.Faint;
            note.HorizontalAlignment = HorizontalAlignment.Center;
            note.VerticalAlignment = VerticalAlignment.Center;
            cover = new Image { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(cover, BitmapScalingMode.HighQuality);
            frame.Children.Add(note);
            frame.Children.Add(cover);
            frame.Clip = new RectangleGeometry(new Rect(0, 0, frame.Width, frame.Height), 6, 6);
            Button art = Push("Open Spotify", frame, Open);
            art.Padding = new Thickness(0);
            art.Background = Brushes.Transparent;
            art.ToolTip = "Open Spotify";

            title = Words("", 14);
            title.FontWeight = FontWeights.SemiBold;
            artist = Faint("");
            if (large) title.TextAlignment = artist.TextAlignment = TextAlignment.Center;

            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(title);
            words.Children.Add(artist);
            if (W.Flag("progress", true)) words.Children.Add(timeline = Timeline());

            var keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
            keys.Children.Add(Key("Previous track", '\uE892', SpotifyCommand.Previous));
            keys.Children.Add(play = Key("Play or pause Spotify", '\uE768', SpotifyCommand.PlayPause));
            keys.Children.Add(Key("Next track", '\uE893', SpotifyCommand.Next));
            words.Children.Add(keys);

            var both = new DockPanel();
            DockPanel.SetDock(art, large ? Dock.Top : Dock.Left);
            art.Margin = large ? new Thickness(0, 0, 0, 6) : new Thickness(0, 0, 12, 0);
            art.VerticalAlignment = VerticalAlignment.Center;
            art.HorizontalAlignment = HorizontalAlignment.Center;
            both.Children.Add(art);
            both.Children.Add(words);
            playing = both;

            var none = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock why = Hint("Spotify is not playing.");
            why.Margin = new Thickness(0, 0, 0, 8);
            none.Children.Add(why);
            Button open = Push("Start Spotify", "Open Spotify", Open);
            open.HorizontalAlignment = HorizontalAlignment.Center;
            none.Children.Add(open);
            idle = none;

            playing.Visibility = idle.Visibility = Visibility.Hidden;
            var all = new Grid();
            all.Children.Add(playing);
            all.Children.Add(idle);
            return all;
        }

        // Time played, a bar to click in, and the length.
        FrameworkElement Timeline()
        {
            var line = new DockPanel { Margin = new Thickness(0, 4, 0, 0), Height = 14 };
            at = Faint("", 10);
            length = Faint("", 10);
            at.MinWidth = length.MinWidth = 28;
            length.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(at, Dock.Left);
            DockPanel.SetDock(length, Dock.Right);
            line.Children.Add(at);
            line.Children.Add(length);
            Grid bar = Bar(out full, out rest);
            bar.Height = 4;
            var hit = new Border { Background = Theme.Hit, Margin = new Thickness(6, 0, 6, 0), Cursor = Cursors.Hand, Child = bar };
            AutomationProperties.SetName(hit, "Position in the track");
            hit.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;       // or the widget would be dragged
                if (C.Preview || shown == null || !shown.CanSeek || shown.Length <= 0 || hit.ActualWidth <= 0) return;
                double to = shown.Length * Math.Max(0, Math.Min(1, e.GetPosition(hit).X / hit.ActualWidth));
                Spotify.Send(SpotifyCommand.Seek, to, Ask);
            };
            line.Children.Add(hit);
            return line;
        }

        Button Key(string name, char glyph, SpotifyCommand command)
        {
            Button b = Push(name, Symbol(glyph, 13), () => { if (!C.Preview) Spotify.Send(command, 0, Ask); });
            b.Width = 36;
            b.Height = 26;
            b.Padding = new Thickness(0);
            b.Margin = new Thickness(3, 0, 3, 0);
            return b;
        }

        void Open()
        {
            if (C.Preview) return;
            try { Process.Start(new ProcessStartInfo("spotify:") { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { C.Owner.Tell("Spotify could not be opened. Is it installed?"); }
        }

        void Ask()
        {
            if (!closed) Spotify.Get(data => { if (!closed) Draw(data); });
        }

        public override void Tick(DateTime now)
        {
            if (!C.Preview) Ask();   // the pictures in the settings show a made-up song
            else Draw(new SpotifyData { There = true, Title = "Song title", Artist = "Artist", Playing = true, Position = 74, Length = 201 });
        }

        static string Clock(double seconds)
        {
            var t = TimeSpan.FromSeconds(Math.Floor(seconds));
            return (t.TotalHours >= 1 ? (int)t.TotalHours + ":" + t.Minutes.ToString("00") : t.Minutes.ToString()) + ":" + t.Seconds.ToString("00");
        }

        void Draw(SpotifyData data)
        {
            shown = data;
            playing.Visibility = data.There ? Visibility.Visible : Visibility.Hidden;
            idle.Visibility = data.There ? Visibility.Hidden : Visibility.Visible;
            if (!data.There) return;
            title.Text = data.Title;
            artist.Text = data.Artist;
            title.ToolTip = data.Title;
            artist.ToolTip = data.Artist.Length > 0 ? data.Artist : null;
            cover.Source = data.Cover;
            note.Visibility = data.Cover == null ? Visibility.Visible : Visibility.Hidden;
            ((TextBlock)play.Content).Text = data.Playing ? "\uE769" : "\uE768";
            if (timeline == null) return;
            timeline.Visibility = data.Length > 0 ? Visibility.Visible : Visibility.Hidden;
            if (data.Length <= 0) return;
            double p = data.PositionNow;
            at.Text = Clock(p);
            length.Text = Clock(data.Length);
            Share(full, rest, p / data.Length);
        }

        public override void Close() { closed = true; }
    }

    // Unread messages and calls from the chosen direct messages, as the Discord app tells of them.
    class DiscordView : WidgetView
    {
        readonly StackPanel list = new StackPanel();
        readonly Grid all = new Grid();
        string drawn;

        public override FrameworkElement Build()
        {
            all.Children.Add(Scrolled(list));
            return all;
        }

        public override void Tick(DateTime now)
        {
            // The pictures in the settings show made-up people.
            if (C.Preview)
            {
                Draw(new[] { new DiscordPerson { Name = "Alex", Calling = true }, new DiscordPerson { Name = "Sam", Unread = 2, Text = "Are you there?" } }.ToList(), null);
                return;
            }
            string app = W.Get("app").Trim();
            var chosen = Discord.Chosen(W.Get("people"));
            if (app.Length == 0 || !app.All(char.IsDigit)) Draw(null, "Open this widget's settings to set up Discord step by step.");
            else if (chosen.Count == 0) Draw(null, "Add direct message links in this widget's settings.");
            else
            {
                Discord.Listen(app, chosen.Select(c => c.Key));
                DiscordState state = Discord.State;
                if (state == DiscordState.NeedsSignIn) Draw(null, "Allow this widget in Discord.", "Sign in");
                else if (state == DiscordState.SigningIn) Draw(null, "Approve the request in Discord.");
                else if (state == DiscordState.NoDiscord) Draw(null, "Discord is not running.");
                else if (state == DiscordState.Failed) Draw(null, "Could not connect: " + Discord.Failure);
                else if (state == DiscordState.Connecting) Draw(null, "Connecting to Discord.");
                else Draw(Discord.Waiting(chosen), null);
            }
        }

        void Draw(List<DiscordPerson> people, string hint, string button = null)
        {
            if (people != null && people.Count == 0) hint = "Nothing new.";
            bool words = W.Flag("text", true);
            // Built again only when something changed, so that a click is not lost.
            string now = hint ?? string.Join("\n", people.Select(p => p.Channel + "|" + p.Name + "|" + p.Unread + "|" + p.Calling + "|" + p.Text + "|" + p.Problem).ToArray());
            if (now == drawn) return;
            drawn = now;
            list.Children.Clear();
            all.Children.RemoveRange(1, all.Children.Count - 1);
            if (hint == null)
            {
                foreach (DiscordPerson p in people) list.Children.Add(Row(p, words));
                return;
            }
            var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            middle.Children.Add(Hint(hint));
            if (button != null)
            {
                Button b = Push(button, button, () => { if (!C.Preview) Discord.SignIn(); });
                b.HorizontalAlignment = HorizontalAlignment.Center;
                b.Margin = new Thickness(0, 8, 0, 0);
                middle.Children.Add(b);
            }
            all.Children.Add(middle);
        }

        UIElement Row(DiscordPerson p, bool words)
        {
            if (p.Problem != null)
            {
                TextBlock wrong = Faint(p.Problem);
                wrong.TextWrapping = TextWrapping.Wrap;
                return wrong;
            }
            var row = new DockPanel { Width = list.ActualWidth > 40 ? list.ActualWidth - 16 : W.width > 0 ? W.width - 40 : 220 };
            var mark = p.Calling ? Symbol('\uE717', 16) : Words(p.Unread > 99 ? "99+" : p.Unread.ToString(), 12);
            mark.FontWeight = FontWeights.Bold;
            mark.Foreground = C.Accent;
            mark.VerticalAlignment = VerticalAlignment.Center;
            mark.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(mark, Dock.Right);
            row.Children.Add(mark);

            var lines = new StackPanel();
            TextBlock name = Words(p.Name, 13);
            name.FontWeight = FontWeights.SemiBold;
            lines.Children.Add(name);
            string under = p.Calling ? "is calling" : words ? p.Text.Replace('\r', ' ').Replace('\n', ' ') : "";
            if (under.Length > 0) lines.Children.Add(Faint(under));
            row.Children.Add(lines);

            Button b = Push(p.Name + (p.Calling ? " is calling" : ", " + p.Unread + " unread"), row, () => Open(p));
            b.Margin = new Thickness(0, 0, 0, 4);
            b.ToolTip = "Open in Discord";
            return b;
        }

        void Open(DiscordPerson p)
        {
            if (C.Preview) return;
            Discord.Seen(p.Channel);
            Tick(DateTime.Now);
            try { Process.Start(new ProcessStartInfo("discord://-/channels/@me/" + p.Channel) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { C.Owner.Tell("Discord could not be opened. Is it installed?"); }
        }
    }

    // ---- Files ------------------------------------------------------------------------

    // Apps and files to start with one click. Files are only pointed to, never moved or hidden.
    class LauncherView : WidgetView
    {
        readonly WrapPanel list = new WrapPanel();
        readonly Grid all = new Grid();

        List<string> Items { get { return W.Get("items").Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).ToList(); } }

        void Keep(IEnumerable<string> items)
        {
            W.Set("items", string.Join("\n", items.ToArray()));
            C.Save();
            Draw();
        }

        public override FrameworkElement Build()
        {
            all.Children.Add(Scrolled(list));
            Draw();
            return all;
        }

        public override bool TakesFiles { get { return true; } }
        public override bool TakesApps { get { return true; } }
        public override void IconLoaded(string path) { if (Items.Contains(path)) Draw(); }

        public override void Dropped(string[] files)
        {
            Keep(Items.Concat(files).Distinct(StringComparer.OrdinalIgnoreCase));
        }

        void Draw()
        {
            list.Children.Clear();
            if (all.Children.Count > 1) all.Children.RemoveAt(1);
            List<string> items = Items;
            if (items.Count == 0)
            {
                all.Children.Add(Hint("Drop apps or files here."));
                return;
            }
            bool names = W.Flag("names", true);
            int size = W.Number("icons", 32, 24, 64);
            foreach (string path in items)
            {
                string app = path;
                var one = new StackPanel { Width = names ? Math.Max(64, size + 16) : size + 8 };
                var image = new Image { Source = Icons.Get(app, size), Width = size, Height = size };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                one.Children.Add(image);
                if (names) one.Children.Add(Centered(Icons.NameOf(app), 11));
                Button b = Push(Icons.NameOf(app), one, () => { if (!C.Preview) C.Owner.Launch(app); });
                b.Background = Brushes.Transparent;
                b.Padding = new Thickness(2, 4, 2, 4);
                b.ToolTip = Icons.NameOf(app);
                b.Tag = app;
                list.Children.Add(b);
            }
        }

        public override void Menu(ContextMenu menu, DependencyObject clicked)
        {
            for (DependencyObject o = clicked; o != null; o = VisualTreeHelper.GetParent(o))
            {
                var b = o as Button;
                if (b != null && b.Tag is string)
                {
                    string app = (string)b.Tag;
                    menu.Items.Add(Ui.Item("Take " + Icons.NameOf(app) + " off this widget", () => Keep(Items.Where(i => i != app))));
                    break;
                }
                if (!(o is Visual)) break;
            }
            menu.Items.Add(Ui.Item("Add app...", () =>
            {
                string[] picked = C.Owner.PickFiles("Add to the launcher", "Apps and shortcuts|*.exe;*.lnk;*.url;*.bat|All files|*.*");
                if (picked != null) Dropped(picked);
            }));
        }
    }

    // The pictures of a folder, one after another.
    class PhotosView : WidgetView
    {
        static readonly string[] Types = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };
        static readonly Random random = new Random();

        readonly Image image = new Image();
        TextBlock hint;
        List<string> files;
        int index = -1, waited, age;
        bool loading, closed;

        string Folder { get { return W.Get("folder").Trim(); } }

        public override bool Clickable { get { return Folder.Length > 0; } }
        public override void Clicked() { if (files != null) Next(); }
        public override bool TakesFiles { get { return true; } }

        public override void Dropped(string[] dropped)
        {
            if (!Directory.Exists(dropped[0])) return;
            W.Set("folder", dropped[0]);
            C.Save();
            C.Rebuild();
        }

        public override FrameworkElement Build()
        {
            var all = new Grid { Background = C.Soft };
            image.Stretch = W.Get("fit", "fill") == "fit" ? Stretch.Uniform : Stretch.UniformToFill;
            image.HorizontalAlignment = HorizontalAlignment.Center;
            image.VerticalAlignment = VerticalAlignment.Center;
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            all.ClipToBounds = true;
            all.Children.Add(image);
            hint = Hint(C.Preview ? "Pictures from a folder" : Folder.Length == 0 ? "Choose a folder in the widget's settings, or drop one here." : "Looking for pictures...");
            all.Children.Add(hint);
            return all;
        }

        public override void Menu(ContextMenu menu, DependencyObject clicked)
        {
            if (files == null || index < 0 || index >= files.Count) return;
            string path = files[index];
            menu.Items.Add(Ui.Item("Next picture", Next));
            menu.Items.Add(Ui.Item("Open this picture", () => C.Owner.Launch(path)));
        }

        public override void Tick(DateTime now)
        {
            if (C.Preview || Folder.Length == 0) return;
            // The folder is read again every ten minutes.
            if (files == null || age++ > 600) { Scan(); return; }
            if (++waited >= W.Number("seconds", 30, 3, 3600)) Next();
        }

        void Next()
        {
            waited = 0;
            if (files == null || files.Count == 0 || loading) return;
            index = W.Flag("shuffle", true) && files.Count > 1 ? (index + 1 + random.Next(files.Count - 1)) % files.Count : (index + 1) % files.Count;
            Load(files[index]);
        }

        void Scan()
        {
            age = 0;
            if (loading) return;
            loading = true;
            string folder = Folder;
            var ui = Application.Current.Dispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<string> found = new List<string>();
                try
                {
                    found = Directory.EnumerateFiles(folder).Where(f => Types.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant()))
                        .Take(2000).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                }
                catch (Exception) { }   // missing or closed to us: shown as empty
                ui.BeginInvoke(new Action(() =>
                {
                    loading = false;
                    if (closed) return;
                    bool first = files == null;
                    files = found;
                    if (files.Count == 0)
                    {
                        image.Source = null;
                        hint.Text = "No pictures in " + folder;
                        hint.Visibility = Visibility.Visible;
                        index = -1;
                    }
                    else if (first || index < 0 || index >= files.Count) Next();
                }));
            });
        }

        void Load(string path)
        {
            loading = true;
            int width = (int)Math.Min(1600, Math.Max(200, (W.width > 0 ? W.width : 260) * W.scale / 100.0 * 1.5));
            var ui = Application.Current.Dispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                BitmapSource picture = null;
                try { picture = Decode(path, width); }
                catch (Exception) { }   // damaged or gone: the one before stays
                ui.BeginInvoke(new Action(() =>
                {
                    loading = false;
                    if (closed) return;
                    if (picture == null) return;
                    image.Source = picture;
                    hint.Visibility = Visibility.Collapsed;
                }));
            });
        }

        // Small, to save memory, and turned the way the camera was held.
        static BitmapSource Decode(string path, int width)
        {
            int orientation = 1;
            using (var file = File.OpenRead(path))
            {
                var meta = BitmapFrame.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Metadata as BitmapMetadata;
                try
                {
                    if (meta != null && meta.ContainsQuery("System.Photo.Orientation")) orientation = Convert.ToInt32(meta.GetQuery("System.Photo.Orientation"));
                }
                catch (NotSupportedException) { }
            }
            var small = new BitmapImage();
            using (var file = File.OpenRead(path))
            {
                small.BeginInit();
                small.CacheOption = BitmapCacheOption.OnLoad;
                small.DecodePixelWidth = width;
                small.StreamSource = file;
                small.EndInit();
            }
            small.Freeze();
            double turn = orientation == 3 ? 180 : orientation == 6 ? 90 : orientation == 8 ? 270 : 0;
            if (turn == 0) return small;
            var turned = new TransformedBitmap(small, new RotateTransform(turn));
            turned.Freeze();
            return turned;
        }

        public override void Close() { closed = true; }
    }
}
