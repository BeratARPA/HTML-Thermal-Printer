using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using PrintHTML.Core.Helpers;
using PrintHTML.Core.Printing;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    public class NetworkPrintTests
    {
        private readonly PrinterService _service = new PrinterService();

        [Fact]
        public void The_receipt_reaches_the_printer()
        {
            using (var printer = new FakePrinter())
            {
                _service.Print("Total 5,00", new PrintOptions { PrinterName = printer.Address, CutPaper = true });

                var received = new EscPosReader(printer.NextJob());
                Assert.Equal(new[] { "init", "picture", "cut" }, received.Commands);
                Assert.Equal(576, received.Pictures[0].Width);
                Assert.True(EscPosReader.CountBlack(received.Pictures[0]) > 100);
            }
        }

        [Fact]
        public void The_old_method_prints_on_network_printers_too()
        {
            using (var printer = new FakePrinter())
            {
                _service.DoPrint("Total", printer.Address.Replace("tcp", " TCP"), 32);
                Assert.Equal(384, new EscPosReader(printer.NextJob()).Pictures[0].Width);
            }
        }

        [Fact]
        public void The_drawer_opens_once_and_every_copy_is_complete()
        {
            using (var printer = new FakePrinter())
            {
                _service.Print("<BEEP:2>\none\n<CASHDRAWER>\n<CUT>\ntwo", new PrintOptions
                {
                    PrinterName = printer.Address, Copies = 3, OpenCashDrawer = true, CutPaper = true
                });

                string[] copy = { "beep 2", "picture", "cut", "picture", "cut" };
                Assert.Equal(new[] { "init", "drawer 1" }.Concat(copy).Concat(copy).Concat(copy), new EscPosReader(printer.NextJob()).Commands);
            }
        }

        [Fact]
        public void An_IPv6_address_works()
        {
            Assert.SkipUnless(Socket.OSSupportsIPv6, "no IPv6");
            using (var printer = new FakePrinter(address: IPAddress.IPv6Loopback))
            {
                Assert.StartsWith("tcp://[::1]:", printer.Address);
                _service.Print("<BEEP>", new PrintOptions { PrinterName = printer.Address });
                Assert.Equal(new[] { "init", "beep 1" }, new EscPosReader(printer.NextJob()).Commands);
            }
        }

        [Fact]
        public async Task Everything_arrives_although_the_printer_is_slow_and_talks_back()
        {
            Assert.Equal(3000000, await CountBytes(address => new NetworkPrinter(address).Send(new[] { new byte[3000000] }), stream =>
            {
                stream.WriteByte(0x14); // an unwanted status message
                Thread.Sleep(5);
            }));
        }

#if NET
        [Fact]
        public async Task Copies_need_no_memory_of_their_own()
        {
            // A few characters from a web page can mean many copies of a receipt of many metres.
            var options = new PrintOptions { Copies = 40 };
            string content = string.Join("\n", Enumerable.Repeat("<FEED:255>", 5));
            long allocated = 0;
            long sent = await CountBytes(address => AsyncPrintTask.RunAsync(() =>
            {
                options.PrinterName = address;
                allocated = -GC.GetAllocatedBytesForCurrentThread();
                _service.Print(content, options);
                allocated += GC.GetAllocatedBytesForCurrentThread();
            }).Wait());

            Assert.InRange(allocated, 1, sent);
        }
#endif

        [Fact]
        public void A_printer_that_is_switched_off_is_named_in_the_error()
        {
            string address = "tcp://127.0.0.1:" + UnusedPort();
            var error = Assert.Throws<PrintException>(() => _service.Print("x", new PrintOptions { PrinterName = address }));
            Assert.Equal($"Printer {address.Substring(6)} cannot be reached.", error.Message);
            Assert.IsType<SocketException>(error.InnerException);

            Assert.Equal(PrinterProblems.Unreachable, PrinterInfo.GetStatus(address).Problems);
        }

        [Theory]
        [InlineData("tcp://192.168.1.50", "192.168.1.50:9100")]
        [InlineData(" TCP://KITCHEN:9101/ ", "kitchen:9101")]
        [InlineData("tcp://[fe80::1]", "[fe80::1]:9100")]
        [InlineData("tcp://192.168.1.50:0", "192.168.1.50:0")] // fails later, but does not print somewhere else
        public void The_port_is_9100_unless_the_address_names_one(string address, string printer)
        {
            Assert.True(NetworkPrinter.IsAddress(address));
            Assert.Equal(printer, new NetworkPrinter(address).ToString());
        }

        [Theory]
        [InlineData("tcp://")]
        [InlineData("tcp://192.168.1.50:99999")]
        [InlineData("tcp://192.168.1.50/printer")]
        [InlineData("tcp://192.168.1.50?port=9101")]
        [InlineData("tcp://a b")]
        public void A_wrong_address_is_reported(string address)
        {
            Assert.Contains("is not a printer address", Assert.Throws<PrintException>(() => _service.Print("x", new PrintOptions { PrinterName = address })).Message);
            Assert.False(PrinterInfo.GetStatus(address).IsReady);
        }

        [Fact]
        public void The_status_combines_all_answers()
        {
            using (var printer = new FakePrinter(new Dictionary<byte, byte> { [1] = 0x1A, [2] = 0x36, [4] = 0x7E }))
            {
                PrinterStatus status = PrinterInfo.GetStatus(printer.Address);
                Assert.Equal(PrinterProblems.Offline | PrinterProblems.CoverOpen | PrinterProblems.PaperOut | PrinterProblems.PaperLow, status.Problems);
                Assert.False(status.IsReady);
            }
        }

        [Fact]
        public void A_printer_that_ignores_the_question_counts_as_ready()
        {
            using (var printer = new FakePrinter())
            {
                Stopwatch watch = Stopwatch.StartNew();
                Assert.True(PrinterInfo.GetStatus(printer.Address).IsReady);
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
            }
        }

        [Fact]
        public void The_printer_is_reached_although_the_program_keeps_its_thread_pool_busy()
        {
            ThreadPool.GetMinThreads(out int threads, out _);
            ThreadPool.GetMaxThreads(out int before, out int others);
            var end = new ManualResetEventSlim(); // never disposed, because some of the threads may only start afterwards
            using (var printer = new FakePrinter())
            {
                ThreadPool.SetMaxThreads(threads, others);
                try
                {
                    for (int i = 0; i < threads; i++) ThreadPool.QueueUserWorkItem(_ => end.Wait(TimeSpan.FromSeconds(10)));
                    Thread.Sleep(50);
                    Assert.True(PrinterInfo.GetStatus(printer.Address).IsReady);
                }
                finally
                {
                    end.Set();
                    ThreadPool.SetMaxThreads(before, others);
                }
            }
        }

        [Fact]
        public async Task Parallel_jobs_are_printed_in_the_order_of_the_calls()
        {
            using (var printer = new FakePrinter())
            {
                Task[] jobs = Enumerable.Range(1, 20)
                    .Select(lines => _service.PrintAsync(string.Join("\n", Enumerable.Repeat("x", lines)), new PrintOptions { PrinterName = printer.Address }))
                    .ToArray();
                await Task.WhenAll(jobs);

                int[] heights = jobs.Select(_ => new EscPosReader(printer.NextJob()).Pictures[0].Height).ToArray();
                Assert.Equal(heights.OrderBy(height => height), heights);
                Assert.Equal(heights.Length, heights.Distinct().Count());
            }
        }

        [Fact]
        public async Task A_waiting_job_can_be_cancelled_and_is_never_printed()
        {
            using (var printer = new FakePrinter())
            using (var gate = new ManualResetEventSlim())
            using (var cancellation = new CancellationTokenSource())
            {
                var options = new PrintOptions { PrinterName = printer.Address };
                Task busy = AsyncPrintTask.RunAsync(() => gate.Wait(TimeSpan.FromSeconds(20)));
                Task cancelled = _service.PrintAsync("no", options, cancellation.Token);
                Task next = _service.PrintAsync("<BEEP:7>", options);
                cancellation.Cancel();
                gate.Set();

                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
                await Task.WhenAll(busy, next);
                Assert.Equal(new[] { "init", "beep 7" }, new EscPosReader(printer.NextJob()).Commands);
                Assert.Equal(0, printer.WaitingJobs);

                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _service.PrintAsync("no", options, cancellation.Token));
            }
        }

        [Fact]
        public async Task Options_may_be_reused_while_the_job_waits()
        {
            using (var first = new FakePrinter())
            using (var second = new FakePrinter())
            using (var gate = new ManualResetEventSlim())
            {
                Task busy = AsyncPrintTask.RunAsync(() => gate.Wait(TimeSpan.FromSeconds(20)));
                var options = new PrintOptions { PrinterName = first.Address, CutPaper = true };
                Task one = _service.PrintAsync("one", options);
                options.PrinterName = second.Address;
                options.CutPaper = false;
                Task two = _service.PrintAsync("two", options);
                gate.Set();
                await Task.WhenAll(busy, one, two);

                Assert.Equal("cut", new EscPosReader(first.NextJob()).Commands.Last());
                Assert.Equal("feed", new EscPosReader(second.NextJob()).Commands.Last());
            }
        }

        [Fact]
        public async Task PrintAsync_reports_errors_in_the_task()
        {
            Task job = _service.PrintAsync("x", new PrintOptions { PrinterName = "tcp://127.0.0.1:" + UnusedPort() });
            await Assert.ThrowsAsync<PrintException>(() => job);
        }

        /// <summary>Prints on a printer that counts the bytes it gets instead of keeping them.</summary>
        private static async Task<long> CountBytes(Action<string> print, Action<NetworkStream>? answer = null)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                Task<long> printer = Task.Run(() =>
                {
                    using (TcpClient client = listener.AcceptTcpClient())
                    using (NetworkStream stream = client.GetStream())
                    {
                        long total = 0;
                        var buffer = new byte[200000];
                        for (int count; (count = stream.Read(buffer, 0, buffer.Length)) > 0; total += count) answer?.Invoke(stream);
                        return total;
                    }
                });
                print("tcp://" + listener.LocalEndpoint);
                return await printer;
            }
            finally
            {
                listener.Stop();
            }
        }

        private static int UnusedPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
