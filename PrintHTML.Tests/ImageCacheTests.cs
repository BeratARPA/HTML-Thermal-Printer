using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PrintHTML.Core.Rendering;
using Xunit;

namespace PrintHTML.Tests
{
    public class ImageCacheTests
    {
        private TimeSpan _now;

        [Fact]
        public void Images_are_remembered_for_minutes_and_failures_for_seconds()
        {
            var cache = new ImageCache(() => _now);
            BitmapSource image = Image(1);
            cache.Add("logo", image, null);
            cache.Add("missing", null, "not found");

            _now = TimeSpan.FromSeconds(29);
            Assert.True(cache.TryGet("logo", out BitmapSource? found, out string? problem));
            Assert.Same(image, found);
            Assert.Null(problem);
            Assert.True(cache.TryGet("missing", out found, out problem));
            Assert.Null(found);
            Assert.Equal("not found", problem);

            _now = TimeSpan.FromSeconds(31);
            Assert.False(cache.TryGet("missing", out _, out _));
            Assert.True(cache.TryGet("logo", out _, out _));

            _now = TimeSpan.FromMinutes(5.1);
            Assert.False(cache.TryGet("logo", out _, out _));
        }

        [Fact]
        public void The_images_that_were_not_used_for_the_longest_time_make_room()
        {
            var cache = new ImageCache(() => _now);
            for (int i = 0; i < 50; i++) cache.Add("image " + i, Image(1), null);
            cache.TryGet("image 0", out _, out _);
            cache.Add("one more", Image(1), null);
            Assert.True(cache.TryGet("image 0", out _, out _));
            Assert.False(cache.TryGet("image 1", out _, out _));
            Assert.True(cache.TryGet("image 2", out _, out _));
        }

        [Fact]
        public void Large_images_do_not_fill_the_memory()
        {
            var cache = new ImageCache(() => _now);
            string[] names = Enumerable.Range(0, 9).Select(i => "image " + i).ToArray();
            foreach (string name in names) cache.Add(name, Image(2000), null); // 4 million pixels
            Assert.Equal(names.Skip(4), names.Where(name => cache.TryGet(name, out _, out _)));

            cache.Add("huge", Image(5000), null);
            Assert.False(cache.TryGet("huge", out _, out _));
        }

        [Fact]
        public void Many_threads_can_use_the_cache()
        {
            var cache = new ImageCache();
            BitmapSource image = Image(1);
            Parallel.For(0, 5000, i =>
            {
                string key = (i * 7 % 80).ToString();
                if (cache.TryGet(key, out BitmapSource? found, out _)) Assert.Same(image, found);
                else cache.Add(key, image, null);
            });
        }

        private static BitmapSource Image(int size)
        {
            int stride = (size + 7) / 8;
            BitmapSource image = BitmapSource.Create(size, size, 96, 96, PixelFormats.BlackWhite, null, new byte[stride * size], stride);
            image.Freeze();
            return image;
        }
    }
}
