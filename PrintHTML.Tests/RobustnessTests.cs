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
    /// Everything runs on a thread with a small stack, because a stack overflow cannot be caught.
    /// </summary>
    public class RobustnessTests
    {
        private const int SmallStack = 768 * 1024; // a normal Windows thread has 1 MB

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
        public void Strange_content_prints_something_and_ends_soon(string name)
        {
            string markup = Inputs[name]();
            var clock = Stopwatch.StartNew();
            ExceptionDispatchInfo? error = null;
            var thread = new Thread(() =>
            {
                try { Layout.Render(markup); }
                catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            }, SmallStack) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "still running");
            error?.Throw();
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), "took " + clock.Elapsed);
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

        [Fact]
        public void Text_is_not_lost_when_elements_are_nested_too_deeply()
        {
            Assert.Contains("end", Layout.Of(Repeat("<div>", 5000) + "end").Text);
        }
    }
}
