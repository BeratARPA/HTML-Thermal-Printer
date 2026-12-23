using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    /// <summary>
    /// Content may come from a web page, so nothing in it may crash the process, hang it or use up the memory.
    /// </summary>
    public class RobustnessTests
    {
        private const int MaxStack = 512 * 1024; // half of a normal thread; the caller needs some of it too

        public static IEnumerable<TheoryDataRow<string>> Cases() => Inputs.Keys.Select(name => new TheoryDataRow<string>(name));

        private static string Repeat(string text, int count) => new StringBuilder().Insert(0, text, count).ToString();

        private static readonly Dictionary<string, Func<string>> Inputs = new Dictionary<string, Func<string>>
        {
            ["empty"] = () => "",
            ["blanks"] = () => " \n\t\n ",
            ["nested tables"] = () => Repeat("<table border=1><tr><td>x", 100) + "end",
            ["nested boxes"] = () => Repeat("<div style='border:1px dashed;padding:1px'>", 2000) + "end",
            ["nested double boxes"] = () => Repeat("<div style='border:3px double'>", 2000) + "end",
            ["nested lists"] = () => Repeat("<ul><li>x", 500),
            ["nested flex rows"] = () => Repeat("<div style='display:flex'><i>a</i>", 500),
            ["nested grids"] = () => Repeat("<div style='display:grid;grid-template-columns:1fr 1fr'><i>a</i>", 500),
            ["nested floats"] = () => Repeat("<div style='float:left'>a", 500),
            ["nested inline boxes"] = () => Repeat("<span style='display:inline-block;width:90%'>a", 500),
            ["nested inline elements"] = () => Repeat("<b><i>", 5000) + "end",
            ["nested boxes in cells"] = () => Repeat("<table><tr><td><div style='border:1px dashed;padding:1px'>x", 100),
            ["nested boxes in lists"] = () => Repeat("<ul><li><div style='border:1px dashed;padding:1px'>x", 100),
            ["nested boxes beside floats"] = () => Repeat("<div><i style='float:left'>a</i>", 100),
            ["nested cells without a table"] = () => Repeat("<div style='display:table-cell'>a", 100),
            ["nested rows without a table"] = () => Repeat("<div style='display:table-row'>a", 100),
            ["nested columns"] = () => Repeat("<div style='column-count:2;display:inline-block;width:45%'>a</div><div style='display:inline-block;width:45%'>", 100),
            ["nested tables behind a line tag"] = () => Repeat("<div>", 90) + "\n<L>" + Repeat("<table><tr><td>x", 100),
            ["unfinished tags"] = () => Repeat("<a ", 20000),
            ["unfinished comments"] = () => Repeat("<!--", 20000),
            ["unfinished attribute"] = () => "<div style=\"" + Repeat("a", 50000),
            ["brackets"] = () => Repeat("<", 50000),
            ["ampersands"] = () => Repeat("&", 50000) + "&#99999999999;&#0;&#xD800;",
            ["wrong end tags"] = () => Repeat("<b><i><u></b>", 2000),
            ["long word"] = () => "<div>" + Repeat("A", 50000),
            ["long wide word"] = () => "<L01>" + Repeat("A", 5000),
            ["many spans"] = () => Repeat("<span>word </span>", 2000),
            ["many rows"] = () => "<table>" + Repeat("<tr><td>name</td><td align=right>1,00</td></tr>", 1000),
            ["many columns"] = () => "<table border=1>" + Repeat("<tr>" + Repeat("<td>1</td>", 500) + "</tr>", 5),
            ["many bars"] = () => "<J>" + Repeat("a|", 5000),
            ["nested selectors"] = () => "<style>" + Repeat(":not(", 20000) + "b" + Repeat(")", 20000) + Repeat("@media print{", 20000) + "b{color:red}</style><b>x",
            ["nested values"] = () => "<div style='width:" + Repeat("calc(", 20000) + "1px" + Repeat(")", 20000) + ";color:" + Repeat("var(--a,", 20000) + "red" + Repeat(")", 20000) + "'>x",
            ["huge spans"] = () => "<table>" + Repeat("<tr><td colspan=100000 rowspan=100000>x</td></tr>", 200),
            ["huge counts"] = () => "<FEED:99999999>\n<BEEP:99999>\n<L77>big\n<ol start=2147483647><li>x</ol><font size=99999999999>y",
            ["huge sizes"] = () => "<div style='font-size:99999px'>B</div><div style='margin:1e9px;padding:1e30px;height:1e9px;line-height:1e30'>q</div><table cellpadding=99999 cellspacing=99999 border=99999><tr><td>t</table><hr size=99999>",
            ["huge borders"] = () => "<div style='border:99999px dotted'>x</div><div style='border:0.001px dashed'>y</div>",
            ["many rules"] = () => "<style>" + Repeat("div .a > b + i:nth-child(2n+1){color:red}", 10000) + "</style>" + Repeat("<div class=a><b>x</b><i>y</i></div>", 50),
            ["long selector"] = () => "<style>" + Repeat("div ", 3000) + "{color:red}</style>" + Repeat("<div>", 90) + "x",
            ["growing variables"] = () => "<div style='--a:xxxxxxxxxx;" + string.Concat(Enumerable.Range(1, 60).Select(i => "--a" + i + ":var(--a" + (i - 1) + ") var(--a" + (i - 1) + ");")) + "color:var(--a60)'>x",
            ["repeat in a grid"] = () => "<div style='display:grid;grid-template-columns:repeat(999999999,repeat(999999999,1fr))'><i>1</i><i>2</i></div>",
            ["markup extension"] = () => "<div style=\"font-family:{x:Static a};color:{Binding}\">{Binding x}</div>",
            ["control characters"] = () => "a\u0000b\u0001\uFFFF\uD800x\uDC00<b\u0000>c"
        };

        [Theory]
        [MemberData(nameof(Cases))]
        public void Strange_content_prints_something_and_ends_soon(string name) => PrintSoon(Inputs[name]());

        /// <summary>A rule such as ".row > * { float: left }" also reaches codes and line tags.</summary>
        [Theory]
        [InlineData("float:left")]
        [InlineData("float:right")]
        [InlineData("position:absolute;right:0")]
        [InlineData("display:block")]
        [InlineData("display:inline-block")]
        [InlineData("display:inline-block;width:40%")]
        [InlineData("display:flex")]
        [InlineData("display:flex;flex-direction:column")]
        [InlineData("display:grid;grid-template-columns:1fr 1fr")]
        [InlineData("display:list-item")]
        [InlineData("display:table")]
        [InlineData("display:table-row")]
        [InlineData("display:table-cell")]
        public void Every_element_can_stand_everywhere(string rule)
        {
            const string elements = "<L>a<C>b<R>c\n<J>a|b\n<BX>box\n<F>-\n<ascii>A\n<C><QR w:50>1\n<BARCODE>123\n<FEED:2>\n<CUT>\n"
                + "<div>text<br><p>p</p><hr><span>s</span><qr w:50>1</qr><barcode>123</barcode><img src='x'><ul><li>1<li>2</ul><table><caption>c</caption><tr><td>1<td>2</table></div>";
            PrintSoon("<style>*{" + rule + "}</style>\n" + elements);
            PrintSoon("<style>:nth-child(2n){" + rule + "}</style>\n" + elements);
            PrintSoon("<style>div *{" + rule + "} *{float:left}</style>\n" + elements);
            PrintSoon("<style>div{" + rule + "} div *{float:right}</style>\n" + elements);
        }

        private static void PrintSoon(string markup)
        {
            var clock = Stopwatch.StartNew();
            ExceptionDispatchInfo? error = null;
            long stack = 0;
            var thread = new Thread(() =>
            {
                try { Layout.Render(markup); }
                catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
                stack = StackMeter.PeakBytes();
            }, 16 * 1024 * 1024) { IsBackground = true }; // with a normal stack an overflow would end the whole test run
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "still running");
            error?.Throw();
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), "took " + clock.Elapsed);
            Assert.InRange(stack, 1, MaxStack);
        }

        [Theory]
        [InlineData("<b>x</b>\n")]
        [InlineData("x\n")]
        [InlineData("<J>a|b|c\n")]
        [InlineData("<div>")]
        [InlineData("<i></i>")]
        public void Content_that_is_far_too_long_is_refused_before_it_uses_up_the_memory(string line)
        {
            string markup = Repeat(line, 10000000 / line.Length);
            Assert.Equal("The receipt is too long.", Assert.Throws<PrintException>(() => Layout.Of(markup)).Message);
        }

        [Theory]
        [InlineData("<div>")]
        [InlineData("<div style='border:1px dashed;margin:2px;padding:1px'>")]
        [InlineData("<ul><li>x")]
        [InlineData("<table><tr><td>x")]
        [InlineData("<div style='display:flex'><i>x</i>")]
        [InlineData("<div style='float:left'>x")]
        [InlineData("<div><i style='float:left'>x</i>")]
        [InlineData("<span style='display:inline-block;padding:1px'>x")]
        public void Text_is_not_lost_when_elements_are_nested_too_deeply(string element)
        {
            string text = Layout.Of(Repeat(element, 90) + "<b>end</b>").Text;
            Assert.Contains("end", text.Replace("\n", "")); // the columns can be too narrow for a word
            Assert.Equal(element.Contains(">x") ? 90 : 0, text.Count(c => c == 'x'));
        }
    }
}
