using System;

namespace PrintHTML.Core.Printing
{
    /// <summary>A black and white picture in the layout ESC/POS printers expect: one bit per dot, 1 = black, first dot in the highest bit.</summary>
    internal sealed class MonoBitmap
    {
        public MonoBitmap(int width, int height)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height < 0) throw new ArgumentOutOfRangeException(nameof(height));
            Width = width;
            Height = height;
            Stride = (width + 7) / 8;
            Data = new byte[Stride * height];
        }

        public int Width { get; }
        public int Height { get; }

        /// <summary>Bytes per row.</summary>
        public int Stride { get; }

        public byte[] Data { get; }

        public bool this[int x, int y]
        {
            get => (Data[y * Stride + (x >> 3)] & (0x80 >> (x & 7))) != 0;
            set
            {
                if (value) Data[y * Stride + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                else Data[y * Stride + (x >> 3)] &= (byte)~(0x80 >> (x & 7));
            }
        }
    }
}
