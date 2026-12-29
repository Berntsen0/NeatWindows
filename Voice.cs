// The voice of the AI assistant: reads the answer aloud when the question was spoken, and shows a glow around the screen
// while it listens or talks. The words are made into sound on this PC.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    enum VoiceState { Quiet, Listening, Talking }

    // Everything public is for the window thread.
    class Voice
    {
        const int Most = 1500;         // characters that are read aloud; nobody wants to hear more

        readonly Chat chat;
        readonly Func<AssistantOptions> options;
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        readonly HashSet<object> listeners = new HashSet<object>();
        readonly Glow glow = new Glow();
        string waiting;                // the language of a spoken question that is being answered, or null
        volatile int said;             // goes up when it has to be quiet
        bool talking;

        public Voice(Chat chat, Func<AssistantOptions> options)
        {
            this.chat = chat;
            this.options = options;
            chat.Changed += Answered;
        }

        public event Action Changed;   // it started or stopped to talk or listen

        public bool Talking { get { return talking; } }

        public void Listening(object who, bool on)
        {
            if (on) { Hush(); listeners.Add(who); } else listeners.Remove(who);
            Show();
        }

        // The question that was just sent was spoken.
        public void Asked(string language) { waiting = language; }

        // Stops talking.
        public void Hush()
        {
            said++;
            waiting = null;
            talking = false;
            Show();
        }

        public void Close()
        {
            Hush();
            listeners.Clear();
            Show();
        }

        void Show()
        {
            glow.Show(!options().glow ? VoiceState.Quiet : listeners.Count > 0 ? VoiceState.Listening : talking ? VoiceState.Talking : VoiceState.Quiet);
            if (Changed != null) Changed();
        }

        void Answered()
        {
            if (chat.Lines.Count == 0) { if (talking || waiting != null) Hush(); return; }   // a new conversation
            if (waiting == null || chat.Busy) return;
            string language = waiting;
            waiting = null;
            int asked = chat.Lines.FindLastIndex(l => l.Kind == ChatKind.User);
            string text = string.Join("\n", chat.Lines.Skip(asked + 1).Where(l => l.Kind == ChatKind.Reply).Select(l => l.Text).ToArray());
            text = Regex.Replace(text, @"https?://\S+", " ").Trim();
            if (chat.Lines.Last().Text == "Stopped" || text.Length == 0 || !options().speakAnswers) return;
            if (text.Length > Most) text = text.Substring(0, Most);
            int mine = ++said;
            new Thread(() =>
            {
                // An error on this thread would end the program and leave its files hidden.
                try
                {
                    byte[] sound = Sound(text, language);
                    ui.BeginInvoke(new Action(() => { if (mine == said) { talking = true; Show(); } }));
                    if (mine == said) Play(sound, () => mine != said);
                }
                catch (Exception) { }   // no voice or no loudspeaker. The answer is there to read
                ui.BeginInvoke(new Action(() => { if (mine == said) { talking = false; Show(); } }));
            }) { IsBackground = true, Name = "Voice" }.Start();
        }

        // A WAV file in memory.
        static byte[] Sound(string text, string language)
        {
            using (var s = new SpeechSynthesizer())
            {
                string start = language.Split('-')[0];
                VoiceInformation voice = SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Language.Split('-')[0].Equals(start, StringComparison.OrdinalIgnoreCase));
                if (voice != null && !s.Voice.Language.StartsWith(start, StringComparison.OrdinalIgnoreCase)) s.Voice = voice;
                using (SpeechSynthesisStream stream = Wait(s.SynthesizeTextToStreamAsync(text)))
                using (var reader = new DataReader(stream.GetInputStreamAt(0)))
                {
                    uint size = (uint)stream.Size;
                    Wait(reader.LoadAsync(size));
                    var bytes = new byte[size];
                    reader.ReadBytes(bytes);
                    return bytes;
                }
            }
        }

        static T Wait<T>(IAsyncOperation<T> call)
        {
            for (int i = 0; call.Status == AsyncStatus.Started; i++)
            {
                if (i == 1500) { call.Cancel(); throw new TimeoutException(); }
                Thread.Sleep(20);
            }
            return call.GetResults();
        }

        static void Play(byte[] sound, Func<bool> stop)
        {
            using (var player = new SoundPlayer(new MemoryStream(sound)))
            {
                player.Play();   // returns at once. How long it takes is in the file: bytes for each second
                int length = (int)(1000.0 * sound.Length / Math.Max(1, BitConverter.ToInt32(sound, 28))) + 200;
                for (int at = 0; at < length && !stop(); at += 30) Thread.Sleep(30);
                player.Stop();
            }
        }
    }

    // Light along the edges of the monitor with the mouse. Four narrow windows, because one as large as the screen would cost
    // much to draw. Clicks go through them, and they never take the keyboard.
    class Glow
    {
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);

        const int Deep = 56;           // before scaling
        static readonly Color Speaks = Color.FromRgb(155, 123, 255);

        readonly List<Window> edges = new List<Window>();
        VoiceState now = VoiceState.Quiet;

        public void Show(VoiceState state)
        {
            if (state == now) return;
            now = state;
            foreach (Window w in edges) w.Close();
            edges.Clear();
            if (state == VoiceState.Quiet) return;
            Color colour = state == VoiceState.Listening ? Theme.AccentOf(null) : Speaks;
            System.Drawing.Rectangle all = Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds;
            int deep = (int)(Deep * Glass.Scale());
            Edge(colour, new Point(0, 0), new Point(0, 1), all.Left, all.Top, all.Width, deep);
            Edge(colour, new Point(0, 1), new Point(0, 0), all.Left, all.Bottom - deep, all.Width, deep);
            Edge(colour, new Point(0, 0), new Point(1, 0), all.Left, all.Top, deep, all.Height);
            Edge(colour, new Point(1, 0), new Point(0, 0), all.Right - deep, all.Top, deep, all.Height);
        }

        void Edge(Color colour, Point from, Point to, int x, int y, int width, int height)
        {
            var light = new LinearGradientBrush { StartPoint = from, EndPoint = to };
            light.GradientStops.Add(new GradientStop(Theme.Alpha(colour, 230), 0));
            light.GradientStops.Add(new GradientStop(Theme.Alpha(colour, 90), 0.25));
            light.GradientStops.Add(new GradientStop(Theme.Alpha(colour, 25), 0.6));
            light.GradientStops.Add(new GradientStop(Theme.Alpha(colour, 0), 1));
            light.Freeze();
            var fill = new Border { Background = light };
            var w = new Window
            {
                Title = "NeatWindows glow", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Content = fill,
                ShowInTaskbar = false, ShowActivated = false, Topmost = true, ResizeMode = ResizeMode.NoResize, IsHitTestVisible = false,
                Left = -10000, Top = 0, Width = 10, Height = 10
            };
            Native.HideFromAltTab(w);
            w.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(w).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x08000020 /* WS_EX_NOACTIVATE | WS_EX_TRANSPARENT */);
            };
            edges.Add(w);
            w.Show();
            // In real pixels, which are right on every monitor.
            SetWindowPos(new WindowInteropHelper(w).Handle, new IntPtr(-1), x, y, width, height, 0x10 /* not to the front */);
            if (!SystemParameters.ClientAreaAnimation) return;
            // Calm while it listens, livelier while it talks.
            var pulse = new DoubleAnimation(0.45, 1, TimeSpan.FromMilliseconds(now == VoiceState.Listening ? 1100 : 420))
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Timeline.SetDesiredFrameRate(pulse, 24);
            fill.BeginAnimation(UIElement.OpacityProperty, pulse);
        }
    }
}
