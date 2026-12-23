using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PrintHTML.Core.Rendering;
using Xunit;

namespace PrintHTML.Tests
{
    /// <summary>Runs alone after all other tests: they would disturb the measurement, and the garbage collections would slow them down.</summary>
    [CollectionDefinition(nameof(ImageLoaderMemoryTests), DisableParallelization = true)]
    [Collection(nameof(ImageLoaderMemoryTests))]
    public class ImageLoaderMemoryTests
    {
        [Fact]
        public void Images_do_not_keep_their_files_in_memory()
        {
            string path = Path.GetTempFileName();
            try
            {
                var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(1, 1, 96, 96, PixelFormats.Gray8, null, new byte[1], 1)) } };
                using (FileStream file = File.Create(path)) encoder.Save(file);

                long before = UsedMemory();
                BitmapSource?[] images = Enumerable.Range(0, 4).Select(i =>
                {
                    using (FileStream file = File.OpenWrite(path)) file.SetLength((15 + i) << 20); // a new size, or the image would come from the cache
                    return new ImageLoader().Load(path, out _);
                }).ToArray();
                Assert.InRange(UsedMemory() - before, long.MinValue, 20 << 20);
                Assert.DoesNotContain(null, images);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static long UsedMemory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect(); // removes what had to wait for a finalizer
            return GC.GetTotalMemory(false);
        }
    }
}
