using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace PrintHTML.Core.Printing
{
    /// <summary>
    /// One background thread for WPF work, shared by the whole process. WPF needs an STA thread with a message loop,
    /// which Task.Run, services and web servers do not offer. Jobs run one after the other, in the order they were added.
    /// </summary>
    internal static class StaWorker
    {
        private static readonly Lazy<Dispatcher> Worker = new Lazy<Dispatcher>(Start);

        /// <summary>Held while a job is running.</summary>
        private static readonly object Running = new object();

        private static volatile bool _isProgramEnding;

        /// <summary>
        /// A program that ends lets the running job finish. Otherwise WPF would crash and the receipt would be cut off.
        /// Handlers run in the order they were added, and those of WPF switch off fonts and message loops. That is why
        /// <see cref="Services.PrinterService"/> calls this before it uses WPF.
        /// </summary>
        static StaWorker()
        {
            AppDomain.CurrentDomain.ProcessExit += (sender, e) =>
            {
                _isProgramEnding = true;
                Monitor.TryEnter(Running, TimeSpan.FromSeconds(10));
                NetworkPrinter.WaitForAll(TimeSpan.FromSeconds(10));
            };
        }

        /// <summary>True inside of a job.</summary>
        public static bool IsHere => Worker.IsValueCreated && Worker.Value.CheckAccess();

        public static Task RunAsync(Action action) => RunAsync(() => { action(); return true; });

        /// <summary>Runs the function on the worker with the culture of the caller. The token cancels it as long as it has not started.</summary>
        public static Task<T> RunAsync<T>(Func<T> function, CancellationToken cancellationToken = default)
        {
            CultureInfo culture = CultureInfo.CurrentCulture;
            CultureInfo uiCulture = CultureInfo.CurrentUICulture;
            return Worker.Value.InvokeAsync(() =>
            {
                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = uiCulture;
                lock (Running)
                {
                    try
                    {
                        return function();
                    }
                    finally
                    {
                        // Does what WPF has put off, such as freeing memory, before the next job starts (jobs have a lower priority) and before
                        // the caller goes on: WPF can crash when a program ends while this thread is still at work.
                        // In a program that is already ending this could wait forever.
                        if (!_isProgramEnding) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    }
                }
            }, DispatcherPriority.ApplicationIdle, cancellationToken).Task;
        }

        /// <summary>
        /// Runs the function right here when this is an STA thread with a message loop, otherwise on the worker, and waits for the result.
        /// </summary>
        public static T Run<T>(Func<T> function)
        {
            // Threads with a message loop have a synchronization context. In others, an STA console program for example,
            // WPF never gets to clean up after itself, and every receipt would stay in memory.
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA && SynchronizationContext.Current != null) return function();
            return RunAsync(function).GetAwaiter().GetResult();
        }

        private static Dispatcher Start()
        {
            using (var ready = new ManualResetEventSlim())
            {
                Dispatcher? dispatcher = null;
                // Web servers such as IIS have a much smaller stack than other programs, too small for nested tables.
                var thread = new Thread(() =>
                {
                    dispatcher = Dispatcher.CurrentDispatcher;
                    // Errors of a job end up in its task. What WPF does here on its own must not end the program.
                    dispatcher.UnhandledException += (sender, e) => e.Handled = true;
                    ready.Set();
                    Dispatcher.Run();
                }, 1024 * 1024) { Name = "PrintHTML", IsBackground = true };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                ready.Wait();
                return dispatcher!;
            }
        }
    }
}
