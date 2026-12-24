using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using PrintHTML.Core.Printing;
using Xunit;

namespace PrintHTML.Tests
{
    public class StaWorkerTests
    {
        [Fact]
        public void Work_stays_on_a_user_interface_thread()
        {
            Sta.Run(() => Dispatcher.CurrentDispatcher.Invoke(() =>
                Assert.Equal(Environment.CurrentManagedThreadId, StaWorker.Run(() => Environment.CurrentManagedThreadId))));
        }

        [Fact]
        public void Other_threads_leave_the_work_to_the_worker()
        {
            // Without a message loop, WPF would keep everything it ever drew on the thread.
            Sta.Run(() => Assert.NotEqual(Environment.CurrentManagedThreadId, StaWorker.Run(() => Environment.CurrentManagedThreadId)));

            Assert.Equal(ApartmentState.STA, StaWorker.Run(() => Thread.CurrentThread.GetApartmentState()));
            Assert.Throws<InvalidOperationException>(() => StaWorker.Run<int>(() => throw new InvalidOperationException()));
        }

        [Fact]
        public async Task A_job_ends_when_the_work_that_WPF_put_off_is_done_too()
        {
            // Otherwise memory grows while jobs are waiting, and WPF can crash when the program ends right after a print.
            bool done = false;
            await StaWorker.RunAsync(() => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => done = true)));

            Assert.True(done);
        }
    }
}
