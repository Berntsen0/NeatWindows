// The Norwegian voices of the AI assistant, which the natural ones of Voices.cs do not have. Two small ones made by Piper on
// any PC, and eight made by Chatterbox on a graphics card: see SpeakerEngine.cs. Both are only downloaded when the user asks
// for it. And numbers in Norwegian words, which the voices read better than digits.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace NeatWindows
{
    class NorwegianVoice
    {
        public string Id, Name;
        public string Model, Extra;    // of a small one: its file, and how it speaks
        public string Clip;            // of a large one: the sound in this program that it speaks like

        // The large ones are no real people. VoxCPM2 made the clips in voices\ from a description, and its licence allows this.
        public static readonly NorwegianVoice[] All =
        {
            new NorwegianVoice { Id = "norwegian:F1", Name = "Woman, warm and calm", Clip = "norwegian-F1.wav" },
            new NorwegianVoice { Id = "norwegian:F2", Name = "Woman, bright and cheerful", Clip = "norwegian-F2.wav" },
            new NorwegianVoice { Id = "norwegian:F3", Name = "Woman, composed like a newsreader", Clip = "norwegian-F3.wav" },
            new NorwegianVoice { Id = "norwegian:F4", Name = "Woman, older and kind", Clip = "norwegian-F4.wav" },
            new NorwegianVoice { Id = "norwegian:M1", Name = "Man, young and relaxed", Clip = "norwegian-M1.wav" },
            new NorwegianVoice { Id = "norwegian:M2", Name = "Man, deep and calm", Clip = "norwegian-M2.wav" },
            new NorwegianVoice { Id = "norwegian:M3", Name = "Man, clear like an announcer", Clip = "norwegian-M3.wav" },
            new NorwegianVoice { Id = "norwegian:M4", Name = "Man, older storyteller", Clip = "norwegian-M4.wav" },
            new NorwegianVoice { Id = "norwegian:small1", Name = "Man, clear (small)", Model = "clear.onnx", Extra = " --noise_scale 0.5 --noise_w 0.333" },
            new NorwegianVoice { Id = "norwegian:small2", Name = "Man, deep (small)", Model = "deep.onnx", Extra = "" }
        };

        public static NorwegianVoice Of(string id) { return All.FirstOrDefault(v => v.Id == id); }

        public Pack Pack { get { return Clip == null ? Small : Large; } }

        const string Piper = "https://github.com/rhasspy/piper", Models = "https://huggingface.co/";
        public const string AboutSmall = Piper, AboutLarge = "https://huggingface.co/ResembleAI/chatterbox";

        // Of the engine only what Norwegian needs.
        public static readonly Pack Small = new Pack("norwegian-small",
            SpeechPack.Runtime(""),
            new PackPart { Name = "engine.zip", Size = 22477236, Sum = "f3c58906402b24f3a96d92145f58acba6d86c9b5db896d207f78dc80811efcea",
                Address = Piper + "/releases/download/2023.11.14-2/piper_windows_amd64.zip",
                Holds = new[]
                {
                    Taken("piper.exe", 509952, "96f3da3811151580073e40bb4dd20eb0fb8115f5f5f76e2fb54282b3edfa5c1f"),
                    Taken("espeak-ng.dll", 380928, "9588480f8197df62fd8461a8431f8eaec6e8e7749c5ffcbe7fee656fe40a2189"),
                    Taken("onnxruntime.dll", 9271704, "a630f67f4a82b6689e4178bf81d362d945522dd907b2a92cb43cebf72c83a06f"),
                    Taken("onnxruntime_providers_shared.dll", 22424, "71705b9bd76baced583eb37fe5ec2101946b4de50f1e9bdb156109f7e8082980"),
                    Taken("piper_phonemize.dll", 407040, "4b5f344b2f31204a8a94a0bf485f93e4971671e81188a0d67f326e113bfb0b2e"),
                    Taken("espeak-ng-data\\intonations", 2040, "3f8af65fd3eda9759a10f021d61361c120871f463515229c925995c7f90918cc"),
                    // For signs such as \u20AC and @, which it takes from English. Without this it crashes on them.
                    Taken("espeak-ng-data\\en_dict", 166944, "71bd330ba8a2e3e8076e631508208ef49449d6147c17b7bd2b4b1e1468292e35"),
                    Taken("espeak-ng-data\\no_dict", 4178, "43b828f8c1709e7abb23a0cc6416fb32e4814e3f1ff1db4baf2935bf7c77c9ff"),
                    Taken("espeak-ng-data\\phondata", 550424, "4e0288957874029a8c3c9f41a8f517ad4bf18127046decbdd4b9d1d6807ce3a3"),
                    Taken("espeak-ng-data\\phonindex", 39074, "3ca7b8fa3b42624e4b0f152707e7a39245fce569aa99ea47c055d9e622fcf0c4"),
                    Taken("espeak-ng-data\\phontab", 55796, "886f3fa402cb0ba73d483aa8ad000af47a6b7cc06293c75a97913fba68a530f6"),
                    Taken("espeak-ng-data\\lang\\gmq\\nb", 87, "d47966621312fb95570539f446982f6deb98fd46d9b71fec4a0005a6bace8f46")
                } },
            // Trained on recordings of the National Library. The settings beside it name some sounds in a way that this Piper cannot read, and these are the same ones.
            new PackPart { Name = "clear.onnx", Size = 63221984, Sum = "f5f33d4e2a67cbef7cc5bab6d4b773a815e6a5cb02438509ea9b7493696f539f",
                Address = Models + "rhasspy/piper-voices/resolve/b35e8d70c72a6e090b48d2886a80bce91d8a9593/no/no_NO/talesyntese/medium/no_NO-talesyntese-medium.onnx" },
            new PackPart { Name = "clear.onnx.json", Size = 4880, Sum = "b0eb0491fc8bf9843d2beac8acf8773b6cf59274316406b36ff579ae8a1909d5",
                Address = Models + "csukuangfj/vits-piper-no_NO-talesyntese-medium/resolve/c9003dc23feabf3579bf390238955ac2e88c179e/no_NO-talesyntese-medium.onnx.json" },
            new PackPart { Name = "deep.onnx", Size = 63516050, Sum = "84efefd38150d87b1d81185a50874d0279d19dd8d1260b7db40091e9b11c5c1f",
                Address = Models + "rasmusjs/nb_NO-vox-medium/resolve/a36ead8f7c914289997e5681a6bbf1386887efab/nb_NO-vox-medium.onnx" },
            new PackPart { Name = "deep.onnx.json", Size = 4742, Sum = "1b6ca6624bf09b80733f6115c1f15e87154231fbc76d3d18de71ce0f523a49ca",
                Address = Models + "rasmusjs/nb_NO-vox-medium/resolve/a36ead8f7c914289997e5681a6bbf1386887efab/nb_NO-vox-medium.onnx.json" })
            { Scratch = new[] { SmallVoices.Said } };

        static PackPart Taken(string name, int size, string sum) { return new PackPart { Name = name, Size = size, Sum = sum, From = "piper/" + name.Replace('\\', '/') }; }

        const string Sounds = Models + "ggml-org/chatterbox-GGUF/resolve/a5c19d4a1377a265a3488d13d9ef53314cc06e81/";

        public static readonly Pack Large = new Pack("norwegian-large",
            SpeechPack.Runtime("runtime\\"),
            new PackPart { Name = "engine.zip", Size = 31226193, Sum = "beb10e8a3fc3319606796edf76b3d0798a97619b5e78a48014bd33037d1eec5b",
                Address = "https://github.com/ggml-org/llama.cpp/releases/download/b13799/llama-b13799-bin-win-vulkan-x64.zip",
                Holds = new[]   // in the order in which they need each other
                {
                    Library("libomp.dll", 856064, "1e4222f195d84e7355109d778e751dfe3c085e42c947f7fe3d7853181329dd40"),
                    Library("ggml-base.dll", 892416, "2c7993c5948b1dfa9a0be156871f3d9c0c5dc6b330401102c247ff7fba1a6224"),
                    Library("ggml.dll", 78848, "59f2c5d19db20ab3200e17a3583cf79ab6f0dc87bdedf9934f4a8e810941c8b4"),
                    Library("llama.dll", 4756992, "8fab7b4d1267c5c8a5ea0528f65d830de9dcc8c66c8faec2a3a16925cff6b65a"),
                    Library("mtmd.dll", 3520512, "f0b258cf8ddf53c45cd6211e3de28572f9b5fbd733caebd20827eb5e76e4d6fc"),
                    Library("ggml-cpu-x64.dll", 1003008, "97d8d90361efe1b2416b467e6944af2c12fe3f264ae2d54f29fc2811ca389223"),
                    Library("ggml-vulkan.dll", 8555008, "ea254c2cf1a08ed0cef80009ed7d6e1e0752b24ce3679a8602b2becb7ca91cc8")
                } },
            new PackPart { Name = "words.gguf", Size = 558520640, Sum = "8fb23a4008577f4fab96083b04da83789934624b0675aafeb7ed72c2bfa5f8d5", Address = Sounds + "chatterbox-Q8_0.gguf" },
            new PackPart { Name = "sound.gguf", Size = 595185120, Sum = "e2bc7506753d8f4ad6f66afe8fb27fdea4256c9a88a37386303e97e0c4a9f492", Address = Sounds + "mmproj-chatterbox-F16.gguf" });

        static PackPart Library(string name, int size, string sum) { return new PackPart { Name = name, Size = size, Sum = sum, From = name }; }
    }

    // Runs Piper itself, which is a program: it is given a line and writes the sound of it to a file.
    class SmallVoices : SecondCopy
    {
        public const string Said = "said.wav";

        NorwegianVoice voice = NorwegianVoice.All.First(v => v.Clip == null);
        double speed = 1;

        protected override string Arguments
        {
            get
            {
                return "-q --model " + voice.Model + voice.Extra + " --length_scale " + (1 / speed).ToString("0.###", CultureInfo.InvariantCulture)
                    + " --espeak_data espeak-ng-data --json-input";
            }
        }

        protected override int Longest { get { return 40000; } }
        protected override bool Ready(int first) { return true; }

        // Names without a folder, because it cannot read every letter that a user's name can have.
        protected override ProcessStartInfo Program()
        {
            string[] files = NorwegianVoice.Small.Libraries("");
            return new ProcessStartInfo(files.First(f => f.EndsWith("piper.exe")), Arguments) { WorkingDirectory = NorwegianVoice.Small.Folder };
        }

        // It says nothing when it has started. What .NET may send before the first line (see Greet) is a sign that JSON may start with.
        protected override void Hello() { Line("."); }

        void Line(string text)
        {
            Write(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new { text = text, output_file = Said }) + "\n"));
            while (Read(1)[0] != '\n') { }   // the name of the file
        }

        void Choose(NorwegianVoice who, double howFast)
        {
            if (who == voice && Math.Abs(howFast - speed) < 0.001) return;
            Close();
            voice = who;
            speed = howFast;
        }

        // So that the first sentence comes sooner. Returns at once.
        public void Prepare(NorwegianVoice who, double howFast)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { lock (gate) { Choose(who, howFast); Warm(); } } catch (Exception) { } });
        }

        // A WAV file in memory. Waits for it, so not for the window thread.
        public byte[] Say(NorwegianVoice who, double howFast, string text)
        {
            lock (gate)
            {
                Choose(who, howFast);
                Start();
                Line(text);
                string file = Path.Combine(NorwegianVoice.Small.Folder, Said);
                byte[] sound = null;
                for (int i = 0; sound == null; i++)   // it tells the name just before it closes the file
                    try { sound = File.ReadAllBytes(file); }
                    catch (IOException) { if (i == 100) throw; System.Threading.Thread.Sleep(10); }
                try { File.Delete(file); } catch (IOException) { }   // the next one replaces it
                Busy();
                if (sound.Length < 1000) throw new Exception("No sound was made.");
                return sound;
            }
        }
    }

    static class Norwegian
    {
        public static bool Is(string language) { return new[] { "nb", "no", "nn" }.Contains(language.Split('-')[0].ToLowerInvariant()); }

        static readonly string[] Small = ("null en to tre fire fem seks sju \u00E5tte ni ti elleve tolv tretten fjorten femten seksten sytten atten nitten").Split(' ');
        static readonly string[] Tens = ("- ti tjue tretti f\u00F8rti femti seksti sytti \u00E5tti nitti").Split(' ');
        static readonly string[] Places = ("- f\u00F8rste andre tredje fjerde femte sjette sjuende \u00E5ttende niende tiende ellevte tolvte trettende fjortende femtende sekstende syttende attende nittende tjuende").Split(' ');
        const string Months = "januar|februar|mars|april|mai|juni|juli|august|september|oktober|november|desember";

        static readonly Dictionary<string, string> Units = new Dictionary<string, string>
        {
            { "%", "prosent" }, { "TB", "terabyte" }, { "GB", "gigabyte" }, { "MB", "megabyte" }, { "kB", "kilobyte" }, { "KB", "kilobyte" }, { "GHz", "gigahertz" }, { "Hz", "hertz" },
            { "\u00B0C", "grader" }, { "\u00B0", "grader" }, { "kr", "kroner" }, { "km/t", "kilometer i timen" }, { "km", "kilometer" }, { "cm", "centimeter" }, { "mm", "millimeter" }, { "kg", "kilo" }
        };

        // The text with its numbers and what belongs to them written out.
        public static string Words(string text)
        {
            text = Regex.Replace(text, @"[\u00A0\u202F\u2009]", " ");
            text = Regex.Replace(text, @"\bkl\.? ?(?=\d)", "klokka ", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"(?<![\d.,:])([01]?\d|2[0-3]):([0-5]\d)(?![\d:]|[.,]\d)", Time);
            text = Regex.Replace(text, @"(?<=\bklokk(?:a|en)(?: er)? )([01]?\d|2[0-3])\.([0-5]\d)(?!\d|[.,]\d)", Time, RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"\b(\d{1,2})\. ?(?=(?:" + Months + @")\b)", m => Place(int.Parse(m.Groups[1].Value)) + " ", RegexOptions.IgnoreCase);
            // 12 345 and 12.345 are one number, 192.168.1.1 is not.
            text = Regex.Replace(text, @"(?<![\d.,])\d{1,3}(?:([ .])\d{3})(?:\1\d{3})*(?![\d]|[.]\d)", m => Regex.Replace(m.Value, "[ .]", ""));
            text = Regex.Replace(text, @"(?<=\d) ?(%|TB|GB|MB|kB|KB|GHz|Hz|\u00B0C|\u00B0|kr\b\.?(?!\w)|km/t|km|cm|mm|kg)(?!\w)", m => " " + Units[m.Groups[1].Value.TrimEnd('.')]);
            text = Regex.Replace(text, @"(?<=^|\s)[-\u2212](?=\d)", "minus ");
            text = Regex.Replace(text, @"(?<=\d) ?[-\u2013] ?(?=\d)", " til ");
            text = Regex.Replace(text, @"(?<=\d)\.(?=\d)", " punkt ");   // of a version
            return Regex.Replace(text, @"\d+(?:,\d+)?", m => Number(m.Value)).Replace(" & ", " og ");
        }

        static string Time(Match m)
        {
            int minutes = int.Parse(m.Groups[2].Value);
            return Whole(int.Parse(m.Groups[1].Value)) + (minutes == 0 ? "" : minutes < 10 ? " null " + Whole(minutes) : " " + Whole(minutes));
        }

        static string Place(int n) { return n < Places.Length ? Places[n] : n < 30 ? "tjue" + Places[n - 20] : n == 30 ? "trettiende" : n == 31 ? "trettif\u00F8rste" : Whole(n); }

        static string Number(string digits)
        {
            string[] parts = digits.Split(',');
            if (parts.Length == 2)
                return Number(parts[0]) + " komma " + (parts[1].Length < 3 && parts[1][0] != '0' ? Number(parts[1]) : Single(parts[1]));
            long n;
            // A phone number or a code is read digit by digit.
            if (digits.Length > 1 && digits[0] == '0' || digits.Length > 12 || !long.TryParse(digits, out n)) return Single(digits);
            if (digits.Length == 4 && n >= 1100 && n < 2000) return Whole(n / 100) + (n % 100 == 0 ? " hundre" : n % 100 < 10 ? " null " + Whole(n % 100) : " " + Whole(n % 100));   // a year, most of the time
            return Whole(n);
        }

        static string Single(string digits) { return string.Join(" ", digits.Select(c => Small[c - '0']).ToArray()); }

        static string Whole(long n)
        {
            if (n < 20) return Small[n];
            if (n < 100) return Tens[n / 10] + (n % 10 == 0 ? "" : Small[n % 10]);
            if (n < 1000) return (n < 200 ? "" : Small[n / 100] + " ") + "hundre" + Rest(n % 100);
            if (n < 1000000) return (n < 2000 ? "" : Whole(n / 1000) + " ") + "tusen" + Rest(n % 1000);
            if (n < 1000000000) return Whole(n / 1000000) + (n < 2000000 ? " million" : " millioner") + Rest(n % 1000000);
            return Whole(n / 1000000000) + (n < 2000000000 ? " milliard" : " milliarder") + Rest(n % 1000000000);
        }

        static string Rest(long n) { return n == 0 ? "" : (n < 100 ? " og " : " ") + Whole(n); }
    }
}
