// Writes down what the user says, once: it stops by itself when they do. With the speech recognition of Windows that needs
// the internet and knows many languages, and if that is off with the older one that works without. Or, if the user chose
// that, Norwegian or English with Whisper on this PC: see SpeechEngine.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using Windows.Foundation;
using Windows.Media.SpeechRecognition;
using Old = System.Speech.Recognition;

namespace NeatWindows
{
    // Knows from the sound when someone has spoken and is done.
    class Utterance
    {
        const double Length = (double)SpeechEngine.Piece / SpeechEngine.Rate;   // of a piece, in seconds
        const double Before = 8, After = 1.5;                                   // seconds of silence, as Windows does it
        const int Around = 5;          // pieces before the first word and after the last that are kept
        const int Fewest = 3;          // fewer is a click

        readonly List<short[]> pieces = new List<short[]>();
        readonly List<double> loud = new List<double>();   // 0 where nobody speaks
        readonly double[] loudest = new double[Fewest];    // the loudest pieces with speech, the least of them first

        // True if there was any sound at all. A microphone that is not allowed or is switched off gives nothing but zeros, give or take what Windows adds.
        public bool Alive { get; private set; }

        // A video that plays in the room is speech too, but it is quieter than the user. That only shows once the user spoke.
        // Not measured by the very loudest: that can be a cough, or a knock on the microphone.
        bool Counts(int i) { return loud[i] > 0 && loud[i] >= loudest[0] / 5; }

        // How sure: that someone speaks in it, 0 to 1. True: nothing more is to come.
        public bool Add(short[] piece, double sure)
        {
            double sum = 0;
            foreach (short s in piece) { sum += (double)s * s; if (Math.Abs((int)s) > 2) Alive = true; }
            pieces.Add(piece);
            loud.Add(sure >= 0.5 ? Math.Sqrt(sum / piece.Length) : 0);
            int last = loud.Count - 1;
            if (loud[last] > loudest[0])
            {
                loudest[0] = loud[last];
                Array.Sort(loudest);
            }
            while (last >= 0 && !Counts(last)) last--;
            if (!Any) return pieces.Count * Length >= Before;
            return (pieces.Count - 1 - last) * Length >= After;
        }

        bool Any { get { return Enumerable.Range(0, loud.Count).Count(Counts) >= Fewest; } }

        // From the first word to the last. Null if nobody spoke.
        public short[] Spoken()
        {
            if (!Any) return null;
            int first = Enumerable.Range(0, loud.Count).First(Counts), last = Enumerable.Range(0, loud.Count).Last(Counts);
            return pieces.Skip(first - Around).Take(last + Around + 1 - Math.Max(0, first - Around)).SelectMany(p => p).ToArray();
        }
    }

    class Listener
    {
        // Its message says all that the user has to know.
        class Problem : Exception { public Problem(string text) : base(text) { } }

        const int Longest = 60;        // seconds

        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        volatile bool cancelled;
        volatile string language = "";
        readonly string speech;

        // What is chosen in the settings: AssistantOptions.speech.
        public Listener(string speech) { this.speech = speech; }

        // That it listened for, such as en-US.
        public string Language { get { return language; } }

        // All on the thread that made it. Started: the microphone is open; what is said before is lost. Heard: what was understood so far.
        // Closed: the microphone is off, but the words are still being written down. Windows is so quick that it is left out there.
        public event Action Started;
        public event Action<string> Heard;
        public event Action Closed;
        public event Action<string, string> Ended;   // all of it, and what went wrong or null

        public void Start()
        {
            new Thread(() =>
            {
                string text = "", problem = null;
                // An error on this thread would end the program and leave its files hidden.
                try
                {
                    string pretend = Environment.GetEnvironmentVariable("NEATWINDOWS_TEST_SAYS");
                    if (pretend != null && System.IO.File.Exists(pretend)) text = Pretend(pretend);
                    else if (SpeechPack.Of(speech) != null) text = Whisper();   // and not Windows if that fails: it could write down another language
                    else try { text = New(); }
                    catch (Exception) { if (!cancelled) text = Offline(); }
                }
                catch (Problem ex) { problem = ex.Message; }
                catch (Exception ex) { problem = "It could not listen. Is there a microphone, and may desktop apps use it (Windows settings, Privacy, Microphone)? Windows says: " + ex.Message.Trim(); }
                if (!cancelled) ui.BeginInvoke(new Action(() => { if (!cancelled && Ended != null) Ended(text, problem); }));
            }) { IsBackground = true, Name = "Speech" }.Start();
        }

        public void Cancel() { cancelled = true; }

        void Open() { ui.BeginInvoke(new Action(() => { if (!cancelled && Started != null) Started(); })); }

        void Tell(string text) { ui.BeginInvoke(new Action(() => { if (!cancelled && Heard != null) Heard(text); })); }

        string Name { get { return speech == "english" ? "English" : "Norwegian"; } }

        string Whisper()
        {
            language = speech == "english" ? "en-US" : "nb-NO";
            Pack files = SpeechPack.Of(speech);
            if (!files.Installed)
                throw new Problem(files.Busy ? "The " + Name + " speech recognition is still being downloaded (" + files.Percent + " %)." : "The " + Name + " speech recognition is not downloaded. That is in the settings, under AI assistant, What you say.");
            var said = new Utterance();
            // The microphone first: what is said while the engine starts is kept for it.
            using (var microphone = new Microphone())
            {
                Open();
                Engine(e => { e.Begin(speech); return true; });
                var quiet = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < Longest * SpeechEngine.Rate / SpeechEngine.Piece;)
                {
                    if (cancelled) return "";
                    short[] piece = microphone.Read();
                    if (piece == null)
                    {
                        if (quiet.ElapsedMilliseconds > 5000) throw new Exception("The microphone stopped.");
                        continue;
                    }
                    quiet.Restart();
                    i++;
                    if (said.Add(piece, Engine(e => e.Speaks(piece)))) break;
                }
            }
            if (!said.Alive) throw new Problem("The microphone gives no sound at all. Is it switched off, or may desktop apps not use it (Windows settings, Privacy, Microphone)?");
            short[] spoken = said.Spoken();
            if (spoken == null || cancelled) return "";
            ui.BeginInvoke(new Action(() => { if (!cancelled && Closed != null) Closed(); }));
            return Engine(e => e.Words(spoken));
        }

        T Engine<T>(Func<SpeechEngine, T> asked)
        {
            try { return asked(SpeechEngine.Shared); }
            catch (Exception ex) { throw new Problem("The " + Name + " speech recognition stopped. Say it again, or remove and download it in the settings if that does not help. (" + ex.Message + ")"); }
        }

        // For the tests, where nobody can speak: takes the first line of a file.
        string Pretend(string file)
        {
            string[] lines = System.IO.File.ReadAllLines(file);
            language = "en-US";
            Open();
            Thread.Sleep(700);
            if (cancelled || lines.Length == 0) return "";
            if (lines[0] == "...")   // nobody says anything for a while
            {
                for (int i = 0; i < 60 && !cancelled; i++) Thread.Sleep(100);
                return "";
            }
            Tell(lines[0]);
            Thread.Sleep(700);
            if (cancelled) return "";
            var rest = new string[lines.Length - 1];
            Array.Copy(lines, 1, rest, 0, rest.Length);
            System.IO.File.WriteAllLines(file, rest);
            return lines[0];
        }

        // Fails if online speech recognition is off in Windows' privacy settings.
        string New()
        {
            using (var r = new SpeechRecognizer())
            {
                language = r.CurrentLanguage.LanguageTag;
                r.Constraints.Add(new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.Dictation, "dictation"));
                r.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(8);
                r.Timeouts.EndSilenceTimeout = TimeSpan.FromSeconds(1.5);
                if (Wait(r.CompileConstraintsAsync(), 10).Status != SpeechRecognitionResultStatus.Success) throw new Exception("not ready");
                r.StateChanged += (s, e) => { if (e.State == SpeechRecognizerState.Capturing) Open(); };
                r.HypothesisGenerated += (s, e) => Tell(e.Hypothesis.Text);
                SpeechRecognitionResult got = Wait(r.RecognizeAsync(), Longest);
                if (got == null || got.Status == SpeechRecognitionResultStatus.TimeoutExceeded || got.Status == SpeechRecognitionResultStatus.UserCanceled) return "";
                if (got.Status != SpeechRecognitionResultStatus.Success) throw new Exception(got.Status.ToString());
                return got.Text;
            }
        }

        // Null if it was cancelled or took too long.
        T Wait<T>(IAsyncOperation<T> call, int seconds) where T : class
        {
            for (int i = 0; call.Status == AsyncStatus.Started; i++)
            {
                if (cancelled || i > seconds * 40) { call.Cancel(); return null; }
                Thread.Sleep(25);
            }
            return call.GetResults();
        }

        string Offline()
        {
            using (var r = new Old.SpeechRecognitionEngine())
            using (var done = new ManualResetEvent(false))
            {
                language = r.RecognizerInfo.Culture.Name;
                string text = "";
                Exception wrong = null;
                r.LoadGrammar(new Old.DictationGrammar());
                r.SetInputToDefaultAudioDevice();
                r.InitialSilenceTimeout = TimeSpan.FromSeconds(8);
                r.EndSilenceTimeout = r.EndSilenceTimeoutAmbiguous = TimeSpan.FromSeconds(1.5);
                r.SpeechHypothesized += (s, e) => Tell(e.Result.Text);
                r.RecognizeCompleted += (s, e) => { if (e.Result != null) text = e.Result.Text; wrong = e.Error; done.Set(); };
                r.RecognizeAsync(Old.RecognizeMode.Single);
                Open();
                for (int i = 0; !done.WaitOne(25); i++)
                    if (cancelled || i > Longest * 40) { r.RecognizeAsyncCancel(); done.WaitOne(2000); break; }
                if (wrong != null) throw wrong;
                return text;
            }
        }
    }
}
