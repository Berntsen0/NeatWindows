// The voice of the AI assistant: reads the answer aloud when the question was spoken, sentence by sentence while it comes in,
// and shows a glow around the screen while it listens or talks. The words are made into sound on this PC.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;
using System.Text;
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

        // One answer that is read. Two threads, so that the next sentence is made while one is heard.
        class Reading
        {
            public readonly BlockingCollection<string> Words = new BlockingCollection<string>();
            public readonly BlockingCollection<byte[]> Sounds = new BlockingCollection<byte[]>(3);
            public string Language, Choice, Norwegian;   // the voices: one for all languages, and one for this
            public double Speed, Volume;
            public int Question;          // whose answer it is
            public int Taken;             // characters of the answer that are in Words
            public bool Sample;           // not an answer, but to hear a voice
            public volatile bool Stopped;
        }

        readonly Chat chat;
        readonly Func<AssistantOptions> options;
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        readonly HashSet<object> listeners = new HashSet<object>();
        readonly Glow glow = new Glow();
        readonly VoiceEngine engine = new VoiceEngine();
        readonly SmallVoices small = new SmallVoices();
        readonly SpeakerEngine speaker = new SpeakerEngine();
        Reading reading;
        int done;                      // the question whose answer is complete here, or was not wanted
        volatile bool hears;
        bool talking;
        bool writes;                   // the one that listened now writes down what it heard

        public Voice(Chat chat, Func<AssistantOptions> options)
        {
            this.chat = chat;
            this.options = options;
            chat.Changed += Answered;
        }

        public event Action Changed;   // it started or stopped to talk or listen
        public event Action Finished;  // all of the answer to a spoken question is there and was read, unless it was hushed

        public bool Talking { get { return talking; } }
        public bool Hears { get { return hears; } }
        public bool Reads { get { return reading != null; } }   // also while the next words are still to come

        // While someone listens an answer that comes in waits: it would be heard as something that the user says.
        public void Listening(object who, bool on)
        {
            if (on) { if (talking) Hush(); listeners.Add(who); } else listeners.Remove(who);
            hears = listeners.Count > 0;
            writes = false;
            Show();
        }

        // The microphone is off already, but an answer still waits: what was said may be about something else.
        public void Writing()
        {
            writes = true;
            Show();
        }

        // A question will be asked soon.
        public void Prepare()
        {
            AssistantOptions o = options();
            if (!o.speakAnswers) return;
            NorwegianVoice own = o.speech == "norwegian" ? NorwegianVoice.Of(o.norwegianVoice) : null;
            if (own != null) { if (own.Clip != null && NorwegianVoice.Large.Installed) speaker.Prepare(); else if (own.Clip == null) small.Prepare(own, o.voiceSpeed); }
            else if (o.speech != "norwegian" && Natural(o.voice) >= 0) engine.Prepare();
        }

        // Stops talking, and does not go on with this answer.
        public void Hush()
        {
            if (reading != null) reading.Stopped = true;
            reading = null;
            done = chat.Question;
            talking = false;
            Show();
        }

        public void Close()
        {
            Hush();
            listeners.Clear();
            hears = false;
            Show();
            CloseEngines();
        }

        // Before the files of the natural voices are removed.
        public void Release()
        {
            Hush();
            CloseEngines();
        }

        void CloseEngines() { engine.Close(); small.Close(); speaker.Close(); }

        // Lets the chosen voice be heard, or the one for Norwegian.
        public void Try(bool norwegian = false)
        {
            Hush();
            Reading r = Begin(norwegian ? "nb-NO" : "");
            r.Sample = true;
            Take(r, norwegian ? "Hei! Slik h\u00F8res jeg ut. Oppdateringen er ferdig, og PC-en m\u00E5 startes p\u00E5 nytt klokka 14.30."
                : "Hello! This is how I sound. The update is done, and your PC needs a restart at 14:30.", true);
        }

        void Show()
        {
            glow.Show(!options().glow ? VoiceState.Quiet : hears && !writes ? VoiceState.Listening : talking ? VoiceState.Talking : VoiceState.Quiet);
            if (Changed != null) Changed();
        }

        void Answered()
        {
            if (chat.Lines.Count == 0) { if (reading != null) Hush(); return; }   // a new conversation
            if (chat.Spoken == null || done == chat.Question) return;
            ChatLine last = chat.Lines.Last();
            bool stopped = !chat.Busy && last.Kind == ChatKind.Step && last.Text == Chat.StoppedText;
            if (stopped) Hush();
            if (stopped || !options().speakAnswers)
            {
                if (chat.Busy) return;
                done = chat.Question;
                if (Finished != null) Finished();
                return;
            }
            if (reading == null || reading.Sample || reading.Question != chat.Question)
            {
                if (reading != null) reading.Stopped = true;   // of the question before, which was not answered to the end
                Begin(chat.Spoken);
            }
            int asked = chat.Lines.FindLastIndex(l => l.Kind == ChatKind.User);
            if (!chat.Busy) done = chat.Question;
            Take(reading, string.Join("\n", chat.Lines.Skip(asked + 1).Where(l => l.Kind == ChatKind.Reply).Select(l => l.Text).ToArray()), !chat.Busy);
        }

        Reading Begin(string language)
        {
            AssistantOptions o = options();
            var r = reading = new Reading { Question = chat.Question, Language = language, Choice = o.voice, Norwegian = o.norwegianVoice, Speed = o.voiceSpeed, Volume = o.voiceVolume / 100.0 };
            Work(r, "Voice maker", () =>
            {
                foreach (string words in r.Words.GetConsumingEnumerable())
                {
                    if (r.Stopped) return;
                    byte[] sound = null;
                    try { sound = Louder(Sound(words, r), r.Volume); }
                    catch (Exception) { }   // no voice for it. The answer is there to read
                    while (sound != null && !r.Stopped && !r.Sounds.TryAdd(sound, 100)) { }
                }
            }, () => r.Sounds.CompleteAdding());
            Work(r, "Voice", () =>
            {
                byte[] sound;
                bool on = false;
                while (!r.Stopped && !r.Sounds.IsCompleted)
                {
                    if (hears || !r.Sounds.TryTake(out sound, 100))
                    {
                        // Nothing to say for now: it still thinks or works.
                        if (on) Tell(r, false);
                        on = false;
                        if (hears) Thread.Sleep(50);
                        continue;
                    }
                    if (!on) Tell(r, on = true);
                    Play(sound, () => r.Stopped);
                }
            }, () => ui.BeginInvoke(new Action(() =>
            {
                if (reading != r) return;
                reading = null;
                talking = false;
                if (!r.Sample && Finished != null) Finished();
                Show();
            })));
            return r;
        }

        static void Work(Reading r, string name, Action work, Action after)
        {
            new Thread(() =>
            {
                // An error on this thread would end the program and leave its files hidden.
                try { work(); }
                catch (Exception) { }   // no loudspeaker, for example
                try { after(); }
                catch (Exception) { }
            }) { IsBackground = true, Name = name }.Start();
        }

        void Tell(Reading r, bool on) { ui.BeginInvoke(new Action(() => { if (reading == r) { talking = on; Show(); } })); }

        // Takes the sentences that are complete out of what is there so far.
        static void Take(Reading r, string all, bool complete)
        {
            if (r.Words.IsAddingCompleted) return;
            bool cut = all.Length > Most;
            if (cut) all = all.Substring(0, Most);
            while (r.Taken < all.Length)
            {
                // Not after a few letters: many short pieces sound worse than one.
                Match end = Regex.Match(all.Substring(r.Taken), @"^[\s\S]{12,}?(?:[.!?:\u2026][""')\]]*(?=\s)|\n|[\u3002\uFF01\uFF1F])");
                int length = end.Success ? end.Length : complete || cut ? all.Length - r.Taken : 0;
                if (length == 0) break;
                string words = Spoken(all.Substring(r.Taken, length));
                r.Taken += length;
                if (Regex.IsMatch(words, @"\w")) r.Words.Add(words);
            }
            if (complete || cut) r.Words.CompleteAdding();
        }

        // Without what is only for the eyes.
        static string Spoken(string text)
        {
            text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]*\)", "$1");
            text = Regex.Replace(text, @"https?://\S+", " ");
            text = Regex.Replace(text, "[*`#]+", "").Replace('_', ' ');
            return Regex.Replace(text, @"\s+", " ").Trim();
        }

        // ---- Making the sound

        // The number of a natural voice, or -1.
        static int Natural(string choice) { return Array.FindIndex(NaturalVoice.All, v => v.Id == choice); }

        // A WAV file in memory.
        byte[] Sound(string text, Reading r)
        {
            string language = r.Language.Length > 0 ? r.Language : "en";
            NorwegianVoice own = Norwegian.Is(language) ? NorwegianVoice.Of(r.Norwegian) : null;
            if (own != null)
            {
                string words = Norwegian.Words(text);
                if (own.Clip != null && speaker.Fit && NorwegianVoice.Large.Installed)
                    try { return speaker.Say(own, r.Speed, words); }
                    catch (Exception) { if (r.Stopped) throw; }
                // No graphics card that can do it, or it has no time for it now.
                if (NorwegianVoice.Small.Installed)
                    try { return small.Say(own.Clip == null ? own : NorwegianVoice.All.First(v => v.Clip == null), r.Speed, words); }
                    catch (Exception) { if (r.Stopped) throw; }
                return OfWindows(text, r);
            }
            int natural = Natural(r.Choice);
            if (natural >= 0 && NaturalVoice.Speaks(language))
                try { return engine.Say(natural, language.Split('-')[0].ToLowerInvariant(), r.Speed, text); }
                catch (Exception) { if (r.Stopped) throw; }   // removed, or it does not work here: then a voice of Windows
            return OfWindows(text, r);
        }

        public static List<VoiceInformation> WindowsVoices() { return SpeechSynthesizer.AllVoices.ToList(); }

        static byte[] OfWindows(string text, Reading r)
        {
            using (var s = new SpeechSynthesizer())
            {
                string start = r.Language.Split('-')[0];
                Func<VoiceInformation, bool> speaks = v => start.Length == 0 || v.Language.Split('-')[0].Equals(start, StringComparison.OrdinalIgnoreCase);
                // The chosen one, unless another speaks this language and that one does not.
                VoiceInformation chosen = SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Id == r.Choice);
                VoiceInformation voice = chosen != null && speaks(chosen) ? chosen : speaks(s.Voice) ? s.Voice : SpeechSynthesizer.AllVoices.FirstOrDefault(speaks) ?? chosen;
                if (voice != null) s.Voice = voice;
                try { Faster(s, r.Speed); }
                catch (MissingMemberException) { }   // Windows 10 before 2017
                catch (TypeLoadException) { }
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

        static void Faster(SpeechSynthesizer s, double speed) { s.Options.SpeakingRate = speed; }

        static T Wait<T>(IAsyncOperation<T> call)
        {
            for (int i = 0; call.Status == AsyncStatus.Started; i++)
            {
                if (i == 1500) { call.Cancel(); throw new TimeoutException(); }
                Thread.Sleep(20);
            }
            return call.GetResults();
        }

        // Where the sound itself starts in a WAV file, and how long it is.
        static int Data(byte[] wav, out int length)
        {
            for (int at = 12; at + 8 <= wav.Length;)
            {
                int size = BitConverter.ToInt32(wav, at + 4);
                if (Encoding.ASCII.GetString(wav, at, 4) == "data") { length = Math.Min(size, wav.Length - at - 8); return at + 8; }
                if (size < 0) break;
                at += 8 + size + size % 2;
            }
            length = 0;
            return wav.Length;
        }

        // SoundPlayer has no volume. The sound of all these voices has 16 bits.
        static byte[] Louder(byte[] wav, double volume)
        {
            int length, start = Data(wav, out length);
            if (volume >= 0.995 || BitConverter.ToInt16(wav, 34) != 16) return wav;
            for (int i = start; i + 1 < start + length; i += 2)
            {
                var quieter = (short)(BitConverter.ToInt16(wav, i) * volume);
                wav[i] = (byte)quieter;
                wav[i + 1] = (byte)(quieter >> 8);
            }
            return wav;
        }

        static void Play(byte[] sound, Func<bool> stop)
        {
            using (var player = new SoundPlayer(new MemoryStream(sound)))
            {
                player.Play();   // returns at once. How long it takes is in the file: bytes for each second
                int length;
                Data(sound, out length);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                long until = (long)(1000.0 * length / Math.Max(1, BitConverter.ToInt32(sound, 28))) + 80;
                while (clock.ElapsedMilliseconds < until && !stop()) Thread.Sleep(15);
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
        public static readonly Color Speaks = Color.FromRgb(155, 123, 255);

        readonly List<Window> edges = new List<Window>();
        readonly DispatcherTimer follow = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(500) };
        VoiceState now = VoiceState.Quiet;
        Forms.Screen begun, screen;    // where the mouse was, and where it is shown: elsewhere if a game hides it there

        public Glow()
        {
            follow.Tick += delegate { if (FreeScreen.For(begun).DeviceName != screen.DeviceName) Draw(now); };
        }

        public void Show(VoiceState state)
        {
            if (state == now) return;
            now = state;
            begun = Forms.Screen.FromPoint(Forms.Cursor.Position);
            Draw(state);
            if (state == VoiceState.Quiet) follow.Stop(); else follow.Start();
        }

        void Draw(VoiceState state)
        {
            foreach (Window w in edges) w.Close();
            edges.Clear();
            if (state == VoiceState.Quiet) return;
            Color colour = state == VoiceState.Listening ? Theme.AccentOf(null) : Speaks;
            screen = FreeScreen.For(begun);
            System.Drawing.Rectangle all = screen.Bounds;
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
