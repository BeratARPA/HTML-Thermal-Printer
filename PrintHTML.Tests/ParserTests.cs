using System.Linq;
using System.Text;
using PrintHTML.Core.Markup;
using Xunit;

namespace PrintHTML.Tests
{
    /// <summary>Checks how HTML and line tags are read. The tree is written as name[children], text in quotes.</summary>
    public class ParserTests
    {
        private static string Tree(string markup)
        {
            HtmlNode root = HtmlParser.Parse(markup).Root;
            HtmlNode html = root.Children.Single(node => node.Name == "html");
            HtmlNode body = html.Children.Single(node => node.Name == "body");
            return string.Join(" ", body.Children.Where(node => !node.IsBlankText).Select(Describe));
        }

        private static string Describe(HtmlNode node)
        {
            if (node.IsText) return "'" + node.Text.Replace("\n", "~") + "'";
            string content = string.Join(" ", node.Children.Where(child => !child.IsBlankText).Select(Describe));
            return content.Length > 0 ? node.Name + "[" + content + "]" : node.Name;
        }

        private static HtmlNode Find(HtmlNode node, string name)
            => node.Name == name ? node : node.Children.Select(child => Find(child, name)).FirstOrDefault(found => found != null)!;

        private static HtmlNode Find(string markup, string name) => Find(HtmlParser.Parse(markup).Root, name);

        // ---------------------------------------------------------------- HTML

        [Theory]
        [InlineData("<p>one<p>two", "p['one'] p['two']")]
        [InlineData("<p>one<div>two</div>", "p['one'] div['two']")]
        [InlineData("<ul><li>a<li>b<ul><li>c</ul><li>d</ul>", "ul[li['a'] li['b' ul[li['c']]] li['d']]")]
        [InlineData("<table><tr><td>a<td>b<tr><td>c</table>", "table[tbody[tr[td['a'] td['b']] tr[td['c']]]]")]
        [InlineData("<table><thead><tr><th>h<tbody><tr><td>b</table>x", "table[thead[tr[th['h']]] tbody[tr[td['b']]]] 'x'")]
        [InlineData("<table><tr><td><table><tr><td>in</table>out</table>", "table[tbody[tr[td[table[tbody[tr[td['in']]]] 'out']]]]")]
        [InlineData("<dl><dt>t<dd>d<dt>u</dl>", "dl[dt['t'] dd['d'] dt['u']]")]
        [InlineData("<b>one<i>two</b>three</i>", "b['one' i['two']] i['three']")]
        [InlineData("<div><table><tr><td>x</div></td></tr></table>y</div>", "div[table[tbody[tr[td['x']]]] 'y']")]
        [InlineData("<div>a</span></b>b</div>c", "div['a' 'b'] 'c'")]
        [InlineData("<DIV><Br/><BR>x</DIV>", "div[br br 'x']")]
        [InlineData("a</br>b", "'a' br 'b'")]
        [InlineData("<unknown>x</unknown>", "unknown['x']")]
        [InlineData("<div/>x", "div 'x'")]
        public void Missing_and_wrong_end_tags_are_repaired(string markup, string expected) => Assert.Equal(expected, Tree(markup));

        [Theory]
        [InlineData("<div>5 < 10 and 3 > 2</div>", "5 < 10 and 3 > 2")]
        [InlineData("<div>a <- b <3 <</div>", "a <- b <3 <")]
        [InlineData("<div>a<!-- <b>x</b> -->b</div>", "ab")]
        [InlineData("<div>a<?xml version=1?>b<!DOCTYPE html></div>", "ab")]
        [InlineData("<div>a<!-- never closed", "a")]
        [InlineData("<div>a<b", "a<b")]
        [InlineData("<div>a<b class=", "a<b class=")]
        [InlineData("<div>x</div", "x</div")]
        public void Brackets_that_are_no_markup_stay_text(string markup, string expected)
        {
            var text = new StringBuilder();
            void Collect(HtmlNode node)
            {
                text.Append(node.Text);
                foreach (HtmlNode child in node.Children) Collect(child);
            }
            Collect(Find(markup, "div"));
            Assert.Equal(expected, text.ToString());
        }

        [Theory]
        [InlineData("<img src=\"a b.png\" width='10'>", "a b.png", "10")]
        [InlineData("<img src=a/b.png width=10>", "a/b.png", "10")]
        [InlineData("<IMG SRC = \"a&amp;b\"\n WIDTH = 10 />", "a&b", "10")]
        [InlineData("<img src=\"x\" src=\"y\" width>", "x", "")]
        [InlineData("<img src=\"a>b\" width=1>", "a>b", "1")]
        public void Attributes_are_read_in_every_form(string markup, string source, string width)
        {
            HtmlNode image = Find(markup, "img");
            Assert.Equal(source, image["src"]);
            Assert.Equal(width, image["width"]);
            Assert.Null(image["height"]);
        }

        [Theory]
        [InlineData("A&B Market", "A&B Market")]
        [InlineData("a&amp;b &lt;x&gt; &quot;q&quot; &apos;", "a&b <x> \"q\" '")]
        [InlineData("&copy;&euro;&nbsp;&ndash;&hellip;", "©€\u00A0–…")]
        [InlineData("&#8378; &#x20BA; &#X20ba;", "₺ ₺ ₺")]
        [InlineData("&#128512;", "😀")]
        [InlineData("&copy 2026 &amp", "© 2026 &")]
        [InlineData("&unknown; &; & &#; &#x;", "&unknown; &; & &#; &#x;")]
        [InlineData("&#0;&#xD800;&#x110000;&#99999999999999;", "\uFFFD\uFFFD\uFFFD\uFFFD")]
        [InlineData("&#128;&#150;", "€–")]
        [InlineData("&Ccedil;&ouml;&uuml;&Scedil;&scedil;&Gbreve;&gbreve;&Idot;&inodot;", "ÇöüŞşĞğİı")]
        public void Entities_are_decoded(string text, string expected) => Assert.Equal(expected, HtmlEntities.Decode(text));

        [Fact]
        public void Styles_are_collected_wherever_they_stand()
        {
            HtmlDocument document = HtmlParser.Parse("<head><style>a{}</style></head><div>x<style media=screen>b{}</style></div><style>c{}");
            Assert.Contains("a{}", document.StyleSheet);
            Assert.Contains("@media screen {b{}}", document.StyleSheet);
            Assert.Contains("c{}", document.StyleSheet);
        }

        [Fact]
        public void Html_and_body_always_exist()
        {
            Assert.Equal("div['x']", Tree("<div>x</div>"));
            Assert.Equal("div['x']", Tree("<html><head><title>t</title></head><body><div>x</div></body></html>"));
            Assert.Equal("div['x']", Tree("<html><head><title>t</title><div>x</div></html>"));
            Assert.Equal("div['x']", Tree("<body class=a><div>x</div></body>"));
        }

        // ---------------------------------------------------------------- line tags

        [Theory]
        [InlineData("<L>a", "ph-line['a']")]
        [InlineData("  <c>a", "ph-line['a']")]
        [InlineData("plain text", "ph-line['plain text']")]
        [InlineData("plain\n<L>a\n\nmore", "ph-line['plain'] ph-line['a'] ph-line['more']")]
        [InlineData("<L>Total<R>10", "ph-row[ph-part['Total'] ph-part['10']]")]
        [InlineData("Total<R>10", "ph-row[ph-part['Total'] ph-part['10']]")]
        [InlineData("<L>a <b>c</b>", "ph-line['a ' b['c']]")]
        [InlineData("<C>a</C>", "ph-line['a']")]
        [InlineData("<T><C11>Title", "ph-line['Title']")]
        [InlineData("<J>a|b\n<J>c|d", "ph-table[ph-tr[ph-td['a'] ph-td['b']] ph-tr[ph-td['c'] ph-td['d']]]")]
        [InlineData("<J>a|b\n<J>c|d|e", "ph-table[ph-tr[ph-td['a'] ph-td['b']]] ph-table[ph-tr[ph-td['c'] ph-td['d'] ph-td['e']]]")]
        [InlineData("<J>a|b\n<L>x\n<J>c|d", "ph-table[ph-tr[ph-td['a'] ph-td['b']]] ph-line['x'] ph-table[ph-tr[ph-td['c'] ph-td['d']]]")]
        [InlineData("<BX>a", "ph-box['a']")]
        [InlineData("<F>=", "ph-fill")]
        [InlineData("<ascii>Hi", "ph-ascii")]
        [InlineData("<C><QR w:120>text", "ph-line[ph-qr['text']]")]
        [InlineData("<QR>a&amp;b</QR>", "ph-line[ph-qr['a&b']]")]
        [InlineData("<QR>N:Doe<br/>TEL:1<BR>&lt;br/&gt;", "ph-line[ph-qr['N:Doe~TEL:1~<br/>']]")]
        [InlineData("<BARCODE:EAN13 w:200 h:50>123", "ph-line[ph-barcode['123']]")]
        [InlineData("<picture w:50>C:/a.png", "ph-line[img]")]
        [InlineData("<CUT>\n<BEEP:3>\n<CASHDRAWER>\n<FEED:2>", "ph-cut ph-beep ph-drawer ph-feed")]
        [InlineData("<EB>a\n<L>b\n<DB>c", "ph-line[ph-bold['a']] ph-line[ph-bold['b']] ph-line['c']")]
        public void Line_tags_become_elements(string markup, string expected) => Assert.Equal(expected, Tree(markup));

        [Theory]
        [InlineData("<b>Table 5</b><R>100,00\nplain", "ph-row[ph-part[b['Table 5']] ph-part['100,00']] ph-line['plain']")]
        [InlineData("<font size=5>TOTAL</font><R>55.00", "ph-row[ph-part[font['TOTAL']] ph-part['55.00']]")]
        [InlineData("<b><L>TOTAL<R>100,00</b>\n<b>next</b>", "ph-row[ph-part[b['TOTAL']] ph-part[b['100,00']]] b['next']")]
        [InlineData("<b><C>TITLE</b>", "ph-row[ph-part[b['TITLE']]]")]
        [InlineData("<u><R>right</u>", "ph-row[ph-part[u['right']]]")]
        public void Line_tags_and_formatting_can_be_mixed(string markup, string expected) => Assert.Equal(expected, Tree(markup));

        [Theory]
        [InlineData("Tea<R>1<br>Milk<R>2<BR />Total<R>3", "ph-row[ph-part['Tea'] ph-part['1']] ph-row[ph-part['Milk'] ph-part['2']] ph-row[ph-part['Total'] ph-part['3']]")]
        [InlineData("<b>Tea<br>Total<R>3</b>", "ph-row[ph-part[b['Tea']]] ph-row[ph-part[b['Total']] ph-part[b['3']]]")]
        [InlineData("<br>Total<R>3", "ph-row[ph-part[br]] ph-row[ph-part['Total'] ph-part['3']]")]
        [InlineData("<C>Shop<br>Street", "ph-line['Shop' br 'Street']")]
        [InlineData("<L>To:<R>Street<br data-soft/>City", "ph-row[ph-part['To:'] ph-part['Street' br 'City']]")] // from a value
        [InlineData("Tea<R>1</br>Milk<R>2", "ph-row[ph-part['Tea'] ph-part['1']] ph-row[ph-part['Milk'] ph-part['2']]")]
        [InlineData("<div>Tea<R><b>1</b></br>Milk</div>", "div['Tea' ph-part[b['1']] br 'Milk']")]
        [InlineData("<div>To<R><p>Street<br>City</p></div>", "div['To' ph-part[p['Street' br 'City']]]")]
        public void A_line_break_starts_a_new_line_of_parts(string markup, string expected) => Assert.Equal(expected, Tree(markup));

        [Theory]
        [InlineData("a\n<!-- one\n<C>two\n--><L>b", "ph-line['a'] ph-line['b']")]
        [InlineData("<L>a<!-- no <R> here -->b", "ph-line['ab']")]
        [InlineData("<L>a<!-- x --><R>b", "ph-row[ph-part['a'] ph-part['b']]")]
        [InlineData("<J>a<!-- | -->|b", "ph-table[ph-tr[ph-td['a'] ph-td['b']]]")]
        [InlineData("<!-- first --> <!-- second\n--><C>b", "ph-line['b']")]
        [InlineData("a <!-- 1 -->\nb <!-- 2 -->\n<!-- 3 -->\nc", "ph-line['a'] ph-line['b'] ph-line['c']")]
        [InlineData("a<!-->b<!--->c", "ph-line['abc']")]
        [InlineData("<CUT> <!-- here -->\n<L>b", "ph-cut ph-line['b']")]
        [InlineData("a <!-- never closed\n<C>b", "'a '")]
        public void Comments_are_never_printed(string markup, string expected) => Assert.Equal(expected, Tree(markup));

        [Theory]
        [InlineData("<table><tr><td>x</table>", "table[tbody[tr[td['x']]]]")]
        [InlineData("<center>x</center>", "center['x']")]
        [InlineData("<code>x</code>", "code['x']")]
        [InlineData("<li>x</li>", "li['x']")]
        [InlineData("<label>x</label>", "label['x']")]
        [InlineData("<footer>x</footer>", "footer['x']")]
        [InlineData("<font>x</font>", "font['x']")]
        [InlineData("<title>x</title>y", "'y'")]
        [InlineData("<th>x", "th['x']")]
        [InlineData("<picture><img src=a></picture>", "picture[img]")]
        [InlineData("<pre>\n<L>x\n</pre>", "pre['x~']")]
        public void Html_elements_with_similar_names_are_no_line_tags(string markup, string expected) => Assert.Equal(expected, Tree(markup));

        [Fact]
        public void Line_tags_inside_elements_belong_to_them()
        {
            Assert.Equal("div[ph-line['a'] ph-row[ph-part['b'] ph-part['c']]]", Tree("<div>\n<L>a\n<L>b<R>c\n</div>"));
            Assert.Equal("table[tbody[tr[td[ph-line['a']]]]]", Tree("<table><tr><td>\n<L>a\n</td></tr></table>"));
        }

        [Fact]
        public void Codes_work_inside_html()
        {
            Assert.Equal("table[tbody[tr[td[ph-qr['text'] 'x']]]]", Tree("<table><tr><td><qr w:80>text</qr>x</td></tr></table>"));
            HtmlNode code = Find("<td><barcode:EAN13 w:200 text:0>123456789012</barcode></td>", "ph-barcode");
            Assert.Equal("ean13", code["type"], ignoreCase: true);
            Assert.Equal("200", code["w"]);
            Assert.Equal("0", code["text"]);
        }

        [Fact]
        public void Plain_text_files_keep_their_blank_lines()
        {
            Assert.Equal(3, HtmlParser.Parse("a\n\nb").Root.Children.Single().Children.Single().Children.Count);
            Assert.Equal("ph-line['a'] ph-line['b']", Tree("a\n\nb\n<!-- x -->"));
            Assert.Equal("ph-line['5 ' '<' ' 10'] ph-line['x']", Tree("5 < 10\nx"));
        }

        [Fact]
        public void The_column_alignment_stays_for_the_group()
        {
            HtmlNode table = Find("<J:L,R,C>a|b|c\n<J>d|e|f", "ph-table");
            foreach (HtmlNode row in table.Children)
                Assert.Equal(new[] { "text-align:left", "text-align:right", "text-align:-webkit-center" }, row.Children.Select(cell => cell["style"]));
        }

        [Theory]
        [InlineData("<C11>x", 1, 1)]
        [InlineData("<C10>x", 1, 0)]
        [InlineData("<c01>x", 0, 1)]
        [InlineData("<C77>x", 7, 7)]
        [InlineData("<C99>x", 7, 7)]
        [InlineData("<C>x", 0, 0)]
        public void Sizes_are_read_from_the_tag(string text, int height, int width)
        {
            LineTag tag = LineTag.Read(text, 0, text.Length)!;
            Assert.Equal(height, tag.ExtraHeight);
            Assert.Equal(width, tag.ExtraWidth);
        }

        [Theory]
        [InlineData("<C1>x")]
        [InlineData("<Cx>x")]
        [InlineData("<LINE>x")]
        [InlineData("<L")]
        [InlineData("< L>")]
        public void Other_tags_are_no_line_tags(string text) => Assert.Null(LineTag.Read(text, 0, text.Length));

        [Fact]
        public void Control_characters_and_line_ends_are_cleaned()
        {
            Assert.Equal("ph-line['a'] ph-line['b'] ph-line['c']", Tree("\uFEFFa\r\nb\rc\u0000\u001B\u0007"));
        }
    }
}
