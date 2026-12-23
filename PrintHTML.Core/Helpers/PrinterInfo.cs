using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Printing;
using System.Runtime.InteropServices;
using System.Text;
using PrintHTML.Core.Printing;
using PrintHTML.Core.Services;

namespace PrintHTML.Core.Helpers
{
    /// <summary>Finds the printers of this computer and tells how they are.</summary>
    public static class PrinterInfo
    {
        // Only names are kept: a PrintQueue can only be used by the thread that created it.
        private static volatile IReadOnlyList<string>? _names;

        /// <summary>Names of all installed printers, network connections included. The list is cached, see <see cref="ResetCache"/>.</summary>
        /// <exception cref="PrintException">The Windows print spooler does not answer.</exception>
        public static IEnumerable<string> GetPrinterNames() => _names ??= ReadNames();

        /// <summary>
        /// Asks Windows itself, because System.Printing would leave a hidden window behind for every thread that asks.
        /// Level 4 comes from the registry. Any other would wait for every network printer that is switched off.
        /// </summary>
        private static IReadOnlyList<string> ReadNames()
        {
            const int local = 2, connections = 4, bufferTooSmall = 122;
            for (int size = 0; ;)
            {
                IntPtr printers = Marshal.AllocHGlobal(size);
                try
                {
                    if (EnumPrinters(local | connections, null, 4, printers, size, out int needed, out int count))
                    {
                        // PRINTER_INFO_4 takes three pointers and starts with the name.
                        return Array.AsReadOnly(Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(printers, i * 3 * IntPtr.Size))!).ToArray());
                    }
                    var error = new Win32Exception(Marshal.GetLastWin32Error());
                    if (error.NativeErrorCode != bufferTooSmall) throw NoAnswer(error);
                    size = needed;
                }
                finally
                {
                    Marshal.FreeHGlobal(printers);
                }
            }
        }

        [DllImport("winspool.drv", EntryPoint = "EnumPrintersW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool EnumPrinters(int flags, string? name, int level, IntPtr pPrinterEnum, int cbBuf, out int pcbNeeded, out int pcReturned);

        /// <summary>Makes <see cref="GetPrinterNames"/> look again and previews ask for the paper of the printer.</summary>
        public static void ResetCache()
        {
            _names = null;
            DriverPage.Forget();
        }

        /// <summary>Name of the default printer, or null when there is none.</summary>
        public static string? GetDefaultPrinterName()
        {
            // System.Printing would open the printer too. That fails when the spooler or the print server does not answer,
            // and then it would look as if there were no default printer.
            var name = new StringBuilder(1024);
            int size = name.Capacity;
            return GetDefaultPrinter(name, ref size) ? name.ToString() : null;
        }

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetDefaultPrinter(StringBuilder pszBuffer, ref int pcchBuffer);

        /// <summary>
        /// Finds a printer by its name or by <c>\\server\share</c>, ignoring case. Returns null when there is none.
        /// The result can only be used by the calling thread.
        /// </summary>
        /// <exception cref="PrintException">The Windows print spooler does not answer.</exception>
        public static PrintQueue? GetPrinter(string shareName) => Find(shareName, HasName) ?? Find(shareName, HasShareName);

        /// <summary>Finds a printer by <c>\\server\share</c>, ignoring case. Returns null when there is none.</summary>
        /// <exception cref="PrintException">The Windows print spooler does not answer.</exception>
        public static PrintQueue? FindPrinterByShareName(string shareName) => Find(shareName, HasShareName);

        /// <summary>
        /// Asks how a printer is: a Windows printer (the default printer when the name is empty) or a <c>tcp://</c> printer.
        /// Never throws, but may take some seconds when a network printer does not answer.
        /// Of a Windows printer only that is known what its driver reports, and many drivers report little.
        /// </summary>
        public static PrinterStatus GetStatus(string? printerName)
        {
            try
            {
                if (NetworkPrinter.IsAddress(printerName)) return new PrinterStatus(new NetworkPrinter(printerName!).GetProblems());
                string? name = string.IsNullOrWhiteSpace(printerName) ? GetDefaultPrinterName() : printerName;
                if (name == null) return new PrinterStatus(PrinterProblems.Unreachable, "There is no default printer.");
                RawPrinterHelper.ReadState(name.Trim(), out int attributes, out PrintQueueStatus status);
                return new PrinterStatus(Translate(attributes, status));
            }
            catch (Exception ex) when (ex is PrintException || ex is Win32Exception)
            {
                return new PrinterStatus(PrinterProblems.Unreachable, ex.Message);
            }
        }

        internal static PrinterProblems Translate(int attributes, PrintQueueStatus status)
        {
            const int workOffline = 0x400; // Windows sets this for USB printers that are switched off
            var problems = PrinterProblems.None;
            void Add(PrintQueueStatus reasons, PrinterProblems problem)
            {
                if ((status & reasons) != 0) problems |= problem;
            }

            if ((attributes & workOffline) != 0) problems |= PrinterProblems.Offline;
            Add(PrintQueueStatus.Offline | PrintQueueStatus.NotAvailable | PrintQueueStatus.ServerUnknown, PrinterProblems.Offline);
            Add(PrintQueueStatus.Paused, PrinterProblems.Paused);
            Add(PrintQueueStatus.PaperOut, PrinterProblems.PaperOut);
            Add(PrintQueueStatus.PaperJam, PrinterProblems.PaperJam);
            Add(PrintQueueStatus.DoorOpen, PrinterProblems.CoverOpen);
            Add(PrintQueueStatus.Error | PrintQueueStatus.PaperProblem | PrintQueueStatus.UserIntervention | PrintQueueStatus.OutOfMemory
                | PrintQueueStatus.PendingDeletion, PrinterProblems.Error);
            return problems;
        }

        /// <summary>Searches the printers. Every search starts with a new list, because printers come and go.</summary>
        private static PrintQueue? Find(string name, Func<PrintQueue, string, bool> matches)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            try
            {
                // Like the names, these two properties come from the registry.
                var properties = new[] { PrintQueueIndexedProperty.Name, PrintQueueIndexedProperty.QueueAttributes };
                var types = new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections };
                return new LocalPrintServer().GetPrintQueues(properties, types).FirstOrDefault(queue => matches(queue, name.Trim()));
            }
            catch (PrintSystemException ex)
            {
                throw NoAnswer(ex);
            }
        }

        private static PrintException NoAnswer(Exception ex) => new PrintException("The Windows print spooler does not answer: " + ex.Message, ex);

        private static bool HasName(PrintQueue queue, string name) => string.Equals(queue.FullName, name, StringComparison.OrdinalIgnoreCase);

        private static bool HasShareName(PrintQueue queue, string name)
        {
            try
            {
                // Reading ShareName asks the server and can take long, so only the printers of the right server are asked.
                string server = queue.HostingPrintServer.Name + "\\";
                return name.StartsWith(server, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(server + queue.ShareName, name, StringComparison.OrdinalIgnoreCase);
            }
            catch (PrintSystemException)
            {
                return false; // this printer cannot be asked, but another one may match
            }
        }
    }
}
