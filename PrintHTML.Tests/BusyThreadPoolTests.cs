using System;
using System.Threading;
using PrintHTML.Core.Helpers;
using Xunit;

namespace PrintHTML.Tests
{
    /// <summary>Runs alone after all other tests, because these would wait for a free thread, too.</summary>
    [CollectionDefinition(nameof(BusyThreadPoolTests), DisableParallelization = true)]
    [Collection(nameof(BusyThreadPoolTests))]
    public class BusyThreadPoolTests
    {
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
    }
}
