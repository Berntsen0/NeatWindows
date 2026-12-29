// The natural voices of the AI assistant: ten voices that speak 31 languages, made on this PC by the free Supertonic 3 with
// sherpa-onnx. Downloaded only when the user asks for it. They run in a second, unseen copy of this program: an error in
// that code would end the program and leave its files hidden.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace NeatWindows
{
    class NaturalVoice
    {
        public string Id, Name;    // their place in this list is their number in the file with the voices

        public static readonly NaturalVoice[] All =
        {
            new NaturalVoice { Id = "natural:F1", Name = "Woman, calm and low" },
            new NaturalVoice { Id = "natural:F2", Name = "Woman, bright and cheerful" },
            new NaturalVoice { Id = "natural:F3", Name = "Woman, clear like an announcer" },
            new NaturalVoice { Id = "natural:F4", Name = "Woman, crisp and confident" },
            new NaturalVoice { Id = "natural:F5", Name = "Woman, kind and gentle" },
            new NaturalVoice { Id = "natural:M1", Name = "Man, lively and upbeat" },
            new NaturalVoice { Id = "natural:M2", Name = "Man, deep and calm" },
            new NaturalVoice { Id = "natural:M3", Name = "Man, polished and sure" },
            new NaturalVoice { Id = "natural:M4", Name = "Man, soft and friendly" },
            new NaturalVoice { Id = "natural:M5", Name = "Man, warm storyteller" }
        };

        static readonly string[] Languages = "en ko ja ar bg cs da de el es et fi fr hi hr hu id it lt lv nl pl pt ro ru sk sl sv tr uk vi".Split(' ');

        public static bool Speaks(string language) { return Languages.Contains(language.Split('-')[0].ToLowerInvariant()); }
    }

    // The files. Each has to be exactly the one that was tried with this version.
    static class VoicePack
    {
        class Part { public string Name, Address, Sum; public int Size; }

        const string Models = "https://huggingface.co/csukuangfj2/sherpa-onnx-supertonic-3-tts-int8-2026-05-11/resolve/cca5a0e6c96e1d2c720986bf7e75fcc81dee3ae4/";
        const string Package = "engine.zip";
        public const string Licence = "https://huggingface.co/Supertone/supertonic-3/blob/main/LICENSE";
        public const int Megabytes = 154;

        static readonly Part[] Downloads =
        {
            new Part { Name = Package, Size = 9050858, Sum = "0be6ec94ff038281433a58a7f88d28f44efd33f6b2e7d72d2200e02df3f7d40d",
                Address = "https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx.runtime.win-x64/2.0.4/org.k2fsa.sherpa.onnx.runtime.win-x64.2.0.4.nupkg" },
            new Part { Name = "tts.json", Size = 8253, Sum = "42078d3aef1cd43ab43021f3c54f47d2d75ceb4e75f627f118890128b06a0d09" },
            new Part { Name = "voice.bin", Size = 517168, Sum = "67d5209b0ee8ce6c74105ffbe12fe6a7628aea3b4ba2fcb308a4a67938a93ce8" },
            new Part { Name = "unicode_indexer.bin", Size = 262144, Sum = "8402ca48e5189a8950138580b0fff64db6f072f24ac07cd54ba8b2fbb9883b30" },
            new Part { Name = "duration_predictor.int8.onnx", Size = 3700147, Sum = "c3eb91414d5ff8a7a239b7fe9e34e7e2bf8a8140d8375ffb14718b1c639325db" },
            new Part { Name = "vocoder.int8.onnx", Size = 25991073, Sum = "e923d60f53f95eb1ce235f1dc33ec56d9c057823c96fa6f8acf98f32b0da6152" },
            new Part { Name = "text_encoder.int8.onnx", Size = 36416150, Sum = "c7befd5ea8c3119769e8a6c1486c4edc6a3bc8365c67621c881bbb774b9902ff" },
            new Part { Name = "vector_estimator.int8.onnx", Size = 78400833, Sum = "20cd86fa5c6effedfda0e7cffe5b0569ca401c440a0c3a1d72bf39286c0db3fd" }
        };

        // Out of the package. Windows can have another onnxruntime.dll of its own, so these are loaded by their full path.
        static readonly Part[] Engine =
        {
            new Part { Name = "onnxruntime.dll", Size = 17799168, Sum = "7f66f939a881baf4f46a2216496798edf4a1429878b646d12674aa62f27d8a25" },
            new Part { Name = "sherpa-onnx-c-api.dll", Size = 5864960, Sum = "ed3560d8abd22766f97c873c00e51701fa92be2a2b9a20646e21a8cde681fb6a" }
        };

        static volatile bool busy, cancelled;
        static int percent;

        public static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeatWindows", "voices"); } }

        public static bool Busy { get { return busy; } }
        public static int Percent { get { return percent; } }
        public static string Problem { get; private set; }

        // On the thread that started it: it came further, is complete, or failed.
        public static event Action Changed;

        static bool Here(Part p)
        {
            var file = new FileInfo(Path.Combine(Folder, p.Name));
            return file.Exists && file.Length == p.Size;
        }

        public static bool Installed { get { return Engine.All(Here) && Downloads.Skip(1).All(Here); } }

        // The two DLLs, looked at before they are loaded.
        public static string[] Libraries()
        {
            foreach (Part p in Engine)
                using (var file = File.OpenRead(Path.Combine(Folder, p.Name)))
                    if (SumOf(file) != p.Sum) throw new InvalidDataException(p.Name + " is not the right file.");
            return Engine.Select(p => Path.Combine(Folder, p.Name)).ToArray();
        }

        static string SumOf(Stream s) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").ToLowerInvariant(); }

        public static void Download()
        {
            if (busy) return;
            busy = true;
            cancelled = false;
            percent = 0;
            Problem = null;
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            Action tell = () => ui.BeginInvoke(new Action(() => { if (Changed != null) Changed(); }));
            new Thread(() =>
            {
                // An error on this thread would end the program and leave its files hidden.
                try { Fetch(tell); }
                catch (Exception ex) { if (!cancelled) Problem = "Not downloaded: " + ex.Message; }
                busy = false;
                tell();
            }) { IsBackground = true, Name = "Voices" }.Start();
            tell();
        }

        public static void Cancel() { cancelled = true; }

        static void Fetch(Action tell)
        {
            Directory.CreateDirectory(Folder);
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            long all = Downloads.Sum(p => (long)p.Size), done = 0;
            foreach (Part p in Downloads)
            {
                // What came in before a failure is kept.
                if (p.Name == Package ? Engine.All(Here) : Here(p)) { done += p.Size; continue; }
                string to = Path.Combine(Folder, p.Name), part = to + ".part";
                try
                {
                    var request = (HttpWebRequest)WebRequest.Create(p.Address ?? Models + p.Name);
                    request.UserAgent = "NeatWindows";
                    request.Timeout = request.ReadWriteTimeout = 60000;
                    using (var answer = request.GetResponse())
                    using (Stream from = answer.GetResponseStream())
                    using (var file = File.Create(part))
                    {
                        var piece = new byte[1 << 17];
                        for (int n; (n = from.Read(piece, 0, piece.Length)) > 0;)
                        {
                            if (cancelled) throw new OperationCanceledException();
                            if (file.Length + n > p.Size) throw new InvalidDataException(p.Name + " is not the right file.");
                            file.Write(piece, 0, n);
                            done += n;
                            int now = (int)(done * 100 / all);
                            if (now != percent) { percent = now; tell(); }
                        }
                        file.Position = 0;
                        if (SumOf(file) != p.Sum) throw new InvalidDataException(p.Name + " did not arrive complete, or is not the right file.");
                    }
                    if (p.Name == Package) Unpack(part);
                    else { File.Delete(to); File.Move(part, to); }
                }
                finally { File.Delete(part); }
            }
        }

        static void Unpack(string package)
        {
            using (var zip = new ZipArchive(File.OpenRead(package)))
                foreach (Part p in Engine)
                {
                    string to = Path.Combine(Folder, p.Name);
                    using (Stream from = zip.GetEntry("runtimes/win-x64/native/" + p.Name).Open())
                    using (var file = File.Create(to)) from.CopyTo(file);
                }
        }

        // Windows holds on to the engine for a moment after its program has ended. Waits for that, so not for the window thread.
        public static void Remove()
        {
            for (int i = 0; ; i++)
                try { Delete(); return; }
                catch (Exception) { if (i == 20) throw; Thread.Sleep(100); }
        }

        // Only what is ours.
        static void Delete()
        {
            if (!Directory.Exists(Folder)) return;
            foreach (Part p in Engine.Concat(Downloads))
                foreach (string end in new[] { "", ".part" }) File.Delete(Path.Combine(Folder, p.Name + end));
            if (!Directory.EnumerateFileSystemEntries(Folder).Any()) Directory.Delete(Folder);
        }
    }

    // Asks the second copy for sound. It is started when it is first needed and ends after some minutes without work, because
    // it holds the voices in memory.
    class VoiceEngine
    {
        const int Rest = 180000;       // milliseconds
        const int Longest = 40000;     // for one sentence, or to start

        readonly object gate = new object();
        readonly Timer rest;
        volatile Process helper;

        public VoiceEngine() { rest = new Timer(delegate { if (Monitor.TryEnter(gate)) try { Close(); } finally { Monitor.Exit(gate); } }); }

        // So that the first sentence comes sooner. Returns at once.
        public void Prepare()
        {
            ThreadPool.QueueUserWorkItem(delegate { try { lock (gate) Start(); } catch (Exception) { } });
        }

        void Start()
        {
            rest.Change(Rest, Timeout.Infinite);
            if (helper != null && !helper.HasExited) return;
            var p = new Process
            {
                StartInfo = new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--voice-engine")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true }
            };
            p.Start();
            helper = p;
            if (Number(p) != NaturalVoice.All.Length) { Close(); throw new Exception("The voices could not be loaded."); }
        }

        // A WAV file in memory. Waits for it, so not for the window thread.
        public byte[] Say(int voice, string language, double speed, string text)
        {
            lock (gate)
            {
                Start();
                Process p = helper;
                byte[] line = Encoding.UTF8.GetBytes(voice + "\t" + language + "\t" + speed.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\t"
                    + text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ') + "\n");
                p.StandardInput.BaseStream.Write(line, 0, line.Length);
                p.StandardInput.BaseStream.Flush();
                int size = Number(p);
                if (size <= 0) throw new Exception("No sound was made.");
                byte[] sound = Read(p, size);
                rest.Change(Rest, Timeout.Infinite);
                return sound;
            }
        }

        static int Number(Process p) { return BitConverter.ToInt32(Read(p, 4), 0); }

        static byte[] Read(Process p, int size)
        {
            using (new Timer(delegate { End(p); }, null, Longest, Timeout.Infinite))
            {
                var bytes = new byte[size];
                for (int at = 0, n; at < size; at += n)
                    if ((n = p.StandardOutput.BaseStream.Read(bytes, at, size - at)) == 0) throw new EndOfStreamException();
                return bytes;
            }
        }

        static void End(Process p) { try { p.Kill(); } catch (Exception) { } }

        // What waits for it then fails.
        public void Close()
        {
            Process p = helper;
            helper = null;
            if (p != null) End(p);
        }

        // ---- The second copy

        [StructLayout(LayoutKind.Sequential)] struct Vits { IntPtr a, b, c, d; float e, f, g; IntPtr h; }
        [StructLayout(LayoutKind.Sequential)] struct Matcha { IntPtr a, b, c, d, e; float f, g; IntPtr h; }
        [StructLayout(LayoutKind.Sequential)] struct Kokoro { IntPtr a, b, c, d; float e; IntPtr f, g, h; }
        [StructLayout(LayoutKind.Sequential)] struct Kitten { IntPtr a, b, c, d; float e; IntPtr f; }
        [StructLayout(LayoutKind.Sequential)] struct Zipvoice { IntPtr a, b, c, d, e, f; float g, h, i, j; }
        [StructLayout(LayoutKind.Sequential)] struct Pocket { IntPtr a, b, c, d, e, f, g; int h; }
        [StructLayout(LayoutKind.Sequential)] struct Supertonic { public IntPtr Duration, Text, Vector, Vocoder, Settings, Letters, Voices; }

        // As SherpaOnnxOfflineTtsConfig in c-api.h of version 2.0.4. What is not used stays empty, but has to have its place.
        [StructLayout(LayoutKind.Sequential)]
        struct Setup
        {
            Vits vits;
            public int Threads, Debug;
            public IntPtr Provider;
            Matcha matcha; Kokoro kokoro; Kitten kitten; Zipvoice zipvoice; Pocket pocket;
            public Supertonic Supertonic;
            IntPtr rules;
            public int MostSentences;
            IntPtr moreRules;
            public float Silence;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Wish
        {
            public float Silence, Speed;
            public int Voice;
            IntPtr reference; int referenceLength, referenceRate; IntPtr referenceText;
            public int Steps;
            public IntPtr Extra;
            IntPtr codes, codeLengths; int codeSentences;
            IntPtr tokens, tokenLengths; int tokenSentences;
        }

        [StructLayout(LayoutKind.Sequential)] struct Made { public IntPtr Samples; public int Count, Rate; }

        const string Library = "sherpa-onnx-c-api.dll";
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr SherpaOnnxCreateOfflineTts(ref Setup setup);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int SherpaOnnxOfflineTtsNumSpeakers(IntPtr tts);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr SherpaOnnxOfflineTtsGenerateWithConfig(IntPtr tts, IntPtr text, ref Wish wish, IntPtr callback, IntPtr arg);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern void SherpaOnnxDestroyOfflineTtsGeneratedAudio(IntPtr made);

        static IntPtr Utf8(string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s + "\0");
            IntPtr p = Marshal.AllocHGlobal(b.Length);
            Marshal.Copy(b, 0, p, b.Length);
            return p;
        }

        // Reads a line for each sentence and writes its sound, until the copy that asks has ended.
        public static void Run()
        {
            SetErrorMode(0x8003);   // no window about an error
            Stream output = Console.OpenStandardOutput();
            IntPtr tts = IntPtr.Zero;
            int voices = 0;
            try
            {
                foreach (string path in VoicePack.Libraries())
                    if (LoadLibraryEx(path, IntPtr.Zero, 8 /* what it needs is beside it */) == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
                Environment.CurrentDirectory = VoicePack.Folder;   // so that the names below have no letters it cannot read
                var setup = new Setup { Threads = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2)), Provider = Utf8("cpu"), MostSentences = 1, Silence = 0.2f };
                setup.Supertonic = new Supertonic
                {
                    Duration = Utf8("duration_predictor.int8.onnx"), Text = Utf8("text_encoder.int8.onnx"), Vector = Utf8("vector_estimator.int8.onnx"),
                    Vocoder = Utf8("vocoder.int8.onnx"), Settings = Utf8("tts.json"), Letters = Utf8("unicode_indexer.bin"), Voices = Utf8("voice.bin")
                };
                tts = SherpaOnnxCreateOfflineTts(ref setup);
                if (tts != IntPtr.Zero) voices = SherpaOnnxOfflineTtsNumSpeakers(tts);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }   // the other copy is told by the 0
            Write(output, BitConverter.GetBytes(voices));
            if (voices == 0) return;
            using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
                for (string line; (line = input.ReadLine()) != null;)
                {
                    byte[] sound = new byte[0];
                    try { sound = Make(tts, line.Split(new[] { '\t' }, 4)); }
                    catch (Exception) { }
                    Write(output, BitConverter.GetBytes(sound.Length));
                    Write(output, sound);
                }
        }

        static void Write(Stream output, byte[] bytes)
        {
            output.Write(bytes, 0, bytes.Length);
            output.Flush();
        }

        static byte[] Make(IntPtr tts, string[] asked)
        {
            var wish = new Wish
            {
                Voice = int.Parse(asked[0]), Steps = 8, Silence = 0.2f, Speed = float.Parse(asked[2], System.Globalization.CultureInfo.InvariantCulture),
                Extra = Utf8("{\"lang\": \"" + asked[1] + "\"}")
            };
            IntPtr text = Utf8(asked[3]), made = IntPtr.Zero;
            try
            {
                made = SherpaOnnxOfflineTtsGenerateWithConfig(tts, text, ref wish, IntPtr.Zero, IntPtr.Zero);
                if (made == IntPtr.Zero) return new byte[0];
                var m = (Made)Marshal.PtrToStructure(made, typeof(Made));
                var samples = new float[m.Count];
                Marshal.Copy(m.Samples, samples, 0, m.Count);
                using (var memory = new MemoryStream())
                using (var w = new BinaryWriter(memory))
                {
                    w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + m.Count * 2);
                    w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
                    w.Write((short)1); w.Write((short)1); w.Write(m.Rate); w.Write(m.Rate * 2); w.Write((short)2); w.Write((short)16);
                    w.Write(Encoding.ASCII.GetBytes("data")); w.Write(m.Count * 2);
                    foreach (float f in samples) w.Write((short)(Math.Max(-1f, Math.Min(1f, f)) * 32767));
                    w.Flush();
                    return memory.ToArray();
                }
            }
            finally
            {
                if (made != IntPtr.Zero) SherpaOnnxDestroyOfflineTtsGeneratedAudio(made);
                Marshal.FreeHGlobal(text);
                Marshal.FreeHGlobal(wish.Extra);
            }
        }
    }
}
