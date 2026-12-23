using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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

        /// <summary>A window prints on its own thread while the worker prints what came from PrintAsync.</summary>
        [Fact]
        public void Receipts_from_two_threads_do_not_get_mixed()
        {
            var printJobs = new List<string>();
            void Add(string printJob)
            {
                lock (printJobs) printJobs.Add(printJob);
                Thread.Sleep(5);
            }
            Paper paper = Paper.Page(new DriverPage(null, null, null, null), 0, 203);
            Parallel.For(0, 6, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i => Sta.Run(()
                => new PrintJob("receipt", new PrintOptions { CutPaper = true, Copies = 2 }, 0).PrintThroughDriver("Same", paper, commands => Add("cut " + i), document => Add("page " + i))));

            for (int i = 0; i < 6; i++) Assert.Contains($"page {i}, cut {i}, page {i}, cut {i}", string.Join(", ", printJobs));
        }

        /// <summary>What a printer with a Windows driver gets, one entry for every print job.</summary>
        private static List<string> PrintJobs(string content, PrintOptions options)
        {
            var printJobs = new List<string>();
            Paper paper = Paper.Page(new DriverPage(null, null, null, null), 0, 203);
            Sta.Run(() => new PrintJob(content, options, 0).PrintThroughDriver("Printer", paper,
                commands => printJobs.Add(string.Join(", ", new EscPosReader(commands.SelectMany(command => command).ToArray()).Commands)),
                document => printJobs.Add("page " + new TextRange(document.ContentStart, document.ContentEnd).Text.Trim())));
            return printJobs;
        }
    }
}
