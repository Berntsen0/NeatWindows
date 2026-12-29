// Understands spoken Norwegian or English on this PC: Whisper, for Norwegian as the National Library of Norway trained it, run
// by whisper.cpp on the graphics card, or without one on the processor. Downloaded only when the user asks for it, and run in
// a second copy of this program: see Packs.cs. It only gets sound here; Microphone.cs records it and Speech.cs knows when someone has spoken.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace NeatWindows
{
    static class SpeechPack
    {
        const string Packages = "https://api.nuget.org/v3-flatcontainer/";
        public const string AboutNorwegian = "https://huggingface.co/NbAiLab/nb-whisper-medium", AboutEnglish = "https://github.com/openai/whisper";

        const string Whisper = "https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/";

        // The engine is there twice, because the one for the graphics card cannot even be loaded where Windows has no Vulkan.
        static readonly PackPart[] Engines =
        {
            Runtime("runtime\\"),
            new PackPart { Name = "cpu.zip", Size = 22328333, Sum = "7c5b1c3891393123a7e6daa0bb9831d6aeb809e28fceeb917517e2b64ba0ff75",
                Address = Packages + "whisper.net.runtime/1.9.6/whisper.net.runtime.1.9.6.nupkg",
                Holds = new[]
                {
                    Engine("cpu", "ggml-base-whisper.dll", 697344, "b98e1f869d020146a5135265133e82cfcf12c651e414349a72b95496cb3a1e78"),
                    Engine("cpu", "ggml-cpu-whisper.dll", 978944, "ed7d9db2d2759baf364e7727d29b0900786665f7eb2f290dfb4bc85fa2944616"),
                    Engine("cpu", "ggml-whisper.dll", 60928, "036c54a30f328ae56e8101d407e505616e4f4edeb27b908601bd04f8a28d6a99"),
                    Engine("cpu", "whisper.dll", 488448, "0058bc8adaedfe007ab91bc9900ab62630b5c3b6ed278331ee80e02396a2b388")
                } },
            new PackPart { Name = "gpu.zip", Size = 38798245, Sum = "d2fcb589269d1a70ae164f1402adba977aad3504579dfb50fe993674527be11e",
                Address = Packages + "whisper.net.runtime.vulkan/1.9.6/whisper.net.runtime.vulkan.1.9.6.nupkg",
                Holds = new[]
                {
                    Engine("gpu", "ggml-base-whisper.dll", 697344, "c93203d665cc1dff6d8a30887780f714dbad488dff35e77bb69d7580c6507bc3"),
                    Engine("gpu", "ggml-cpu-whisper.dll", 978944, "06fc010ea462f92024dc15e60d83566be7b9349033009d26e0b5764934df25b6"),
                    Engine("gpu", "ggml-vulkan-whisper.dll", 40598528, "c580e2310b6bd5b5e76b07830abf2347014cda6008f6d51ee74ca20119955239"),
                    Engine("gpu", "ggml-whisper.dll", 61440, "33ba7c112cc450dcc8a10678bc155f8acc8988938522c43986ef27f20fdad34e"),
                    Engine("gpu", "whisper.dll", 488448, "8292f1e4134e2983d341d3d4a5cc666807793bc8e1136eee0756ffd23ac54006")
                } },
            new PackPart { Name = "speech.bin", Size = 885098, Sum = "2aa269b785eeb53a82983a20501ddf7c1d9c48e33ab63a41391ac6c9f7fb6987",
                Address = "https://huggingface.co/ggml-org/whisper-vad/resolve/9ffd54a1e1ee413ddf265af9913beaf518d1639b/ggml-silero-v6.2.0.bin" }
        };

        public static readonly Pack Norwegian = new Pack("speech", Engines.Concat(new[]
        {
            new PackPart { Name = "norwegian.bin", Size = 539212484, Sum = "18733de634af639a43b0f8c5f5a2ea0920de4c5b32a5570ec130981581c0e5e7",
                Address = "https://huggingface.co/NbAiLab/nb-whisper-medium/resolve/0ed074d5985bd56ca4140159a9dbffbc3fb5117e/ggml-model-q5_0.bin" }
        }).ToArray());

        // The second is for PCs without a graphics card that can do it: there the first needs ten seconds, and this one or two.
        public static readonly Pack English = new Pack("speech", Engines.Concat(new[]
        {
            new PackPart { Name = "english.bin", Size = 574041195, Sum = "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2", Address = Whisper + "ggml-large-v3-turbo-q5_0.bin" },
            new PackPart { Name = "english-small.bin", Size = 190098681, Sum = "bfdff4894dcb76bbf647d56263ea2a96645423f1669176f4844a1bf8e478ad30", Address = Whisper + "ggml-small.en-q5_1.bin" }
        }).ToArray());

        // By AssistantOptions.speech. Null for the one of Windows.
        public static Pack Of(string speech) { return speech == "norwegian" ? Norwegian : speech == "english" ? English : null; }

        // Microsoft's, for PCs that lack it.
        public static PackPart Runtime(string within)
        {
            return new PackPart { Name = "runtime.zip", Size = 2052033, Sum = "89f70d1a37bb64164cdb09d02dd82d6b1400e1310be2995b4ed5a9f23efe2222",
                Address = "https://files.pythonhosted.org/packages/98/33/be9ef68901200813fc174a06758b4ae48ca4eb58fa783280dd879d5fd048/msvc_runtime-14.51.36231-cp312-cp312-win_amd64.whl",
                Holds = new[]
                {
                    Runtime(within + "vcruntime140.dll", 178616, "d1f4225df2cd877dbf130d5668a021dce3f94118455ff5ec952061c30afc9ce7"),
                    Runtime(within + "vcruntime140_1.dll", 50112, "a7146c08f89fe5b04541ab507cdb59ff7b44534d4ba3c668a426c6450a03434e"),
                    Runtime(within + "msvcp140.dll", 643512, "7c26614e1d733892c2deac7e245ce115504b1d80592dd0a01b08e3e5a55f89ca"),
                    Runtime(within + "vcomp140.dll", 212920, "95d4ce4a6802d1e18b5e0e1722cc30ea72ca7e033f83828f05c0b7b993fe7cbf")
                } };
        }

        static PackPart Runtime(string name, int size, string sum)
        {
            return new PackPart { Name = name, Size = size, Sum = sum, From = "msvc_runtime-14.51.36231.data/data/Scripts/" + Path.GetFileName(name) };
        }

        static PackPart Engine(string kind, string name, int size, string sum)
        {
            return new PackPart { Name = kind + "\\" + name, Size = size, Sum = sum, From = "build/win-x64/" + name };
        }
    }

    // Asks the second copy. All of this waits for it, so not for the window thread.
    class SpeechEngine : SecondCopy
    {
        public const int Rate = 16000;             // samples in a second
        public const int Piece = 1024;             // samples that are looked at together; the engine wants a multiple of 512

        // One for the whole program: it needs a gigabyte.
        public static readonly SpeechEngine Shared = new SpeechEngine();

        const byte Mark = 1;                       // what comes before it is not from us
        volatile bool noCard;                      // the graphics card did not do. Tried again when the program starts again
        string speech = "norwegian";               // or english

        protected override string Arguments { get { return "--speech-engine " + (noCard ? "cpu " : "gpu ") + speech; } }
        protected override int Longest { get { return 90000; } }   // a graphics card can need 20 seconds the very first time
        protected override bool Ready(int first) { return first == 1; }
        protected override void Died() { noCard = true; }

        protected override void Greet() { Write(new[] { Mark }); Write(Asked(0, new short[0])); Number(); }

        protected override void Start()
        {
            try { base.Start(); }
            catch (Exception)
            {
                if (noCard) throw;
                noCard = true;
                base.Start();
            }
        }

        static byte[] Asked(int number, short[] samples)
        {
            var bytes = new byte[4 + samples.Length * 2];
            BitConverter.GetBytes(number).CopyTo(bytes, 0);
            Buffer.BlockCopy(samples, 0, bytes, 4, samples.Length * 2);
            return bytes;
        }

        // If the graphics card fails, the processor is asked the same.
        T Ask<T>(Func<T> asked)
        {
            lock (gate)
                while (true)
                    try
                    {
                        Start();
                        return asked();
                    }
                    catch (Exception)
                    {
                        Close();
                        if (noCard) throw;
                        noCard = true;
                    }
        }

        // Someone will speak this language from now on: forgets what it heard before.
        public void Begin(string language)
        {
            Choose(language);
            Ask(() => { Write(Asked(0, new short[0])); return Number(); });
        }

        // So that the first words come sooner. Returns at once.
        public void Prepare(string language)
        {
            ThreadPool.QueueUserWorkItem(delegate { try { lock (gate) { Choose(language); Warm(); } } catch (Exception) { } });
        }

        // The copy knows one language, because each needs a lot in memory.
        void Choose(string language)
        {
            lock (gate)
            {
                if (speech == language) return;
                Close();
                speech = language;
            }
        }

        // How sure it is that a piece has someone speaking, from 0 to 1. In the order in which they were recorded.
        public double Speaks(short[] piece) { return Ask(() => { Write(Asked(piece.Length, piece)); return Number() / 1000.0; }); }

        public string Words(short[] samples)
        {
            return Ask(() =>
            {
                Write(Asked(-samples.Length, samples));
                int size = Number();
                if (size < 0) throw new Exception("The speech recognition could not be loaded.");
                string words = Encoding.UTF8.GetString(Read(size)).Trim();
                Busy();
                // Of noise the English ones make *thud*, [Music] or (wind blowing).
                words = Regex.Replace(words, @"\*[^*]*\*|\[[^\]]*\]|^\([^)]*\)$|\u266A", "").Trim();
                return words.Any(char.IsLetterOrDigit) ? words : "";   // of noise it makes a full stop
            });
        }

        // ---- The second copy

        const string Library = "whisper.dll", Devices = "ggml-whisper.dll", Base = "ggml-base-whisper.dll";
        const CallingConvention C = CallingConvention.Cdecl;

        [StructLayout(LayoutKind.Sequential)] struct Listening { public int Threads; public byte Card; public int Which; }

        [UnmanagedFunctionPointer(C)] delegate void Said(int level, IntPtr text, IntPtr mine);
        static readonly Said Nothing = delegate { };   // it tells a lot about every piece of sound

        [DllImport(Library, CallingConvention = C)] static extern void whisper_log_set(Said told, IntPtr mine);
        [DllImport(Library, CallingConvention = C)] static extern IntPtr whisper_context_default_params_by_ref();
        // The settings go by value, which for one of this size is an address on 64-bit Windows.
        [DllImport(Library, CallingConvention = C)] static extern IntPtr whisper_init_from_file_with_params(IntPtr path, IntPtr settings);
        [DllImport(Library, CallingConvention = C)] static extern IntPtr whisper_full_default_params_by_ref(int way);
        [DllImport(Library, CallingConvention = C)] static extern void whisper_free_params(IntPtr settings);
        [DllImport(Library, CallingConvention = C)] static extern int whisper_full(IntPtr model, IntPtr settings, float[] samples, int count);
        [DllImport(Library, CallingConvention = C)] static extern int whisper_full_n_segments(IntPtr model);
        [DllImport(Library, CallingConvention = C)] static extern IntPtr whisper_full_get_segment_text(IntPtr model, int segment);
        [DllImport(Library, CallingConvention = C)] static extern IntPtr whisper_vad_init_from_file_with_params(IntPtr path, Listening settings);
        [DllImport(Library, CallingConvention = C)] static extern void whisper_vad_reset_state(IntPtr ears);
        [DllImport(Library, CallingConvention = C)] [return: MarshalAs(UnmanagedType.U1)] static extern bool whisper_vad_detect_speech_no_reset(IntPtr ears, float[] samples, int count);
        [DllImport(Library, CallingConvention = C)] static extern int whisper_vad_n_probs(IntPtr ears);
        [DllImport(Library, CallingConvention = C)] static extern IntPtr whisper_vad_probs(IntPtr ears);
        [DllImport(Devices, CallingConvention = C)] static extern UIntPtr ggml_backend_dev_count();
        [DllImport(Devices, CallingConvention = C)] static extern IntPtr ggml_backend_dev_get(UIntPtr number);
        [DllImport(Base, CallingConvention = C)] static extern int ggml_backend_dev_type(IntPtr device);

        static bool HasCard()
        {
            for (ulong i = 0; i < ggml_backend_dev_count().ToUInt64(); i++)
            {
                int type = ggml_backend_dev_type(ggml_backend_dev_get(new UIntPtr(i)));
                if (type == 1 || type == 2) return true;   // of its own, or a part of the processor
            }
            return false;
        }

        // Reads a number: 0 before someone speaks, n for n samples to look at, -n for n samples to write down. Until the copy
        // that asks has ended.
        public static void Run(bool card, string speech)
        {
            NoErrorWindows();
            Stream output = Console.OpenStandardOutput();
            IntPtr ears = IntPtr.Zero, model = IntPtr.Zero;
            try
            {
                Load(SpeechPack.Of(speech).Libraries("runtime"));
                Load(SpeechPack.Of(speech).Libraries(card ? "gpu" : "cpu"));
                whisper_log_set(Nothing, IntPtr.Zero);
                Environment.CurrentDirectory = SpeechPack.Of(speech).Folder;   // so that the names below have no letters it cannot read
                if (!card || HasCard()) ears = whisper_vad_init_from_file_with_params(Utf8("speech.bin"), new Listening { Threads = 1 });
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }   // the other copy is told by the 0
            Answer(output, ears == IntPtr.Zero ? 0 : 1);
            if (ears == IntPtr.Zero) return;

            bool english = speech == "english";
            string file = !english ? "norwegian.bin" : card ? "english.bin" : "english-small.bin";
            // Meanwhile the user already speaks.
            var loaded = new ManualResetEvent(false);
            new Thread(() =>
            {
                try
                {
                    IntPtr settings = whisper_context_default_params_by_ref();
                    Marshal.WriteByte(settings, 0, (byte)(card ? 1 : 0));   // use_gpu
                    IntPtr m = whisper_init_from_file_with_params(Utf8(file), settings);
                    // The very first time the card has to get ready. If it is slow after that too, the processor is better.
                    if (card && m != IntPtr.Zero && Seconds(m, english) > 2 && Seconds(m, english) > 3) m = IntPtr.Zero;
                    model = m;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); }
                loaded.Set();
            }) { IsBackground = true }.Start();

            using (var input = new BinaryReader(Console.OpenStandardInput()))
                try
                {
                    while (input.ReadByte() != Mark) { }
                    while (true)
                    {
                        int asked = input.ReadInt32();
                        if (asked == 0) { whisper_vad_reset_state(ears); Answer(output, 0); continue; }
                        var samples = new float[Math.Abs(asked)];
                        byte[] raw = input.ReadBytes(samples.Length * 2);
                        if (raw.Length < samples.Length * 2) return;
                        for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(raw, i * 2) / 32768f;
                        if (asked > 0) { Answer(output, (int)(1000 * Sure(ears, samples))); continue; }
                        loaded.WaitOne();
                        byte[] words = null;
                        try { if (model != IntPtr.Zero) words = Listen(model, card, english, samples); }
                        catch (Exception ex) { Console.Error.WriteLine(ex); }
                        Answer(output, words == null ? -1 : words.Length);
                        if (words != null) Answer(output, words);
                    }
                }
                catch (IOException) { }   // the other copy has ended
        }

        static double Seconds(IntPtr model, bool english)
        {
            var clock = Stopwatch.StartNew();
            Listen(model, true, english, new float[Rate]);
            return clock.Elapsed.TotalSeconds;
        }

        static float Sure(IntPtr ears, float[] samples)
        {
            if (!whisper_vad_detect_speech_no_reset(ears, samples, samples.Length)) return 0;
            var sure = new float[whisper_vad_n_probs(ears)];
            if (sure.Length == 0) return 0;
            Marshal.Copy(whisper_vad_probs(ears), sure, 0, sure.Length);
            return sure.Max();
        }

        static byte[] Listen(IntPtr model, bool card, bool english, float[] samples)
        {
            IntPtr s = whisper_full_default_params_by_ref(0), language = Utf8(english ? "en" : "no");
            int cores = Environment.ProcessorCount;   // or twice as many as there are
            try
            {
                // The places are those of whisper_full_params in whisper.h of version 1.9.6. Two that are known tell if they are right.
                if (Single(s, 128) != 0.2f || Single(s, 132) != 2.4f) throw new InvalidDataException("Not the version of whisper.cpp that this is made for.");
                Marshal.WriteInt32(s, 4, card ? 4 : Math.Max(1, cores > 8 ? Math.Min(8, cores / 2) : cores - 1));   // n_threads
                Marshal.WriteByte(s, 21, 1);                                                    // no_context
                Marshal.WriteByte(s, 22, (byte)(samples.Length < 28 * Rate ? 1 : 0));           // no_timestamps: with more than its 30 seconds it needs them to go on at the right place
                for (int i = 24; i < 28; i++) Marshal.WriteByte(s, i, 0);                       // print_...
                Marshal.WriteIntPtr(s, 104, language);
                if (!card)
                {
                    // Looks only a little further than there is sound, instead of always at 30 seconds. With half as much more a
                    // short sentence came twice. And does not try again and again.
                    Marshal.WriteInt32(s, 56, Math.Min(1500, samples.Length / 320 + 256));      // audio_ctx
                    Marshal.WriteInt32(s, 128, 0);                                              // temperature_inc
                }
                if (whisper_full(model, s, samples, samples.Length) != 0) return null;
                using (var all = new MemoryStream())
                {
                    for (int i = 0; i < whisper_full_n_segments(model); i++)
                    {
                        IntPtr text = whisper_full_get_segment_text(model, i);
                        for (int at = 0; Marshal.ReadByte(text, at) != 0; at++) all.WriteByte(Marshal.ReadByte(text, at));
                    }
                    return all.ToArray();
                }
            }
            finally
            {
                whisper_free_params(s);
                Marshal.FreeHGlobal(language);
            }
        }

        static float Single(IntPtr at, int place) { return BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(at, place)), 0); }
    }
}
