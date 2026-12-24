using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrintHTML.Tests
{
    /// <summary>A black picture for receipts that need a logo.</summary>
    internal static class TestPicture
    {
        /// <summary>Address that contains the picture itself.</summary>
        public static string Address(int width = 400, int height = 160) => Sta.Run(() =>
        {
            BitmapSource picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, new byte[width * height], width);
            var file = new MemoryStream();
            new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } }.Save(file);
            return "data:image/png;base64," + Convert.ToBase64String(file.ToArray());
        });
    }
}
