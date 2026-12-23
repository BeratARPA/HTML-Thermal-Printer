using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using PrintHTML.Core.Templates;
using Xunit;

namespace PrintHTML.Tests
{
    /// <summary>Flex and grid items, floats, and boxes and pictures in a line of text.</summary>
    public class SideBySideTests
    {
        private const double Paper = Layout.PaperWidth;

        private static readonly string Logo = TestPicture.Address(100, 80);

        private static void Near(double expected, double actual, double tolerance = 1) => Assert.InRange(actual, expected - tolerance, expected + tolerance);

        // ---------------------------------------------------------------- pictures and codes

        [Theory]
        [InlineData("<div style='display:flex;gap:8px'><img src=#><div>text</div></div>", 100)]
        [InlineData("<div style='display:flex;gap:8px'><img src=# style='height:40px'><div>text</div></div>", 50)]
        [InlineData("<div style='display:flex;gap:8px'><img src=# style='max-width:60px'><div>text</div></div>", 60)]
        [InlineData("<div style='display:flex;gap:8px'><img src=# width=40><div>text</div></div>", 40)]
        [InlineData("<div style='display:flex;gap:8px'><div><img src=# height=40></div><div>text</div></div>", 50)]
        [InlineData("<div style='display:flex'><img src=# height=40 style='margin-right:8px'><div>text</div></div>", 50)]
        [InlineData("<div style='display:grid;grid-template-columns:auto 1fr;gap:8px'><img src=# height=40><div>text</div></div>", 50)]
        [InlineData("<div><img src=# style='float:left;height:40px;margin-right:4px'>text</div>", 50)]
        [InlineData("<div><img src=# align=left hspace=4 height=40>text</div>", 50)]
        public void A_logo_beside_text_keeps_its_size(string markup, double width)
        {
            Layout layout = Layout.Of(markup.Replace("#", Logo));
            Rect logo = Assert.Single(layout.Pictures);
            Near(0, logo.Left, 5);
            Near(width, logo.Width, 0.5);
            Near(width * 0.8, logo.Height, 0.5);
            Near(logo.Right + 8, layout["text"].Left, 6);
            Assert.True(layout["text"].Baseline < logo.Bottom);
        }

        [Theory]
        [InlineData("<div style='display:flex;justify-content:center'><img src=# height=40></div>", (Paper - 50) / 2)]
        [InlineData("<div style='display:flex;justify-content:space-between'><div>text</div><img src=# height=40></div>", Paper - 50)]
        [InlineData("<div><img src=# align=right height=40>text</div>", Paper - 50)]
        [InlineData("<div><img src=# style='float:right;height:40px;margin:0 0 5px 15px'>text</div>", Paper - 50)]
        [InlineData("<img src=# style='display:block;margin:0 auto;height:40px'>", (Paper - 50) / 2)]
        [InlineData("<img src=# style='display:block;margin-left:30px;height:40px'>", 30)]
        [InlineData("a <img src=# style='margin:0 30px;height:40px'> b", 2 * Paper / 42 + 30)]
        public void A_logo_stands_where_it_belongs(string markup, double left)
        {
            Rect logo = Assert.Single(Layout.Of(markup.Replace("#", Logo)).Pictures);
            Near(left, logo.Left, 1.5);
            Near(50, logo.Width, 0.5);
        }

        [Theory]
        [InlineData("<div style='padding:10px;border:1px solid'><img src=# style='width:100%'></div>", Paper - 22)]
        [InlineData("<div style='width:80px;padding:6px;border:1px solid'><img src=# style='max-width:100%'></div>", 66)]
        [InlineData("<div style='display:flex;gap:10px'><div style='width:80px;padding:6px;border:1px solid'><img src=# style='width:100%'></div><div>text</div></div>", 66)]
        [InlineData("<div style='float:left;width:80px;padding:6px;border:1px solid'><img src=# style='max-width:100%'></div><div>text</div>", 66)]
        [InlineData("<span style='display:inline-block;width:80px;padding:6px;border:1px solid'><img src=# style='width:100%'></span>", 66)]
        [InlineData("<table style='width:50%'><tr><td style='padding:8px;border:1px solid'><img src=# style='width:100%'></td></tr></table>", Paper / 2 - 18)]
        public void A_picture_never_sticks_out_of_its_box(string markup, double width)
        {
            Rect picture = Assert.Single(Layout.Of(markup.Replace("#", Logo)).Pictures);
            Near(width, picture.Width, 1.5);
            Near(width * 0.8, picture.Height, 1.5);
        }

        [Theory]
        [InlineData("<qr w:80>https://example.com/12345</qr>", 80)]
        [InlineData("<barcode:CODE128 w:120 h:40>1234567</barcode>", 120)]
        public void A_code_beside_text_is_as_wide_as_asked(string code, double width)
        {
            Layout layout = Layout.Of("<div style='display:flex;gap:8px'>" + code + "<div>Scan<br>me</div></div>");
            Near(width + 8, layout["Scan"].Left, 1.5);
            Near(layout["Scan"].Left, layout["me"].Left);

            layout = Layout.Of("<div style='display:flex;justify-content:space-between'><div>Scan to pay</div>" + code + "</div>");
            Assert.Contains("Scan to pay", layout.Lines.First());
        }

        // ---------------------------------------------------------------- flex and grid

        [Theory]
        [InlineData("<L>#<R>125,00 TL")]
        [InlineData("#<R>125,00 TL")]
        [InlineData("<J:L,R>#|125,00 TL")]
        [InlineData("<table cellspacing=0 cellpadding=0><tr><td>#</td><td align=right>125,00 TL</td></tr></table>")]
        [InlineData("<div style='display:flex;justify-content:space-between'><span>#</span><span>125,00 TL</span></div>")]
        [InlineData("<div style='display:flex'><span style='flex:1'>#</span><span>125,00 TL</span></div>")]
        [InlineData("<div>#<span style='float:right'>125,00 TL</span></div>")]
        public void A_long_name_wraps_and_its_price_stays_whole(string markup)
        {
            Layout layout = Layout.Of(markup.Replace("#", "A big pizza with mushrooms, sausage and extra cheese"));
            Assert.Equal(2, layout.Lines.Count);
            Assert.EndsWith("125,00 TL", layout.Lines[0]);
            Near(Paper, layout["125,00 TL"].Right);
            string name = layout.Lines[0].Substring(0, layout.Lines[0].IndexOf("125", StringComparison.Ordinal)).TrimEnd();
            Assert.InRange(layout["125,00 TL"].Left - layout[name].Right, 5, 60);
        }

        [Theory]
        [InlineData("<div style='width:85px;display:flex;justify-content:space-between'><div>Fanta 33</div><div>12,50</div></div>")]
        [InlineData("<div style='width:85px;display:flex'><div style='flex:1'>Fanta 33</div><div>12,50</div></div>")]
        [InlineData("<div style='width:85px;display:grid;grid-template-columns:1fr auto'><div>Fanta 33</div><div>12,50</div></div>")]
        public void Texts_that_fill_the_line_do_not_become_one_word(string markup)
        {
            Layout layout = Layout.Of(markup);
            Assert.Equal(new[] { "Fanta  12,50", "33" }, layout.Lines);
        }

        [Fact]
        public void Texts_that_were_put_together_stay_together()
        {
            Layout layout = Layout.Of("<div style='display:flex'><div>No.</div><div>15</div></div>");
            Near(layout["No."].Right, layout["15"].Left, 0.5);

            // A colon is enough between two texts that just fill the line.
            Assert.Single(Layout.Of("<div style='width:137px;display:flex;justify-content:space-between'><div><b>Date: </b></div><div>12.05.2026 14:05</div></div>").Lines);
            Assert.Single(Layout.Of("<div style='width:137px;display:grid;grid-template-columns:auto 1fr'><div>Date:</div><div>12.05.2026 14:05</div></div>").Lines);

            // Two halves of a black bar.
            layout = Layout.Of("<div style='width:85px;display:flex;color:#fff'><div style='background:#000'>Fanta 33</div><div style='background:#000'>12,50</div></div>");
            Assert.Equal(2, layout.Shapes.Count);
            Near(layout.Shapes[0].Right, layout.Shapes[1].Left, 0.1);
        }

        [Fact]
        public void Percentages_refer_to_the_whole_line()
        {
            Layout layout = Layout.Of("<div style='display:flex'><div style='width:48%;margin-right:4%'>name</div><div style='width:48%;text-align:right'>12,50</div></div>");
            Near(Paper, layout["12,50"].Right);

            layout = Layout.Of("<div style='display:flex'><div style='max-width:40%'>A name that has to wrap</div><div>12,50</div></div>");
            Assert.InRange(layout["12,50"].Left, Paper * 0.3, Paper * 0.4 + 1);
            Assert.True(layout.Lines.Count > 1);

            Rect logo = Assert.Single(Layout.Of("<div style='display:flex;justify-content:center'><img src=# style='max-width:20%'></div>".Replace("#", Logo)).Pictures);
            Near(Paper * 0.2, logo.Width);
            Near(Paper / 2, (logo.Left + logo.Right) / 2);
        }

        [Fact]
        public void A_growing_column_is_never_narrower_than_its_words()
        {
            Layout layout = Layout.Of("<div style='display:flex'><div style='flex:1'>Quantity</div><div style='flex:9'>A name that is really very long</div></div>");
            Assert.StartsWith("Quantity", layout.Lines[0]);
            Assert.True(layout["Quantity"].Right <= layout["A name"].Left);
        }

        [Theory]
        [InlineData("<div style='display:flex'><div style='flex:1'>Kraftfahrzeughaftpflichtversicherungsbeitrag</div><div>1.548,00</div></div>")]
        [InlineData("<div style='display:flex'><div style='flex:1;white-space:nowrap;overflow:hidden;text-overflow:ellipsis'>Menemen (sucuklu, kasarli) buyuk porsiyon</div><div>1.548,00</div></div>")]
        [InlineData("<div style='display:flex'><div style='width:28px'>3</div><div style='flex:1'>Schokoladenkuchenstueckchen</div><div style='width:60px;text-align:right'>1.548,00</div></div>")]
        [InlineData("<div style='display:flex;justify-content:space-between'><span>SKU-00012-RED-XL-2026-WITH-A-SPECIAL-EDITION-EU</span><span>1.548,00</span></div>")]
        [InlineData("<table><tr><td>Chicken with rice, salad, extra large</td><td style='display:flex;justify-content:space-between'><span>2</span><span>1.548,00</span></td></tr></table>")]
        public void A_long_word_never_pushes_the_price_off_the_paper(string markup)
        {
            foreach (double width in new[] { 181, Paper })
            {
                Layout layout = Layout.Of(markup, width);
                Assert.Contains(layout.Lines, line => line.EndsWith("  1.548,00", StringComparison.Ordinal));
                Near(width, layout["1.548,00"].Right, 1.5);
                Assert.DoesNotContain(layout.Lines, line => line == "0" || line == "00");
            }
        }

        [Fact]
        public void Items_below_each_other_can_be_centered_and_have_gaps()
        {
            Layout layout = Layout.Of("<div style='display:flex;flex-direction:column;align-items:center;gap:10px'><b>first</b><div>second</div></div>");
            Assert.Equal(new[] { "first", "second" }, layout.Lines);
            Near(Paper / 2, layout["first"].Center);
            Near(Paper / 2, layout["second"].Center);
            Near(Layout.Of("a<br>b").Height + 10, layout.Height, 0.5);

            Near(Paper, Layout.Of("<div style='display:flex;flex-direction:column;align-items:flex-end'><b>x</b></div>")["x"].Right);
        }

        [Fact]
        public void The_gap_also_separates_lines_of_items()
        {
            string Items(string gap) => "<div style='display:flex;flex-wrap:wrap;gap:" + gap + "'><i style='width:200px'>1</i><i style='width:200px'>2</i></div>";
            Near(Layout.Of(Items("0")).Height + 12, Layout.Of(Items("12px")).Height, 0.5);
        }

        [Fact]
        public void A_receipt_is_not_lost_when_there_is_too_little_room()
        {
            Layout layout = Layout.Of("<div style='display:flex'><div style='width:3.1px'></div><div><qr w:400>x</qr></div></div>after");
            Assert.Equal("after", layout.Lines.Last());
        }

        // ---------------------------------------------------------------- floats

        [Fact]
        public void An_address_stands_beside_the_logo()
        {
            Layout layout = Layout.Of("<img src=# style='float:left;height:60px;margin-right:8px'><b>Company Ltd.</b><br>Street 5<br>12345 City<div style='clear:both'></div>below".Replace("#", Logo));
            Rect logo = Assert.Single(layout.Pictures);
            foreach (string line in new[] { "Company", "Street", "12345" }) Near(layout["Company"].Left, layout[line].Left, 0.5);
            Assert.True(layout["Company"].Left > logo.Right);
            Assert.True(layout["12345"].Baseline < logo.Bottom);
            Near(0, layout["below"].Left);
            Assert.True(layout["below"].Baseline > logo.Bottom);
        }

        [Fact]
        public void Blocks_stand_beside_a_float_as_long_as_it_is_high()
        {
            string blocks = string.Concat(Enumerable.Range(1, 8).Select(i => "<div>block " + i + "</div>"));
            Layout layout = Layout.Of("<img src=# style='float:left;height:50px'>".Replace("#", Logo) + blocks);
            Assert.Equal(8, layout.Lines.Count);
            Assert.True(layout["block 1"].Left > 60);
            Near(0, layout["block 8"].Left);
            double logo = Assert.Single(layout.Pictures).Bottom;
            Assert.All(layout.Lines, line => Assert.True(layout[line].Left > 60 || layout[line].Baseline > logo));
        }

        [Fact]
        public void Three_columns_can_be_made_with_two_floats()
        {
            Layout layout = Layout.Of("<div style='float:left'>Left</div><div style='float:right'>Right</div><div style='text-align:center'>Middle</div><div style='clear:both'></div>After");
            Assert.Equal(new[] { "Left  Middle  Right", "After" }, layout.Lines);
            Near(Paper, layout["Right"].Right);
        }

        [Fact]
        public void Many_floats_continue_on_the_next_line()
        {
            string row = "<div><div style='float:left;width:60%'>#</div><div style='float:left;width:15%'>1</div><div style='float:right;width:25%;text-align:right'>9,50</div></div>";
            Assert.Equal(new[] { "Tea  1  9,50", "Cake  1  9,50" }, Layout.Of(row.Replace("#", "Tea") + row.Replace("#", "Cake")).Lines);
        }

        [Fact]
        public void Text_continues_below_a_logo_as_soon_as_a_word_has_no_room_beside_it()
        {
            string address = "<div style='font:12px Arial'><img src=# width=90 style='float:left;margin-right:10px'><b>Restaurant Sonnenschein</b><br>Hauptstr. 12<br>info@sonnenschein.example</div>";
            Layout layout = Layout.Of(address.Replace("#", Logo), 181);
            Assert.Equal(new[] { "Restaurant Sonnenschein", "Hauptstr. 12", "info@sonnenschein.example" }, layout.Lines);
            Assert.True(layout["Restaurant"].Baseline > Assert.Single(layout.Pictures).Bottom);

            // The words of the first two lines have room beside a smaller one.
            layout = Layout.Of(address.Replace("#", Logo).Replace("90", "60"), 181);
            Assert.Equal(new[] { "Restaurant", "Sonnenschein", "Hauptstr. 12", "info@sonnenschein.example" }, layout.Lines);
            Assert.True(layout["Hauptstr."].Baseline < Assert.Single(layout.Pictures).Bottom);
            Near(0, layout["info@"].Left);

            // Blanks between the floats are no text, and many small floats share a line.
            string floats = string.Concat(Enumerable.Range(0, 10).Select(i => "<i style='float:left;width:10%'>" + i + "</i>\n"));
            Assert.Single(Layout.Of("<div>" + floats + "</div>").Lines);
        }

        [Theory]
        [InlineData("<div><span style='float:right'>12,50</span><span style='border:1px solid'>Special offer: buy two and get one now</span></div>", "now")]
        [InlineData("<div><b style='background:#000;color:#fff;padding:0 4px'>TAKE AWAY - ORDER NO 1234 - JOHN DOE</b><span style='float:right'>12,50</span></div>", "DOE")]
        public void A_framed_text_beside_a_price_wraps(string markup, string end)
        {
            Layout layout = Layout.Of(markup);
            Assert.EndsWith(end, layout.Lines.Last());
            Near(Paper, layout["12,50"].Right);
            Assert.All(layout.Shapes, shape => Assert.True(shape.Right < layout["12,50"].Left));
        }

        [Theory]
        [InlineData("<div style='position:relative'>Rye<span style='position:absolute;right:100px'>2</span><span style='position:absolute;right:55px'>3.50</span><span style='position:absolute;right:0'>7.00</span></div>")]
        [InlineData("<div style='position:relative'>Rye<span style='position:absolute;right:0'>7.00</span><span style='position:absolute;right:55px'>3.50</span><span style='position:absolute;right:100px'>2</span></div>")]
        public void Texts_that_were_placed_keep_their_order(string markup)
        {
            Layout layout = Layout.Of(markup);
            Assert.Equal("Rye  2  3.50  7.00", layout.Text);
            Near(Paper, layout["7.00"].Right);
        }

        [Theory]
        [InlineData("<div>\nCoffee<R>3,50<br>Tea<R>2,50<br>Juice<R>4,50</div>")]
        [InlineData("<div>Coffee<R>3,50<br>Tea<R>2,50<br>Juice<R>4,50</div>")]
        [InlineData("<div>Coffee<R>3,50\nTea<R>2,50\nJuice<R>4,50</div>")]
        [InlineData("<pre>\nCoffee<R>3,50\nTea<R>2,50\nJuice<R>4,50\n</pre>")]
        [InlineData("<div><b>Coffee<R>3,50</b><br>Tea<R><b>2,50<br></b>Juice<R>4,50</div>")]
        [InlineData("Coffee<R>3,50<br>Tea<R>2,50<br>Juice<R>4,50<br>")]
        [InlineData("<b>Coffee<R>3,50<br>Tea<R>2,50<br>Juice<R>4,50<br></b>")]
        public void A_line_break_ends_what_stands_at_the_right(string markup)
        {
            Layout layout = Layout.Of(markup);
            Assert.Equal(new[] { "Coffee  3,50", "Tea  2,50", "Juice  4,50" }, layout.Lines);
            foreach (string price in new[] { "3,50", "2,50", "4,50" }) Near(Paper, layout[price].Right);
            Near(Layout.Of("a<br>b<br>c").Height, layout.Height, 2);
        }

        [Theory]
        [InlineData("<L>Ship to:<R>{{address}}")]
        [InlineData("<div>Ship to:<R>{{address}}</div>")]
        public void All_lines_of_a_value_stay_at_the_right(string template)
        {
            Layout layout = Layout.Of(TemplateEngine.Render(template, new { address = "Street 5\n12345 City" }));
            Assert.Equal(new[] { "Ship to:  Street 5", "12345 City" }, layout.Lines);
            Near(Paper, layout["Street 5"].Right);
            Near(Paper, layout["12345 City"].Right);
        }

        // ---------------------------------------------------------------- boxes in a line of text

        [Theory]
        [InlineData("<span style='margin-right:12px'>7</span><span style='margin-left:20px'>12,50</span>", 32)]
        [InlineData("<span style='padding:0 10px'>7</span><span style='padding:0 10px'>12,50</span>", 20)]
        [InlineData("<span style='display:inline-block;min-width:60px'>7</span><span>12,50</span>", 60 - Paper / 42)]
        [InlineData("<span style='display:inline-block;margin-right:15px'>7</span><span>12,50</span>", 15)]
        [InlineData("<table><tr><td>7<span style='margin-left:20px'>12,50</span></td></tr></table>", 20)]
        public void Margins_and_padding_keep_words_apart(string markup, double gap)
        {
            Layout layout = Layout.Of(markup);
            Assert.Equal("7  12,50", layout.Text);
            Near(gap, layout["12,50"].Left - layout["7"].Right, 1.5);
        }

        [Fact]
        public void Text_that_was_placed_at_the_right_goes_to_the_right()
        {
            Layout layout = Layout.Of("<div style='position:relative'>Fanta 33<span style='position:absolute;right:0'>12,50</span></div>");
            Assert.Equal("Fanta 33  12,50", layout.Text);
            Near(Paper, layout["12,50"].Right);

            // Any other place cannot be kept, but the two texts must not become one number.
            layout = Layout.Of("<div style='position:relative'>Table 1<span style='position:absolute;left:150px'>250,00</span></div>");
            Assert.True(layout["250,00"].Left - layout["Table 1"].Right > 3);
        }

        [Theory]
        [InlineData("<div style='font:#px Arial;display:inline-block;border:1px solid;padding:4px'><L>Chicken<R>101.77</div>")]
        [InlineData("<div style='font:#px Arial;display:inline-block;border:1px solid;padding:4px'><L>1<C>Chicken<R>101.77</div>")]
        [InlineData("<div style='font:#px Arial;display:inline-block;border:1px solid'><div style='display:flex;gap:8px'><span>1x</span><span>Chicken</span><span>101.77</span></div></div>")]
        [InlineData("<div style='display:flex'><div style='font:#px Arial;border:1px solid'><div style='display:flex;gap:8px'><span>Chicken</span><span>101.77</span></div></div><div>x</div></div>")]
        [InlineData("<div style='font:#px Arial;float:right;border:1px solid'><div style='display:flex'><span>Chicken&nbsp;</span><span>101.77</span></div></div>")]
        [InlineData("<div style='font:#px Arial;float:left;border:1px solid'><table><tr><td>1x</td><td>Chicken</td><td>101.77</td></tr></table></div>")]
        [InlineData("<div style='font:#px Arial;float:right'><div style='display:flex;justify-content:space-between'><div>Chicken</div><div>101.77</div></div></div>")]
        [InlineData("<div style='font:#px Arial;float:right'><div style='display:flex'><div style='flex:1'>Chicken</div><div>101.77</div></div></div>")]
        [InlineData("<table style='font:#px Arial;border:1px solid'><tr><td><div style='display:flex;gap:4px'><span>Chicken</span><span>101.77</span></div></td></tr></table>")]
        public void A_box_that_is_as_wide_as_its_text_does_not_cut_it(string markup)
        {
            for (double size = 9; size < 23; size += 0.5)
            {
                Layout layout = Layout.Of(markup.Replace("#", size.ToString(CultureInfo.InvariantCulture)));
                Assert.True(layout.Lines.Any(line => line.Contains("Chicken") && line.Contains("101.77")), size + "px:\n" + layout.Text);
            }
        }

        [Theory]
        [InlineData("<div style='display:table;margin:0 auto'>Paid by card</div>", Paper / 2)]
        [InlineData("<div style='display:table;margin:0 auto;border:1px solid;padding:4px'>Paid by card</div>", Paper / 2)]
        [InlineData("<div style='width:fit-content;margin:0 auto;border:1px solid'>Paid by card</div>", Paper / 2)]
        [InlineData("<table style='width:fit-content;margin:0 auto'><tr><td>Paid by card</td></tr></table>", Paper / 2)]
        [InlineData("<div style='display:table;margin-left:auto'>Paid by card</div>", Paper - 6 * Paper / 42)]
        [InlineData("<div><div style='display:table;float:right'>Paid by card</div>x</div>", Paper - 6 * Paper / 42)]
        [InlineData("<div style='display:flex;justify-content:flex-end'><div style='display:table'>Paid by card</div></div>", Paper - 6 * Paper / 42)]
        [InlineData("<div style='display:table'>Paid by card</div>", 6 * Paper / 42)]
        public void A_box_can_be_as_wide_as_its_text(string markup, double center) => Near(center, Layout.Of(markup)["Paid by card"].Center, 4);

        [Theory]
        [InlineData("<div style='display:flex;gap:40px'><div>Latte</div><div>Qty 2</div><div>12,50</div></div>")]
        [InlineData("<div style='display:flex;gap:300px'><div>Latte</div><div>Qty 2</div><div>12,50</div></div>")]
        [InlineData("<div style='display:flex;gap:300px;justify-content:space-between'><div>Latte</div><div>Qty 2</div><div>12,50</div></div>")]
        public void Gaps_get_smaller_before_words_are_cut(string markup)
        {
            Layout layout = Layout.Of(markup, 120);
            Assert.True(layout["Latte"].Right < layout["Qty"].Left - 3);
            Assert.True(layout["Qty"].Right < layout["12,50"].Left - 3);
            Assert.InRange(layout["12,50"].Right, 0, 120);
        }

        [Fact]
        public void A_framed_word_stays_in_its_line()
        {
            Layout layout = Layout.Of("<p style='margin:0'>Status: <span style='border:1px solid #000;padding:2px 6px'>PAID</span> now</p>");
            Assert.Single(layout.Lines);
            Rect frame = layout.Shapes.Single(shape => shape.Width > 20 && shape.Width < 60 && shape.Height > 10);
            Near(frame.Left + 7, layout["PAID"].Left, 0.5);
            Near(frame.Right - 7, layout["PAID"].Right, 0.5);
            Assert.True(layout["Status:"].Right < frame.Left && frame.Right < layout["now"].Left);

            layout = Layout.Of("<div style='text-align:center'><b style='border:2px solid;padding:4px'>TABLE 7</b></div>");
            Near(Paper / 2, layout["TABLE 7"].Center);
        }

        [Theory]
        [InlineData("<div style='display:flex;justify-content:space-between'><div>Status: #</div><div>12,50</div></div>")]
        [InlineData("<table><tr><td>Status: #</td><td align=right>12,50</td></tr></table>")]
        [InlineData("<div><span style='float:right'>12,50</span>Status: #</div>")]
        [InlineData("<span style='display:inline-block'>Status: #</span> 12,50")]
        public void A_framed_word_does_not_wrap_when_there_is_room(string markup)
        {
            foreach (string frame in new[] { "border:1px solid;padding:0 4px", "display:inline-block;border:1px solid;padding:1px 3px" })
                Assert.Contains("Status:  PAID", Layout.Of(markup.Replace("#", "<span style='" + frame + "'>PAID</span>")).Text);
        }

        [Fact]
        public void A_box_with_blocks_in_it_shrinks_to_its_content()
        {
            Layout layout = Layout.Of("<div style='text-align:center'><span style='display:inline-block;border:1px solid'><div>Table</div><div>12</div></span></div>");
            Assert.Equal(new[] { "Table", "12" }, layout.Lines);
            Near(Paper / 2, layout["Table"].Center, 1.5);
            Assert.DoesNotContain(layout.Shapes, shape => shape.Width > 60);
        }

        [Theory]
        [InlineData("<div>Table 4 <span style='border:1px solid;padding:2px'><b style='background:#000;color:#fff;padding:0 4px'>TAKE AWAY</b></span></div>")]
        [InlineData("<div>Table 4 <span style='border:1px solid;padding:2px'><span style='border:1px solid;padding:2px'>TAKE AWAY</span></span></div>")]
        [InlineData("<div>Table 4 <span style='display:inline-block;border:1px solid'><span style='display:inline-block'>TAKE AWAY</span></span></div>")]
        [InlineData("<div>Table 4 <span style='display:inline-block;border:1px solid'><span style='display:inline-block'>TAKE</span> <span style='display:inline-block'>AWAY</span></span></div>")]
        public void A_box_in_a_box_keeps_its_text(string markup)
        {
            Layout layout = Layout.Of(markup);
            Assert.Equal("Table 4 TAKE AWAY", layout.Text.Replace("  ", " "));
        }

        [Theory]
        [InlineData("<span style='background:#000;color:#fff;padding:2px 8px'>12</span>", 20)]
        [InlineData("<span style='display:inline-block;border:1px solid;padding:2px 8px'>12</span>", 34)] // it has the line height of its own
        public void The_text_stands_in_the_middle_of_its_frame(string box, double height)
        {
            Layout layout = Layout.Of("<div style='font:14px Arial;line-height:2'>Table " + box + "</div>");
            Rect frame = layout.Shapes.First(shape => shape.Height > 10);
            Near(height, frame.Height, 1.5);
            Near(layout["Table"].Baseline, layout["12"].Baseline, 0.5);
            Near((frame.Top + frame.Bottom) / 2 + 6, layout["12"].Baseline, 3); // the middle of the digits
        }

        [Theory]
        [InlineData("<div style='width:300px;margin:20px;padding:15px;font:14px Arial'><div style='font-size:125%;padding-left:6em'>TOTAL<span style='float:right'>$ 1,523.75</span></div></div>", "1,523.75")]
        [InlineData("<div style='padding:0 40px;border:2px solid;font:bold 30px Arial'>1.523,75</div>", "1.523,75")]
        public void Padding_gives_way_before_words_are_cut(string markup, string amount)
        {
            Layout layout = Layout.Of(markup, 181);
            Assert.Contains(layout.Lines, line => line.EndsWith(amount, StringComparison.Ordinal));
            Assert.InRange(layout[amount].Right, 0, 181);
        }

        [Fact]
        public void An_empty_box_is_a_line_to_sign_on()
        {
            Layout layout = Layout.Of("<div>Sign: <span style='display:inline-block;width:120px;border-bottom:1px solid #000'></span></div>");
            Assert.Contains(layout.Shapes, shape => shape.Width > 118 && shape.Width < 122);
            layout = Layout.Of("<div><span style='display:inline-block;width:12px;height:12px;border:1px solid'></span> paid</div>");
            Assert.True(layout["paid"].Left > 14);

            // Alone in its line it leaves room to write.
            layout = Layout.Of("<div>Name: <span style='display:inline-block;width:250px;border-bottom:1px solid #000'></span></div>");
            Assert.True(layout.Shapes.Single(shape => shape.Width > 200).Bottom - layout["Name:"].Baseline > 10);
        }

        [Fact]
        public void A_line_break_behind_a_row_of_boxes_does_not_leave_an_empty_line()
        {
            string row = "<span style='display:inline-block;width:70%'>#</span><span style='display:inline-block;width:30%;text-align:right'>35,00</span><br>";
            Layout layout = Layout.Of("<div>" + row.Replace("#", "Cola") + row.Replace("#", "Bread") + "</div>");
            Assert.Equal(new[] { "Cola  35,00", "Bread  35,00" }, layout.Lines);
            Near(Layout.Of("a<br>b").Height, layout.Height, 1);

            // The second one makes an empty line.
            Near(Layout.Of("a<br><br>b").Height, Layout.Of("<div>" + row + "<br>" + row + "</div>").Height, 1);
        }
    }
}
