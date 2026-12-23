using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Printing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Documents.Serialization;
using System.Windows.Media.Imaging;
using System.Windows.Xps;
using PrintHTML.Core.Helpers;
using PrintHTML.Core.Rendering;
using PrintHTML.Core.Services;
using PrintHTML.Core.Templates;

namespace PrintHTML.Core.Printing
{
    /// <summary>
    /// One call of the print service. Content, data and options are read when the job is created,
    /// so the caller may change them while the job waits for its turn.
    /// </summary>
    internal sealed class PrintJob
    {
        /// <summary>Feeds the last line past the tear bar when the paper is not cut.</summary>
        private const int TearOffLines = 5;

        /// <summary>For every Windows printer the lock of the receipt that is being printed.</summary>
        private static readonly ConcurrentDictionary<string, object> Locks = new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        private readonly string _content;
        private readonly PrintOptions _options;
        private readonly ImageLoader _images;
        private readonly bool _isOldCall;

        /// <param name="charactersPerLine">Used when the options do not say it; 0 = automatic.</param>
        /// <param name="isOldCall">
        /// The first versions knew no paper width. Their methods use the whole width of office paper, only use a printer that is named,
        /// and for a preview without one conclude from few characters that the paper is narrow.
        /// </param>
        public PrintJob(string content, PrintOptions options, int charactersPerLine, bool isOldCall = false)
        {
            CultureInfo culture = options.Culture ?? CultureInfo.CurrentCulture;
            _content = options.Data == null ? content : TemplateEngine.Render(content, options.Data, culture);
            _isOldCall = isOldCall;
            _images = new ImageLoader(options.BaseDirectory, options.AllowedImages);
            _options = new PrintOptions
            {
                PrinterName = options.PrinterName,
                CharactersPerLine = options.CharactersPerLine > 0 ? options.CharactersPerLine : charactersPerLine,
                PaperWidth = InRange(options.PaperWidth, 20, 400, "The paper width must be between 20 and 400 mm."),
                Copies = Math.Max(1, (int)InRange(options.Copies, 1, 1000, "The number of copies must be between 1 and 1000.")),
                Mode = options.Mode,
                Culture = culture,
                FontFamily = string.IsNullOrWhiteSpace(options.FontFamily) ? "Consolas" : options.FontFamily,
                FontSize = options.FontSize,
                JobName = string.IsNullOrWhiteSpace(options.JobName) ? "Receipt" : options.JobName,
                Dpi = (int)InRange(options.Dpi, 72, 1200, "The resolution must be between 72 and 1200 dpi."),
                OpenCashDrawer = options.OpenCashDrawer,
                CutPaper = options.CutPaper
            };
        }

        /// <summary>Resolution for everything that is drawn here and not by a driver.</summary>
        private double Dpi => _options.Dpi > 0 ? _options.Dpi : Paper.DefaultDpi;

        /// <summary>Prints. What goes over the network is sent in the background, and the task ends when the printer has it.</summary>
        public Task Print(CancellationToken cancellationToken)
        {
            if (NetworkPrinter.IsAddress(_options.PrinterName))
            {
                var printer = new NetworkPrinter(_options.PrinterName!);
                return printer.SendAsync(ToEscPos(RollPaper(null), _options.Copies), cancellationToken);
            }

            string name = !string.IsNullOrWhiteSpace(_options.PrinterName) ? _options.PrinterName!
                : _isOldCall ? throw new PrintException("No printer is named.")
                : PrinterInfo.GetDefaultPrinterName() ?? throw new PrintException("There is no default printer.");
            using (PrintQueue queue = PrinterInfo.GetPrinter(name) ?? throw new PrintException($"Printer '{name}' was not found."))
            {
                if (_options.Mode == PrintMode.EscPos)
                {
                    DriverPage? page = _options.PaperWidth > 0 ? null : DriverPage.Read(queue);
                    SendCommands(queue, ToEscPos(RollPaper(page), _options.Copies));
                }
                else PrintThroughDriver(queue);
            }
            return Task.CompletedTask;
        }

        /// <summary>One copy as ESC/POS commands.</summary>
        public byte[] ToEscPos() => Join(ToEscPos(RollPaper(FindPage()), 1));

        public byte[] ToPng()
        {
            Paper paper = PreviewPaper(Dpi);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(DocumentRasterizer.Render(ToPreview(paper), paper.Width, paper.Dpi)));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                return stream.ToArray();
            }
        }

        /// <summary>
        /// Does everything that can take long, so that <see cref="ToPreview()"/> does not block a window:
        /// asks the driver for its page and loads the pictures.
        /// </summary>
        public void Prepare()
        {
            PreviewPaper(_options.Dpi);
            ReceiptRenderer.LoadImages(_content, _images);
        }

        public FlowDocument ToPreview() => ToPreview(PreviewPaper(_options.Dpi));

        private FlowDocument ToPreview(Paper paper)
        {
            FlowDocument document = Render(paper, preview: true)[0].Document;
            document.PageWidth = paper.Width;
            document.PagePadding = paper.Margin;
            document.ColumnWidth = double.PositiveInfinity;
            return document;
        }

        /// <summary>The page of the printer that would print; null when nothing is known about it.</summary>
        private DriverPage? FindPage() => _isOldCall && string.IsNullOrWhiteSpace(_options.PrinterName) ? null : DriverPage.Find(_options.PrinterName);

        /// <param name="dpi">0 = as the driver says.</param>
        private Paper PreviewPaper(double dpi)
        {
            DriverPage? page = FindPage();
            if (page == null || _options.Mode == PrintMode.EscPos) return RollPaper(page);
            return Paper.Page(page, RollWidth(page), dpi > 0 ? dpi : page.Dpi).WithoutRest(RollWidth(page));
        }

        /// <summary>The paper for ESC/POS commands.</summary>
        /// <param name="page">What the driver says; it only counts when the options do not name the width.</param>
        private Paper RollPaper(DriverPage? page)
        {
            if (_options.PaperWidth > 0) return Paper.Roll(_options.PaperWidth, Dpi);
            if (page != null) return Paper.Roll(page, Dpi);
            return Paper.Roll(_isOldCall && _options.CharactersPerLine < 40 ? 58 : Paper.DefaultWidth, Dpi);
        }

        /// <summary>Millimetres that a receipt may use on the page of a driver; 0 = all.</summary>
        private double RollWidth(DriverPage page)
            => _options.PaperWidth == 0 && page.IsOfficePaper && !_isOldCall ? Paper.DefaultWidth : _options.PaperWidth;

        private IReadOnlyList<ReceiptSegment> Render(Paper paper, bool preview = false)
        {
            // Without a number the text is as large as on the usual rolls: 32 characters on 58 mm, 42 on 80 mm.
            int characters = _options.CharactersPerLine > 0 ? _options.CharactersPerLine
                : paper.ContentWidth < 200 ? 32 : Math.Max(42, (int)(paper.ContentWidth / 272 * 42));
            double fontSize = FontMetrics.FitFontSize(_options.FontFamily, paper.ContentWidth, characters);
            IReadOnlyList<ReceiptSegment> segments = ReceiptRenderer.Render(_content, new RenderContext
            {
                ContentWidth = paper.ContentWidth,
                FontFamily = _options.FontFamily,
                FontSize = _options.FontSize > 0 ? _options.FontSize : fontSize,
                Dpi = paper.Dpi,
                Culture = _options.Culture!,
                Images = _images,
                Preview = preview
            });
            ReceiptSegment? last = segments.LastOrDefault(segment => segment.HasContent);
            if (_options.CutPaper && last != null) last.Cut = true;
            return segments;
        }

        /// <summary>The drawer opens once and before everything else, however many copies and receipt parts there are.</summary>
        private List<byte[]> TakeDrawerCommands(IReadOnlyList<ReceiptSegment> segments)
        {
            var commands = new List<byte[]>();
            if (_options.OpenCashDrawer) commands.Add(EscPos.OpenDrawer());
            foreach (ReceiptSegment segment in segments)
            {
                commands.AddRange(segment.Before.Where(EscPos.IsOpenDrawer));
                segment.Before.RemoveAll(EscPos.IsOpenDrawer);
            }
            return commands.GroupBy(command => command[2] & 1).Select(sameDrawer => sameDrawer.First()).ToList();
        }

        /// <summary>The commands in parts. All copies are the same part, so that many copies of a long receipt need no more memory than one.</summary>
        private IEnumerable<byte[]> ToEscPos(Paper paper, int copies)
        {
            IReadOnlyList<ReceiptSegment> segments = Render(paper);
            var start = new List<byte[]> { EscPos.Initialize() };
            start.AddRange(TakeDrawerCommands(segments));

            var receipt = new List<byte[]>();
            foreach (ReceiptSegment segment in segments)
            {
                receipt.AddRange(segment.Before);
                if (segment.HasContent)
                {
                    segment.Document.PagePadding = new Thickness(0);
                    receipt.Add(EscPos.Raster(DocumentRasterizer.RenderMono(segment.Document, paper.ContentWidth, paper.Dots)));
                }
                receipt.AddRange(segment.After);
                if (segment.Cut) receipt.Add(EscPos.Cut());
                else if (segment.HasContent) receipt.Add(EscPos.Feed(TearOffLines));
            }
            return new[] { Join(start) }.Concat(Enumerable.Repeat(Join(receipt), copies));
        }

        private void PrintThroughDriver(PrintQueue queue)
        {
            DriverPage page = DriverPage.Read(queue);
            Paper paper = Paper.Page(page, RollWidth(page), _options.Dpi > 0 ? _options.Dpi : page.Dpi);
            PrintThroughDriver(queue.FullName, paper, commands => SendCommands(queue, commands), document => PrintDocument(queue, document, paper));
        }

        /// <summary>
        /// A driver takes only pages, so the commands around them are print jobs of their own. Those of another receipt must not get between them:
        /// a window prints on its own thread, also while the worker is printing.
        /// </summary>
        internal void PrintThroughDriver(string printer, Paper paper, Action<IEnumerable<byte[]>> sendCommands, Action<FlowDocument> printDocument)
        {
            IReadOnlyList<ReceiptSegment> segments = Render(paper);
            lock (LockOf(printer)) PrintCopies(segments, sendCommands, printDocument);
        }

        private static object LockOf(string printer) => Locks.GetOrAdd(printer, _ => new object());

        private void PrintCopies(IReadOnlyList<ReceiptSegment> segments, Action<IEnumerable<byte[]>> sendCommands, Action<FlowDocument> printDocument)
        {
            // Commands wait until paper has to be printed, so that neighbours travel in one job.
            List<byte[]> commands = TakeDrawerCommands(segments);
            void SendWaiting()
            {
                if (commands.Count > 0) sendCommands(commands);
                commands.Clear();
            }

            for (int copy = 0; copy < _options.Copies; copy++)
            {
                foreach (ReceiptSegment segment in segments)
                {
                    commands.AddRange(segment.Before);
                    if (segment.HasContent)
                    {
                        SendWaiting();
                        printDocument(segment.Document);
                    }
                    commands.AddRange(segment.After);
                    if (segment.Cut) commands.Add(EscPos.Cut());
                }
            }
            SendWaiting();
        }

        private void SendCommands(PrintQueue queue, IEnumerable<byte[]> commands)
        {
            lock (LockOf(queue.FullName)) RawPrinterHelper.SendBytesToPrinter(queue.FullName, commands, _options.JobName!);
        }

        private void PrintDocument(PrintQueue queue, FlowDocument document, Paper paper)
        {
            document.PagePadding = paper.Margin;
            document.ColumnWidth = double.PositiveInfinity;
            var paginator = (DynamicDocumentPaginator)((IDocumentPaginatorSource)document).DocumentPaginator;
            paginator.IsBackgroundPaginationEnabled = false; // it goes on after a failed print, and WPF crashes when the program ends meanwhile
            paginator.PageSize = new Size(paper.Width, paper.Height);
            try
            {
                queue.CurrentJobSettings.Description = _options.JobName;
            }
            catch (Exception)
            {
                // Some drivers fail here. The name is not worth a failed print.
            }

            Exception? cancelled = null;
            XpsDocumentWriter writer = PrintQueue.CreateXpsDocumentWriter(queue);
            writer.WritingCancelled += (sender, e) => cancelled = e.Error ?? new OperationCanceledException();
            try
            {
                writer.Write(paginator);
            }
            finally
            {
                // WPF remembers pictures it has laid out until the next layout pass. Without a window there is none,
                // and the whole receipt would stay in memory.
                new UIElement().UpdateLayout();
            }
            if (cancelled != null) throw new PrintException("Windows cancelled the print job.", cancelled);
        }

        private static byte[] Join(IEnumerable<byte[]> parts)
        {
            using (var stream = new MemoryStream())
            {
                foreach (byte[] part in parts) stream.Write(part, 0, part.Length);
                return stream.ToArray();
            }
        }

        /// <summary>0 means "not set" and stays 0.</summary>
        private static double InRange(double value, double min, double max, string message)
            => value == 0 || (value >= min && value <= max) ? value : throw new PrintException(message);
    }
}
