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
        public void A_total_and_its_amount_stand_on_two_lines_before_one_of_them_is_cut(string markup) => Check(markup, "TOPLAM");

        [Theory]
        [InlineData("<div style='font:bold #px Arial;display:flex'><div style='width:20px'>3</div><div style='flex:1'>Schokoladenkuchen</div><div>12.345,67</div></div>")]
        [InlineData("<div style='font:bold #px Arial;display:grid;grid-template-columns:1fr auto'><div>TOPLAM</div><div style='text-align:right'>12.345,67</div></div>")]
        [InlineData("<table width='100%' style='font:bold #px Arial'><tr><td>TOPLAM</td><td align=right>12.345,67</td></tr></table>")]
        [InlineData("<table width='100%' style='font:bold #px Arial'><tr><td width='50%'>TOPLAM</td><td width='50%' align=right>12.345,67</td></tr></table>")]
        [InlineData("<table width='100%' border=1 cellpadding=4 style='font:bold #px Arial'><tr><td>TOPLAM</td><td align=right>12.345,67</td></tr></table>")]
        [InlineData("<div style='font:bold #px Arial'>\n<J>TOPLAM|12.345,67\n</div>")]
        public void In_columns_the_words_beside_an_amount_are_cut_first(string markup) => Check(markup, "");

        private static void Check(string markup, string word)
        {
            foreach (double width in new[] { 181.0, Layout.PaperWidth })
                for (int size = 12; Measure(size) < width - 16; size += 4)
                {
                    Layout layout = Layout.Of(markup.Replace("#", size.ToString()), width);
                    Assert.True(layout.Lines.Any(line => line.EndsWith(Amount)) && layout.Text.Contains(word), size + "px on " + width + ":\n" + layout.Text);
                    Assert.InRange(layout[Amount].Right, width - 12, width + 0.5);
                }
        }

        private static double Measure(double size) => Sta.Run(() => FontMetrics.Measure(Amount, "Arial", size, FontWeights.Bold, FontStyles.Normal));
    }
}
