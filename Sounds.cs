// The sounds of the notification dots, made here so that no files are needed. The user picks one tune
// and a volume for each kind of dot. One kind is not heard again until its pause is over.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;

namespace NeatWindows
{
    // In the order of importance: of those that come at once, only the first is heard.
    enum Chime { Call, Input, Message, Done, Other }

    static class Sounds
    {
        const int Rate = 44100;
        const double Loudest = 0.6;   // of full scale, at 100 %
        public const int DefaultVolume = 40;

        class Tune
        {
            public string Name;
            public bool Struck;       // rings out like a bell, else holds and fades
            public double[] Notes;    // pairs of pitch (in Hz, 0 for silence) and length (in seconds)
        }

        static Tune T(string name, bool struck, params double[] notes) { return new Tune { Name = name, Struck = struck, Notes = notes }; }

        static readonly Tune[] Tunes =
        {
            T("Ringing", false, 659, .14, 880, .14, 659, .14, 880, .14, 0, .12, 659, .14, 880, .14, 659, .14, 880, .25),
            T("Knock", false, 440, .11, 0, .07, 440, .11, 0, .07, 622, .30),
            T("Blip", false, 988, .07, 1319, .18),
            T("Chord", false, 523, .11, 659, .11, 784, .11, 1047, .35),
            T("Low note", false, 330, .28),
            T("Bell", true, 880, .9),
            T("Doorbell", true, 784, .35, 622, .7),
            T("Marimba", true, 523, .13, 784, .13, 659, .13, 1047, .45),
            T("Sparkle", true, 1319, .08, 1568, .08, 2093, .08, 2637, .4),
            T("Drop", false, 1175, .06, 880, .06, 587, .06, 392, .18),
            T("Beeps", false, 1000, .09, 0, .08, 1000, .09, 0, .08, 1000, .09),
            T("Old phone", false, 1400, .05, 1100, .05, 1400, .05, 1100, .05, 1400, .05, 1100, .05, 1400, .05, 1100, .05, 0, .2,
                                  1400, .05, 1100, .05, 1400, .05, 1100, .05, 1400, .05, 1100, .05, 1400, .05, 1100, .05),
            T("Fanfare", false, 523, .12, 523, .08, 0, .03, 523, .08, 784, .4),
            T("Soft pop", true, 494, .16)
        };

        public static string[] Names { get { return Tunes.Select(t => t.Name).ToArray(); } }

        // What each kind has until the user chooses.
        public static string Default(Chime kind) { return Tunes[(int)kind].Name; }

        static readonly Dictionary<Chime, SoundPlayer> players = new Dictionary<Chime, SoundPlayer>();
        static readonly Dictionary<Chime, string> made = new Dictionary<Chime, string>();   // what each player holds
        static readonly Dictionary<Chime, DateTime> last = new Dictionary<Chime, DateTime>();

        // Silent if this kind was heard less than pause ago.
        public static void Ring(Chime kind, string tune, int volume, TimeSpan pause)
        {
            DateTime before, now = DateTime.UtcNow;
            if (volume <= 0 || last.TryGetValue(kind, out before) && now - before < pause) return;
            last[kind] = now;
            Play(kind, tune, volume);
        }

        public static void Play(Chime kind, string name, int volume)
        {
            if (volume <= 0) return;
            Tune tune = Tunes.FirstOrDefault(t => t.Name == name) ?? Tunes[(int)kind];
            string wanted = tune.Name + "|" + volume;
            try
            {
                string has;
                if (!made.TryGetValue(kind, out has) || has != wanted)
                {
                    var player = new SoundPlayer(new MemoryStream(Wave(tune, Math.Min(volume, 100) / 100.0 * Loudest)));
                    player.Load();
                    players[kind] = player;
                    made[kind] = wanted;
                }
                players[kind].Play();   // returns at once
            }
            catch (InvalidOperationException) { }
            catch (TimeoutException) { }
        }

        // A mono 16 bit WAV file of the tune.
        static byte[] Wave(Tune tune, double loudness)
        {
            var samples = new List<short>();
            for (int i = 0; i < tune.Notes.Length; i += 2)
            {
                double pitch = tune.Notes[i];
                int count = (int)(tune.Notes[i + 1] * Rate);
                for (int s = 0; s < count; s++)
                {
                    double turn = 2 * Math.PI * pitch * s / Rate, start = s / (Rate * .008), end = (count - s) / (Rate * .01);
                    // Fades in and out, or each note would click.
                    double value = tune.Struck
                        ? (Math.Sin(turn) + .35 * Math.Sin(2 * turn) + .15 * Math.Sin(3 * turn)) / 1.5 * Math.Exp(-4.0 * s / count)
                        : Math.Sin(turn);
                    double edge = Math.Min(1, Math.Min(start, tune.Struck ? end : (count - s) / (count * .5)));
                    samples.Add((short)(value * edge * loudness * short.MaxValue));
                }
            }
            var all = new MemoryStream();
            var w = new BinaryWriter(all);
            w.Write("RIFF".ToCharArray());
            w.Write(36 + samples.Count * 2);
            w.Write("WAVEfmt ".ToCharArray());
            w.Write(16);
            w.Write((short)1);        // plain samples
            w.Write((short)1);        // one channel
            w.Write(Rate);
            w.Write(Rate * 2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write("data".ToCharArray());
            w.Write(samples.Count * 2);
            foreach (short s in samples) w.Write(s);
            return all.ToArray();
        }
    }
}
