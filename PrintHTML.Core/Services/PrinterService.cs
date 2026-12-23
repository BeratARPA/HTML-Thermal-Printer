using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Documents;
using PrintHTML.Core.Printing;

namespace PrintHTML.Core.Services
{
    /// <summary>
    /// Prints and previews HTML receipts. One instance can be used by many threads, and they need not be STA threads (except for previews).
    /// </summary>
    public class PrinterService
    {
        private volatile int _charactersPerLine;

        /// <summary>Default for the calls that do not name the characters per line.</summary>
        public void SetCharactersPerLine(int charactersPerLine) => _charactersPerLine = charactersPerLine;

        /// <summary>
        /// Prints on a Windows printer (or a <c>tcp://</c> printer) and returns when the job has been handed over.
        /// The printer has to be named; only <see cref="Print(string, PrintOptions)"/> knows the default printer.
        /// </summary>
        /// <exception cref="PrintException">Printing failed.</exception>
        public void DoPrint(string content, string printerName, int charactersPerLine = 0)
            => Print(CreateSimpleJob(content, printerName, charactersPerLine));

        /// <summary>Creates the preview for a <c>FlowDocumentScrollViewer</c>; it uses the paper of the printer when one is named.</summary>
        public FlowDocument GeneratePreview(string previewContent, string? printerName = null, int charactersPerLine = 0)
            => CreatePreview(CreateSimpleJob(previewContent, printerName, charactersPerLine));

        /// <summary>
        /// Prints and returns when the job has been handed over to the printer. The calling thread waits so long. A server with many requests
        /// at once should use <see cref="PrintAsync"/>, because pictures from the web are only loaded when the thread pool has a free thread.
        /// </summary>
        /// <exception cref="PrintException">Printing failed.</exception>
        public void Print(string content, PrintOptions? options = null) => Print(CreateJob(content, options));

        /// <summary>
        /// Prints on a background thread. Jobs are printed one after the other, in the order of the calls. Options and data are read at once,
        /// so they may be changed after the call. A job can be cancelled until it starts. Wait for the task before the program ends.
        /// </summary>
        /// <exception cref="PrintException">Printing failed.</exception>
        /// <exception cref="OperationCanceledException">The job was cancelled before it started.</exception>
        public async Task PrintAsync(string content, PrintOptions? options = null, CancellationToken cancellationToken = default)
        {
            PrintJob job = CreateJob(content, options);
            await StaWorker.RunAsync(() => Execute(job), cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Creates the preview for a <c>FlowDocumentScrollViewer</c>. Call it on the UI thread.
        /// It waits for pictures from the web and for the printer driver; <see cref="CreatePreviewAsync"/> does not block the window meanwhile.
        /// </summary>
        /// <exception cref="PrintException">The preview cannot be created.</exception>
        public FlowDocument CreatePreview(string content, PrintOptions? options = null) => CreatePreview(CreateJob(content, options));

        /// <summary>
        /// Creates the preview for a <c>FlowDocumentScrollViewer</c>. Call it on the UI thread; pictures are loaded and the printer driver is
        /// asked in the background.
        /// </summary>
        /// <exception cref="PrintException">The preview cannot be created.</exception>
        public async Task<FlowDocument> CreatePreviewAsync(string content, PrintOptions? options = null)
        {
            PrintJob job = CreateJob(content, options);
            await Task.Run(() => Guard("The preview cannot be created", () => { job.Prepare(); return true; }));
            return CreatePreview(job); // back on the UI thread, because only the thread that creates a document can show it
        }

        /// <summary>Renders the receipt as a PNG picture.</summary>
        /// <exception cref="PrintException">The picture cannot be created.</exception>
        public byte[] RenderPng(string content, PrintOptions? options = null)
        {
            PrintJob job = CreateJob(content, options);
            return StaWorker.Run(() => Guard("The picture cannot be created", job.ToPng));
        }

        /// <summary>Renders one copy of the receipt as ESC/POS commands, ready to be sent to a printer.</summary>
        /// <exception cref="PrintException">The commands cannot be created.</exception>
        public byte[] RenderEscPos(string content, PrintOptions? options = null)
        {
            PrintJob job = CreateJob(content, options);
            return StaWorker.Run(() => Guard("The commands cannot be created", job.ToEscPos));
        }

        private static void Print(PrintJob job) => StaWorker.Run(() => Execute(job));

        private static bool Execute(PrintJob job) => Guard("Printing failed", () => { job.Print(); return true; });

        private static FlowDocument CreatePreview(PrintJob job) => Guard("The preview cannot be created", job.ToPreview);

        private PrintJob CreateJob(string content, PrintOptions? options)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            return Guard("The template cannot be filled", () => new PrintJob(content, options ?? new PrintOptions(), _charactersPerLine));
        }

        /// <summary>The job for the methods of the first versions.</summary>
        private PrintJob CreateSimpleJob(string content, string? printerName, int charactersPerLine)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            if (charactersPerLine <= 0) charactersPerLine = _charactersPerLine > 0 ? _charactersPerLine : 42;
            return new PrintJob(content, new PrintOptions { PrinterName = printerName }, charactersPerLine, isOldCall: true);
        }

        private static T Guard<T>(string failure, Func<T> action)
        {
            try
            {
                return action();
            }
            catch (Exception ex) when (!(ex is PrintException))
            {
                throw new PrintException(failure + ": " + ex.Message, ex);
            }
        }
    }
}
