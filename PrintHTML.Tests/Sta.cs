using System;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace PrintHTML.Tests
{
    /// <summary>Runs test code on an STA thread, which WPF needs, optionally with a certain culture.</summary>
    internal static class Sta
    {
        // Every test waits here and keeps a thread of the pool. What the product runs there would have to wait for a free one.
        static Sta() => ThreadPool.SetMinThreads(100, 100);

        public static void Run(Action action, string? culture = null) => Run<object?>(() => { action(); return null; }, culture);

        public static T Run<T>(Func<T> func, string? culture = null)
        {
            T result = default!;
            ExceptionDispatchInfo? error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    if (culture != null)
                    {
                        Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                        Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                    }
                    result = func();
                }
                catch (Exception ex)
                {
                    error = ExceptionDispatchInfo.Capture(ex);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            error?.Throw();
            return result;
        }
    }
}
