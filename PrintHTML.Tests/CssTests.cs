using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PrintHTML.Core.Markup;
using PrintHTML.Core.Rendering;
using Xunit;

namespace PrintHTML.Tests
{
    public class CssTests
    {
        private const double FontSize = 10;
        private const double Paper = 200;

        /// <summary>The style of the element with id="x"; the base font has 10 pixels and the paper 200.</summary>
        private static ComputedStyle Style(string markup)
        {
            HtmlDocument document = HtmlParser.Parse(markup);
            StyleResolver.Apply(document, "Consolas", FontSize, Paper);
            return All(document.Root).Single(node => node["id"] == "x").Style;
        }

        private static IEnumerable<HtmlNode> All(HtmlNode node) => node.Children.SelectMany(All).Concat(new[] { node });

        private static ComputedStyle Inline(string css) => Style("<div id=x style=\"" + css + "\">t</div>");

        // ---------------------------------------------------------------- selectors and cascade

        [Theory]
        [InlineData("p", true)]
        [InlineData("P", true)]
        [InlineData("*", true)]
        [InlineData(".a", true)]
        [InlineData(".a.b", true)]
        [InlineData(".a.c", false)]
        [InlineData("p.a#x", true)]
        [InlineData("#x", true)]
        [InlineData("#y", false)]
        [InlineData("div p", true)]
        [InlineData("section p", true)]
        [InlineData("div > p", true)]
        [InlineData("section > p", false)]
        [InlineData("section>div>p", true)]
        [InlineData("section > div p", true)]
        [InlineData("i + p", true)]
        [InlineData("b + p", false)]
        [InlineData("[title]", true)]
        [InlineData("p[title=hi]", true)]
        [InlineData("p[title=\"hi\"]", true)]
        [InlineData("[title=ho]", false)]
        [InlineData("p:last-child", true)]
        [InlineData("p:first-child", false)]
        [InlineData("p:nth-child(2)", true)]
        [InlineData("p:nth-child(even)", true)]
        [InlineData("p:nth-child(odd)", false)]
        [InlineData("p:nth-child(2n+1)", false)]
        [InlineData("p:not(.c)", true)]
        [InlineData("p:not(.a)", false)]
        [InlineData("h1, p", true)]
        [InlineData("h1, h2", false)]
        [InlineData(":root p", true)]
        [InlineData("body p", true)]
        [InlineData("html > body p", true)]
        [InlineData("p:hover", false)]
        [InlineData("p::before", false)]
        [InlineData("p >", false)]
        [InlineData("> p", false)]
        public void Selectors(string selector, bool matches)
        {
            ComputedStyle style = Style("<style>" + selector + "{color:#f00}</style><section><div><i>s</i><p class='a b' id=x title=hi>t</p></div></section>");
            Assert.Equal(matches ? Colors.Red : Colors.Black, style.Color);
        }

        [Theory]
        [InlineData("p{color:red} p{color:blue}", "blue")]
        [InlineData("p.a{color:red} p{color:blue}", "red")]
        [InlineData("#x{color:red} p.a.b{color:blue}", "red")]
        [InlineData("p{color:red !important} #x{color:blue}", "red")]
        [InlineData("p{color:red;color:blue}", "blue")]
        [InlineData("p{color:red;color:nonsense}", "red")]
        [InlineData("p{color:red} @media screen{p{color:blue}}", "red")]
        [InlineData("p{color:red} @media print{p{color:blue}}", "blue")]
        [InlineData("p{color:red} @media print and (max-width:300px){p{color:blue}}", "blue")]
        [InlineData("p{color:red} @media (min-width:300px){p{color:blue}}", "red")]
        [InlineData("@import url(x.css); @font-face{font-family:x} @page{margin:0} p{color:red}", "red")]
        [InlineData("/* p{color:blue} */ p{color:red} /* open", "red")]
        [InlineData("p{color:red", "red")]
        [InlineData("div{color:red}", "red")]
        [InlineData("}} p{color:red}", "black")]
        [InlineData("<!-- p{color:red} -->", "red")]
        public void Cascade(string css, string color)
        {
            ComputedStyle style = Style("<style>" + css + "</style><div><p class='a b' id=x>t</p></div>");
            Assert.Equal((Color)ColorConverter.ConvertFromString(color), style.Color);
        }

        [Fact]
        public void The_style_attribute_wins_unless_the_rule_is_important()
        {
            Assert.Equal(Colors.Blue, Style("<style>#x{color:red}</style><p id=x style='color:blue'>t").Color);
            Assert.Equal(Colors.Red, Style("<style>#x{color:red!important}</style><p id=x style='color:blue'>t").Color);
        }

        [Fact]
        public void Variables_are_inherited_and_have_fallbacks()
        {
            Assert.Equal(Colors.Red, Style("<style>:root{--main: red} p{color:var(--main)}</style><p id=x>t").Color);
            Assert.Equal(Colors.Blue, Style("<style>:root{--main: red} div{--main:var(--other);--other:blue} p{color:var(--main)}</style><div><p id=x>t</div>").Color);
            Assert.Equal(Colors.Blue, Inline("color:var(--none, blue)").Color);
            Assert.Equal(Colors.Black, Inline("color:var(--none)").Color);
            Assert.Equal(Colors.Black, Inline("--a:var(--b);--b:var(--a);color:var(--a)").Color);
            Assert.Equal(12, Inline("--p:6px 12px;padding:var(--p)").PaddingLeft!.Value.Resolve(0));
        }

        [Fact]
        public void Inherit_and_initial_work()
        {
            Assert.Equal(Colors.Red, Style("<style>p{color:blue}</style><div style='color:red'><p id=x style='color:inherit'>t</div>").Color);
            Assert.Equal(Colors.Black, Style("<div style='color:red'><p id=x style='color:initial'>t</div>").Color);
        }

        // ---------------------------------------------------------------- values

        [Theory]
        [InlineData("#f00", 255, 255, 0, 0)]
        [InlineData("#FF0000", 255, 255, 0, 0)]
        [InlineData("#f008", 0x88, 255, 0, 0)]
        [InlineData("red", 255, 255, 0, 0)]
        [InlineData("DarkSlateGrey", 255, 47, 79, 79)]
        [InlineData("rgb(255,0,0)", 255, 255, 0, 0)]
        [InlineData("rgb(100% 0% 0% / 50%)", 128, 255, 0, 0)]
        [InlineData("rgba(1, 2, 3, 0.5)", 128, 1, 2, 3)]
        [InlineData("hsl(120, 100%, 50%)", 255, 0, 255, 0)]
        [InlineData("hsl(240deg 100% 50%)", 255, 0, 0, 255)]
        public void Colors_are_read(string text, int alpha, int red, int green, int blue)
        {
            Assert.True(CssValue.TryColor(text, out Color? color));
            Assert.Equal(Color.FromArgb((byte)alpha, (byte)red, (byte)green, (byte)blue), color);
        }

        [Theory]
        [InlineData("")]
        [InlineData("ab")]
        [InlineData("#12")]
        [InlineData("#ggg")]
        [InlineData("rgb(1,2)")]
        [InlineData("rgb(")]
        [InlineData("hsl(a,b,c)")]
        [InlineData("{x}")]
        public void Wrong_colors_are_ignored(string text) => Assert.False(CssValue.TryColor(text, out _));

        [Theory]
        [InlineData("12px", 12)]
        [InlineData("12", 12)]
        [InlineData("1in", 96)]
        [InlineData("25.4mm", 96)]
        [InlineData("2.54cm", 96)]
        [InlineData("72pt", 96)]
        [InlineData("6pc", 96)]
        [InlineData("2em", 20)]
        [InlineData("2rem", 32)]
        [InlineData("50%", 50)]
        [InlineData("10vw", 20)]
        [InlineData(" 1.5EM ", 15)]
        [InlineData("-5px", 0)]
        public void Lengths_are_read(string text, double pixels)
        {
            Assert.True(CssValue.TryLength(text, 10, 16, 200, out Length length));
            Assert.Equal(pixels, length.Resolve(100), 3);
        }

        [Theory]
        [InlineData("1,5px")]
        [InlineData("abc")]
        [InlineData("px")]
        [InlineData("12 px")]
        [InlineData("NaN")]
        [InlineData("1e400px")]
        [InlineData("calc(1px + 2px)")]
        public void Wrong_lengths_are_ignored(string text) => Assert.False(CssValue.TryLength(text, 10, 16, 200, out _));

        [Theory]
        [InlineData("Arial", "Arial, Consolas")]
        [InlineData("'Courier New', monospace", "Courier New, Consolas")]
        [InlineData("\"Segoe UI\", sans-serif", "Segoe UI, Arial, Consolas")]
        [InlineData("file:///c:/x.ttf#Evil, Arial", "Arial, Consolas")]
        [InlineData("\\\\server\\share\\#x, serif", "Times New Roman, Consolas")]
        public void Font_names_are_cleaned(string text, string expected)
        {
            Assert.True(CssValue.TryFontFamily(text, "Consolas", out string family));
            Assert.Equal(expected, family);
        }

        [Theory]
        [InlineData("font-size:1.5em", 15)]
        [InlineData("font-size:150%", 15)]
        [InlineData("font-size:x-large", 15)]
        [InlineData("font-size:larger", 12)]
        [InlineData("font:bold 18px/1.5 Arial, sans-serif", 18)]
        [InlineData("font:700 12px Arial", 12)]
        [InlineData("font-size:99999px", 500)]
        [InlineData("font-size:0", 1)]
        [InlineData("font-size:big", 10)]
        public void Font_sizes(string css, double expected) => Assert.Equal(expected, Inline(css).FontSize, 3);

        [Fact]
        public void The_font_shorthand_sets_everything()
        {
            ComputedStyle style = Inline("font:italic bold 18px/1.5 'Courier New', serif");
            Assert.Equal(FontStyles.Italic, style.FontStyle);
            Assert.Equal(FontWeights.Bold, style.FontWeight);
            Assert.Equal(27, style.EffectiveLineHeight, 3);
            Assert.Equal("Courier New, Times New Roman, Consolas", style.FontFamily);
        }

        [Theory]
        [InlineData("bold", 700)]
        [InlineData("bolder", 700)]
        [InlineData("600", 600)]
        [InlineData("normal", 400)]
        [InlineData("lighter", 100)]
        [InlineData("fat", 400)]
        public void Font_weights(string value, int expected) => Assert.Equal(expected, Inline("font-weight:" + value).FontWeight.ToOpenTypeWeight());

        [Fact]
        public void Em_lengths_use_the_font_size_of_the_element_even_when_it_comes_later()
        {
            ComputedStyle style = Inline("padding:1em 2em;font-size:20px");
            Assert.Equal(20, style.PaddingTop!.Value.Resolve(0));
            Assert.Equal(40, style.PaddingRight!.Value.Resolve(0));
        }

        [Theory]
        [InlineData("margin:1px 2px 3px 4px", 1, 2, 3, 4)]
        [InlineData("margin:1px 2px 3px", 1, 2, 3, 2)]
        [InlineData("margin:1px 2px", 1, 2, 1, 2)]
        [InlineData("margin:1px", 1, 1, 1, 1)]
        [InlineData("margin:1px;margin-left:9px", 1, 1, 1, 9)]
        [InlineData("margin:10%", 20, 20, 20, 20)]
        [InlineData("margin:-5px", 0, 0, 0, 0)]
        public void Margins(string css, double top, double right, double bottom, double left)
        {
            ComputedStyle style = Inline(css);
            Assert.Equal(new[] { top, right, bottom, left }, new[] { style.MarginTop, style.MarginRight, style.MarginBottom, style.MarginLeft }.Select(margin => margin.Resolve(Paper)));
        }

        [Theory]
        [InlineData("border:1px solid #f00", "Solid", 1)]
        [InlineData("border:dashed thin", "Dashed", 1)]
        [InlineData("border:solid", "Solid", 3)]
        [InlineData("border:1px", "None", 0)]
        [InlineData("border:1px solid;border-style:dotted", "Dotted", 1)]
        [InlineData("border:1px solid;border-width:2px 2px", "Solid", 2)]
        [InlineData("border:1px solid;border:none", "None", 0)]
        [InlineData("border:1px solid;border:0", "None", 0)]
        [InlineData("border-bottom:2px solid;border-bottom-style:double", "Double", 2)]
        public void Borders(string css, string kind, double width)
        {
            BorderSide side = Inline(css).BorderBottom;
            Assert.Equal(width, side.Width);
            if (width > 0) Assert.Equal(kind, side.Kind.ToString());
        }

        [Theory]
        [InlineData("border-radius:8px")]
        [InlineData("border-top-left-radius:8px")]
        public void A_radius_is_no_border(string css)
        {
            ComputedStyle style = Inline(css);
            Assert.DoesNotContain(new[] { style.BorderLeft, style.BorderTop, style.BorderRight, style.BorderBottom }, side => side.IsVisible);
        }

        [Fact]
        public void Text_in_a_line_has_no_size_of_its_own()
        {
            const string Size = "width:50px;min-width:50px;max-width:50px;height:50px";
            Assert.True(Style("<span id=x style='" + Size + "'>t</span>").Width.IsAuto);
            Assert.Equal(0, Style("<span id=x style='" + Size + "'>t</span>").MinWidth.Resolve(Paper));
            Assert.Equal(50, Style("<span id=x style='display:inline-block;" + Size + "'>t</span>").Width.Resolve(Paper));
            Assert.Equal(50, Style("<img id=x style='" + Size + "'>").Width.Resolve(Paper));
        }

        [Theory]
        [InlineData("position:absolute;right:0", "Right")]
        [InlineData("position:absolute;left:0;right:0", "None")]
        [InlineData("position:relative;right:5px", "None")]
        public void Only_elements_that_stand_at_the_right_edge_float(string css, string expected) => Assert.Equal(expected, Inline(css).Float.ToString());

        [Fact]
        public void Html_attributes_work_and_are_weaker_than_css()
        {
            Assert.Equal(TextAlignment.Right, Style("<table><tr><td id=x align=right>t</table>").TextAlign);
            Assert.Equal(TextAlignment.Center, Style("<style>td{text-align:center}</style><table><tr><td id=x align=right>t</table>").TextAlign);
            Assert.Equal(Colors.Red, Style("<font id=x color=red>t</font>").Color);
            Assert.Equal(12, Style("<font id=x size=4>t</font>").FontSize, 3);
            Assert.Equal(Colors.Red, Style("<table id=x bgcolor='#ff0000'></table>").Background);
        }

        [Fact]
        public void Left_and_right_stay_physical_in_right_to_left_text()
        {
            // In WPF "Left" means the side where the text starts.
            Assert.Equal(TextAlignment.Left, Inline("direction:rtl").TextAlign);
            Assert.Equal(TextAlignment.Right, Inline("text-align:left;direction:rtl").TextAlign);
            Assert.Equal(TextAlignment.Left, Inline("text-align:right;direction:rtl").TextAlign);
        }

        // ---------------------------------------------------------------- column widths

        private static ColumnSize Column(double min, double max, string? width = null, double grow = 0)
        {
            var size = new ColumnSize(min, max) { Grow = grow };
            if (width != null && CssValue.TryLength(width, 10, 10, 100, out Length length)) size.Width = length;
            return size;
        }

        private static void Equal(double[] expected, double[] actual)
        {
            Assert.Equal(expected.Length, actual.Length);
            for (int i = 0; i < expected.Length; i++) Assert.Equal(expected[i], actual[i], 3);
        }

        [Fact]
        public void Table_columns_share_the_width()
        {
            Equal(new[] { 75.0, 25 }, ColumnLayout.Fill(new[] { Column(5, 30), Column(5, 10) }, 100));
            Equal(new[] { 20.0, 80 }, ColumnLayout.Fill(new[] { Column(5, 30, "20px"), Column(5, 10) }, 100));
            Equal(new[] { 25.0, 75 }, ColumnLayout.Fill(new[] { Column(5, 30, "25%"), Column(5, 10, "75%") }, 100));
            Equal(new[] { 60.0, 40 }, ColumnLayout.Fill(new[] { Column(5, 5, "30%"), Column(5, 5, "20%") }, 100));
            Equal(new[] { 0.0 }.Select(_ => 100.0).ToArray(), ColumnLayout.Fill(new[] { Column(0, 0) }, 100));
        }

        [Fact]
        public void Columns_in_fr_units_get_the_rest()
        {
            Equal(new[] { 60.0, 10, 30 }, ColumnLayout.Fill(new[] { Column(5, 90, grow: 2), Column(5, 10), Column(5, 20, grow: 1) }, 100));
            Equal(new[] { 50.0, 50 }, ColumnLayout.Fill(new[] { Column(5, 90, grow: 1), Column(5, 6, grow: 1) }, 100));
        }

        [Fact]
        public void Columns_shrink_to_their_longest_words_first()
        {
            Equal(new[] { 80.0, 20 }, ColumnLayout.Fill(new[] { Column(30, 200), Column(20, 20) }, 100));
            // Not even the longest words fit: the price stays whole.
            Equal(new[] { 80.0, 20 }, ColumnLayout.Fill(new[] { Column(300, 300), Column(20, 20) }, 100));
            // The widest columns give way first, however many there are.
            Equal(new[] { 35.0, 35, 20, 10 }, ColumnLayout.Fill(new[] { Column(10, 80), Column(10, 60), Column(20, 20), Column(10, 10) }, 100));
        }

        [Fact]
        public void Empty_room_goes_before_any_text_has_to_wrap()
        {
            Equal(new[] { 60.0, 40 }, ColumnLayout.Fit(new[] { Column(5, 20, "100px"), Column(5, 20, "60px") }, 100)); // half of the empty room is left
            Equal(new[] { 70.0, 30 }, ColumnLayout.Fit(new[] { Column(5, 10, "130px"), Column(30, 30) }, 100));
        }

        [Fact]
        public void The_margins_of_an_item_are_added_to_its_width()
        {
            ColumnSize item = Column(15, 20, "48%");
            item.Margins = 4;
            Equal(new[] { 52.0, 48 }, ColumnLayout.Fit(new[] { item, Column(5, 20, "48%") }, 100));
        }

        [Fact]
        public void Growing_columns_are_never_narrower_than_their_words()
        {
            double[] Grow(double[] shares, params ColumnSize[] columns)
            {
                double[] widths = ColumnLayout.Fit(columns, 100);
                ColumnLayout.Grow(widths, columns, shares, 100);
                return widths;
            }
            Equal(new[] { 80.0, 20 }, Grow(new[] { 1.0, 0 }, Column(5, 30), Column(20, 20)));
            Equal(new[] { 25.0, 75 }, Grow(new[] { 1.0, 3 }, Column(5, 30, "0px"), Column(5, 30, "0px")));
            Equal(new[] { 40.0, 60 }, Grow(new[] { 1.0, 9 }, Column(40, 40, "0px"), Column(5, 30, "0px")));
            Equal(new[] { 10.0, 20 }, Grow(new[] { 0.0, 0 }, Column(5, 10), Column(5, 20)));
        }

        [Fact]
        public void Justified_columns_have_equal_gaps()
        {
            Equal(new[] { 40.0, 50, 10 }, ColumnLayout.Justify(new[] { Column(10, 10), Column(20, 20), Column(10, 10) }, 100));
            Equal(new[] { 100.0 }, ColumnLayout.Justify(new[] { Column(10, 10) }, 100));
        }
    }
}
