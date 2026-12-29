// Records from the microphone that Windows uses, in small pieces, while someone speaks to the AI assistant. Nothing is kept
// in a file. For the tests it can take a sound file instead, because nobody can speak there.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace NeatWindows
{
    class Microphone : IDisposable
    {
        const int Buffers = 160;       // ten seconds: the speech recognition may still be starting

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct Format { public short Tag, Channels; public int Rate, Bytes; public short Block, Bits, Extra; }

        [StructLayout(LayoutKind.Sequential)]
        struct Header { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }

        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr device, uint which, ref Format format, IntPtr told, IntPtr instance, uint how);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr device);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr device);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr device);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInGetErrorTextW(int error, StringBuilder text, int size);

        static readonly int Size = Marshal.SizeOf(typeof(Header));

        readonly AutoResetEvent told = new AutoResetEvent(false);
        readonly IntPtr[] headers = new IntPtr[Buffers];
        IntPtr device;
        int next;
        readonly short[] pretend;      // the samples of the sound file, or null
        int at;

        public Microphone()
        {
            string file = Environment.GetEnvironmentVariable("NEATWINDOWS_TEST_HEARS");
            if (file != null && File.Exists(file)) { pretend = Samples(File.ReadAllBytes(file)); return; }
            try
            {
                var format = new Format { Tag = 1, Channels = 1, Rate = SpeechEngine.Rate, Bytes = SpeechEngine.Rate * 2, Block = 2, Bits = 16 };
                Try(waveInOpen(out device, uint.MaxValue /* the one of Windows */, ref format, told.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000 /* CALLBACK_EVENT */));
                for (int i = 0; i < Buffers; i++)
                {
                    IntPtr h = headers[i] = Marshal.AllocHGlobal(Size + SpeechEngine.Piece * 2);
                    Marshal.StructureToPtr(new Header { Data = IntPtr.Add(h, Size), Length = SpeechEngine.Piece * 2 }, h, false);
                    Try(waveInPrepareHeader(device, h, Size));
                    Try(waveInAddBuffer(device, h, Size));
                }
                Try(waveInStart(device));
            }
            catch (Exception) { Dispose(); throw; }
        }

        static void Try(int error)
        {
            if (error == 0) return;
            var text = new StringBuilder(256);
            waveInGetErrorTextW(error, text, text.Capacity);
            throw new Exception(text.Length > 0 ? text.ToString() : "Error " + error + ".");
        }

        // The next piece, when it is there. Null if there is nothing new yet; then it can be asked again.
        public short[] Read()
        {
            var piece = new short[SpeechEngine.Piece];
            if (pretend != null)
            {
                Thread.Sleep(15);      // four times as fast as someone speaks
                if (at < pretend.Length) Array.Copy(pretend, at, piece, 0, Math.Min(piece.Length, pretend.Length - at));
                at += piece.Length;
                return piece;
            }
            IntPtr h = headers[next];
            var header = (Header)Marshal.PtrToStructure(h, typeof(Header));
            if ((header.Flags & 1 /* WHDR_DONE */) == 0) { told.WaitOne(50); return null; }
            Marshal.Copy(header.Data, piece, 0, Math.Min(piece.Length, header.Recorded / 2));
            Try(waveInAddBuffer(device, h, Size));
            next = (next + 1) % Buffers;
            return piece;
        }

        // Of a WAV file with one channel, 16 bits and the right rate.
        static short[] Samples(byte[] file)
        {
            int start = 12;
            while (Encoding.ASCII.GetString(file, start, 4) != "data") start += 8 + BitConverter.ToInt32(file, start + 4);
            var samples = new short[Math.Min(BitConverter.ToInt32(file, start + 4), file.Length - start - 8) / 2];
            Buffer.BlockCopy(file, start + 8, samples, 0, samples.Length * 2);
            return samples;
        }

        public void Dispose()
        {
            if (device != IntPtr.Zero)
            {
                waveInReset(device);   // gives all buffers back
                foreach (IntPtr h in headers) if (h != IntPtr.Zero) waveInUnprepareHeader(device, h, Size);
                waveInClose(device);
                device = IntPtr.Zero;
            }
            for (int i = 0; i < Buffers; i++) { Marshal.FreeHGlobal(headers[i]); headers[i] = IntPtr.Zero; }
            told.Close();
        }
    }
}
