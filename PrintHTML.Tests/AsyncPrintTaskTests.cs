using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PrintHTML.Core.Helpers;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    public class AsyncPrintTaskTests
    {
        [Fact]
        public void High_priority_runs_at_once_and_keeps_the_original_error()
        {
            var original = new InvalidOperationException("no paper");
            var error = Assert.Throws<PrintException>(() => AsyncPrintTask.Exec(true, () => throw original));
            Assert.Same(original, error.InnerException);
            Assert.Contains("no paper", error.Message);
        }

        [Fact]
        public void Low_priority_works_without_a_WPF_application()
        {
            using (var done = new ManualResetEventSlim())
            {
                AsyncPrintTask.Exec(false, done.Set);
                Assert.True(done.Wait(TimeSpan.FromSeconds(20)));
            }
        }

        [Fact]
        public async Task Actions_run_on_an_STA_thread_one_after_the_other_with_the_culture_of_the_caller()
        {
            var order = new List<int>(); // no lock: only one action runs at a time
            Task[] tasks = Enumerable.Range(0, 100).Select(i => AsyncPrintTask.RunAsync(() => order.Add(i))).ToArray();
            await Task.WhenAll(tasks);
            Assert.Equal(Enumerable.Range(0, 100), order);

            string culture = "", apartment = "";
            Task task = Sta.Run(() => AsyncPrintTask.RunAsync(() =>
            {
                culture = CultureInfo.CurrentCulture.Name;
                apartment = Thread.CurrentThread.GetApartmentState().ToString();
            }), "fr-FR");
            await task;
            Assert.Equal("fr-FR", culture);
            Assert.Equal("STA", apartment);
        }

        [Fact]
        public async Task Code_after_an_await_does_not_occupy_the_print_thread()
        {
            // Otherwise a program that prints again there and waits for it would wait forever.
            Assert.True(await ContinuesOnAnotherThread());
        }

        private static async Task<bool> ContinuesOnAnotherThread()
        {
            int printThread = 0;
            await AsyncPrintTask.RunAsync(() =>
            {
                printThread = Environment.CurrentManagedThreadId;
                Thread.Sleep(20); // so that the await really has to wait
            }).ConfigureAwait(false);
            return printThread != Environment.CurrentManagedThreadId;
        }

        [Fact]
        public async Task An_error_ends_up_in_the_task_and_the_next_action_still_runs()
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => AsyncPrintTask.RunAsync(() => throw new InvalidOperationException()));
            await AsyncPrintTask.RunAsync(() => { });
        }
    }
}
