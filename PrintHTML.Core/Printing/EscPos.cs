using System;

namespace PrintHTML.Core.Printing
{
    /// <summary>Builds the ESC/POS commands this library uses.</summary>
    internal static class EscPos
    {
        private const int RasterHeader = 8;
        private const int RasterRows = 240; // some printers accept only one byte for the number of rows

        /// <summary>ESC @ - resets the printer.</summary>
        public static byte[] Initialize() => new byte[] { 0x1B, 0x40 };

        /// <summary>GS V 66 0 - feeds the paper to the cutter and cuts it, leaving a small bridge.</summary>
        public static byte[] Cut() => new byte[] { 0x1D, 0x56, 0x42, 0x00 };

        /// <summary>ESC d - feeds the paper by 0 to 255 lines.</summary>
        public static byte[] Feed(int lines) => new byte[] { 0x1B, 0x64, (byte)Math.Min(255, Math.Max(0, lines)) };

        /// <summary>ESC p - opens cash drawer 1 (pin 2) or 2 (pin 5).</summary>
        public static byte[] OpenDrawer(int drawer = 1) => new byte[] { 0x1B, 0x70, (byte)(drawer == 2 ? 1 : 0), 25, 250 };

        public static bool IsOpenDrawer(byte[] command) => command.Length == 5 && command[0] == 0x1B && command[1] == 0x70;

        /// <summary>ESC B - sounds the buzzer 1 to 9 times.</summary>
        public static byte[] Beep(int times = 1) => new byte[] { 0x1B, 0x42, (byte)Math.Min(9, Math.Max(1, times)), 2 };

        /// <summary>GS v 0 - prints a picture, split into bands so that printers with small buffers keep up.</summary>
        public static byte[] Raster(MonoBitmap bitmap)
        {
            int bands = (bitmap.Height + RasterRows - 1) / RasterRows;
            var result = new byte[bitmap.Data.Length + bands * RasterHeader];
            int position = 0;
            for (int top = 0; top < bitmap.Height; top += RasterRows)
            {
                int rows = Math.Min(RasterRows, bitmap.Height - top);
                int size = rows * bitmap.Stride;
                var header = new byte[RasterHeader]
                {
                    0x1D, 0x76, 0x30, 0,
                    (byte)bitmap.Stride, (byte)(bitmap.Stride >> 8),
                    (byte)rows, (byte)(rows >> 8)
                };
                header.CopyTo(result, position);
                Buffer.BlockCopy(bitmap.Data, top * bitmap.Stride, result, position + RasterHeader, size);
                position += RasterHeader + size;
            }
            return result;
        }
    }
}
