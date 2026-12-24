using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Xunit;

namespace PrintHTML.Tests
{
    /// <summary>Checks where the content ends up on the paper.</summary>
    public class RenderingTests
    {
        private const double Paper = Layout.PaperWidth;

        private static void Near(double expected, double actual, double tolerance = 1) => Assert.InRange(actual, expected - tolerance, expected + tolerance);

        // ---------------------------------------------------------------- line tags

        [Fact]
        public void Lines_are_aligned()
        {
            Layout layout = Layout.Of("<L>left\n<C>center\n<R>right");
            Assert.Equal(new[] { "left", "center", "right" }, layout.Lines);
            Near(0, layout["left"].Left);
            Near(Paper / 2, layout["center"].Center);
            Near(Paper, layout["right"].Right);
        }

        [Fact]
        public void Lines_without_a_letter_stand_like_the_text_around_them()
        {
            Layout layout = Layout.Of("<T>first\n<div style=\"text-align:center\">\n<T>bold\n<EB>loud<DB>\n<L>left\n</div>\n<T>last");
            Near(0, layout["first"].Left);
            Near(Paper / 2, layout["bold"].Center);
            Near(Paper / 2, layout["loud"].Center);
            Near(0, layout["left"].Left);
            Near(0, layout["last"].Left);
        }

        [Theory]
        [InlineData("<L>left<C>middle<R>right")]
        [InlineData("<R>right<L>left<C>middle")]
        [InlineData("left<C>middle<R>right")]
        public void Parts_share_a_line(string markup)
        {
            Layout layout = Layout.Of(markup);
            Assert.Single(layout.Lines);
            Near(0, layout["left"].Left);
            Near(Paper / 2, layout["middle"].Center);
            Near(Paper, layout["right"].Right);
        }

        [Fact]
        public void A_centered_part_moves_aside_when_the_left_one_is_long()
        {
            Layout layout = Layout.Of("<L>a rather long text to the left<C>mid<R>end");
            Assert.Equal("a rather long text to the left  mid  end", layout.Text);
        }

        [Fact]
        public void A_long_left_part_wraps_beside_the_price()
        {
            Layout layout = Layout.Of("<L>A product with a name that does not fit on one line<R>1.250,00");
            Assert.Equal(2, layout.Lines.Count);
            Near(Paper, layout["1.250,00"].Right);
            Assert.Equal(layout["A product"].Baseline, layout["1.250,00"].Baseline, 1);
        }

        [Fact]
        public void Forty_two_characters_fill_the_line_and_the_next_one_wraps()
        {
            Assert.Single(Layout.Of("<L>" + new string('X', 42)).Lines);
            Near(Paper, Layout.Of("<L>" + new string('X', 42))["X"].Piece.Edges.Last());
            Assert.Equal(2, Layout.Of("<L>" + new string('X', 43)).Lines.Count);
        }

        [Fact]
        public void Sizes_scale_height_and_width()
        {
            double normal = Layout.Of("<L>MMMM")["MMMM"].Right;
            Layout layout = Layout.Of("<L10>HHHH\n<L01>WWWW\n<L11>BBBB");
            double size = Layout.Of("<L>M")["M"].Piece.FontSize;

            Near(normal, layout["HHHH"].Right, 0.5);
            Near(2 * size, layout["HHHH"].Piece.FontSize, 0.1);
            Near(2 * normal, layout["WWWW"].Right, 0.5);
            Near(size, layout["WWWW"].Piece.FontSize, 0.1);
            Near(2 * normal, layout["BBBB"].Right, 0.5);
            Near(2 * size, layout["BBBB"].Piece.FontSize, 0.1);
        }

        [Fact]
        public void A_part_can_have_a_size_of_its_own()
        {
            Layout layout = Layout.Of("<L>TOTAL<R11>125,00\n<b><C11>big</b>\n<L11>table<R>7");
            double size = layout["TOTAL"].Piece.FontSize;
            Near(2 * size, layout["125,00"].Piece.FontSize, 0.1);
            Near(Paper, layout["125,00"].Right);
            Near(layout["TOTAL"].Baseline, layout["125,00"].Baseline, 0.5);

            Near(2 * size, layout["big"].Piece.FontSize, 0.1);
            Near(Paper / 2, layout["big"].Center);
            Near(2 * size, layout["7"].Piece.FontSize, 0.1); // the size of the line
        }

        [Fact]
        public void Wide_text_wraps_and_long_words_are_split_instead_of_lost()
        {
            Assert.Equal(new[] { "one  two  three  four", "five" }, Layout.Of("<L01>one two three four five").Lines);
            string word = new string('W', 50);
            Layout layout = Layout.Of("<L01>" + word);
            Assert.Equal(word, string.Concat(layout.Lines));
            Assert.All(layout.Shapes, shape => Assert.True(shape.Right <= Paper + 1));
        }

        [Fact]
        public void Bold_tags_work_within_lines_and_across_them()
        {
            Layout layout = Layout.Of("<T>title\n<L>plain\n<EB>on the same line\nstill\n<table><tr><td>cell</td></tr></table>\n<DB>after\n<J><b>x</b>|y");
            Assert.True(layout["title"].Piece.Bold);
            Assert.False(layout["plain"].Piece.Bold);
            Assert.True(layout["on the same line"].Piece.Bold);
            Assert.True(layout["still"].Piece.Bold);
            Assert.True(layout["cell"].Piece.Bold);
            Assert.False(layout["after"].Piece.Bold);
            Assert.True(layout["x"].Piece.Bold);
            Assert.False(layout["y"].Piece.Bold);
        }

        [Theory]
        [InlineData("<F>=", "=")]
        [InlineData("<F>", "-")]
        [InlineData("<F>=-", "=-")]
        [InlineData("<F>*</F>", "*")]
        public void A_fill_line_is_exactly_one_line(string markup, string pattern)
        {
            Layout layout = Layout.Of(markup);
            string line = Assert.Single(layout.Lines);
            Assert.Equal(42, line.Length);
            Assert.StartsWith(pattern + pattern, line);
        }

        [Fact]
        public void Columns_of_neighbouring_lines_line_up()
        {
            Layout layout = Layout.Of("<J:LRR>Item|Qty|Total\n\n<J>Tea|2|30.00\n<J>A longer name|10|1250.00");
            Assert.Equal(3, layout.Lines.Count);
            Near(layout["Qty"].Right, layout["2"].Right);
            Near(layout["Qty"].Right, layout["10"].Right);
            Near(Paper, layout["Total"].Right);
            Near(Paper, layout["1250.00"].Right);
        }

        [Fact]
        public void The_free_space_between_columns_is_the_same()
        {
            Layout layout = Layout.Of("<J>aaaa|bb|cccccc|dd");
            double first = layout["bb"].Left - layout["aaaa"].Right, second = layout["cccccc"].Left - layout["bb"].Right, third = layout["dd"].Left - layout["cccccc"].Right;
            Near(first, second);
            Near(second, third);
            Near(Paper, layout["dd"].Right);
        }

        [Fact]
        public void A_column_that_is_too_long_wraps()
        {
            Layout layout = Layout.Of("<J:LR>A product with a very long name that needs two lines|99.00");
            Assert.Equal(2, layout.Lines.Count);
            Near(Paper, layout["99.00"].Right);
        }

        [Fact]
        public void Columns_may_contain_colons_markup_and_an_escaped_bar()
        {
            Assert.Equal("Time  12:30", Layout.Of("<J>Time | 12:30").Text);
            Assert.Equal("a|b  c", Layout.Of("<J>a&#124;b|c").Text);
        }

        [Fact]
        public void A_box_surrounds_long_text()
        {
            Layout layout = Layout.Of("<BX>This is a very long box text that is certainly longer than the paper width");
            Assert.Equal(2, layout.Lines.Count);
            Near(Paper / 2, layout["This is"].Piece.Edges.First() / 2 + layout["This is"].Piece.Edges.Last() / 2, 5);
            Assert.Contains(layout.Shapes, shape => shape.Width > Paper - 2 && shape.Height > 25);
        }

        [Fact]
        public void Feed_prints_blank_lines()
        {
            double line = Layout.Of("<L>x").Height;
            Near(5 * line, Layout.Of("<L>a\n<FEED:3>\n<L>b").Height, 0.5);
            Near(3 * line, Layout.Of("<L>a\n<FEED>\n<L>b").Height, 0.5);
            Near(3 * line, Layout.Of("<L>a\n<L>\n<L>b").Height, 0.5);
        }

        [Fact]
        public void Text_without_any_tag_keeps_its_lines_and_spaces()
        {
            Layout layout = Layout.Of("Hello\r\n\r\n  World   here\r\nA&B");
            Assert.Equal(new[] { "Hello", "", "  World   here", "A&B" }, layout.Lines.Select(line => line).ToArray());
        }

        [Fact]
        public void Line_tags_work_inside_html_elements()
        {
            Layout layout = Layout.Of("<table><tr><td>\n<L>a\n<R>b\n</td><td>c</td></tr></table>");
            Assert.Equal(2, layout.Lines.Count);
            Assert.True(layout["c"].Left > layout["b"].Right);
        }

        // ---------------------------------------------------------------- tables

        [Fact]
        public void A_table_fills_the_paper_and_long_columns_get_more_room()
        {
            Layout layout = Layout.Of("<table><tr><td>A longer name</td><td>2</td><td align=right>120.00</td></tr></table>");
            Near(0, layout["A longer name"].Left);
            Near(Paper, layout["120.00"].Right);
            Assert.True(layout["2"].Left > Paper / 2);
        }

        [Fact]
        public void Column_widths_are_respected()
        {
            Layout layout = Layout.Of("<table><tr><td width=\"25%\">a</td><td width=\"50%\">b</td><td width=\"25%\">c</td></tr></table>");
            Near(Paper * 0.25, layout["b"].Left);
            Near(Paper * 0.75, layout["c"].Left);

            layout = Layout.Of("<table><tr><td style=\"width:100px\">a</td><td>b</td></tr></table>");
            Near(100, layout["b"].Left);
        }

        [Fact]
        public void Spans_put_the_cells_in_the_right_columns()
        {
            Layout layout = Layout.Of("<table><tr><td>A</td><td>B</td><td>C</td></tr><tr><td colspan=2>TOTAL</td><td>363</td></tr><tr><td rowspan=2>r</td><td>1</td></tr><tr><td>2</td></tr></table>");
            Near(layout["C"].Left, layout["363"].Left);
            Near(layout["B"].Left, layout["1"].Left);
            Near(layout["B"].Left, layout["2"].Left);
        }

        [Fact]
        public void Numbers_in_neighbouring_columns_never_touch()
        {
            Layout layout = Layout.Of("<style>td{padding:0}</style><table><tr><td>A product with a long name</td><td align=right>1</td><td align=right>250,00</td></tr></table>");
            Assert.True(layout["250,00"].Left - layout["1"].Right > 5);
        }

        [Theory]
        [InlineData("100%")]
        [InlineData("99")]
        [InlineData("10")]
        [InlineData("2")]
        public void A_cell_does_not_span_more_columns_than_there_are(string span)
        {
            Layout layout = Layout.Of("<table cellspacing=0 cellpadding=0><tr><td colspan='" + span + "' align=center>title</td></tr><tr><td>name</td><td align=right>12,50</td></tr></table>");
            Near(Paper / 2, layout["title"].Center);
            Near(0, layout["name"].Left);
            Near(Paper, layout["12,50"].Right);
        }

        [Fact]
        public void Nothing_behind_or_below_a_cell_that_spans_all_columns_is_lost()
        {
            const string items = "<tr><td>Tea</td><td>1</td><td align=right>2,50</td></tr>";
            Layout layout = Layout.Of("<table>" + items + "<tr><td colspan='100%'>TOTAL</td><td align=right>9,50</td></tr></table>");
            Near(layout["Tea"].Left, layout["TOTAL"].Left);
            Near(layout["2,50"].Right, layout["9,50"].Right);

            layout = Layout.Of("<table><tr><td colspan='100%' rowspan=3>Title</td></tr>" + items + "</table>");
            Assert.Equal(new[] { "Title", "Tea  1  2,50" }, layout.Lines);
        }

        [Theory]
        [InlineData("<table width=0><tr><td>Product</td><td align=right>12,50</td></tr></table>")]
        [InlineData("<table width='100%'><tr><td width=400>Product</td><td width=200 align=right>12,50</td></tr></table>")]
        [InlineData("<table><tr><td nowrap>Product with a very long name that does not fit</td><td align=right>12,50</td></tr></table>")]
        [InlineData("<style>td{padding:8px 30px}</style><table><tr><td>Product</td><td>Quantity</td><td>12,50</td></tr></table>")]
        [InlineData("<table cellpadding=25><tr><td>Product</td><td>Quantity</td><td>12,50</td></tr></table>")]
        public void Words_stay_whole_in_tables_made_for_the_screen(string markup)
        {
            Layout layout = Layout.All(markup, width: 181, characters: 32).Single();
            Assert.True(layout["Product"].Right < layout["12,50"].Left);
            Near(181, layout["12,50"].Right, 40);
            foreach (string word in new[] { "Quantity", "name" }.Where(markup.Contains)) Assert.True(layout[word].Right < layout["12,50"].Left);
        }

        [Fact]
        public void Widths_in_pixels_are_kept_in_proportion_when_the_paper_is_too_narrow()
        {
            Layout layout = Layout.Of("<table cellspacing=0 cellpadding=0><tr><td width=400>name</td><td width=100>2</td><td width=300>12,50</td></tr></table>");
            Near(layout["2"].Left / 4, layout["12,50"].Left - layout["2"].Left, 12);
            Assert.InRange(layout["2"].Left, Paper * 0.4, Paper * 0.55);
        }

        [Fact]
        public void Borders_are_drawn_once_between_cells()
        {
            Layout layout = Layout.Of("<table border=1><tr><td>a</td><td>b</td></tr><tr><td>c</td><td>d</td></tr></table>");
            Assert.True(layout["a"].Left > 1);
            double left = layout.Shapes.Min(shape => shape.Left), right = layout.Shapes.Max(shape => shape.Right);
            Near(0, left, 0.5);
            Near(Paper, right, 0.5);
            Assert.True(layout["d"].Baseline > layout["b"].Baseline);
        }

        [Theory]
        [InlineData("dashed")]
        [InlineData("dotted")]
        [InlineData("double")]
        public void Patterned_borders_do_not_disturb_the_table(string kind)
        {
            Layout plain = Layout.Of("<table><tr><td>a</td><td align=right>1</td></tr><tr><td>b</td><td align=right>2</td></tr></table>");
            Layout layout = Layout.Of("<style>tr:first-child td{border-bottom:3px " + kind + "}</style><table><tr><td>a</td><td align=right>1</td></tr><tr><td>b</td><td align=right>2</td></tr></table>");
            Assert.Equal(plain.Lines, layout.Lines);
            Near(plain.Height + 3, layout.Height, 0.5);
            Near(plain["2"].Right, layout["2"].Right);
        }

        [Fact]
        public void Head_and_foot_are_printed_in_their_places()
        {
            Assert.Equal(new[] { "head", "body", "foot" }, Layout.Of("<table><tfoot><tr><td>foot<tbody><tr><td>body<thead><tr><th>head</table>").Lines);
        }

        // ---------------------------------------------------------------- blocks, floats, flex, grid

        [Fact]
        public void Margins_collapse_like_in_browsers()
        {
            double line = Layout.Of("<L>x").Height;
            string margin = "style=\"margin:20px 0\"";
            Near(2 * line + 20, Layout.Of($"<div {margin}>a</div><div {margin}>b</div>").Height, 0.5);
            Near(2 * line + 20, Layout.Of($"<div {margin}><div {margin}>a</div></div><div>b</div>").Height, 0.5);
        }

        [Fact]
        public void A_margin_is_not_repeated_after_a_table()
        {
            double line = Layout.Of("<L>x").Height;
            Near(4 * line + 10, Layout.Of("<div style=\"margin-bottom:10px\">a</div><L>b<R>c\n<L>d<R>e\n<L>f").Height, 0.5);
        }

        [Fact]
        public void Blocks_can_be_centered_and_pushed_to_the_right()
        {
            Layout layout = Layout.Of("<div style=\"width:100px;margin:0 auto\">mid</div><div style=\"width:50%;margin-left:auto\">right</div>");
            Near((Paper - 100) / 2, layout["mid"].Left);
            Near(Paper / 2, layout["right"].Left);
        }

        [Fact]
        public void Floats_share_the_line_with_the_text()
        {
            foreach (string markup in new[]
            {
                "<div>Item <span style=\"float:right\">5.00</span></div>",
                "<div><span style=\"float:right\">5.00</span>Item</div>",
                "<div style=\"float:left\">Item</div><div style=\"float:right\">5.00</div>"
            })
            {
                Layout layout = Layout.Of(markup);
                Assert.Equal("Item  5.00", layout.Text);
                Near(Paper, layout["5.00"].Right);
            }
        }

        [Theory]
        [InlineData("space-between", 0, 272)]
        [InlineData("flex-end", 252, 272)]
        [InlineData("center", 126, 146)]
        public void Flex_rows_distribute_their_items(string justify, double left, double right)
        {
            Layout layout = Layout.Of($"<div style=\"display:flex;justify-content:{justify}\"><b>a</b><b>bb</b></div>");
            Near(left, layout["a"].Left, 1.5);
            Near(right, layout["bb"].Right, 1.5);
        }

        [Fact]
        public void Flex_items_grow_and_wrap()
        {
            Layout layout = Layout.Of("<div style=\"display:flex\"><div style=\"flex:1\">a</div><div style=\"flex:3\">b</div></div>");
            Near(Paper / 4, layout["b"].Left);
            layout = Layout.Of("<div style=\"display:flex;flex-wrap:wrap\"><i style=\"width:50%\">1</i><i style=\"width:50%\">2</i><i style=\"width:50%\">3</i></div>");
            Assert.Equal(new[] { "1  2", "3" }, layout.Lines);
        }

        [Fact]
        public void Grids_with_columns_line_up()
        {
            Layout layout = Layout.Of("<div style=\"display:grid;grid-template-columns:1fr auto auto;gap:8px\"><b>Item</b><b>Qty</b><b>Total</b><i>Tea</i><i>2</i><i>1.250,00</i><p style=\"grid-column:1/-1;margin:0\">all</p></div>");
            Assert.Equal(new[] { "Item  Qty  Total", "Tea  2  1.250,00", "all" }, layout.Lines);
            Near(layout["Qty"].Left, layout["2"].Left);
            Near(Paper, layout["1.250,00"].Right);
            layout = Layout.Of("<table style=\"grid-template-columns:auto\"><tr><td></td><td>12,50</td></tr></table>"); // no grid, the word has no meaning here
            Assert.Equal("12,50", layout.Text);

            layout = Layout.Of("<div style=\"display:grid;grid-template-columns:repeat(4,1fr)\"><i>1</i><i>2</i><i>3</i><i>4</i></div>");
            Near(Paper * 0.75, layout["4"].Left);
        }

        [Fact]
        public void Inline_blocks_with_widths_stand_side_by_side()
        {
            Layout layout = Layout.Of("<span style=\"display:inline-block;width:50%\">left</span><span style=\"display:inline-block;width:50%;text-align:right\">right</span>");
            Assert.Single(layout.Lines);
            Near(Paper, layout["right"].Right);
        }

        [Theory]
        [InlineData("<picture w:150 h:150>#", 150, 60)]
        [InlineData("<img width=150 height=150 src=#>", 150, 60)]
        [InlineData("<picture w:300 h:40>#", 100, 40)]
        [InlineData("<picture h:40>#", 100, 40)]
        [InlineData("<picture w:100>#", 100, 40)]
        [InlineData("<img src=#>", Paper, Paper * .4)] // never wider than the paper
        [InlineData("<img src=# style=\"width:50%;height:200px\">", Paper / 2, Paper / 5)]
        [InlineData("<img src=# style=\"max-width:100px;height:100px\">", 100, 40)]
        public void Pictures_keep_their_proportions(string markup, double width, double height)
        {
            Rect picture = Assert.Single(Layout.Of(markup.Replace("#", TestPicture.Address())).Pictures);
            Near(width, picture.Width, 0.5);
            Near(height, picture.Height, 0.5);
        }

        [Fact]
        public void Only_the_first_line_is_indented()
        {
            Layout layout = Layout.Of("<div style=\"text-indent:30px\">The first line starts further to the right than the others<br>second<p>paragraph</p>third</div>");
            Near(30, layout["The"].Left);
            Near(30, layout["paragraph"].Left);
            Assert.Equal(5, layout.Lines.Count);
            foreach (int line in new[] { 1, 2, 4 }) Near(0, layout[layout.Lines[line]].Left);

            Near(Paper / 10, Layout.Of("<p style=\"text-indent:10%\">x</p>")["x"].Left);
            Assert.Single(Layout.Of("<div style=\"float:right\"><p style=\"text-indent:2em\">one two</p></div>").Lines); // There is room for it.
            Near(0, Layout.Of("<div style=\"text-indent:30px\"><table cellpadding=0 cellspacing=0><tr><td>x</td></tr></table></div>")["x"].Left);
        }

        [Fact]
        public void The_first_line_can_hang_out_to_the_left()
        {
            Layout layout = Layout.Of("<div style='margin-left:30px;text-indent:-30px'>2 x A dish with a very long name that needs more than one line</div>");
            Near(0, layout["2 x"].Left);
            Near(30, layout[layout.Lines[1]].Left);
            Near(12, Layout.Of("<div style='padding-left:20px;text-indent:-8px'>x</div>")["x"].Left);
            Near(0, Layout.Of("<div style='text-indent:-99999999px'>x</div>")["x"].Left); // never off the paper
        }

        [Fact]
        public void Lists_have_markers_and_hanging_lines()
        {
            Layout layout = Layout.Of("<ol start=9><li>one</li><li>two is so long that it has to continue on the next line</li></ol><ul><li>dot</li></ul>");
            Assert.Equal("9. one", layout.Lines[0]);
            Assert.StartsWith("10. two", layout.Lines[1]);
            Near(layout["two"].Left, layout["one"].Left);
            Near(layout["two"].Left, layout["next line"].Piece.Edges[0], 1);
            Assert.All(layout.Lines, line => Assert.NotEqual("", line));
        }

        [Theory]
        [InlineData("<ol type=I><li>1</li><li>2</li><li>3</li><li>4</li><li>5</li><li>6</li><li>7</li><li>8</li></ol>", "VIII.")]
        [InlineData("<ul style=\"padding:0;list-style-type:decimal\"><li>x</li></ul>", "1.")]
        [InlineData("<ol start=99><li>x</li><li>y</li></ol>", "100.")]
        [InlineData("<ol><li>x</li><li value=100>y</li></ol>", "100.")]
        public void Markers_are_never_cut_off(string markup, string marker) => Assert.True(Layout.Of(markup)[marker].Left >= 0);

        [Theory]
        [InlineData("<ol><li>one</li><li>two</li><ul><li>nested</li></ul><li>next</li></ol>", "3. next")]
        [InlineData("<ol><li>one</li><br><li>two</li><p>text</p><li>next</li></ol>", "3. next")]
        [InlineData("<ol><li>one</li><li value=7>seven</li><li>next</li></ol>", "8. next")]
        [InlineData("<ol start=3><li>one</li><li>next</li></ol>", "4. next")]
        public void The_numbers_of_a_list_go_on(string markup, string expected) => Assert.Contains(expected, Layout.Of(markup).Lines);

        [Fact]
        public void An_empty_list_item_needs_a_line_for_its_number()
        {
            Layout layout = Layout.Of("<ol><li></li><li><b></b></li><li>x</li></ol>");
            Assert.Equal(new[] { "1.", "2.", "3. x" }, layout.Lines.Select(line => line.Trim()));
        }

        [Fact]
        public void Preformatted_text_keeps_lines_and_tabs()
        {
            Layout layout = Layout.Of("<pre>\na   b\n\tc\n</pre>");
            Assert.Equal(new[] { "a   b", "        c" }, layout.Lines);
        }

        [Fact]
        public void White_space_collapses_in_html()
        {
            Assert.Equal("one two three", Layout.Of("<div>  one \n  two\t<b> three</b>  </div>").Text);
            Assert.Equal(new[] { "a", "b" }, Layout.Of("<div>a<br>  b<br></div>").Lines);
            Assert.Equal("A&B  x", Layout.Of("<div>A&B&nbsp;&nbsp;x</div>").Text);
        }

        [Fact]
        public void Text_styles_reach_the_paper()
        {
            Layout layout = Layout.Of("<div style=\"color:rgb(255,0,0);font-size:20px\">red<b>bold</b><i>slanted</i><mark>marked</mark></div>");
            Assert.Equal(Colors.Red, layout["red"].Piece.Color);
            Near(20, layout["red"].Piece.FontSize, 0.1);
            Assert.True(layout["bold"].Piece.Bold);
            Assert.True(layout["slanted"].Piece.Italic);
            Assert.Equal(Colors.White, layout["marked"].Piece.Color);
        }

        [Theory]
        [InlineData("<div style='background:rgba(0,0,0,.3)'>Total</div>")]
        [InlineData("<table><tr><td style='background:rgba(0,0,0,.3)'>Total</td></tr></table>")]
        [InlineData("<p>a <b style='background:rgba(0,0,0,.3)'>Total</b> b</p>")]
        public void A_background_is_painted_only_once(string markup) => Assert.Single(Layout.Of(markup).Shapes);

        [Fact]
        public void Elements_that_do_not_belong_on_paper_are_not_printed()
        {
            Assert.Equal("a b", Layout.Of("<title>t</title><script>if (a < b) alert('<b>x</b>')</script>a <!-- <b>c</b> --><button>go</button><input value=1><p hidden>h</p><span style=\"display:none\">n</span>b").Text);
        }

        [Fact]
        public void A_rule_and_a_spacer_need_no_content()
        {
            Assert.Contains(Layout.Of("a<hr>b").Shapes, shape => shape.Width > Paper - 1 && Math.Abs(shape.Height - 1) < 0.2);
            Near(30, Layout.Of("<div style=\"height:30px\"></div>").Height, 0.5);
            Near(0, Layout.Of("<div></div><p></p><span> </span>").Height, 0.5);
        }

        [Fact]
        public void Text_transform_follows_the_language()
        {
            string markup = "<style>*{text-transform:uppercase}</style><div>izmir ılık</div>";
            Assert.Equal("IZMIR ILIK", Layout.Of(markup, culture: "en-US").Text);
            Assert.Equal("İZMİR ILIK", Layout.Of(markup, culture: "tr-TR").Text);
            Assert.Equal("İZMİR ILIK", Layout.Of(markup.Replace("<div>", "<div lang=tr>"), culture: "en-US").Text);
            Assert.Equal("IZMIR ILIK", Layout.Of(markup.Replace("<div>", "<div lang=en>"), culture: "tr-TR").Text);
        }

        // ---------------------------------------------------------------- cuts and commands

        [Fact]
        public void A_cut_starts_a_new_receipt()
        {
            List<Layout> parts = Layout.All("<L>kitchen\n<CUT>\n<L>customer\n<cut>");
            Assert.Equal(new[] { "kitchen", "customer" }, parts.Select(part => part.Text));
            Assert.Equal(2, Layout.All("<div>a</div><div style=\"page-break-before:always\">b</div>").Count);
        }

        [Fact]
        public void An_open_box_continues_after_the_cut()
        {
            List<Layout> parts = Layout.All("<div style=\"border:1px solid\">a<CUT>b</div>");
            Assert.Equal(2, parts.Count);
            Assert.All(parts, part => Assert.NotEmpty(part.Shapes));
        }

        [Fact]
        public void A_cut_inside_a_table_waits_for_its_end()
        {
            List<Layout> parts = Layout.All("<table><tr><td>a<CUT></td><td>b</td></tr></table><L>c");
            Assert.Equal(new[] { "a  b", "c" }, parts.Select(part => part.Text));
        }

        [Theory]
        [InlineData("<b style='border:1px solid'>a b<CUT></b>\nc")]
        [InlineData("<div style='display:inline-block'>a<CUT> b</div>\nc")]
        [InlineData("<div style='display:flex'><b style='border:1px solid'>a b<CUT></b></div>\nc")]
        [InlineData("<div><b style='float:right'>a b<CUT></b></div>\nc")]
        public void A_cut_inside_a_framed_text_waits_for_its_end(string markup)
            => Assert.Equal(new[] { "a b", "c" }, Layout.All(markup).Select(part => part.Text));

        [Fact]
        public void The_preview_shows_cuts_as_lines()
        {
            Layout layout = Layout.All("<L>a\n<CUT>\n<L>b", preview: true).Single();
            Assert.Equal(new[] { "a", "b" }, layout.Lines);
            Assert.NotEmpty(layout.Shapes);
        }

        [Fact]
        public void Commands_are_sent_at_the_right_time_and_print_nothing()
        {
            Sta.Run(() =>
            {
                var segments = Layout.Segments("<BEEP>\n<L>text\n<RAW:1B 70 01>\n<CASHDRAWER:2>\n<CUT>\n<L>next");
                Assert.Equal(new byte[] { 0x1B, 0x70, 1 }, segments[0].Before[0].Take(3)); // the drawer comes first
                Assert.Equal(0x1B, segments[0].Before[1][0]);
                Assert.Equal(new byte[] { 0x1B, 0x70, 1 }, segments[0].After.Single());
                Assert.True(segments[0].Cut);
                Assert.False(segments[1].Cut);
                Assert.Empty(segments[1].Before);

                var only = Assert.Single(Layout.Segments("<CASHDRAWER>"));
                Assert.False(only.HasContent);
                Assert.Single(only.Before);
            });
        }

        // ---------------------------------------------------------------- other scripts

        [Fact]
        public void Large_words_of_another_direction_keep_their_order()
        {
            Layout layout = Layout.Of("<C10>\u05D0\u05D7\u05EA \u05E9\u05EA\u05D9\u05D9\u05DD \u05E9\u05DC\u05D5\u05E9"); // one two three in Hebrew
            Assert.True(layout["\u05D0\u05D7\u05EA"].Left > layout["\u05E9\u05EA\u05D9\u05D9\u05DD"].Left);
            Assert.True(layout["\u05E9\u05EA\u05D9\u05D9\u05DD"].Left > layout["\u05E9\u05DC\u05D5\u05E9"].Left);

            layout = Layout.Of("<div dir=rtl>\n<C10>one two three\n</div>");
            Assert.True(layout["one"].Left < layout["two"].Left);
            Assert.True(layout["two"].Left < layout["three"].Left);
        }

        [Fact]
        public void Chinese_text_wraps_between_any_two_characters()
        {
            string name = string.Concat(Enumerable.Repeat("\u5BAB\u4FDD\u9E21\u4E01", 16));
            Layout layout = Layout.Of("<div style='display:flex;justify-content:space-between'><div>" + name + "</div><div>125,00</div></div>");
            Near(Paper, layout["125,00"].Right);
            Assert.True(layout.Lines.Count > 1);
            Assert.Equal(name, string.Concat(layout.Lines).Replace("125,00", "").Replace(" ", ""));
        }

        // ---------------------------------------------------------------- right-to-left text

        [Fact]
        public void Lines_columns_and_flex_items_start_at_the_right()
        {
            Layout layout = Layout.Of("<html dir=rtl><p style='margin:0'>line</p>\n<J>first|second|last\n<div style='display:flex;justify-content:space-between'><i>one</i><b>two</b></div>\n<T>title</html>");
            Near(Paper, layout["line"].Right);
            Near(Paper, layout["first"].Right);
            Near(0, layout["last"].Left);
            Near(Paper, layout["one"].Right);
            Near(0, layout["two"].Left);
            Near(Paper, layout["title"].Right);
        }

        [Fact]
        public void Left_and_right_keep_their_meaning_in_right_to_left_text()
        {
            Layout layout = Layout.Of("<div dir=rtl>\n<L>L<C>C<R>R\n<div><i style='float:left'>fl</i><i style='float:right'>fr</i></div><div style='margin-right:20px;padding-right:15px'>box</div>"
                + "<table width='100%' style='border-spacing:0'><tr><td style='padding-right:7px'><div style='margin-right:20px;padding-right:15px'>cell</div></td><td width=50>x</td></tr></table>"
                + "<ul style='margin:0;padding:0 30px 0 0'><li><div style='margin-right:20px'>item</div></li></ul></div>");
            Near(0, layout["L"].Left);
            Near(Paper / 2, layout["C"].Center);
            Near(Paper, layout["R"].Right);
            Near(0, layout["fl"].Left);
            Near(Paper, layout["fr"].Right);
            Near(Paper - 35, layout["box"].Right);
            Near(Paper - 42, layout["cell"].Right);
            Near(Paper - 50, layout["item"].Right);
        }

        [Fact]
        public void Borders_stay_on_their_side_in_right_to_left_tables()
        {
            Layout layout = Layout.Of("<table dir=rtl width='100%' style='border-collapse:collapse'><tr><td style='border-right:4px solid'>a</td><td style='border-left:2px solid'>b</td></tr></table>");
            Assert.Contains(layout.Shapes, shape => shape.Width < 5 && Math.Abs(shape.Right - Paper) < 1);
            Assert.Contains(layout.Shapes, shape => shape.Width < 3 && shape.Left < 1);
            Assert.True(layout["b"].Right < layout["a"].Left);
        }

        [Fact]
        public void List_markers_stand_at_the_right_in_right_to_left_text()
        {
            Layout layout = Layout.Of("<ol dir=rtl><li>one<li>two</ol>");
            Assert.True(layout["1"].Left > layout["one"].Right);
            Assert.True(layout["1"].Right <= Paper + 1);
        }

        [Fact]
        public void Narrow_boxes_stand_at_the_right_in_right_to_left_text()
        {
            Layout layout = Layout.Of("<div dir=rtl><div style='width:100px'>right</div><div style='width:100px;margin-right:auto'>left</div><div style='width:100px;margin:0 auto'>center</div></div>");
            Near(Paper, layout["right"].Right);
            Near(100, layout["left"].Right);
            Near(Paper / 2 + 50, layout["center"].Right);

            layout = Layout.Of("<div dir=rtl style='display:flex'><div>one</div><div style='margin-left:auto'>two</div></div>");
            Near(Paper, layout["one"].Right);
            Near(layout["one"].Left, layout["two"].Right);
        }
    }
}
