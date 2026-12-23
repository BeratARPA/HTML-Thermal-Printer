using System;
using PrintHTML.Core.Printing;
using Xunit;

namespace PrintHTML.Tests
{
    public class EscPosTests
    {
        [Theory]
        [InlineData(576, 1)]
        [InlineData(576, 240)]
        [InlineData(384, 1003)]
        [InlineData(2400, 241)] // more than 255 bytes per row
        public void A_picture_arrives_dot_by_dot(int width, int height)
        {
            var picture = new MonoBitmap(width, height);
            new Random(1).NextBytes(picture.Data);

            var received = new EscPosReader(EscPos.Raster(picture));

            MonoBitmap result = Assert.Single(received.Pictures);
            Assert.Equal(width, result.Width);
            Assert.Equal(height, result.Height);
            Assert.Equal(picture.Data, result.Data);
        }

        [Fact]
        public void The_number_of_rows_fits_into_one_byte_because_some_printers_ignore_the_second()
        {
            byte[] data = EscPos.Raster(new MonoBitmap(8, 1000));
            for (int i = 0; i < data.Length; i += 8 + data[i + 6]) Assert.Equal(0, data[i + 7]);
        }

        [Fact]
        public void A_picture_without_rows_sends_nothing() => Assert.Empty(EscPos.Raster(new MonoBitmap(576, 0)));
    }
}
