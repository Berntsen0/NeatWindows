// A small panel by the clock: weather, volume, network and keyboard language.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    class QuickPanel : Window
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, IntPtr id);
        [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(int thread);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int message, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int max);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

        static IntPtr lastWindow;   // the window that was in use before the taskbar was clicked

        // Call often. Clicking the icon takes the focus, so the window to change language for is noted beforehand.
        public static void Watch()
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return;
            var cls = new StringBuilder(64);
            GetClassName(h, cls, 64);
            string c = cls.ToString();
            if (c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "NotifyIconOverflowWindow") return;
            if (Application.Current.Windows.OfType<QuickPanel>().Any()) return;
            lastWindow = h;
        }

        const double PanelWidth = 320, Edge = 24 /* room for the shadow */, Round = 30, Spill = 40 /* so the blur has no pale rim */;
        static readonly Brush White = Theme.Frozen(Colors.White);
        static readonly Brush Soft = Theme.Frozen(Color.FromArgb(170, 255, 255, 255));
        static readonly Brush Glass = Theme.Frozen(Color.FromArgb(30, 255, 255, 255));
        static readonly Brush Circle = Theme.Frozen(Color.FromArgb(55, 255, 255, 255));
        static readonly Brush Blue = Theme.Frozen(Color.FromRgb(10, 132, 255));
        static readonly FontFamily Symbols = new FontFamily("Segoe MDL2 Assets");

        readonly Controller owner;
        readonly ResourceDictionary styles = (ResourceDictionary)XamlReader.Parse(Styles);
        readonly Grid glass = new Grid();
        readonly StackPanel body = new StackPanel { Margin = new Thickness(14) };
        BitmapSource behind;          // the screen where the panel is, as it was just before it opened
        Rect captured;                // where that picture is, in WPF units
        long chosen;                  // the layout last picked here
        bool closing;

        public QuickPanel(Controller owner)
        {
            this.owner = owner;
            Title = "NeatWindows quick panel";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI");
            Width = PanelWidth + 2 * Edge;
            SizeToContent = SizeToContent.Height;
            Resources.MergedDictionaries.Add(styles);
            Native.HideFromAltTab(this);

            Rect area = SystemParameters.WorkArea;
            Left = area.Right - Width + Edge - 10;
            Top = area.Bottom - 500;   // put right as soon as the height is known
            Capture(area);

            Weather(owner.Config.taskbar.city);
            Volume();
            Network();
            Languages();

            var root = new Grid { Margin = new Thickness(Edge) };
            root.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(Round), Background = Theme.Frozen(Color.FromRgb(30, 30, 36)),
                Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Direction = 270, Opacity = 0.45 }
            });
            root.Children.Add(glass);
            root.Children.Add(body);
            Content = root;

            SizeChanged += delegate
            {
                Top = area.Bottom - ActualHeight + Edge - 10;
                PaintGlass(ActualHeight - 2 * Edge);
            };
            Loaded += delegate { BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))); };
            // Only a click somewhere else closes it.
            Deactivated += delegate { Dismiss(); };
            Closing += delegate { closing = true; };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Dismiss(); };
        }

        void Dismiss() { if (!closing) Close(); }

        // ---- The glass

        void Capture(Rect area)
        {
            double scale;
            using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96.0;
            captured = new Rect(area.Right - 10 - PanelWidth - Spill, area.Top, PanelWidth + 2 * Spill, area.Height - 10 + Spill);
            try
            {
                using (var bitmap = new System.Drawing.Bitmap((int)(captured.Width * scale), (int)(captured.Height * scale)))
                {
                    using (var g = System.Drawing.Graphics.FromImage(bitmap))
                        g.CopyFromScreen((int)(captured.X * scale), (int)(captured.Y * scale), 0, 0, bitmap.Size);
                    IntPtr h = bitmap.GetHbitmap();
                    try
                    {
                        behind = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        behind.Freeze();
                    }
                    finally { DeleteObject(h); }
                }
            }
            catch (System.ComponentModel.Win32Exception) { }   // the screen is locked: plain dark glass
        }

        // The picture behind, blurred, placed so that it lines up with the real screen. zoom bends it like a lens.
        UIElement Picture(double height, double blur, double zoom)
        {
            double top = SystemParameters.WorkArea.Bottom - 10 - height;
            var image = new Image { Source = behind, Width = captured.Width, Height = captured.Height, Stretch = Stretch.Fill };
            if (blur > 0) image.Effect = new BlurEffect { Radius = blur, KernelType = KernelType.Gaussian };
            image.RenderTransform = new ScaleTransform(zoom, zoom, Spill + PanelWidth / 2, top - captured.Top + height / 2);
            var canvas = new Canvas();
            Canvas.SetLeft(image, -Spill);
            Canvas.SetTop(image, captured.Top - top);
            canvas.Children.Add(image);
            return canvas;
        }

        void PaintGlass(double height)
        {
            glass.Children.Clear();
            if (height <= 0) return;
            var whole = new RectangleGeometry(new Rect(0, 0, PanelWidth, height), Round, Round);
            glass.Clip = whole;
            if (behind != null)
            {
                glass.Children.Add(Picture(height, 34, 1.04));
                var rim = new Grid
                {
                    Clip = new CombinedGeometry(GeometryCombineMode.Exclude, whole,
                        new RectangleGeometry(new Rect(11, 11, PanelWidth - 22, Math.Max(0, height - 22)), Round - 11, Round - 11))
                };
                rim.Children.Add(Picture(height, 7, 1.13));
                glass.Children.Add(rim);
            }
            glass.Children.Add(new Border { Background = Theme.Frozen(Color.FromArgb(105, 22, 24, 32)) });
            glass.Children.Add(new Border { Background = Shine(45, 0, 0.45, 0) });
            glass.Children.Add(new Border { CornerRadius = new CornerRadius(Round), BorderThickness = new Thickness(1.4), BorderBrush = Shine(170, 22, 0.5, 90) });
        }

        // Light from a corner: white, strongest at the start, weak in the middle.
        static LinearGradientBrush Shine(byte start, byte middle, double at, byte end)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(start, 255, 255, 255), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(middle, 255, 255, 255), at));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(end, 255, 255, 255), 1));
            return brush;
        }

        // ---- Building blocks

        static TextBlock Words(string text, Brush brush, double size)
        {
            return new TextBlock { Text = text, Foreground = brush, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis };
        }

        static TextBlock Symbol(char glyph, double size)
        {
            return new TextBlock
            {
                Text = glyph.ToString(), FontFamily = Symbols, FontSize = size, Foreground = White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
        }

        static Border Tile(UIElement child)
        {
            return new Border
            {
                Child = child, Background = Glass, CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 11, 14, 12),
                BorderThickness = new Thickness(1), BorderBrush = Shine(70, 12, 0.5, 34), Margin = new Thickness(0, 0, 0, 10)
            };
        }

        static Border Dot(char glyph, Brush fill)
        {
            return new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = fill, Child = Symbol(glyph, 15) };
        }

        // A circle, a name and a line under it.
        static DockPanel Line(Border circle, TextBlock name, TextBlock under)
        {
            var line = new DockPanel();
            DockPanel.SetDock(circle, Dock.Left);
            circle.Margin = new Thickness(0, 0, 11, 0);
            line.Children.Add(circle);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(name);
            words.Children.Add(under);
            line.Children.Add(words);
            return line;
        }

        static TextBlock Bold(string text)
        {
            TextBlock t = Words(text, White, 13);
            t.FontWeight = FontWeights.SemiBold;
            return t;
        }

        Slider Pill(double value, Action<double> set)
        {
            var slider = new Slider { Style = (Style)styles["Pill"], Minimum = 0, Maximum = 100, Value = value, IsMoveToPointEnabled = true, SmallChange = 2, LargeChange = 10 };
            slider.ValueChanged += delegate { set(slider.Value); };
            return slider;
        }

        // ---- Weather, from open-meteo.com. Only the city name from the settings is sent.

        static string weatherCity, weatherText;
        static DateTime weatherAt;

        void Weather(string city)
        {
            TextBlock name = Bold("Weather"), under = Words("", Soft, 12);
            Border circle = Dot('\u2601', Blue);
            ((TextBlock)circle.Child).FontFamily = new FontFamily("Segoe UI Symbol");
            body.Children.Add(Tile(Line(circle, name, under)));
            if (city.Length == 0) { under.Text = "Set a city in NeatWindows settings"; return; }
            bool fresh = city == weatherCity && DateTime.UtcNow - weatherAt < TimeSpan.FromMinutes(15);
            Action<string> show = result =>
            {
                int colon = result.IndexOf(": ");
                name.Text = colon < 0 ? "Weather" : result.Substring(0, colon);
                under.Text = colon < 0 ? result : result.Substring(colon + 2);
            };
            if (fresh) { show(weatherText); return; }
            under.Text = "Loading...";
            ThreadPool.QueueUserWorkItem(delegate
            {
                string result;
                bool ok = false;
                try
                {
                    result = Fetch(city);
                    ok = true;
                }
                catch (Exception ex) { result = "Not available: " + ex.Message; }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    show(result);
                    if (ok) { weatherCity = city; weatherText = result; weatherAt = DateTime.UtcNow; }
                }));
            });
        }

        static string Fetch(string city)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            var places = Get("https://geocoding-api.open-meteo.com/v1/search?count=1&name=" + Uri.EscapeDataString(city));
            object found;
            if (!places.TryGetValue("results", out found)) return "No place called " + city + ".";
            var place = (Dictionary<string, object>)((IList)found)[0];
            var now = (Dictionary<string, object>)Get(string.Format(CultureInfo.InvariantCulture,
                "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&current_weather=true",
                place["latitude"], place["longitude"]))["current_weather"];
            int code = Convert.ToInt32(now["weathercode"]);
            string sky = code == 0 ? "Clear" : code <= 3 ? "Cloudy" : code <= 48 ? "Fog" : code <= 67 ? "Rain"
                : code <= 77 ? "Snow" : code <= 82 ? "Showers" : code <= 86 ? "Snow showers" : "Thunder";
            return place["name"] + ": " + Math.Round(Convert.ToDouble(now["temperature"])) + " \u00B0C, " + sky.ToLowerInvariant();
        }

        static Dictionary<string, object> Get(string url)
        {
            using (var web = new WebClient { Encoding = Encoding.UTF8 })
                return (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(web.DownloadString(url));
        }

        // ---- Volume

        void Volume()
        {
            var tile = new StackPanel();
            tile.Children.Add(Bold("Sound"));
            try
            {
                Audio audio = AudioDevices.Default();
                float level;
                bool muted;
                Guid none = Guid.Empty;
                audio.GetMasterVolumeLevelScalar(out level);
                audio.GetMute(out muted);
                Border mute = Dot(muted ? '\uE74F' : '\uE767', muted ? Blue : Circle);
                mute.Cursor = Cursors.Hand;
                mute.ToolTip = "Mute";
                mute.MouseLeftButtonUp += delegate
                {
                    muted = !muted;
                    audio.SetMute(muted, ref none);
                    mute.Background = muted ? Blue : Circle;
                    ((TextBlock)mute.Child).Text = muted ? "\uE74F" : "\uE767";
                };
                var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                DockPanel.SetDock(mute, Dock.Right);
                mute.Margin = new Thickness(10, 0, 0, 0);
                row.Children.Add(mute);
                row.Children.Add(Pill(level * 100, v => audio.SetMasterVolumeLevelScalar((float)(v / 100), ref none)));
                tile.Children.Add(row);
                Mixer(tile);
            }
            catch (Exception) { tile.Children.Add(Words("No sound device", Soft, 12)); }
            body.Children.Add(Tile(tile));
        }

        // One slider for each app that has sound open, as in the Windows volume mixer.
        void Mixer(StackPanel tile)
        {
            var apps = AudioDevices.Apps();
            if (apps.Count == 0) return;
            var rows = new StackPanel();
            foreach (var group in apps.GroupBy(a => a.Name).OrderBy(g => g.Key))
            {
                var sounds = group.Select(a => a.Volume).ToList();
                float level;
                bool muted;
                Guid none = Guid.Empty;
                sounds[0].GetMasterVolume(out level);
                sounds[0].GetMute(out muted);
                TextBlock name = Words(group.Key, muted ? Soft : White, 12);
                name.Cursor = Cursors.Hand;
                name.ToolTip = "Click to mute or unmute";
                name.TextDecorations = muted ? TextDecorations.Strikethrough : null;
                name.MouseLeftButtonUp += delegate
                {
                    muted = !muted;
                    foreach (var s in sounds) s.SetMute(muted, ref none);
                    name.Foreground = muted ? Soft : White;
                    name.TextDecorations = muted ? TextDecorations.Strikethrough : null;
                };
                name.Margin = new Thickness(2, 9, 0, 4);
                Slider slider = Pill(level * 100, v => { foreach (var s in sounds) s.SetMasterVolume((float)(v / 100), ref none); });
                rows.Children.Add(name);
                rows.Children.Add(slider);
            }
            tile.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 210, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }

        // ---- Network

        void Network()
        {
            var up = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Count > 0)
                .Select(n => n.Name.Split('[')[0].Trim()).ToArray();
            Border tile = Tile(Line(Dot('\uE774', up.Length == 0 ? Circle : Blue), Bold("Network"),
                Words(up.Length == 0 ? "Not connected" : string.Join(", ", up), Soft, 12)));
            tile.Cursor = Cursors.Hand;
            tile.ToolTip = "Show networks";
            tile.MouseLeftButtonUp += delegate { Process.Start("ms-availablenetworks:"); };
            body.Children.Add(tile);
        }

        // ---- Keyboard language

        void Languages()
        {
            var all = Forms.InputLanguage.InstalledInputLanguages.Cast<Forms.InputLanguage>().ToList();
            if (all.Count < 2) return;
            var holder = new StackPanel();
            body.Children.Add(Tile(holder));
            chosen = GetKeyboardLayout(GetWindowThreadProcessId(lastWindow, IntPtr.Zero)).ToInt64();
            ShowLanguages(holder, all);
            ((Border)body.Children[body.Children.Count - 1]).Margin = new Thickness(0);
        }

        // Draws the list again after a choice, so that the panel can stay open.
        void ShowLanguages(StackPanel holder, List<Forms.InputLanguage> all)
        {
            holder.Children.Clear();
            holder.Children.Add(Bold("Keyboard"));
            long locked = owner.Config.taskbar.lockedLayout;
            long current = locked != 0 ? locked : chosen;
            foreach (Forms.InputLanguage language in all)
            {
                IntPtr layout = language.Handle;
                bool on = layout.ToInt64() == current;
                var line = new DockPanel();
                TextBlock tick = Symbol('\uE73E', 12);
                tick.Visibility = on ? Visibility.Visible : Visibility.Hidden;
                DockPanel.SetDock(tick, Dock.Right);
                line.Children.Add(tick);
                line.Children.Add(Words(language.Culture.NativeName + " - " + language.LayoutName, White, 12.5));
                var row = new Border
                {
                    Child = line, Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 3, 0, 0),
                    Background = on ? Circle : Brushes.Transparent, Cursor = Cursors.Hand
                };
                if (locked != 0 && !on) { row.Opacity = 0.35; row.Cursor = Cursors.Arrow; }
                row.MouseLeftButtonUp += delegate
                {
                    if (owner.Config.taskbar.lockedLayout != 0) return;
                    chosen = layout.ToInt64();
                    PostMessage(lastWindow, 0x0050 /* WM_INPUTLANGCHANGEREQUEST */, IntPtr.Zero, layout);
                    ShowLanguages(holder, all);
                };
                holder.Children.Add(row);
            }
            var lockIt = new CheckBox { Style = (Style)styles["Lock"], IsChecked = locked != 0, Margin = new Thickness(0, 9, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(lockIt, "Lock keyboard");
            lockIt.Click += delegate
            {
                owner.LockKeyboard(lockIt.IsChecked == true ? current : 0);
                ShowLanguages(holder, all);
            };
            holder.Children.Add(lockIt);
        }

        const string Styles = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Part' TargetType='RepeatButton'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Pill' TargetType='Slider'>
    <Setter Property='Height' Value='22'/>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Slider'>
      <Grid Background='Transparent'>
        <Border Height='6' CornerRadius='3' Background='#30FFFFFF' VerticalAlignment='Center'/>
        <Track x:Name='PART_Track'>
          <Track.DecreaseRepeatButton>
            <RepeatButton Command='Slider.DecreaseLarge' Focusable='False'>
              <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>
                <Grid Background='Transparent'>
                  <Border Height='6' CornerRadius='3,0,0,3' Margin='0,0,-8,0' VerticalAlignment='Center'>
                    <Border.Background>
                      <LinearGradientBrush StartPoint='0,0' EndPoint='1,0'>
                        <GradientStop Color='#2F8F89' Offset='0'/><GradientStop Color='#6FE0D6' Offset='1'/>
                      </LinearGradientBrush>
                    </Border.Background>
                  </Border>
                </Grid>
              </ControlTemplate></RepeatButton.Template>
            </RepeatButton>
          </Track.DecreaseRepeatButton>
          <Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource Part}' Command='Slider.IncreaseLarge'/></Track.IncreaseRepeatButton>
          <Track.Thumb>
            <Thumb Width='16'>
              <Thumb.Template><ControlTemplate TargetType='Thumb'>
                <Grid Background='Transparent'>
                  <Ellipse x:Name='halo' Width='22' Height='22' Margin='-3,0' Fill='#386FE0D6' Opacity='0'/>
                  <Ellipse x:Name='knob' Width='12' Height='12' Fill='White'/>
                </Grid>
                <ControlTemplate.Triggers>
                  <Trigger Property='IsMouseOver' Value='True'>
                    <Setter TargetName='halo' Property='Opacity' Value='1'/>
                    <Setter TargetName='knob' Property='Width' Value='14'/>
                    <Setter TargetName='knob' Property='Height' Value='14'/>
                  </Trigger>
                  <Trigger Property='IsDragging' Value='True'><Setter TargetName='halo' Property='Opacity' Value='1'/></Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate></Thumb.Template>
            </Thumb>
          </Track.Thumb>
        </Track>
      </Grid>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Lock' TargetType='CheckBox'>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Foreground' Value='White'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
      <Grid>
        <Border x:Name='back' CornerRadius='10' Background='#14FFFFFF' BorderBrush='#38FFFFFF' BorderThickness='1'/>
        <Border x:Name='over' CornerRadius='10' Background='#18FFFFFF' Opacity='0'/>
        <StackPanel Orientation='Horizontal' HorizontalAlignment='Center' Margin='0,8'>
          <TextBlock x:Name='glyph' Text='&#xE785;' FontFamily='Segoe MDL2 Assets' FontSize='13' VerticalAlignment='Center' Margin='0,0,8,0'/>
          <TextBlock x:Name='label' Text='Lock layout' FontSize='12.5' VerticalAlignment='Center'/>
        </StackPanel>
      </Grid>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='over' Property='Opacity' Value='1'/></Trigger>
        <Trigger Property='IsChecked' Value='True'>
          <Setter TargetName='back' Property='Background' Value='#553FA7A0'/>
          <Setter TargetName='back' Property='BorderBrush' Value='#CC6FE0D6'/>
          <Setter TargetName='glyph' Property='Text' Value='&#xE72E;'/>
          <Setter TargetName='label' Property='Text' Value='Layout locked - click to unlock'/>
        </Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }

    // The volume of the default playback device (Windows Core Audio).
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Audio
    {
        // Unused methods are listed to keep the order Windows expects.
        void RegisterControlChangeNotify(IntPtr notify);
        void UnregisterControlChangeNotify(IntPtr notify);
        void GetChannelCount(out int count);
        void SetMasterVolumeLevel(float db, ref Guid context);
        void SetMasterVolumeLevelScalar(float level, ref Guid context);
        void GetMasterVolumeLevel(out float db);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(int channel, float db, ref Guid context);
        void SetChannelVolumeLevelScalar(int channel, float level, ref Guid context);
        void GetChannelVolumeLevel(int channel, out float db);
        void GetChannelVolumeLevelScalar(int channel, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    // The volume of one app's sound.
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface AppVolume
    {
        void SetMasterVolume(float level, ref Guid context);
        void GetMasterVolume(out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    class AppSound
    {
        public string Name;
        public AppVolume Volume;
    }

    static class AudioDevices
    {
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISessions
        {
            void GetAudioSessionControl(IntPtr id, int flags, out IntPtr control);
            void GetSimpleAudioVolume(IntPtr id, int flags, out IntPtr volume);
            void GetSessionEnumerator(out ISessionList list);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISessionList
        {
            void GetCount(out int count);
            void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
        }

        // IAudioSessionControl2; unused methods keep the order.
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISession
        {
            void GetState(out int state);
            void GetDisplayName(out IntPtr name);
            void SetDisplayName(IntPtr name, IntPtr context);
            void GetIconPath(out IntPtr path);
            void SetIconPath(IntPtr path, IntPtr context);
            void GetGroupingParam(out Guid group);
            void SetGroupingParam(IntPtr group, IntPtr context);
            void RegisterAudioSessionNotification(IntPtr events);
            void UnregisterAudioSessionNotification(IntPtr events);
            void GetSessionIdentifier(out IntPtr id);
            void GetSessionInstanceIdentifier(out IntPtr id);
            [PreserveSig] int GetProcessId(out int pid);
            [PreserveSig] int IsSystemSoundsSession();   // 0 means yes
        }

        public static List<AppSound> Apps()
        {
            var apps = new List<AppSound>();
            try
            {
                Guid iid = typeof(ISessions).GUID;
                object result;
                Device().Activate(ref iid, 23, IntPtr.Zero, out result);
                ISessionList list;
                ((ISessions)result).GetSessionEnumerator(out list);
                int count;
                list.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    object found;
                    list.GetSession(i, out found);
                    var session = (ISession)found;
                    int state, pid;
                    session.GetState(out state);
                    if (state == 2) continue;   // ended
                    string name = "System sounds";
                    if (session.IsSystemSoundsSession() != 0)
                    {
                        session.GetProcessId(out pid);
                        name = NameOf(pid);
                        if (name == null) continue;
                    }
                    apps.Add(new AppSound { Name = name, Volume = (AppVolume)found });
                }
            }
            catch (COMException) { }
            catch (InvalidCastException) { }
            return apps;
        }

        // What the program calls itself, or its file name; null if it has closed.
        static string NameOf(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    try
                    {
                        string described = p.MainModule.FileVersionInfo.FileDescription;
                        if (!string.IsNullOrWhiteSpace(described)) return described.Trim();
                    }
                    catch (System.ComponentModel.Win32Exception) { }   // no rights to look
                    return p.ProcessName;
                }
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class Enumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumerator
        {
            void EnumAudioEndpoints(int flow, int state, out IntPtr devices);
            void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice
        {
            void Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        }

        static IDevice Device()
        {
            IDevice device;
            ((IEnumerator)new Enumerator()).GetDefaultAudioEndpoint(0 /* playback */, 1 /* multimedia */, out device);
            return device;
        }

        public static Audio Default()
        {
            IDevice device = Device();
            Guid iid = typeof(Audio).GUID;
            object result;
            device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out result);
            return (Audio)result;
        }
    }
}
