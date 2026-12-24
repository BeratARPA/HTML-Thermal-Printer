using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Xps.Packaging;
using System.Windows.Xps.Serialization;
using PrintHTML.Core.Rendering;
using Xunit;
using ZXing;

namespace PrintHTML.Tests
{
    public class CodeImageTests
    {
        private const string Turkish = "Çiğ köfte 12,50 ₺, ĞÜŞİÖÇ ğüşıöç";

        [Theory]
        [InlineData("CODE128", "ABC-abc 1234567", "ABC-abc 1234567")]
        [InlineData("CODE93", "Abc 12+3", "Abc 12+3")]
        [InlineData("CODE39", "abc-12 $/%.", "ABC-12 $/%.")]
        [InlineData("EAN13", "123456789012", "1234567890128")]
        [InlineData("EAN13", "1234567890128", "1234567890128")]
        [InlineData("EAN8", "1234567", "12345670")]
        [InlineData("UPCA", "03600029145", "036000291452")]
        [InlineData("UPCE", "0123456", "01234565")]
        [InlineData("UPCE", "01234565", "01234565")]
        [InlineData("ITF", "12345678901231", "12345678901231")]
        [InlineData("CODABAR", "12-34$5:6/7.8+9", "12-34$5:6/7.8+9")]
        [InlineData("CODABAR", "a40156b", "40156")]
        public void One_dimensional_codes_can_be_scanned_and_show_what_the_scanner_reads(string type, string text, string expected) => Sta.Run(() =>
        {
            foreach (var (width, height) in new[] { (272.0, 100.0), (181.4, 50.0), (300.0, 30.0) })
            {
                FrameworkElement code = Create(text, type, width, height);
                Assert.Equal(new Size(width, height), new Size(code.Width, code.Height));
                Assert.Equal(expected, ((CodeElement)code).Label);
                Assert.Equal(expected, new Print(code).Scan()?.Text);
            }
        });

        [Theory]
        [InlineData("QR")]
        [InlineData("PDF417")]
        [InlineData("DATAMATRIX")]
        [InlineData("AZTEC")]
        public void Two_dimensional_codes_can_be_scanned(string type) => Sta.Run(() =>
        {
            foreach (string text in new[] { Turkish, "https://example.com/?no=123&total=45.90" })
            {
                foreach (var (width, height) in new[] { (272.0, 100.0), (181.4, 80.0), (110.0, 240.0) })
                {
                    Assert.Equal(text, new Print(Create(text, type, width, height)).Scan()?.Text);
                }
            }
        });

        [Theory]
        [InlineData("L", "L")]
        [InlineData("m", "M")]
        [InlineData("Q", "Q")]
        [InlineData("H", "H")]
        [InlineData(null, "Q")]
        [InlineData("?", "Q")]
        public void Qr_codes_have_the_wanted_error_correction_and_plain_text(string? level, string expected) => Sta.Run(() =>
        {
            foreach (double size in new[] { 80.0, 150.0, 272.0 })
            {
                FrameworkElement? code = CodeImage.CreateQr(Turkish, size, level, 203, out string? error);
                Assert.Null(error);
                Result? result = new Print(code!).Scan();
                Assert.Equal(Turkish, result?.Text);
                Assert.Equal(expected, result!.ResultMetadata[ResultMetadataType.ERROR_CORRECTION_LEVEL]);
                Assert.Equal("]Q1", result.ResultMetadata[ResultMetadataType.SYMBOLOGY_IDENTIFIER]); // "]Q2" is a code with an ECI header
            }
        });

        [Theory]
        [InlineData("upca", BarcodeFormat.UPC_A)]
        [InlineData("Upc_A", BarcodeFormat.UPC_A)]
        [InlineData("code_39", BarcodeFormat.CODE_39)]
        [InlineData("codabar", BarcodeFormat.CODABAR)]
        [InlineData("itf", BarcodeFormat.ITF)]
        [InlineData("pdf_417", BarcodeFormat.PDF_417)]
        [InlineData("data_matrix", BarcodeFormat.DATA_MATRIX)]
        [InlineData("qr_code", BarcodeFormat.QR_CODE)]
        [InlineData("QRCODE", BarcodeFormat.QR_CODE)]
        [InlineData("nonsense", BarcodeFormat.CODE_128)]
        [InlineData(null, BarcodeFormat.CODE_128)]
        public void Type_names_work_in_any_case_and_culture(string? type, BarcodeFormat expected) => Sta.Run(() =>
        {
            Assert.Equal(expected, new Print(Create("036000291452", type, 272, 100)).Scan()?.BarcodeFormat);
        }, "tr-TR");

        [Theory]
        [InlineData(203, 57)] // WPF rounds to 1/16 of a dot, which made modules uneven at places like these
        [InlineData(300, 6.25)]
        [InlineData(203, 39.17)]
        [InlineData(180, 10)]
        public void All_modules_have_the_same_width_wherever_the_code_stands(double dpi, double x) => Sta.Run(() =>
        {
            foreach (string type in new[] { "EAN13", "QR" })
            {
                var print = new Print(Create("123456789012", type, 180, 60, false, dpi), dpi, x);
                int[] runs = print.Runs(print.Height / 2);
                Assert.All(runs, run => Assert.Equal(0, run % runs.Min()));
                Assert.DoesNotContain(print.Pixels, pixel => pixel != 0 && pixel != 255);
            }
        });

        [Theory]
        [InlineData("EAN13")]
        [InlineData("QR")]
        public void Modules_stay_on_whole_dots_when_a_driver_prints_them(string type) => Sta.Run(() =>
        {
            // Drivers get the page as XPS, which keeps only two decimals of a coordinate.
            using var package = Package.Open(new MemoryStream(), FileMode.Create, FileAccess.ReadWrite);
            var document = new XpsDocument(package, CompressionOption.NotCompressed, "memory://" + type + ".xps");
            var manager = new XpsSerializationManager(new XpsPackagingPolicy(document), false);
            manager.SaveAsXaml(Create("123456789012", type, 150, 100, false));
            manager.Commit();

            PackagePart page = package.GetParts().Single(part => part.Uri.OriginalString.EndsWith(".fpage", StringComparison.Ordinal));
            string xml = new StreamReader(page.GetStream()).ReadToEnd();
            string bars = Regex.Match(xml, "#FF000000\" Data=\"([^\"]+)").Groups[1].Value;
            Assert.Matches("^M[0-9]+,[0-9]+L", bars);
            string[] horizontal = Regex.Matches(bars, "([0-9.]+),").Cast<Match>().Select(match => match.Groups[1].Value).ToArray();
            Assert.All(horizontal, x => Assert.DoesNotContain(".", x));
        });

        [Theory]
        [InlineData("QR", 100, 8)] // 211 dots for 21 modules and 2 white ones on each side
        [InlineData("QR", 50, 4)]
        [InlineData("EAN13", 272, 5)] // 575 dots for 95 modules and 5 white ones on each side
        [InlineData("EAN13", 200, 4)]
        [InlineData("EAN13", 91, 2)] // 192 dots: less white space, because thinner bars would be worse
        [InlineData("EAN13", 50, 1)]
        public void Modules_are_as_large_as_the_box_allows(string type, double width, int dots) => Sta.Run(() =>
        {
            var print = new Print(Create("123456789012", type, width, 100));
            Assert.Equal(dots, print.Runs(print.Height / 2).Min());
        });

        [Theory]
        [InlineData("QR", "Merhaba")]
        [InlineData("PDF417", "Merhaba")]
        [InlineData("DATAMATRIX", "Merhaba")]
        [InlineData("EAN13", "1234567890128")]
        [InlineData("UPCA", "036000291452")]
        public void The_box_brings_its_own_white_space(string type, string text) => Sta.Run(() =>
        {
            Assert.Equal(text, new Print(Create(text, type, 200, 100), paper: Brushes.Black).Scan()?.Text);
        });

        [Theory]
        [InlineData("QR")]
        [InlineData("EAN13")]
        public void Codes_are_not_mirrored_in_right_to_left_text(string type) => Sta.Run(() =>
        {
            // Many scanners read mirrored codes too, so this compares the pictures.
            FrameworkElement code = Create("123456789012", type, 150, 100);
            byte[] normal = new Print(code).Pixels, inRightToLeftText = new Print(code, direction: FlowDirection.RightToLeft).Pixels;
            Assert.Equal(normal.Length, inRightToLeftText.Length);
            // WPF mirrors twice there, which can round the edges of the digits differently.
            Assert.InRange(normal.Zip(inRightToLeftText, (a, b) => Math.Abs(a - b)).Max(), 0, 2);
        });

        [Fact]
        public void The_text_line_shrinks_to_the_width_of_the_box() => Sta.Run(() =>
        {
            // 24 digits need 168 dots for the bars, but 158 pixels for the text at its normal size.
            var print = new Print(Create("123456789012345678901234", "CODE128", 100, 60), x: 40);
            Assert.True(print.HasInk(40, 100));
            Assert.False(print.HasInk(0, 39.5));
            Assert.False(print.HasInk(140.5, 180));
        });

        [Fact]
        public void Without_the_text_line_the_bars_use_the_full_height() => Sta.Run(() =>
        {
            Assert.Null(((CodeElement)Create("123456789012", "EAN13", 200, 100, showText: false)).Label);
            Assert.True(BarHeight(false) > 99);
            Assert.InRange(BarHeight(true), 80, 90);

            double BarHeight(bool showText)
            {
                var print = new Print(Create("123456789012", "EAN13", 200, 100, showText));
                int bars = print.Runs(print.Height / 2).Length;
                return Enumerable.Range(0, print.Height).Count(y => print.Runs(y).Length == bars) * 96 / 203.0;
            }
        });

        [Theory]
        [InlineData("EAN13", "12345678901X", "EAN13 needs 12 or 13 digits")]
        [InlineData("EAN13", "١٢٣٤٥٦٧٨٩٠١٢", "EAN13 needs 12 or 13 digits")]
        [InlineData("EAN13", "1234567890123", "wrong check digit, it should be 8")]
        [InlineData("EAN8", "123", "EAN8 needs 7 or 8 digits")]
        [InlineData("UPCA", "036000291453", "wrong check digit, it should be 2")]
        [InlineData("UPCE", "01234566", "wrong check digit, it should be 5")]
        [InlineData("UPCE", "2123456", "UPCE needs 7 or 8 digits, the first one 0 or 1")]
        [InlineData("ITF", "123", "ITF needs an even number of digits")]
        [InlineData("CODABAR", "12A34", "CODABAR holds only digits and - $ : / . +")]
        [InlineData("CODE39", "ŞİŞ", "CODE39 holds only A-Z, digits, blanks and - . $ / + %")]
        [InlineData("CODE128", "ayşe", "this type holds only ASCII characters")]
        [InlineData("CODE128", " \t ", "no text")]
        [InlineData("QR", "", "no text")]
        public void Wrong_data_gives_a_reason(string type, string text, string reason) => Sta.Run(() =>
        {
            Assert.Null(CodeImage.CreateBarcode(text, type, 272, 100, true, 203, out string? error));
            Assert.Equal(reason, error);
        });

        [Fact]
        public void Codes_that_do_not_fit_give_a_reason() => Sta.Run(() =>
        {
            foreach (string type in new[] { "QR", "PDF417", "DATAMATRIX", "AZTEC", "CODE128" })
            {
                Assert.Null(CodeImage.CreateBarcode(new string('x', 70), type, 40, 10, true, 203, out string? error));
                Assert.Equal("too long for this size", error);
            }
            foreach (double size in new[] { 0, -10, double.NaN, double.PositiveInfinity, 1e9 })
            {
                Assert.Null(CodeImage.CreateQr("text", size, null, 203, out string? error));
                Assert.Equal("wrong size", error);
            }
        });

        [Theory]
        [InlineData("CODE128")]
        [InlineData("CODE93")]
        [InlineData("CODE39")]
        [InlineData("EAN13")]
        [InlineData("UPCE")]
        [InlineData("ITF")]
        [InlineData("CODABAR")]
        [InlineData("PDF417")]
        [InlineData("DATAMATRIX")]
        [InlineData("AZTEC")]
        [InlineData("QR")]
        public void No_text_leads_to_an_exception(string type) => Sta.Run(() =>
        {
            string[] texts = { "\0", "\uD800", "a\nb\r\nc", "😀", "ñòóô", "ğ?", "A", "\u001E\u0004", new string('9', 7088), new string('ğ', 7089), new string('x', 100000) };
            foreach (string text in texts)
            {
                FrameworkElement? code = CodeImage.CreateBarcode(text, type, 272, 9999, true, 203, out string? error);
                Assert.True(code == null ^ error == null);
            }
        });

        private static FrameworkElement Create(string text, string? type, double width, double height, bool showText = true, double dpi = 203)
        {
            FrameworkElement? code = CodeImage.CreateBarcode(text, type, width, height, showText, dpi, out string? error);
            Assert.Null(error);
            return code!;
        }

        /// <summary>A code on a piece of paper, drawn as the dots of a printer. It stands 4 mm from the edges.</summary>
        private sealed class Print
        {
            private readonly double _dpi;

            public Print(FrameworkElement code, double dpi = 203, double x = 15.2, Brush? paper = null, FlowDirection direction = FlowDirection.LeftToRight)
            {
                _dpi = dpi;
                var page = new Border { Background = paper ?? Brushes.White, Padding = new Thickness(x, 15.2, x, 15.2), FlowDirection = direction, Child = code };
                page.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                page.Arrange(new Rect(page.DesiredSize));
                Width = (int)(page.ActualWidth * dpi / 96);
                Height = (int)(page.ActualHeight * dpi / 96);
                var bitmap = new RenderTargetBitmap(Width, Height, dpi, dpi, PixelFormats.Pbgra32);
                bitmap.Render(page);
                Pixels = new byte[Width * Height];
                new FormatConvertedBitmap(bitmap, PixelFormats.Gray8, null, 0).CopyPixels(Pixels, Width, 0);
                page.Child = null;
            }

            public int Width { get; }

            public int Height { get; }

            public byte[] Pixels { get; }

            public Result? Scan()
            {
                var reader = new BarcodeReaderGeneric { AutoRotate = true };
                reader.Options.TryHarder = true;
                return reader.Decode(Pixels, Width, Height, RGBLuminanceSource.BitmapFormat.Gray8);
            }

            /// <summary>Widths of the dark and light stretches in a line, without the paper before and after the code.</summary>
            public int[] Runs(int y)
            {
                var runs = new List<int>();
                int start = 0;
                for (int x = 1; x < Width; x++)
                {
                    if (Pixels[y * Width + x] == Pixels[y * Width + x - 1]) continue;
                    runs.Add(x - start);
                    start = x;
                }
                return runs.Skip(1).ToArray();
            }

            /// <summary>Is anything printed between two places, given in pixels?</summary>
            public bool HasInk(double from, double to)
                => Pixels.Where((pixel, i) => pixel != 255 && i % Width >= from * _dpi / 96 && i % Width < to * _dpi / 96).Any();
        }
    }
}
