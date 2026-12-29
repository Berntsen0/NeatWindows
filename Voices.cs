// The natural voices of the AI assistant: ten voices that speak 31 languages, made on this PC by the free Supertonic 3 with
// sherpa-onnx. Downloaded only when the user asks for it, and run in a second copy of this program: see Packs.cs.
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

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

    static class VoicePack
    {
        const string Models = "https://huggingface.co/csukuangfj2/sherpa-onnx-supertonic-3-tts-int8-2026-05-11/resolve/cca5a0e6c96e1d2c720986bf7e75fcc81dee3ae4/";
        public const string Licence = "https://huggingface.co/Supertone/supertonic-3/blob/main/LICENSE";

        public static readonly Pack Files = new Pack("voices",
            new PackPart { Name = "engine.zip", Size = 9050858, Sum = "0be6ec94ff038281433a58a7f88d28f44efd33f6b2e7d72d2200e02df3f7d40d",
                Address = "https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx.runtime.win-x64/2.0.4/org.k2fsa.sherpa.onnx.runtime.win-x64.2.0.4.nupkg",
                Holds = new[]
                {
                    Library("onnxruntime.dll", 17799168, "7f66f939a881baf4f46a2216496798edf4a1429878b646d12674aa62f27d8a25"),
                    Library("sherpa-onnx-c-api.dll", 5864960, "ed3560d8abd22766f97c873c00e51701fa92be2a2b9a20646e21a8cde681fb6a")
                } },
            Model("tts.json", 8253, "42078d3aef1cd43ab43021f3c54f47d2d75ceb4e75f627f118890128b06a0d09"),
            Model("voice.bin", 517168, "67d5209b0ee8ce6c74105ffbe12fe6a7628aea3b4ba2fcb308a4a67938a93ce8"),
            Model("unicode_indexer.bin", 262144, "8402ca48e5189a8950138580b0fff64db6f072f24ac07cd54ba8b2fbb9883b30"),
            Model("duration_predictor.int8.onnx", 3700147, "c3eb91414d5ff8a7a239b7fe9e34e7e2bf8a8140d8375ffb14718b1c639325db"),
            Model("vocoder.int8.onnx", 25991073, "e923d60f53f95eb1ce235f1dc33ec56d9c057823c96fa6f8acf98f32b0da6152"),
            Model("text_encoder.int8.onnx", 36416150, "c7befd5ea8c3119769e8a6c1486c4edc6a3bc8365c67621c881bbb774b9902ff"),
            Model("vector_estimator.int8.onnx", 78400833, "20cd86fa5c6effedfda0e7cffe5b0569ca401c440a0c3a1d72bf39286c0db3fd"));

        static PackPart Library(string name, int size, string sum) { return new PackPart { Name = name, Size = size, Sum = sum, From = "runtimes/win-x64/native/" + name }; }

        static PackPart Model(string name, int size, string sum) { return new PackPart { Name = name, Size = size, Sum = sum, Address = Models + name }; }
    }

    // Asks the second copy for sound.
    class VoiceEngine : SecondCopy
    {
        protected override string Arguments { get { return "--voice-engine"; } }
        protected override int Longest { get { return 40000; } }
        protected override bool Ready(int first) { return first == NaturalVoice.All.Length; }

        // A WAV file in memory. Waits for it, so not for the window thread.
        public byte[] Say(int voice, string language, double speed, string text)
        {
            lock (gate)
            {
                Start();
                Write(Encoding.UTF8.GetBytes(voice + "\t" + language + "\t" + speed.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\t"
                    + text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ') + "\n"));
                int size = Number();
                if (size <= 0) throw new Exception("No sound was made.");
                byte[] sound = Read(size);
                Busy();
                return sound;
            }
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
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr SherpaOnnxCreateOfflineTts(ref Setup setup);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int SherpaOnnxOfflineTtsNumSpeakers(IntPtr tts);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr SherpaOnnxOfflineTtsGenerateWithConfig(IntPtr tts, IntPtr text, ref Wish wish, IntPtr callback, IntPtr arg);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern void SherpaOnnxDestroyOfflineTtsGeneratedAudio(IntPtr made);

        // Reads a line for each sentence and writes its sound, until the copy that asks has ended.
        public static void Run()
        {
            NoErrorWindows();
            Stream output = Console.OpenStandardOutput();
            IntPtr tts = IntPtr.Zero;
            int voices = 0;
            try
            {
                Load(VoicePack.Files.Libraries(""));
                Environment.CurrentDirectory = VoicePack.Files.Folder;   // so that the names below have no letters it cannot read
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
            Answer(output, voices);
            if (voices == 0) return;
            using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
                for (string line; (line = input.ReadLine()) != null;)
                {
                    byte[] sound = new byte[0];
                    try { sound = Make(tts, line.Split(new[] { '\t' }, 4)); }
                    catch (Exception) { }
                    Answer(output, sound.Length);
                    Answer(output, sound);
                }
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
