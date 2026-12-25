// What Spotify is playing, asked of Windows' own media controls (Windows 10 1809 or later). No
// account, key or network is needed, and only Spotify's own session is read or told anything.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace NeatWindows
{
    class SpotifyData
    {
        public bool There;                       // Spotify is open and has a track
        public string Title = "", Artist = "";
        public bool Playing, CanSeek;
        public double Position, Length;          // seconds; Length is 0 if Spotify does not say
        public DateTime Updated;                 // universal time at which Position was true
        public BitmapSource Cover;

        // Spotify only reports the position now and then, so the time since is added.
        public double PositionNow
        {
            get
            {
                double p = Position;
                if (Playing && Updated.Year > 2000) p += (DateTime.UtcNow - Updated).TotalSeconds;
                return Math.Max(0, Math.Min(Length, p));
            }
        }
    }

    enum SpotifyCommand { Previous, PlayPause, Next, Seek }

    // Get and Send are called, and answered, on the window thread; the work is done away from it.
    static class Spotify
    {
        static List<Action<SpotifyData>> waiting;

        // Only used by the one thread that holds gate.
        static readonly object gate = new object();
        static GlobalSystemMediaTransportControlsSessionManager manager;
        static string track;
        static BitmapSource cover;
        static int again;                        // reads of the cover left for this track

        public static void Get(Action<SpotifyData> done)
        {
            if (waiting != null)
            {
                waiting.Add(done);
                return;
            }
            var list = waiting = new List<Action<SpotifyData>> { done };
            var ui = Application.Current.Dispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                var data = new SpotifyData();
                lock (gate)
                    try { data = Read(); }
                    catch (Exception) { manager = null; }   // Spotify closed just now; asked again next time
                ui.BeginInvoke(new Action(() =>
                {
                    waiting = null;
                    foreach (Action<SpotifyData> a in list) a(data);
                }));
            });
        }

        // at is the wanted position in seconds, for Seek.
        public static void Send(SpotifyCommand command, double at, Action done)
        {
            var ui = Application.Current.Dispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (gate)
                    try
                    {
                        var s = Session();
                        if (s != null)
                        {
                            if (command == SpotifyCommand.Previous) Wait(s.TrySkipPreviousAsync());
                            else if (command == SpotifyCommand.Next) Wait(s.TrySkipNextAsync());
                            else if (command == SpotifyCommand.PlayPause) Wait(s.TryTogglePlayPauseAsync());
                            else Wait(s.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(at).Ticks));
                        }
                    }
                    catch (Exception) { manager = null; }
                Thread.Sleep(250);   // Spotify needs a moment before it reports the change
                ui.BeginInvoke(done);
            });
        }

        static T Wait<T>(IAsyncOperation<T> call)
        {
            for (int i = 0; call.Status == AsyncStatus.Started; i++)
            {
                if (i == 500) { call.Cancel(); throw new TimeoutException(); }
                Thread.Sleep(10);
            }
            return call.GetResults();
        }

        // Spotify's session, not the current one, which may be a browser's video.
        static GlobalSystemMediaTransportControlsSession Session()
        {
            if (manager == null) manager = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            foreach (var s in manager.GetSessions())
                if (s.SourceAppUserModelId.IndexOf("spotify", StringComparison.OrdinalIgnoreCase) >= 0) return s;
            return null;
        }

        static SpotifyData Read()
        {
            var data = new SpotifyData();
            var session = Session();
            if (session == null) return data;
            var what = Wait(session.TryGetMediaPropertiesAsync());
            if (what == null || string.IsNullOrEmpty(what.Title)) return data;
            data.There = true;
            data.Title = what.Title;
            data.Artist = what.Artist ?? "";
            var playback = session.GetPlaybackInfo();
            data.Playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            data.CanSeek = playback.Controls.IsPlaybackPositionEnabled;
            var time = session.GetTimelineProperties();
            data.Length = Math.Max(0, (time.EndTime - time.StartTime).TotalSeconds);
            data.Position = (time.Position - time.StartTime).TotalSeconds;
            data.Updated = time.LastUpdatedTime.UtcDateTime;

            string now = data.Title + "\n" + data.Artist + "\n" + what.AlbumTitle;
            if (now != track)
            {
                track = now;
                cover = null;
                again = 4;
            }
            // The picture can arrive after the name, so it is read a few times after a change.
            if (again > 0)
            {
                again--;
                try { cover = Picture(what.Thumbnail) ?? cover; }
                catch (Exception) { }   // no picture is no reason to show nothing
            }
            data.Cover = cover;
            return data;
        }

        static BitmapSource Picture(IRandomAccessStreamReference from)
        {
            if (from == null) return null;
            byte[] bytes;
            using (var stream = Wait(from.OpenReadAsync()))
            using (var reader = new DataReader(stream.GetInputStreamAt(0)))
            {
                uint got = Wait(reader.LoadAsync((uint)Math.Min(stream.Size, 4000000)));
                if (got == 0) return null;
                bytes = new byte[got];
                reader.ReadBytes(bytes);
            }
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.StreamSource = new System.IO.MemoryStream(bytes);
            picture.EndInit();
            picture.Freeze();
            return Trimmed(picture);
        }

        // Spotify sets the cover inside a see-through border with its logo below. Only that shape is
        // cut, so that any other picture stays whole.
        static BitmapSource Trimmed(BitmapSource picture)
        {
            if (picture.PixelWidth != 300 || picture.PixelHeight != 300) return picture;
            var dots = new FormatConvertedBitmap(picture, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var dot = new byte[4];
            foreach (int x in new[] { 8, 291 })
            {
                dots.CopyPixels(new Int32Rect(x, 8, 1, 1), dot, 4, 0);
                if (dot[3] != 0) return picture;
            }
            var cut = new CroppedBitmap(picture, new Int32Rect(33, 0, 234, 234));
            cut.Freeze();
            return cut;
        }
    }
}
