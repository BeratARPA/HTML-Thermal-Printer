using System.Threading.Tasks;

namespace PrintHTML
{
    /// <summary>Time limits for network streams. .NET Framework cannot cancel a read or write that has begun.</summary>
    internal static class Deadline
    {
        /// <summary>Waits for the task, but not longer than until the deadline ends. Returns false when the task is not done by then.</summary>
        public static async Task<bool> EndsBefore(this Task task, Task deadline)
        {
            // The deadline comes first: it also has to end a client that sends without a pause.
            if (await Task.WhenAny(deadline, task) == deadline)
            {
                // The task will fail when the connection is closed, and nobody has to hear of that.
                _ = task.ContinueWith(failed => failed.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return false;
            }
            await task; // throws what went wrong
            return true;
        }
    }
}
