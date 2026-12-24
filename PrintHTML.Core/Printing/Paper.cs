using System;
using System.Windows;

namespace PrintHTML.Core.Printing
{
    /// <summary>The paper a receipt is laid out on. Sizes are in CSS pixels (1/96 inch).</summary>
    internal sealed class Paper
    {
        public const double PixelsPerMillimetre = 96 / 25.4;
        public const double DefaultDpi = 203;
        public const double DefaultWidth = 80;

        private const double MinMargin = 3;

        private Paper(double width, double height, Thickness margin, double dpi)
        {
            Width = width;
            Height = height;
            Margin = margin;
            Dpi = dpi;
        }

        public double Width { get; }

        /// <summary>Page height of a printer driver; NaN for a roll without one.</summary>
        public double Height { get; }

        /// <summary>The margins the receipt must keep.</summary>
        public Thickness Margin { get; }

        public double Dpi { get; }

        public double ContentWidth => Width - Margin.Left - Margin.Right;

        /// <summary>Content width in printer dots.</summary>
        public int Dots => (int)Math.Round(ContentWidth * Dpi / 96);

        /// <summary>A paper roll of the given width in millimetres. Printers cannot reach its edges.</summary>
        public static Paper Roll(double width, double dpi) => Roll(width, StandardPrintableWidth(width) ?? width - 8, dpi);

        /// <summary>The roll in a Windows printer that gets ESC/POS commands instead of pages.</summary>
        public static Paper Roll(DriverPage page, double dpi)
        {
            if (page.IsOfficePaper) return Roll(DefaultWidth, dpi);
            double width = page.Width / PixelsPerMillimetre;
            double printable = page.Imageable.Width / PixelsPerMillimetre;
            return Roll(width, Math.Min(printable, StandardPrintableWidth(width) ?? printable), dpi);
        }

        /// <summary>The page of a printer driver.</summary>
        /// <param name="rollWidth">When not 0, the receipt gets no wider than on a roll of this width in millimetres.</param>
        public static Paper Page(DriverPage page, double rollWidth, double dpi)
        {
            var margin = new Thickness(
                Math.Max(MinMargin, page.Imageable.Left),
                Math.Max(MinMargin, page.Imageable.Top),
                Math.Max(MinMargin, page.Width - page.Imageable.Right),
                Math.Max(MinMargin, page.Height - page.Imageable.Bottom));
            if (rollWidth > 0) margin.Right = Math.Max(margin.Right, page.Width - margin.Left - Roll(rollWidth, dpi).ContentWidth);
            return new Paper(page.Width, page.Height, margin, dpi);
        }

        /// <summary>The same paper for a preview: when the page is wider than the roll, the preview shows the receipt in the middle of the roll.</summary>
        public Paper WithoutRest(double rollWidth)
        {
            double width = Math.Max(rollWidth * PixelsPerMillimetre, ContentWidth + 2 * Margin.Left);
            if (rollWidth <= 0 || width >= Width) return this;
            double side = (width - ContentWidth) / 2;
            return new Paper(width, Height, new Thickness(side, Math.Max(side, Margin.Top), side, Math.Max(side, Margin.Bottom)), Dpi);
        }

        private static Paper Roll(double width, double printable, double dpi)
        {
            // Whole dots everywhere: a raster line has a multiple of 8 dots, and the preview must break lines like the printer.
            double dotsPerMillimetre = dpi / 25.4;
            double dots = 8 * Math.Max(1, Math.Round(printable * dotsPerMillimetre / 8));
            double margin = Math.Max(0, Math.Round((width * dotsPerMillimetre - dots) / 2));
            return new Paper((dots + 2 * margin) * 96 / dpi, double.NaN, new Thickness(margin * 96 / dpi), dpi);
        }

        /// <summary>The two usual rolls. Their real width differs a little: 58 mm rolls are 57 mm wide, 80 mm rolls 79.5 mm.</summary>
        private static double? StandardPrintableWidth(double width)
        {
            if (Math.Abs(width - 80) <= 1) return 72;
            if (Math.Abs(width - 58) <= 1) return 48;
            return null;
        }
    }
}
