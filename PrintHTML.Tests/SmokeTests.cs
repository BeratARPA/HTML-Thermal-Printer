using System.Windows;
using PrintHTML.Core.Printing;
using PrintHTML.Core.Rendering;
using Xunit;

namespace PrintHTML.Tests
{
    public class SmokeTests
    {
        [Fact]
        public void MonoBitmap_stores_dots()
        {
            var bitmap = new MonoBitmap(10, 2);
            bitmap[9, 1] = true;
            Assert.True(bitmap[9, 1]);
            Assert.Equal(0x40, bitmap.Data[3]);
        }

        [Theory]
        [InlineData(272, 42)]
        [InlineData(181.4, 32)]
        [InlineData(272, 64)]
        public void The_requested_characters_fill_the_line_without_overflowing(double width, int columns)
        {
            Sta.Run(() =>
            {
                double size = FontMetrics.FitFontSize("Consolas, Courier New", width, columns);
                double used = FontMetrics.Measure(new string('0', columns), "Consolas, Courier New", size, FontWeights.Normal, FontStyles.Normal);
                Assert.InRange(used, width - 1, width);
            });
        }

        [Fact]
        public void Characters_outside_the_font_are_measured_too()
        {
            Assert.True(Sta.Run(() => FontMetrics.Measure("漢字😀", "Consolas", 12, FontWeights.Normal, FontStyles.Normal)) > 12);
        }
    }
}
