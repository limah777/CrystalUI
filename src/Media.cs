using System;
using System.Threading;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace CrystalUI
{
    internal class MediaInfo
    {
        public string Title, Artist;
        public bool Playing;
        public byte[] Art; // album cover, when the player shares one
    }

    // Whatever Windows lists in its media flyout (Spotify, browsers, players).
    // WinRT calls block, so they run on pool threads.
    internal static class Media
    {
        static GlobalSystemMediaTransportControlsSessionManager manager;
        static bool failed;

        static T Wait<T>(IAsyncOperation<T> op)
        {
            using (var done = new ManualResetEvent(false))
            {
                op.Completed = (o, s) => { try { done.Set(); } catch (ObjectDisposedException) { } };
                if (!done.WaitOne(3000)) throw new TimeoutException();
                return op.GetResults();
            }
        }

        static GlobalSystemMediaTransportControlsSession Session()
        {
            if (failed) return null;
            if (manager == null)
            {
                try { manager = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync()); }
                catch (Exception ex) { failed = true; Log.Write("media: " + ex.Message); return null; }
            }
            return manager.GetCurrentSession();
        }

        public static MediaInfo Read()
        {
            try
            {
                var s = Session();
                if (s == null) return null;
                var p = Wait(s.TryGetMediaPropertiesAsync());
                if (p == null || string.IsNullOrEmpty(p.Title)) return null;
                var status = s.GetPlaybackInfo().PlaybackStatus;
                string key = p.Title + "|" + p.Artist;
                if (key != artKey)
                {
                    artKey = key;
                    artBytes = p.Thumbnail != null ? ReadAll(p.Thumbnail) : null;
                }
                return new MediaInfo { Title = p.Title, Artist = p.Artist, Art = artBytes, Playing = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing };
            }
            catch { return null; }
        }

        static string artKey;
        static byte[] artBytes;

        static byte[] ReadAll(IRandomAccessStreamReference r)
        {
            try
            {
                using (var stream = Wait(r.OpenReadAsync()))
                {
                    if (stream.Size == 0 || stream.Size > 8 * 1024 * 1024) return null;
                    using (var reader = new DataReader(stream))
                    {
                        uint n = Wait(reader.LoadAsync((uint)stream.Size));
                        var bytes = new byte[n];
                        reader.ReadBytes(bytes);
                        return bytes;
                    }
                }
            }
            catch { return null; }
        }

        public static void Send(int command, Action after)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var s = Session();
                    if (s != null)
                        Wait(command < 0 ? s.TrySkipPreviousAsync() : command > 0 ? s.TrySkipNextAsync() : s.TryTogglePlayPauseAsync());
                }
                catch (Exception ex) { Log.Write("media command: " + ex.Message); }
                if (after != null) after();
            });
        }
    }
}
