using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Media.Imaging;

namespace PrintHTML.Core.Rendering
{
    /// <summary>
    /// Remembers images for a few minutes, because shops print the same logo all day and a live preview draws it again at every key press.
    /// Failures are remembered for a short time, so that a server that does not answer does not block every key press. Thread safe.
    /// </summary>
    internal sealed class ImageCache
    {
        private const int MaxCount = 50;

        /// <summary>For all images together, 80 MB in memory. A single image must not be larger either, it would only push out the others.</summary>
        public const double MaxPixels = 20e6;

        /// <summary>How long an image is remembered.</summary>
        public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

        private readonly List<Entry> _entries = new List<Entry>(); // in the order of their last use
        private readonly Func<TimeSpan> _clock;

        /// <param name="clock">Lets tests move the time.</param>
        public ImageCache(Func<TimeSpan>? clock = null)
        {
            Stopwatch watch = Stopwatch.StartNew();
            _clock = clock ?? (() => watch.Elapsed);
        }

        /// <summary>Finds what was added under the key: an image, or the problem with it.</summary>
        public bool TryGet(string key, out BitmapSource? image, out string? problem)
        {
            lock (_entries)
            {
                TimeSpan now = _clock();
                _entries.RemoveAll(entry => entry.Expires <= now);
                Entry? found = _entries.Find(entry => entry.Key == key);
                image = found?.Image;
                problem = found?.Problem;
                if (found == null) return false;
                _entries.Remove(found);
                _entries.Add(found);
                return true;
            }
        }

        public void Add(string key, BitmapSource? image, string? problem)
        {
            lock (_entries)
            {
                _entries.RemoveAll(entry => entry.Key == key);
                _entries.Add(new Entry(key, image, problem, _clock() + (image != null ? Lifetime : TimeSpan.FromSeconds(30))));
                while (_entries.Count > MaxCount || _entries.Sum(entry => entry.Pixels) > MaxPixels) _entries.RemoveAt(0);
            }
        }

        private sealed class Entry
        {
            public Entry(string key, BitmapSource? image, string? problem, TimeSpan expires)
            {
                Key = key;
                Image = image;
                Problem = problem;
                Expires = expires;
                Pixels = image == null ? 0 : (double)image.PixelWidth * image.PixelHeight;
            }

            public string Key { get; }

            public BitmapSource? Image { get; }

            public string? Problem { get; }

            public TimeSpan Expires { get; }

            public double Pixels { get; }
        }
    }
}
