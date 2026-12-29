// Makes Norwegian speech that sounds like a given clip: Chatterbox Multilingual, run by llama.cpp on the graphics card. In a
// second copy of this program: see Packs.cs. Its voices and files are in NorwegianVoices.cs. Without a graphics card it would
// need many times as long as it speaks, so then it says that it cannot, and a small voice is used.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace NeatWindows
{
    class SpeakerEngine : SecondCopy
    {
        const int Pause = 300000;                  // milliseconds without a new try after it failed
        readonly Stopwatch failed = new Stopwatch();

        protected override string Arguments { get { return "--speaker-engine"; } }
        protected override int Longest { get { return 90000; } }   // a graphics card can need 30 seconds the very first time
        protected override bool Ready(int first) { return first == 1; }

        // False for some time after it was too slow or did not work: a game can have the card, for example.
        public bool Fit { get { return !failed.IsRunning || failed.ElapsedMilliseconds > Pause; } }

        protected override void Warm() { if (Fit) Start(); }

        protected override void Start()
        {
            try { base.Start(); }
            catch (Exception) { failed.Restart(); throw; }
        }

        // A WAV file in memory. Waits for it, so not for the window thread.
        public byte[] Say(NorwegianVoice voice, double speed, string text)
        {
            lock (gate)
            {
                Start();
                try
                {
                    Write(Encoding.UTF8.GetBytes(voice.Clip + "\t" + speed.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\t"
                        + text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ') + "\n"));
                    int size = Number();
                    if (size <= 0) throw new Exception("No sound was made, or too slowly.");
                    byte[] sound = Read(size);
                    Busy();
                    return sound;
                }
                catch (Exception)
                {
                    failed.Restart();
                    Close();   // the card is of more use to something else
                    throw;
                }
            }
        }

        // ---- The second copy

        const string Llama = "llama.dll", Mtmd = "mtmd.dll", Devices = "ggml.dll", Base = "ggml-base.dll";
        const CallingConvention C = CallingConvention.Cdecl;
        const int Rate = 16000, Second = 25;       // samples in a second of a clip, and steps in a second of speech

        [UnmanagedFunctionPointer(C)] delegate void Said(int level, IntPtr text, IntPtr mine);
        static readonly Said Nothing = delegate { };

        // Settings of this size are given and taken by address on 64-bit Windows.
        [DllImport(Llama, CallingConvention = C)] static extern void llama_log_set(Said told, IntPtr mine);
        [DllImport(Llama, CallingConvention = C)] static extern IntPtr llama_model_default_params(IntPtr into);
        [DllImport(Llama, CallingConvention = C)] static extern IntPtr llama_context_default_params(IntPtr into);
        [DllImport(Llama, CallingConvention = C)] static extern IntPtr llama_model_load_from_file(IntPtr path, IntPtr settings);
        [DllImport(Llama, CallingConvention = C)] static extern IntPtr llama_init_from_model(IntPtr model, IntPtr settings);
        [DllImport(Llama, CallingConvention = C)] static extern IntPtr llama_get_embeddings_ith(IntPtr context, int which);
        [DllImport(Llama, CallingConvention = C)] static extern IntPtr llama_sampler_chain_init(byte settings);
        [DllImport(Llama, CallingConvention = C)] static extern void llama_sampler_chain_add(IntPtr chain, IntPtr one);
        [DllImport(Llama, CallingConvention = C)] static extern IntPtr llama_sampler_init_top_k(int k);
        [DllImport(Llama, CallingConvention = C)] static extern IntPtr llama_sampler_init_top_p(float p, UIntPtr least);
        [DllImport(Llama, CallingConvention = C)] static extern IntPtr llama_sampler_init_min_p(float p, UIntPtr least);
        [DllImport(Llama, CallingConvention = C)] static extern IntPtr llama_sampler_init_temp(float t);
        [DllImport(Llama, CallingConvention = C)] static extern IntPtr llama_sampler_init_dist(uint seed);
        [DllImport(Llama, CallingConvention = C)] static extern int llama_sampler_sample(IntPtr chain, IntPtr context, int which);
        [DllImport(Llama, CallingConvention = C)] static extern void llama_sampler_free(IntPtr chain);
        [DllImport(Mtmd, CallingConvention = C)] static extern void mtmd_helper_log_set(Said told, IntPtr mine);
        [DllImport(Mtmd, CallingConvention = C)] static extern IntPtr mtmd_context_params_default(IntPtr into);
        [DllImport(Mtmd, CallingConvention = C)] static extern IntPtr mtmd_init_from_file(IntPtr path, IntPtr model, IntPtr settings);
        [DllImport(Mtmd, CallingConvention = C)] static extern int mtmd_get_audio_sample_rate(IntPtr sound);
        [DllImport(Mtmd, CallingConvention = C)] static extern IntPtr mtmd_bitmap_init_from_audio(UIntPtr count, float[] samples);
        [DllImport(Mtmd, CallingConvention = C)] static extern IntPtr mtmd_helper_gen_audio_init(IntPtr context, IntPtr sound);
        [DllImport(Mtmd, CallingConvention = C)] static extern IntPtr mtmd_helper_gen_audio_inp_default(IntPtr into);
        [DllImport(Mtmd, CallingConvention = C)] static extern int mtmd_helper_gen_audio_set_input(IntPtr maker, IntPtr asked);
        [DllImport(Mtmd, CallingConvention = C)] static extern int mtmd_helper_gen_audio_step_prompt(IntPtr maker, int most);
        [DllImport(Mtmd, CallingConvention = C)] static extern int mtmd_helper_gen_audio_step_gen(IntPtr maker, int chosen, IntPtr state, out IntPtr next, out byte stop);
        [DllImport(Mtmd, CallingConvention = C)] static extern int mtmd_helper_gen_audio_get_output(IntPtr maker, out int rate, out IntPtr data, out UIntPtr length, out long samples);
        [DllImport(Devices, CallingConvention = C)] static extern void ggml_backend_load_all_from_path(IntPtr folder);
        [DllImport(Devices, CallingConvention = C)] static extern UIntPtr ggml_backend_dev_count();
        [DllImport(Devices, CallingConvention = C)] static extern IntPtr ggml_backend_dev_get(UIntPtr number);
        [DllImport(Base, CallingConvention = C)] static extern int ggml_backend_dev_type(IntPtr device);

        static IntPtr context, maker;
        static readonly Dictionary<string, IntPtr> clips = new Dictionary<string, IntPtr>();

        // Reads a line for each sentence and writes its sound, until the copy that asks has ended.
        public static void Run()
        {
            NoErrorWindows();
            Stream output = Console.OpenStandardOutput();
            bool ready = false;
            try { ready = Open(); }
            catch (Exception ex) { Console.Error.WriteLine(ex); }   // the other copy is told by the 0
            Answer(output, ready ? 1 : 0);
            if (!ready) return;
            using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
                for (string line; (line = input.ReadLine()) != null;)
                {
                    byte[] sound = new byte[0];
                    try
                    {
                        string[] asked = line.TrimStart('\uFEFF').Split(new[] { '\t' }, 3);
                        float[] made = Make(asked[0], asked[2], true);
                        sound = Wave.Of(Wave.Faster(made, rate, double.Parse(asked[1], System.Globalization.CultureInfo.InvariantCulture)), rate);
                    }
                    catch (Exception ex) { Console.Error.WriteLine(ex); }
                    Answer(output, sound.Length);
                    Answer(output, sound);
                }
        }

        static bool Open()
        {
            Load(NorwegianVoice.Large.Libraries("runtime"));
            Load(NorwegianVoice.Large.Libraries("").Where(f => !Path.GetFileName(f).StartsWith("ggml-") || f.EndsWith(Base)));
            llama_log_set(Nothing, IntPtr.Zero);
            mtmd_helper_log_set(Nothing, IntPtr.Zero);
            Environment.CurrentDirectory = NorwegianVoice.Large.Folder;   // so that the names below have no letters it cannot read
            ggml_backend_load_all_from_path(Utf8("."));
            if (!Enumerable.Range(0, (int)ggml_backend_dev_count().ToUInt32()).Any(i => ggml_backend_dev_type(ggml_backend_dev_get(new UIntPtr((uint)i))) == 1)) return false;

            // The places are those of the structures in llama.h, mtmd.h and mtmd-helper.h of build b13799. Some that are known tell if they are right.
            IntPtr s = Marshal.AllocHGlobal(1024);
            llama_model_default_params(s);
            Marshal.WriteInt32(s, 16, 99);         // n_gpu_layers
            IntPtr model = llama_model_load_from_file(Utf8("words.gguf"), s);
            if (model == IntPtr.Zero) return false;
            llama_context_default_params(s);
            if (Marshal.ReadInt32(s, 0) != 512 || Marshal.ReadInt32(s, 4) != 2048) throw new InvalidDataException("Not the version of llama.cpp that this is made for.");
            Marshal.WriteInt32(s, 0, 2048);        // n_ctx: 40 seconds of speech, twice
            Marshal.WriteInt32(s, 4, 512);         // n_batch
            Marshal.WriteInt32(s, 8, 512);         // n_ubatch
            Marshal.WriteInt32(s, 12, 2);          // n_seq_max: with and without the words
            Marshal.WriteByte(s, 168, 1);          // embeddings
            Marshal.WriteByte(s, 173, 1);          // kv_unified: a third quicker
            context = llama_init_from_model(model, s);
            if (context == IntPtr.Zero) return false;
            mtmd_context_params_default(s);
            Marshal.WriteByte(s, 0, 1);            // use_gpu
            IntPtr sound = mtmd_init_from_file(Utf8("sound.gguf"), model, s);
            if (sound == IntPtr.Zero || mtmd_get_audio_sample_rate(sound) != Rate) return false;
            maker = mtmd_helper_gen_audio_init(context, sound);
            if (maker == IntPtr.Zero) return false;
            // The card has to get ready, which takes much longer the very first time. If it is slow after that too, a small voice is better.
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 2; i++)
            {
                Make(NorwegianVoice.All[0].Clip, "Hei, dette er en liten pr\u00F8ve.", i > 0);
                if (clock.ElapsedMilliseconds < 9000) break;
            }
            return true;
        }

        static IntPtr Clip(string name)
        {
            IntPtr clip;
            if (clips.TryGetValue(name, out clip)) return clip;
            using (Stream from = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var r = new BinaryReader(from))
            {
                r.ReadBytes(44);
                var samples = new float[(from.Length - 44) / 2];
                for (int i = 0; i < samples.Length; i++) samples[i] = r.ReadInt16() / 32768f;
                return clips[name] = mtmd_bitmap_init_from_audio(new UIntPtr((uint)samples.Length), samples);
            }
        }

        static int rate;

        static float[] Make(string clip, string text, bool inTime)
        {
            // It learned small letters only, with the ring of an \u00E5 as a letter of its own.
            byte[] words = Encoding.UTF8.GetBytes(text.ToLowerInvariant().Normalize(NormalizationForm.FormKD));
            int most = Math.Min(1000, (int)(Second * (text.Length / 7.0 + 3)));   // it may not find the end
            float[] made = null;
            var clock = new Stopwatch();
            for (uint seed = 7; ; seed++)
            {
                bool ended;
                clock.Restart();
                made = Speak(Clip(clip), words, seed, most, out ended);
                bool noise = Wave.Steady(made, rate) > 1;   // now and then it makes seconds of loud noise before the words
                if (ended && !noise) break;
                if (seed == 9) { if (noise) throw new Exception("Only noise was made."); break; }
            }
            made = Wave.Trimmed(made, rate);
            // Faster than it is spoken, or nearly: the next sentence is made while this one is heard.
            if (inTime && clock.Elapsed.TotalSeconds > 3 + 1.5 * made.Length / rate) throw new TimeoutException("Too slow: " + clock.Elapsed.TotalSeconds + " s.");
            return made;
        }

        static float[] Speak(IntPtr clip, byte[] words, uint seed, int most, out bool ended)
        {
            ended = false;
            IntPtr asked = Marshal.AllocHGlobal(256), text = Marshal.AllocHGlobal(words.Length + 1), language = Utf8("no");
            IntPtr chain = llama_sampler_chain_init(1);
            try
            {
                Marshal.Copy(words, 0, text, words.Length);
                Marshal.WriteByte(text, words.Length, 0);
                foreach (IntPtr one in new[] { llama_sampler_init_top_k(40), llama_sampler_init_top_p(0.95f, new UIntPtr(1)), llama_sampler_init_min_p(0.05f, new UIntPtr(1)),
                    llama_sampler_init_temp(Heat), llama_sampler_init_dist(seed) }) llama_sampler_chain_add(chain, one);
                mtmd_helper_gen_audio_inp_default(asked);
                if (Marshal.ReadInt32(asked, 68) != -1 || Marshal.ReadInt32(asked, 72) != 0x3F800000) throw new InvalidDataException("Not the version of llama.cpp that this is made for.");
                Marshal.WriteIntPtr(asked, 8, text);                          // prompt
                Marshal.WriteIntPtr(asked, 16, new IntPtr(words.Length));     // prompt_len
                Marshal.WriteIntPtr(asked, 32, clip);                         // speaker_ref
                Marshal.WriteIntPtr(asked, 48, language);                     // lang
                Marshal.WriteInt32(asked, 68, (int)seed);                     // seed
                Marshal.WriteInt32(asked, 88, 0);                             // out_type: floating point numbers
                if (mtmd_helper_gen_audio_set_input(maker, asked) != 0) throw new Exception("The words were not taken.");
                for (int left = 1; left != 0;) if ((left = mtmd_helper_gen_audio_step_prompt(maker, 512)) < 0) throw new Exception("The words were not read.");
                IntPtr state = llama_get_embeddings_ith(context, -1);
                for (int i = 0; i < most; i++)
                {
                    IntPtr next;
                    byte stop;
                    if (mtmd_helper_gen_audio_step_gen(maker, llama_sampler_sample(chain, context, -1), state, out next, out stop) != 0) throw new Exception("It stopped.");
                    if (stop != 0 || next == IntPtr.Zero) { ended = true; break; }
                    state = next;
                }
                IntPtr data;
                UIntPtr length;
                long count;
                if (mtmd_helper_gen_audio_get_output(maker, out rate, out data, out length, out count) != 0 || count == 0) throw new Exception("No sound was made.");
                var samples = new float[count];
                Marshal.Copy(data, samples, 0, samples.Length);
                return samples;
            }
            finally
            {
                llama_sampler_free(chain);
                foreach (IntPtr p in new[] { asked, text, language }) Marshal.FreeHGlobal(p);
            }
        }

        static readonly float Heat = 0.5f;         // how much it varies: more gives more mistakes
    }

    static class Wave
    {
        // How loud each twentieth of a second is.
        static double[] Loud(float[] samples, int rate)
        {
            int piece = rate / 20;
            return Enumerable.Range(0, samples.Length / piece).Select(n =>
            {
                double sum = 0;
                for (int i = n * piece; i < (n + 1) * piece; i++) sum += samples[i] * samples[i];
                return Math.Sqrt(sum / piece);
            }).ToArray();
        }

        // The longest stretch, in seconds, that is about equally loud. Speech has never more than 0.6, because of its syllables.
        public static double Steady(float[] samples, int rate)
        {
            double[] loud = Loud(samples, rate);
            int longest = 0, now = 0;
            for (int i = 0; i < loud.Length; i++)
            {
                double around = 0;
                for (int j = Math.Max(0, i - 5); j <= Math.Min(loud.Length - 1, i + 5); j++) around = Math.Max(around, loud[j]);
                now = loud[i] > 0.02 && loud[i] > 0.6 * around ? now + 1 : 0;
                longest = Math.Max(longest, now);
            }
            return longest / 20.0;
        }

        // Without the silence before and after, but for a little.
        public static float[] Trimmed(float[] samples, int rate)
        {
            double[] loud = Loud(samples, rate);
            int first = Array.FindIndex(loud, l => l > 0.004), last = Array.FindLastIndex(loud, l => l > 0.004);
            if (first < 0) return samples;
            int from = Math.Max(0, first - 2) * (rate / 20), to = Math.Min(samples.Length, (last + 4) * (rate / 20));
            return samples.Skip(from).Take(to - from).ToArray();
        }

        // A WAV file with 16 bits.
        public static byte[] Of(float[] samples, int rate)
        {
            using (var memory = new MemoryStream())
            using (var w = new BinaryWriter(memory))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + samples.Length * 2);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
                w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(samples.Length * 2);
                foreach (float f in samples) w.Write((short)(Math.Max(-1f, Math.Min(1f, f)) * 32767));
                w.Flush();
                return memory.ToArray();
            }
        }

        // The same voice, quicker or slower: takes pieces of 30 ms closer together or further apart, each where it fits best on the one before.
        public static float[] Faster(float[] from, int rate, double speed)
        {
            if (Math.Abs(speed - 1) < 0.02 || from.Length < rate / 5) return from;
            int half = rate * 15 / 1000, around = rate * 8 / 1000;
            var to = new float[(int)(from.Length / speed) + half * 2];
            int was = 0, end = 0;
            for (int n = 0; ; n++)
            {
                int at = (int)(n * half * speed), best = at;
                if (at + around + half * 2 >= from.Length) break;
                if (n > 0)
                {
                    double most = double.MinValue;
                    for (int i = Math.Max(0, at - around); i <= at + around; i += 2)
                    {
                        double same = 0;
                        for (int k = 0; k < half; k += 3) same += from[i + k] * from[was + half + k];
                        if (same > most) { most = same; best = i; }
                    }
                }
                for (int k = 0; k < half * 2; k++) to[n * half + k] += from[best + k] * (float)(0.5 - 0.5 * Math.Cos(Math.PI * (k + 0.5) / half));
                was = best;
                end = n * half + half * 2;
            }
            return to.Take(end).ToArray();
        }
    }
}
