using System.Collections.Generic;
using System.Linq;
using System.Windows.Documents;
using PrintHTML.Core.Printing;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    public class PrintJobTests
    {
        [Fact]
        public void Commands_around_a_receipt_keep_their_order_and_neighbours_travel_in_one_print_job()
        {
            var options = new PrintOptions { Copies = 2, OpenCashDrawer = true, CutPaper = true };
            Assert.Equal(
                new[] { "drawer 1, beep 2", "page one", "cut, beep 3", "page two", "cut, beep 2", "page one", "cut, beep 3", "page two", "cut" },
                PrintJobs("<BEEP:2>\none\n<CASHDRAWER>\n<CUT>\n<BEEP:3>\ntwo", options));
        }

        [Fact]
        public void A_receipt_without_commands_is_one_print_job()
            => Assert.Equal(new[] { "page text" }, PrintJobs("text", new PrintOptions()));

        [Fact]
        public void Commands_alone_are_one_print_job_without_paper()
            => Assert.Equal(new[] { "drawer 2, beep 3, beep 3" }, PrintJobs("<CASHDRAWER:2>\n<BEEP:3>", new PrintOptions { Copies = 2, CutPaper = true }));

        /// <summary>What a printer with a Windows driver gets, one entry for every print job.</summary>
        private static List<string> PrintJobs(string content, PrintOptions options)
        {
            var printJobs = new List<string>();
            Paper paper = Paper.Page(new DriverPage(null, null, null, null), 0, 203);
            Sta.Run(() => new PrintJob(content, options, 0).PrintThroughDriver(paper,
                commands => printJobs.Add(string.Join(", ", new EscPosReader(commands.SelectMany(command => command).ToArray()).Commands)),
                document => printJobs.Add("page " + new TextRange(document.ContentStart, document.ContentEnd).Text.Trim())));
            return printJobs;
        }
    }
}
