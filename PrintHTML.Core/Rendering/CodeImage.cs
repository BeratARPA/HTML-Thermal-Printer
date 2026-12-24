using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using ZXing;
using ZXing.Common;
using ZXing.Datamatrix.Encoder;
using ZXing.OneD;
using ZXing.PDF417.Internal;
using ZXing.QrCode.Internal;

namespace PrintHTML.Core.Rendering
{
    /// <summary>Draws QR codes and barcodes as vector graphics whose modules are a whole number of printer dots wide.</summary>
    internal static class CodeImage
    {
        /// <summary>Digits in the largest QR code. No other code holds more, and some encoders are very slow with longer texts.</summary>
        private const int MaxLength = 7089;

        /// <summary>Pixels. Larger boxes can only come from mistakes or bad intentions.</summary>
        private const double MaxSize = 10000;

        private static readonly Dictionary<string, BarcodeFormat> Types = new Dictionary<string, BarcodeFormat>(StringComparer.OrdinalIgnoreCase)
        {
            ["CODE128"] = BarcodeFormat.CODE_128,
            ["CODE93"] = BarcodeFormat.CODE_93,
            ["CODE39"] = BarcodeFormat.CODE_39,
            ["EAN13"] = BarcodeFormat.EAN_13,
            ["EAN8"] = BarcodeFormat.EAN_8,
            ["UPCA"] = BarcodeFormat.UPC_A,
            ["UPCE"] = BarcodeFormat.UPC_E,
            ["ITF"] = BarcodeFormat.ITF,
            ["CODABAR"] = BarcodeFormat.CODABAR,
            ["QR"] = BarcodeFormat.QR_CODE,
            ["QRCODE"] = BarcodeFormat.QR_CODE,
            ["PDF417"] = BarcodeFormat.PDF_417,
            ["DATAMATRIX"] = BarcodeFormat.DATA_MATRIX,
            ["AZTEC"] = BarcodeFormat.AZTEC
        };

        /// <summary>
        /// Creates a QR code in a box of <paramref name="size"/> x <paramref name="size"/> pixels.
        /// Returns null and the reason when that is not possible. Never throws for bad data.
        /// </summary>
        /// <param name="level">Error correction: L, M, Q or H. Anything else means Q.</param>
        public static FrameworkElement? CreateQr(string text, double size, string? level, double dpi, out string? error)
            => Create(text, BarcodeFormat.QR_CODE, level, size, size, false, dpi, out error);

        /// <summary>
        /// Creates a barcode in a box of <paramref name="width"/> x <paramref name="height"/> pixels, text line included.
        /// Returns null and the reason when that is not possible. Never throws for bad data.
        /// </summary>
        /// <param name="type">EAN13, CODE128, PDF417, ... Null or unknown means CODE128.</param>
        /// <param name="showText">Print the human-readable text below one-dimensional codes.</param>
        public static FrameworkElement? CreateBarcode(string text, string? type, double width, double height, bool showText, double dpi, out string? error)
        {
            if (!Types.TryGetValue((type ?? "").Replace("_", ""), out BarcodeFormat format)) format = BarcodeFormat.CODE_128;
            return Create(text, format, null, width, height, showText, dpi, out error);
        }

        private static FrameworkElement? Create(
            string text, BarcodeFormat format, string? level, double width, double height, bool showText, double dpi, out string? error)
        {
            text = (text ?? "").Trim();
            error = Check(format, ref text);
            if (error == null && !(width > 0 && width < MaxSize && height > 0 && height < MaxSize)) error = "wrong size";
            if (error != null) return null;

            // The box in printer dots. The small addition makes up for rounding errors in sizes that were calculated from dots.
            int columns = (int)(width * dpi / 96 + 0.01), rows = (int)(height * dpi / 96 + 0.01);

            BitMatrix? matrix;
            try
            {
                matrix = Encode(format, text, level, columns, rows);
            }
            catch (Exception) // ZXing throws many kinds, also when a text is only too long
            {
                error = "too long, or characters that this type cannot hold";
                return null;
            }

            int scale = matrix == null ? 0 : Math.Min(columns / matrix.Width, rows / matrix.Height);
            if (matrix == null || scale < 1)
            {
                error = "too long for this size";
                return null;
            }

            double dot = 96 / dpi;
            if (!IsOneDimensional(format))
            {
                Geometry squares = Draw(matrix, (columns - matrix.Width * scale) / 2, (rows - matrix.Height * scale) / 2, scale, scale);
                return new CodeElement(width, height, dot, squares, null);
            }

            // Scanners need about ten white modules on each side of the bars. Five of them lie in the box, the paper around it has the rest.
            // Bars of a single dot would be worse than a narrow margin, so it never costs the second dot.
            if (scale > 2) scale = Math.Max(2, columns / (matrix.Width + 10));
            FormattedText? label = showText ? CreateLabel(format, text, width, height) : null;
            Geometry bars = Draw(matrix, (columns - matrix.Width * scale) / 2, 0, scale, (height - (label?.Height ?? 0)) / dot);
            return new CodeElement(width, height, dot, bars, label);
        }

        private static bool IsOneDimensional(BarcodeFormat format)
            => !(format is BarcodeFormat.QR_CODE or BarcodeFormat.PDF_417 or BarcodeFormat.DATA_MATRIX or BarcodeFormat.AZTEC);

        /// <summary>Checks the text and completes it to what a scanner will read. Returns the reason when it cannot be encoded.</summary>
        private static string? Check(BarcodeFormat format, ref string text)
        {
            if (text.Length == 0) return "no text";
            if (text.Length > MaxLength) return "the text is too long";
            if (!IsOneDimensional(format)) return null;
            if (format == BarcodeFormat.CODE_39) text = text.ToUpperInvariant(); // it has no lower case letters

            // The number is the full length of codes that end with a check digit.
            (string pattern, int length, string rule) = format switch
            {
                BarcodeFormat.EAN_13 => ("[0-9]{12,13}", 13, "EAN13 needs 12 or 13 digits"),
                BarcodeFormat.EAN_8 => ("[0-9]{7,8}", 8, "EAN8 needs 7 or 8 digits"),
                BarcodeFormat.UPC_A => ("[0-9]{11,12}", 12, "UPCA needs 11 or 12 digits"),
                BarcodeFormat.UPC_E => ("[01][0-9]{6,7}", 8, "UPCE needs 7 or 8 digits, the first one 0 or 1"),
                BarcodeFormat.ITF => ("([0-9]{2})+", 0, "ITF needs an even number of digits"),
                BarcodeFormat.CODABAR => ("[0-9$:/.+-]+|[A-Da-d][0-9$:/.+-]+[A-Da-d]", 0, "CODABAR holds only digits and - $ : / . +"),
                BarcodeFormat.CODE_39 => ("[0-9A-Z. $/+%-]+", 0, "CODE39 holds only A-Z, digits, blanks and - . $ / + %"),
                _ => (@"[\x00-\x7F]+", 0, "this type holds only ASCII characters")
            };
            if (!Regex.IsMatch(text, "^(" + pattern + ")$")) return rule;
            if (length == 0) return null;

            // UPC-E is a short form. Its check digit is that of the UPC-A number it stands for.
            string number = text.Substring(0, length - 1);
            string full = format == BarcodeFormat.UPC_E ? UPCEReader.convertUPCEtoUPCA(number) : number;
            char digit = OneDimensionalCodeWriter.CalculateChecksumDigitModulo10(full).Last();
            if (text.Length == length && text[length - 1] != digit) return "wrong check digit, it should be " + digit;
            text = number + digit;
            return null;
        }

        /// <summary>The line below the bars. It shrinks when it would be wider than the box or leave too little room for the bars.</summary>
        private static FormattedText CreateLabel(BarcodeFormat format, string text, double width, double height)
        {
            if (format == BarcodeFormat.CODABAR) text = text.Trim("ABCDabcd".ToCharArray()); // the start and stop letters are not data
            double size = Math.Min(12, height / 4);
            var label = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Consolas"), size, Brushes.Black, 1)
            {
                MaxLineCount = 1
            };
            if (label.Width > width) label.SetFontSize(size * width / label.Width);
            return label;
        }

        /// <summary>Encodes the text with one cell per module. Returns null when it does not fit into the given number of dots.</summary>
        private static BitMatrix? Encode(BarcodeFormat format, string text, string? level, int columns, int rows)
        {
            var writer = new MultiFormatWriter();
            if (IsOneDimensional(format)) return writer.encode(text, format, 0, 0, new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = 0 });

            var hints = new Dictionary<EncodeHintType, object>
            {
                [EncodeHintType.MARGIN] = 2,
                [EncodeHintType.DATA_MATRIX_SHAPE] = SymbolShapeHint.FORCE_SQUARE
            };
            if (format == BarcodeFormat.QR_CODE)
            {
                hints[EncodeHintType.ERROR_CORRECTION] = ParseLevel(level);
                // Phones recognise UTF-8 on their own, and some cannot read the header that would announce it.
                hints[EncodeHintType.CHARACTER_SET] = "UTF-8";
                hints[EncodeHintType.DISABLE_ECI] = true;
            }
            else if (text.Any(c => c > 255))
            {
                hints[EncodeHintType.CHARACTER_SET] = "UTF-8"; // the other codes hold Latin-1 text unless a header says something else
            }
            return format == BarcodeFormat.PDF_417 ? EncodePdf417(writer, text, hints, columns, rows) : writer.encode(text, format, 0, 0, hints);
        }

        /// <summary>PDF417 codes have no fixed shape. ZXing finds one for a given space, so this looks for the largest modules that still fit.</summary>
        private static BitMatrix? EncodePdf417(Writer writer, string text, Dictionary<EncodeHintType, object> hints, int columns, int rows)
        {
            hints[EncodeHintType.ERROR_CORRECTION] = PDF417ErrorCorrectionLevel.AUTO;
            hints[EncodeHintType.PDF417_ASPECT_RATIO] = PDF417AspectRatio.A3; // rows are three modules high

            BitMatrix? best = null;
            int low = 1, high = Math.Min(Math.Max(columns, rows) / 107, Math.Min(columns, rows) / 13); // the smallest code has 107 x 13 modules
            while (low <= high)
            {
                int scale = (low + high) / 2;
                BitMatrix matrix = writer.encode(text, BarcodeFormat.PDF_417, columns / scale - 4, rows / scale - 4, hints);
                if (matrix.Width <= columns / scale && matrix.Height <= rows / scale)
                {
                    best = matrix;
                    low = scale + 1;
                }
                else
                {
                    high = scale - 1;
                }
            }
            return best;
        }

        private static ErrorCorrectionLevel ParseLevel(string? level) => level?.Trim().ToUpperInvariant() switch
        {
            "L" => ErrorCorrectionLevel.L,
            "M" => ErrorCorrectionLevel.M,
            "H" => ErrorCorrectionLevel.H,
            _ => ErrorCorrectionLevel.Q
        };

        /// <summary>Draws the dark modules. All measures are in dots.</summary>
        private static Geometry Draw(BitMatrix matrix, int left, int top, int moduleWidth, double moduleHeight)
        {
            var geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                for (int y = 0; y < matrix.Height; y++)
                {
                    BitArray row = matrix.getRow(y, null);
                    double y1 = top + y * moduleHeight, y2 = top + (y + 1) * moduleHeight;
                    // Neighbouring dark modules become one rectangle.
                    for (int start = row.getNextSet(0), end; start < matrix.Width; start = row.getNextSet(end))
                    {
                        end = row.getNextUnset(start);
                        double x1 = left + start * moduleWidth, x2 = left + end * moduleWidth;
                        context.BeginFigure(new Point(x1, y1), true, true);
                        context.PolyLineTo(new[] { new Point(x2, y1), new Point(x2, y2), new Point(x1, y2) }, false, false);
                    }
                }
            }
            geometry.Freeze();
            return geometry;
        }
    }

    /// <summary>A finished code of fixed size: the modules and the text line below them.</summary>
    internal sealed class CodeElement : FrameworkElement
    {
        private readonly double _dot;
        private readonly Geometry _modules;
        private readonly FormattedText? _label;

        /// <param name="dot">Size of a printer dot in pixels.</param>
        /// <param name="modules">The dark modules, measured in dots.</param>
        public CodeElement(double width, double height, double dot, Geometry modules, FormattedText? label)
        {
            Width = width;
            Height = height;
            _dot = dot;
            _modules = modules;
            _label = label;
            RenderOptions.SetEdgeMode(this, EdgeMode.Aliased); // grey edges would make modules a dot wider or narrower
            FlowDirection = FlowDirection.LeftToRight; // WPF would mirror the code in right-to-left text
        }

        /// <summary>The printed text line.</summary>
        public string? Label => _label?.Text;

        protected override void OnRender(DrawingContext drawingContext)
        {
            // The white ground keeps the code readable in a coloured cell.
            drawingContext.DrawRectangle(Brushes.White, null, new Rect(0, 0, Width, Height));

            // Rounding must not make single modules a dot wider or narrower. Printing through a driver keeps only two decimals of a coordinate,
            // which is enough for whole dots, but all decimals of the scale. The guidelines put the code on the dots, wherever the element stands.
            Rect bounds = _modules.Bounds;
            drawingContext.PushTransform(new ScaleTransform(_dot, _dot));
            drawingContext.PushGuidelineSet(new GuidelineSet(new[] { bounds.Left }, new[] { bounds.Top }));
            drawingContext.DrawGeometry(Brushes.Black, null, _modules);
            drawingContext.Pop();
            drawingContext.Pop();

            if (_label != null) drawingContext.DrawText(_label, new Point((Width - _label.Width) / 2, Height - _label.Height));
        }
    }
}
