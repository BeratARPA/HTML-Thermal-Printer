using System.Linq;
using System.Windows;
using PrintHTML.Core.Rendering;
using Xunit;

namespace PrintHTML.Tests
{
    /// <summary>Large letters on narrow paper: part of an amount reads like another amount, so it must never be cut when it has room on a line.</summary>
    public class AmountTests
    {
        private const string Amount = "12.345,67";

        [Theory]
        [InlineData("<div style='font:bold #px Arial'>TOPLAM<span style='float:right'>12.345,67</span></div>")]
        [InlineData("<div style='font:bold #px Arial'><span style='float:right'>12.345,67</span>TOPLAM</div>")]
        [InlineData("<div style='font:bold #px Arial'><div style='float:left'>TOPLAM</div><div style='float:right'>12.345,67</div></div>")]
        [InlineData("<div style='font:bold #px Arial'>\n<L>TOPLAM<R>12.345,67\n</div>")]
        [InlineData("<div style='font:bold #px Arial'>\n<L>TOPLAM<C>TL<R>12.345,67\n</div>")]
        [InlineData("<div style='font:bold #px Arial;position:relative'>TOPLAM<span style='position:absolute;right:0'>12.345,67</span></div>")]
        [InlineData("<div style='font:bold #px Arial;display:flex;justify-content:space-between'><span>TOPLAM</span><span>12.345,67</span></div>")]
        [InlineData("<div style='font:bold #px Arial;display:flex'><span style='flex:1'>TOPLAM</span><span>12.345,67</span></div>")]
        [InlineData("<div style='font:bold #px Arial;display:flex'><span>TOPLAM</span><span style='margin-left:auto'>12.345,67</span></div>")]
        [InlineData("<div style='font:bold #px Arial;display:flex'><div style='width:50%'>TOPLAM</div><div style='width:50%;text-align:right'>12.345,67</div></div>")]
        [InlineData("<div style='font:bold #px Arial'><div style='display:inline-block;width:49%'>TOPLAM</div><div style='display:inline-block;width:49%;text-align:right'>12.345,67</div></div>")]
        public void A_total_and_its_amount_stand_on_two_lines_before_one_of_them_is_cut(string markup) => Check(markup, "TOPLAM", 0);

        [Theory]
        [InlineData("<div style='font:bold #px Arial;display:flex'><div style='width:20px'>3</div><div style='flex:1'>Schokoladenkuchen</div><div>12.345,67</div></div>")]
        [InlineData("<div style='font:bold #px Arial;display:grid;grid-template-columns:1fr auto'><div>TOPLAM</div><div style='text-align:right'>12.345,67</div></div>")]
        [InlineData("<table width='100%' style='font:bold #px Arial'><tr><td>TOPLAM</td><td align=right>12.345,67</td></tr></table>")]
        [InlineData("<table width='100%' style='font:bold #px Arial'><tr><td width='50%'>TOPLAM</td><td width='50%' align=right>12.345,67</td></tr></table>")]
        [InlineData("<table width='100%' border=1 cellpadding=4 style='font:bold #px Arial'><tr><td>TOPLAM</td><td align=right>12.345,67</td></tr></table>")]
        [InlineData("<div style='font:bold #px Arial'>\n<J>TOPLAM|12.345,67\n</div>")]
        [InlineData("<table width='100%' style='font:bold #px Arial;white-space:nowrap'><tr><td>Cola Zero 330 ml</td><td align=right>12.345,67</td></tr></table>")]
        [InlineData("<div style='font:bold #px Arial;display:flex'><span style='flex:1'>SKU-00012-RED-XL-2026-SPECIAL</span><span>12.345,67</span></div>")]
        public void In_columns_the_words_beside_an_amount_are_cut_first(string markup) => Check(markup, "", 2); // but they keep room for two letters

        [Theory]
        [InlineData("<div style='display:flex'><div style='flex:1'>Tea</div><div style='width:30px;text-align:right'>12.345,67</div></div>")]
        [InlineData("<div style='display:flex'><div style='flex:1'>Tea</div><div style='flex:0 0 30px'>12<i>.345</i>,67</div></div>")]
        [InlineData("<div>Tea<div style='float:right;width:30px'>12.345,67</div></div>")]
        [InlineData("<div>Tea <span style='display:inline-block;width:30px'>12.345,67</span></div>")]
        [InlineData("<div>Tea</div><div style='width:30px;margin-left:auto'>12.345,67</div>")]
        public void A_column_that_is_too_narrow_gets_wider(string markup) => Assert.EndsWith(Amount, Layout.Of(markup).Lines.Last());

        [Fact]
        public void Words_give_way_before_amounts_touch_each_other()
        {
            Layout layout = Layout.Of("<div style='display:flex;justify-content:space-between'><div>12x</div><div>Schokoladenkuchen</div><div>1.234,50</div><div>12.345,67</div></div>");
            Assert.StartsWith("12x  Schokolade", layout.Lines[0]);
            Assert.EndsWith("  1.234,50  12.345,67", layout.Lines[0]);

            // There is still room at the right.
            layout = Layout.Of("<div style='display:flex'><div style='width:20px'>1.234,50</div><div style='width:20px;text-align:right'>12.345,67</div></div>");
            Assert.Equal("1.234,50  12.345,67", layout.Text);

            // Words keep room for a few letters. When even that is too much, everything gets narrower.
            layout = Layout.Of("<div style='display:flex;font-size:20px'><div style='flex:1'>Kuchen</div><div>1.234,50</div><div>12.345,67</div></div>", 181);
            Assert.True(layout["Ku"].Right > layout["Ku"].Left);
        }

        private static void Check(string markup, string word, double lettersBeside)
        {
            foreach (double width in new[] { 181.0, Layout.PaperWidth })
                for (int size = 12; Measure(size) + lettersBeside * size < width - 16; size += 4)
                {
                    Layout layout = Layout.Of(markup.Replace("#", size.ToString()), width);
                    Assert.True(layout.Lines.Any(line => line.EndsWith(Amount)) && layout.Text.Contains(word), size + "px on " + width + ":\n" + layout.Text);
                    Assert.InRange(layout[Amount].Right, width - 12, width + 0.5);
                }
        }

        private static double Measure(double size) => Sta.Run(() => FontMetrics.Measure(Amount, "Arial", size, FontWeights.Bold, FontStyles.Normal));
    }
}
