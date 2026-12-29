// Writes down what the user says, once: it stops by itself when they do. First with the speech recognition of Windows that
// needs the internet and knows many languages, and if that is off with the older one that works without.
using System;
using System.Threading;
using System.Windows.Threading;
using Windows.Foundation;
using Windows.Media.SpeechRecognition;
using Old = System.Speech.Recognition;

namespace NeatWindows
{
    class Listener
    {
        const int Longest = 60;        // seconds

        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        volatile bool cancelled;
        volatile string language = "";

        // That it listened for, such as en-US.
        public string Language { get { return language; } }

        // All on the thread that made it. Started: the microphone is open; what is said before is lost. Heard: what was understood so far.
        public event Action Started;
        public event Action<string> Heard;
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
                    else try { text = New(); }
                    catch (Exception) { if (!cancelled) text = Offline(); }
                }
                catch (Exception ex) { problem = "It could not listen. Is there a microphone, and may desktop apps use it (Windows settings, Privacy, Microphone)? Windows says: " + ex.Message.Trim(); }
                if (!cancelled) ui.BeginInvoke(new Action(() => { if (!cancelled && Ended != null) Ended(text, problem); }));
            }) { IsBackground = true, Name = "Speech" }.Start();
        }

        public void Cancel() { cancelled = true; }

        void Open() { ui.BeginInvoke(new Action(() => { if (!cancelled && Started != null) Started(); })); }

        void Tell(string text) { ui.BeginInvoke(new Action(() => { if (!cancelled && Heard != null) Heard(text); })); }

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
