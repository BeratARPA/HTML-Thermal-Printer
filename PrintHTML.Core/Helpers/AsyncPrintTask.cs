using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PrintHTML.Core.Printing;
using PrintHTML.Core.Services;

namespace PrintHTML.Core.Helpers
{
    /// <summary>Runs print code now, later or in the background.</summary>
    public class AsyncPrintTask
    {
        /// <summary>
        /// Runs the action right here when the priority is high, otherwise when the user interface is idle.
        /// A program without a WPF application runs low priority actions on the background print thread; use <see cref="RunAsync"/> to see their errors.
        /// </summary>
        public static void Exec(bool highPriority, Action action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            Dispatcher? userInterface = Application.Current?.Dispatcher;
            if (highPriority) Execute(action);
            else if (userInterface != null) userInterface.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Execute(action)));
            else StaWorker.RunAsync(() => Execute(action));
        }

        /// <summary>Runs the action on the background print thread, after everything that is already waiting there.</summary>
        public static Task RunAsync(Action action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            return StaWorker.RunAsync(action);
        }

        private static void Execute(Action action)
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                throw new PrintException($"There is a problem while printing.\n\nError Message: {exception.Message}", exception);
            }
        }
    }
}
