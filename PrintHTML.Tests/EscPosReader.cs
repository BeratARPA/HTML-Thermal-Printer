using System;
using System.Collections.Generic;
using System.Linq;
using PrintHTML.Core.Printing;

namespace PrintHTML.Tests
{
    /// <summary>Takes a stream of ESC/POS commands apart, the way a printer does.</summary>
    internal sealed class EscPosReader
    {
        private readonly List<byte[]> _bands = new List<byte[]>();
        private int _stride;

        public EscPosReader(byte[] data)
        {
            for (int i = 0; i < data.Length;)
            {
                int left = data.Length - i;
                if (left >= 8 && Is(data, i, 0x1D, 0x76, 0x30, 0))
                {
                    int stride = data[i + 4] + 256 * data[i + 5], rows = data[i + 6] + 256 * data[i + 7];
                    if (_bands.Count > 0 && stride != _stride) throw new InvalidOperationException("The bands of a picture differ in width.");
                    _stride = stride;
                    _bands.Add(data.Skip(i + 8).Take(stride * rows).ToArray());
                    if (_bands[_bands.Count - 1].Length != stride * rows) throw new InvalidOperationException("The picture ends too early.");
                    i += 8 + stride * rows;
                    continue;
                }

                EndPicture();
                if (Is(data, i, 0x1B, 0x40)) { Commands.Add("init"); i += 2; }
                else if (left >= 5 && Is(data, i, 0x1B, 0x70)) { Commands.Add("drawer " + (data[i + 2] + 1)); i += 5; }
                else if (left >= 4 && Is(data, i, 0x1B, 0x42)) { Commands.Add("beep " + data[i + 2]); i += 4; }
                else if (left >= 3 && Is(data, i, 0x1B, 0x64)) { Commands.Add("feed"); i += 3; }
                else if (Is(data, i, 0x1D, 0x56, 0x42, 0)) { Commands.Add("cut"); i += 4; }
                else throw new InvalidOperationException($"Unknown command at {i}: {BitConverter.ToString(data, i, Math.Min(8, left))}");
            }
            EndPicture();
        }

        /// <summary>All commands in order. The bands of a picture count as one "picture".</summary>
        public List<string> Commands { get; } = new List<string>();

        public List<MonoBitmap> Pictures { get; } = new List<MonoBitmap>();

        /// <summary>Counts the black dots in a part of a picture.</summary>
        public static int CountBlack(MonoBitmap picture, int left, int top, int width, int height)
        {
            int count = 0;
            for (int y = top; y < top + height; y++)
                for (int x = left; x < left + width; x++)
                    if (picture[x, y]) count++;
            return count;
        }

        public static int CountBlack(MonoBitmap picture) => CountBlack(picture, 0, 0, picture.Width, picture.Height);

        private void EndPicture()
        {
            if (_bands.Count == 0) return;
            byte[] data = _bands.SelectMany(band => band).ToArray();
            var picture = new MonoBitmap(_stride * 8, data.Length / _stride);
            data.CopyTo(picture.Data, 0);
            Pictures.Add(picture);
            Commands.Add("picture");
            _bands.Clear();
        }

        private static bool Is(byte[] data, int position, params byte[] command)
            => data.Skip(position).Take(command.Length).SequenceEqual(command);
    }
}
