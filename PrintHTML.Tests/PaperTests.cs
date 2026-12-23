using System.Windows;
using PrintHTML.Core.Printing;
using Xunit;

namespace PrintHTML.Tests
{
    public class PaperTests
    {
        private const double Mm = 96 / 25.4;

        [Theory]
        [InlineData(80, 203, 576)]
        [InlineData(79.5, 203, 576)]
        [InlineData(58, 203, 384)]
        [InlineData(57, 203, 384)]
        [InlineData(112, 203, 832)] // 4 mm margins
        [InlineData(80, 180, 512)]
        [InlineData(80, 300, 848)]
        public void A_roll_has_as_many_dots_as_the_print_head(double millimetres, double dpi, int dots)
        {
            Paper paper = Paper.Roll(millimetres, dpi);
            Assert.Equal(dots, paper.Dots);
            Assert.InRange(paper.Width, (millimetres - 0.3) * Mm, (millimetres + 0.3) * Mm);
            Assert.Equal(paper.Margin.Left, paper.Margin.Right);
        }

        [Fact]
        public void Driver_margins_are_kept_but_never_smaller_than_3_pixels()
        {
            Paper paper = Paper.Page(new DriverPage(300, 1000, new Rect(10, 0, 289, 980), 203), 0, 203);
            Assert.Equal(new Thickness(10, 3, 3, 20), paper.Margin);
            Assert.Equal(287, paper.ContentWidth);
            Assert.Equal(1000, paper.Height);
        }

        [Fact]
        public void A_paper_width_makes_the_receipt_narrower_on_a_wide_page_but_never_wider()
        {
            var a4 = new DriverPage(210 * Mm, 297 * Mm, new Rect(12, 12, 210 * Mm - 24, 297 * Mm - 24), 600);
            Paper narrow = Paper.Page(a4, 80, 203);
            Assert.Equal(Paper.Roll(80, 203).ContentWidth, narrow.ContentWidth, 3);
            Assert.Equal(12, narrow.Margin.Left);

            var small = new DriverPage(58 * Mm, 297 * Mm, new Rect(5 * Mm, 0, 48 * Mm, 297 * Mm), 203);
            Assert.Equal(48 * Mm, Paper.Page(small, 80, 203).ContentWidth, 3);
        }

        [Fact]
        public void Previews_leave_out_what_is_left_of_a_wide_page()
        {
            var a4 = new DriverPage(210 * Mm, 297 * Mm, new Rect(12, 12, 210 * Mm - 24, 297 * Mm - 24), 600);
            Assert.True(a4.IsOfficePaper);
            Paper paper = Paper.Page(a4, 80, 203), preview = paper.WithoutRest(80);
            Assert.Equal(80 * Mm, preview.Width, 3);
            Assert.Equal(paper.ContentWidth, preview.ContentWidth, 3);
            Assert.Equal(preview.Margin.Left, preview.Margin.Right, 3);
            Assert.Equal(preview.Margin.Left, preview.Margin.Top, 3);
            Assert.Same(paper, paper.WithoutRest(0)); // the receipt fills the page

            var roll = new DriverPage(80 * Mm, 297 * Mm, new Rect(4 * Mm, 0, 72 * Mm, 297 * Mm), 203);
            Assert.False(roll.IsOfficePaper);
            paper = Paper.Page(roll, 80, 203);
            Assert.Same(paper, paper.WithoutRest(80));
            Assert.Equal(58 * Mm, Paper.Page(roll, 58, 203).WithoutRest(58).Width, 3);
        }

        [Fact]
        public void Impossible_answers_of_a_driver_are_replaced()
        {
            foreach (DriverPage page in new[]
            {
                new DriverPage(null, null, null, null),
                new DriverPage(0, double.NaN, new Rect(500, 500, 10, 10), 0),
                new DriverPage(double.PositiveInfinity, -5, new Rect(0, 0, 0, 0), 32767)
            })
            {
                Assert.Equal(80 * Mm, page.Width, 3);
                Assert.Equal(297 * Mm, page.Height, 3);
                Assert.Equal(new Rect(0, 0, page.Width, page.Height), page.Imageable);
                Assert.Equal(203, page.Dpi);
            }
        }

        [Theory]
        [InlineData(80, 80, 576)] // a driver that forgets its margins
        [InlineData(80, 72.1, 576)]
        [InlineData(72, 72, 576)] // paper sizes named after the printable width
        [InlineData(58, 58, 384)]
        [InlineData(48, 48, 384)]
        [InlineData(210, 200, 576)] // "Generic / Text Only" says A4
        public void Direct_printing_finds_the_width_of_the_print_head_from_the_driver(double pageWidth, double printableWidth, int dots)
        {
            var page = new DriverPage(pageWidth * Mm, 297 * Mm, new Rect((pageWidth - printableWidth) / 2 * Mm, 0, printableWidth * Mm, 297 * Mm), 203);
            Assert.Equal(dots, Paper.Roll(page, 203).Dots);
        }
    }
}
