using System.Linq;
using PrintHTML.Core.Printing;
using Xunit;

namespace PrintHTML.Tests
{
    /// <summary>WPF cuts off what sticks out of a table cell or of the paper. The dots and tails of letters must not get lost there.</summary>
    public class LetterRoomTests
    {
        [Theory]
        [InlineData("<div style='line-height:#'>@</div>")]
        [InlineData("<div style='line-height:#;font-size:20px'>@</div>")]
        [InlineData("<div style='line-height:#;display:flex'><div>@</div></div>")]
        [InlineData("<div style='line-height:#;display:flex'><div><div>@</div></div></div>")]
        [InlineData("<div style='line-height:#;display:flex'><b style='font-size:30px'>@</b></div>")]
        [InlineData("<table style='line-height:#;border-spacing:0'><tr><td style='padding:0'>@</td></tr></table>")]
        [InlineData("<ul style='line-height:#;list-style:none'><li>@</li></ul>")]
        public void Letters_are_whole_however_low_their_line_is(string markup)
        {
            markup = markup.Replace("@", "\u0130\u00D6\u00DC\u011E \u015E\u00C7jpqy");
            int height = InkHeight(markup.Replace("#", "2"));
            Assert.InRange(InkHeight(markup.Replace("#", "0.8")), height - 1, height + 1);
        }

        /// <summary>The number of rows of dots from the highest black one to the lowest.</summary>
        private static int InkHeight(string markup) => Sta.Run(() =>
        {
            MonoBitmap picture = DocumentRasterizer.RenderMono(Layout.Segments(markup)[0].Document, Layout.PaperWidth, 576);
            int[] rows = Enumerable.Range(0, picture.Height).Where(y => Enumerable.Range(0, picture.Width).Any(x => picture[x, y])).ToArray();
            return rows.Last() - rows.First() + 1;
        });
    }
}
