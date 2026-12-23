using System;
using System.Printing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using PrintHTML.Core.Helpers;
using PrintHTML.Core.Printing;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    public class PrinterInfoTests
    {
        private const string Unknown = "PrintHTML test, no such printer";

        /// <summary>Skips a test on computers whose print spooler is switched off, as it is on some build servers.</summary>
        internal static void NeedsSpooler()
        {
            try
            {
                PrinterInfo.GetPrinter(Unknown);
            }
            catch (PrintException ex)
            {
                Assert.Skip(ex.Message);
            }
        }

        [Fact]
        public void An_unknown_printer_is_not_found_and_not_ready()
        {
            NeedsSpooler();
            Sta.Run(() =>
            {
                Assert.Null(PrinterInfo.GetPrinter(Unknown));
                Assert.Null(PrinterInfo.GetPrinter(@"\\no-such-server\share"));
                Assert.Null(PrinterInfo.GetPrinter(null!));
                PrinterStatus status = PrinterInfo.GetStatus(Unknown);
                Assert.False(status.IsReady);
                Assert.Equal(PrinterProblems.Unreachable, status.Problems);
                Assert.NotEmpty(status.Text);
            });
        }

        [Fact]
        public void Asking_for_the_default_printer_never_fails()
        {
            Sta.Run(() =>
            {
                string? name = PrinterInfo.GetDefaultPrinterName();
                Assert.NotEqual("", name);
                Assert.NotEmpty(PrinterInfo.GetStatus(null).Text);
            });
        }

        [Fact]
        public void Every_listed_printer_is_found_by_its_name_in_any_case()
        {
            NeedsSpooler();
            Sta.Run(() =>
            {
                PrinterInfo.ResetCache();
                foreach (string name in PrinterInfo.GetPrinterNames()) Assert.Equal(name, PrinterInfo.GetPrinter(name.ToUpperInvariant())?.FullName);
            });
        }

        [Fact]
        public void Questions_about_printers_leave_no_hidden_window_behind()
        {
            NeedsSpooler();
            bool hasWindow = true;
            var thread = new Thread(() =>
            {
                PrinterInfo.ResetCache();
                PrinterInfo.GetPrinterNames();
                PrinterInfo.GetDefaultPrinterName();
                PrinterInfo.GetStatus(Unknown);
                hasWindow = Dispatcher.FromThread(Thread.CurrentThread) != null;
            });
            thread.Start();
            thread.Join();
            Assert.False(hasWindow);
        }

        [Theory]
        [InlineData(0, PrintQueueStatus.None, PrinterProblems.None)]
        [InlineData(0, PrintQueueStatus.Printing | PrintQueueStatus.Processing, PrinterProblems.None)]
        [InlineData(0x400, PrintQueueStatus.None, PrinterProblems.Offline)] // PRINTER_ATTRIBUTE_WORK_OFFLINE, a USB printer that is switched off
        [InlineData(0, PrintQueueStatus.PaperOut | PrintQueueStatus.DoorOpen, PrinterProblems.PaperOut | PrinterProblems.CoverOpen)]
        [InlineData(0, PrintQueueStatus.Paused, PrinterProblems.Paused)]
        [InlineData(0, PrintQueueStatus.PaperJam | PrintQueueStatus.Error, PrinterProblems.PaperJam | PrinterProblems.Error)]
        public void The_status_of_a_Windows_printer_is_translated(int attributes, PrintQueueStatus status, PrinterProblems expected)
            => Assert.Equal(expected, PrinterInfo.Translate(attributes, status));

        [Theory]
        [InlineData(1, 0x12, PrinterProblems.None)]
        [InlineData(1, 0x16, PrinterProblems.None)] // drawer pin
        [InlineData(1, 0x1A, PrinterProblems.Offline)]
        [InlineData(2, 0x16, PrinterProblems.CoverOpen)]
        [InlineData(2, 0x1A, PrinterProblems.None)] // somebody holds the feed button
        [InlineData(2, 0x32, PrinterProblems.PaperOut)]
        [InlineData(2, 0x52, PrinterProblems.Error)]
        [InlineData(4, 0x1E, PrinterProblems.PaperLow)]
        [InlineData(4, 0x7E, PrinterProblems.PaperLow | PrinterProblems.PaperOut)]
        public void The_answers_of_a_network_printer_are_translated(byte question, byte answer, PrinterProblems expected)
            => Assert.Equal(expected, NetworkPrinter.Decode(question, answer));

        [Fact]
        public void Low_paper_is_worth_a_message_but_no_reason_to_stop()
        {
            Assert.True(new PrinterStatus(PrinterProblems.PaperLow).IsReady);
            Assert.Equal("Paper low", new PrinterStatus(PrinterProblems.PaperLow).Text);
            Assert.False(new PrinterStatus(PrinterProblems.PaperLow | PrinterProblems.PaperOut).IsReady);
            Assert.Equal("Offline, out of paper", new PrinterStatus(PrinterProblems.Offline | PrinterProblems.PaperOut).ToString());
        }

        [Fact]
        public void The_attributes_of_a_driver_are_read_from_the_right_place()
        {
            // DRIVER_INFO_8 of the Windows API: a number, ten pointers, a date, a version of 64 bits and eight pointers stand before them.
            Assert.Equal(Environment.Is64BitProcess ? 168 : 96, (int)Marshal.OffsetOf<RawPrinterHelper.DriverInfo>("Attributes"));
        }
    }
}
