using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Printing;
using System.Threading;
using System.Windows.Documents;
using PrintHTML.Core.Helpers;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    /// <summary>What version 1.0.5 printed wrongly or not at all. Every receipt here comes from a problem that was seen with that version.</summary>
    public class RegressionTests
    {
        [Theory]
        // These stopped the whole receipt with an error.
        [InlineData("<BX>This text in a box is certainly longer than the paper is wide", "This text in a box is certainly longer\nthan the paper is wide")]
        [InlineData("<div style=\"font-size:1.2em\">x</div>", "x")]
        [InlineData("<div style=\"margin:1em\">x</div>", "x")]
        [InlineData("<div style=\"color:ab\">x</div>", "x")]
        [InlineData("<div style=\"font-weight:bolder\">x</div>", "x")]
        [InlineData("<div style=\"font-family:{x}\">x</div>", "x")]
        [InlineData("<J>Time | 12:30", "Time  12:30")]
        [InlineData("<div>A&B", "A&B")]
        // Text got lost or was printed as something else.
        [InlineData("A&B Market\n<L>Tea&Milk 10\n<L>last: X&Y", "A&B Market\nTea&Milk 10\nlast: X&Y")]
        [InlineData("<div>10 &#x20BA; &#8378;&nbsp;&euro;</div>", "10 ₺ ₺ €")]
        [InlineData("<EB>bold on one line<DB>", "bold on one line")]
        [InlineData("<EB>bold\n<DB>normal", "bold\nnormal")]
        [InlineData("<font color=\"red\">red</font>\n<L>end", "red\nend")]
        [InlineData("<header>top</header><section>middle</section><footer>bottom</footer>", "top\nmiddle\nbottom")]
        [InlineData("Hello\nWorld", "Hello\nWorld")]
        [InlineData("<L>a\n<CASHDRAWER>\n<L>b", "a\nb")]
        [InlineData("<ol>\n<li>one</li>\n<li>two</li>\n</ol>", "1. one\n2. two")]
        // Cells moved into other columns.
        [InlineData("<table>\n<tr>\n<td>Pizza</td>\n<td>2</td>\n<td>120</td>\n</tr>\n<tr>\n<td></td>\n<td>1</td>\n<td>60</td>\n</tr>\n</table>", "Pizza  2  120\n1  60")]
        [InlineData("<table><tr><td nowrap width=\"200\">A</td><td width=\"33.5%\">B</td></tr></table>", "A  B")]
        // A capital I is another letter in Turkish.
        [InlineData("<DIV STYLE=\"TEXT-ALIGN:CENTER\">TITLE</DIV>", "TITLE")]
        public void Receipts_print_all_of_their_text(string markup, string expected)
        {
            Assert.Equal(expected, Layout.Of(markup).Text);
            Assert.Equal(expected, Layout.Of(markup, culture: "tr-TR").Text);
        }

        [Theory]
        [InlineData("<L>before\n<BARCODE:EAN13 w:200 h:50>ABC\n<L>after")]
        [InlineData("<L>before\n<div><img src=\"C:/missing/logo.png\" width=\"50%\"/></div>\n<L>after")]
        [InlineData("<L>before\n<PICTURE w:50>C:/missing.png\n<L>after")]
        public void A_wrong_code_or_picture_does_not_stop_the_receipt(string markup)
        {
            foreach (string culture in new[] { "", "tr-TR" })
            {
                Layout layout = Layout.Of(markup, culture: culture);
                Assert.Equal("before", layout.Lines.First());
                Assert.Equal("after", layout.Lines.Last());
                Assert.True(layout.Lines.Count > 2, "The notice is missing.");
            }
        }

        [Fact]
        public void Big_letters_work_with_a_capital_tag_on_a_Turkish_computer()
        {
            Layout layout = Layout.Of("<ASCII>Hi", culture: "tr-TR");
            Assert.True(layout.Lines.Count >= 4, layout.Text);
            Assert.DoesNotContain("Hi", layout.Text);
        }

        [Fact]
        public void Cells_stay_in_their_columns()
        {
            Layout spanned = Layout.Of("<table><tr><td width=\"100\">A</td><td>B</td><td>C</td></tr><tr><td colspan=\"2\">TOTAL</td><td>363</td></tr></table>");
            Assert.Equal(spanned["C"].Left, spanned["363"].Left, 0.5);

            Layout empty = Layout.Of("<table><tr><td>Pizza</td><td>two</td><td>120</td></tr><tr><td></td><td>one</td><td>60</td></tr></table>");
            Assert.Equal(empty["two"].Left, empty["one"].Left, 0.5);
            Assert.Equal(empty["120"].Left, empty["60"].Left, 0.5);
        }

        [Fact]
        public void Style_sheets_apply_completely()
        {
            const double middle = Layout.PaperWidth / 2;
            // No semicolon at the end of the rule
            Assert.Equal(middle, Layout.Of("<style>p.x{text-align:center}</style>\n<p class=\"x\">title</p>")["title"].Center, 1.0);
            Assert.Equal(middle, Layout.Of("<DIV STYLE=\"TEXT-ALIGN:CENTER\">title</DIV>", culture: "tr-TR")["title"].Center, 1.0);

            Layout both = Layout.Of("<style>.a{font-weight:bold;} .b{text-align:center;}</style>\n<div class=\"a b\">title</div>");
            Assert.True(both["title"].Piece.Bold);
            Assert.Equal(middle, both["title"].Center, 1.0);

            // The rule of a class adds to the rule of the element.
            Layout cascade = Layout.Of("<style>td{font-weight:bold; } .r{text-align:right; }</style><table><tr><td class=\"r\" width=\"50%\">left</td><td width=\"50%\">right</td></tr></table>");
            Assert.True(cascade["left"].Piece.Bold);
            Assert.InRange(cascade["right"].Left - cascade["left"].Right, 0, 20);
        }

        [Fact]
        public void Long_centered_text_stays_on_the_paper()
        {
            Layout layout = Layout.Of("<C>This text is centered and certainly longer than the forty-two characters of a line");
            Assert.True(layout.Lines.Count > 1);
            foreach (string line in layout.Lines) Assert.InRange(layout[line].Left, 0, Layout.PaperWidth);
        }

        [Fact]
        public void Programs_for_version_1_still_find_the_methods()
        {
            var service = new PrinterService();
            // This only compiles as long as no method gets another parameter, not even an optional one.
            Assert.All(new Delegate[]
            {
                (Action<string, string, int>)service.DoPrint,
                (Func<string, string?, int, FlowDocument>)service.GeneratePreview,
                (Action<int>)service.SetCharactersPerLine,
                (Action<bool, Action>)AsyncPrintTask.Exec,
                (Func<string, PrintQueue?>)PrinterInfo.GetPrinter,
                (Func<string, PrintQueue?>)PrinterInfo.FindPrinterByShareName,
                (Func<IEnumerable<string>>)PrinterInfo.GetPrinterNames,
                (Action)PrinterInfo.ResetCache,
                (Func<string, IntPtr>)RawPrinterHelper.GetPrinter,
                (Action<string, byte[]>)RawPrinterHelper.SendBytesToPrinter,
                (Action<IntPtr>)RawPrinterHelper.EndPrinter
            }, method => Assert.True(method.Method.IsPublic));
        }

        [Fact]
        public void The_second_print_may_come_from_another_thread()
        {
            var service = new PrinterService();
            using (var printer = new FakePrinter())
            {
                for (int i = 0; i < 2; i++)
                {
                    Exception? error = null;
                    var thread = new Thread(() =>
                    {
                        try { service.DoPrint("<L>copy " + i, printer.Address, 42); }
                        catch (Exception ex) { error = ex; }
                    });
                    thread.SetApartmentState(ApartmentState.STA);
                    thread.Start();
                    thread.Join();
                    Assert.Null(error);
                }
            }
        }

        [Fact]
        public void Codes_leave_no_files_behind()
        {
            string[] before = Files();
            FlowDocument? preview = Sta.Run(() => new PrinterService().GeneratePreview("<C><QR w:150>https://example.com\n<BARCODE:EAN13 w:200 h:60>869000000001"));
            Assert.NotNull(preview);
            Assert.Empty(Files().Except(before));

            string[] Files() => Directory.GetFiles(Path.GetTempPath(), "*.png"); // other tests have pictures in folders of their own
        }
    }
}
