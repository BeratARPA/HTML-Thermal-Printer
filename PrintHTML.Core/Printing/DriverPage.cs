using System;
using System.Collections.Concurrent;
using System.Printing;
using System.Windows;
using PrintHTML.Core.Helpers;
using PrintHTML.Core.Services;

namespace PrintHTML.Core.Printing
{
    /// <summary>What a printer driver says about its page, in CSS pixels. Missing and impossible values are replaced.</summary>
    internal sealed class DriverPage
    {
        private const int MemoryTime = 30000; // milliseconds
        private const int MaxNameLength = 260; // no printer has a longer one

        private static readonly ConcurrentDictionary<string, (int Time, DriverPage? Page)> Known
            = new ConcurrentDictionary<string, (int, DriverPage?)>(StringComparer.OrdinalIgnoreCase);

        public DriverPage(double? width, double? height, Rect? imageable, double? dpi)
        {
            Width = Plausible(width, 50, 100000, Paper.DefaultWidth * Paper.PixelsPerMillimetre);
            Height = Plausible(height, 50, 100000, 297 * Paper.PixelsPerMillimetre);
            Dpi = Plausible(dpi, 72, 2400, Paper.DefaultDpi);

            var page = new Rect(0, 0, Width, Height);
            Imageable = Rect.Intersect(imageable ?? page, page);
            if (Imageable.Width < 50 || Imageable.Height < 50) Imageable = page;
        }

        public double Width { get; }
        public double Height { get; }

        /// <summary>The part of the page the printer can reach.</summary>
        public Rect Imageable { get; }

        public double Dpi { get; }

        /// <summary>
        /// Paper that no receipt printer has. Drivers such as "Generic / Text Only" and "Microsoft Print to PDF" report A4 or Letter,
        /// which says nothing about the receipt.
        /// </summary>
        public bool IsOfficePaper => Width > 120 * Paper.PixelsPerMillimetre;

        /// <summary>
        /// The page of a Windows printer (the default printer when the name is empty), or null when there is no such printer.
        /// Asking a driver can take a while and a live preview asks at every key press, so an answer is good for half a minute.
        /// </summary>
        public static DriverPage? Find(string? printerName)
        {
            string name = (printerName ?? "").Trim();
            if (NetworkPrinter.IsAddress(name) || name.Length > MaxNameLength) return null;
            if (Known.TryGetValue(name, out (int Time, DriverPage? Page) known) && unchecked((uint)(Environment.TickCount - known.Time)) < MemoryTime) return known.Page;

            DriverPage? page = null;
            try
            {
                using (PrintQueue? queue = PrinterInfo.GetPrinter(name.Length > 0 ? name : PrinterInfo.GetDefaultPrinterName() ?? ""))
                {
                    if (queue != null) page = Read(queue);
                }
            }
            catch (PrintException)
            {
                // The spooler does not answer. A receipt can be shown all the same.
            }
            if (Known.Count > 100) Known.Clear(); // the names can come from requests
            Known[name] = (Environment.TickCount, page);
            return page;
        }

        /// <summary>Makes <see cref="Find"/> ask again.</summary>
        public static void Forget() => Known.Clear();

        /// <summary>Asks the driver. The settings the user chose in Windows count first.</summary>
        public static DriverPage Read(PrintQueue queue)
        {
            PrintTicket? ticket = Ask(() => queue.UserPrintTicket) ?? Ask(() => queue.DefaultPrintTicket);
            PrintCapabilities? capabilities = Ask(() => ticket == null ? queue.GetPrintCapabilities() : queue.GetPrintCapabilities(ticket));
            PageMediaSize? media = Ask(() => ticket?.PageMediaSize);
            return new DriverPage(
                Ask(() => capabilities?.OrientedPageMediaWidth) ?? media?.Width,
                Ask(() => capabilities?.OrientedPageMediaHeight) ?? media?.Height,
                Ask(() => ToRect(capabilities?.PageImageableArea)),
                Ask(() => ticket?.PageResolution?.X));
        }

        private static double Plausible(double? value, double min, double max, double replacement)
            => value >= min && value <= max ? value.Value : replacement;

        private static Rect? ToRect(PageImageableArea? area)
            => area == null ? (Rect?)null : new Rect(area.OriginWidth, area.OriginHeight, area.ExtentWidth, area.ExtentHeight);

        /// <summary>Many drivers fail on questions they do not know. That must not stop the print.</summary>
        private static T? Ask<T>(Func<T?> question)
        {
            try
            {
                return question();
            }
            catch (Exception)
            {
                return default;
            }
        }
    }
}
