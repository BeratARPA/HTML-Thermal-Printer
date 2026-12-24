using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PrintHTML.Core.Printing;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    public class DocumentRasterizerTests
    {
        private const int Dots = 576;
        private const double Width = Dots * 96 / 203.0;
        private const double Dot = 96 / 203.0;

        [Fact]
        public void The_picture_is_as_wide_as_asked_and_as_tall_as_the_content()
        {
            Sta.Run(() =>
            {
                MonoBitmap ten = Mono(Text(10)), thirty = Mono(Text(30));
                Assert.Equal(Dots, ten.Width);
                Assert.InRange(ten.Height, 10 * 12, 10 * 60);
                Assert.InRange(thirty.Height, 3 * ten.Height - 3, 3 * ten.Height + 3);
            });
        }

        [Fact]
        public void The_page_padding_belongs_to_the_picture()
        {
            Sta.Run(() =>
            {
                FlowDocument document = Text(3);
                int plain = DocumentRasterizer.Render(document, Width, 203).PixelHeight;
                document.PagePadding = new Thickness(0, 10, 0, 20);
                int padded = DocumentRasterizer.Render(document, Width, 203).PixelHeight;
                Assert.InRange(padded - plain, 30 * 203 / 96 - 1, 30 * 203 / 96 + 2);
            });
        }

        [Fact]
        public void The_document_stays_as_it_was()
        {
            Sta.Run(() =>
            {
                FlowDocument document = Text(5);
                byte[] first = Mono(document).Data;
                Assert.Equal(5, document.Blocks.Count);
                Assert.Equal(first, Mono(document).Data);
            });
        }

        [Fact]
        public void An_empty_document_is_no_error()
        {
            Sta.Run(() =>
            {
                Assert.Equal(0, EscPosReader.CountBlack(Mono(new FlowDocument())));
                Assert.Equal(640, DocumentRasterizer.Render(new FlowDocument(), 640 * Dot, 203).PixelWidth);
            });
        }

        [Fact]
        public void A_receipt_of_several_metres_keeps_its_last_line()
        {
            // WPF stops drawing at row 32768 of a bitmap, without an error.
            Sta.Run(() =>
            {
                FlowDocument document = Text(1);
                document.Blocks.Add(new BlockUIContainer(new Border { Height = 40000 * Dot }) { Margin = new Thickness(0) });
                document.Blocks.Add(new Paragraph(new Run("last")) { Margin = new Thickness(0) });

                MonoBitmap mono = Mono(document);
                Assert.True(EscPosReader.CountBlack(mono, 0, mono.Height - 40, Dots, 40) > 20);

                BitmapSource picture = DocumentRasterizer.Render(document, Width, 203);
                var rows = new byte[Dots * 4 * 40];
                picture.CopyPixels(new Int32Rect(0, picture.PixelHeight - 40, Dots, 40), rows, Dots * 4, 0);
                Assert.Contains(rows.Where((_, i) => i % 4 == 0), blue => blue < 100);
            });
        }

        [Fact]
        public void An_endless_receipt_is_refused()
        {
            Sta.Run(() =>
            {
                FlowDocument document = Text(1);
                for (int i = 0; i < 3; i++) document.Blocks.Add(new BlockUIContainer(new Border { Height = 90000 }));
                Assert.Contains("too long", Assert.Throws<PrintException>(() => Mono(document)).Message);
                Assert.Equal(4, document.Blocks.Count);
            });
        }

        [Fact]
        public void Dots_that_are_drawn_exactly_stay_exact()
        {
            Sta.Run(() =>
            {
                // Like the bars of a barcode: 2 dots black, 2 dots white, in the middle of the paper.
                var bars = new DrawingGroup();
                for (int i = 0; i < 50; i++) bars.Children.Add(new GeometryDrawing(Brushes.Black, null, new RectangleGeometry(new Rect(i * 4 * Dot, 0, 2 * Dot, 40 * Dot))));
                var image = new Image { Source = new DrawingImage(bars), Width = 198 * Dot, Height = 40 * Dot, SnapsToDevicePixels = true };
                MonoBitmap mono = Mono(new FlowDocument(new BlockUIContainer(image) { Margin = new Thickness(0) }));

                string row = new string(Enumerable.Range(0, Dots).Select(x => mono[x, 20] ? '#' : ' ').ToArray()).Trim();
                Assert.Equal(string.Join("  ", Enumerable.Repeat("##", 50)), row);
            });
        }

        [Fact]
        public void A_thin_line_has_no_holes()
        {
            Sta.Run(() =>
            {
                var line = new Border { Height = 1, Background = Brushes.Black };
                foreach (double offset in new[] { 0, 0.13, 0.3, 0.77 })
                {
                    MonoBitmap mono = Mono(new FlowDocument(new BlockUIContainer(line) { Margin = new Thickness(0, 0, 0, 0), Padding = new Thickness(0, offset, 0, 3) }));
                    int solid = Enumerable.Range(0, mono.Height).Count(y => EscPosReader.CountBlack(mono, 0, y, Dots, 1) == Dots);
                    Assert.InRange(solid, 1, 3);
                    ((BlockUIContainer)line.Parent).Child = null;
                }
            });
        }

        [Fact]
        public void Photos_are_dithered_and_everything_else_is_not()
        {
            Sta.Run(() =>
            {
                MonoBitmap photo = Mono(GrayBox(128, DocumentRasterizer.PhotoTag));
                Assert.InRange(EscPosReader.CountBlack(photo) / (double)(photo.Width * photo.Height), 0.45, 0.55);

                Assert.Equal(0, EscPosReader.CountBlack(Mono(GrayBox(200, null))));
                MonoBitmap dark = Mono(GrayBox(100, null));
                Assert.Equal(dark.Width * dark.Height, EscPosReader.CountBlack(dark));
            });
        }

        [Theory]
        [InlineData(32)]
        [InlineData(224)]
        public void The_brightness_of_a_photo_is_kept(byte gray)
        {
            Sta.Run(() =>
            {
                MonoBitmap photo = Mono(GrayBox(gray, DocumentRasterizer.PhotoTag));
                Assert.InRange(EscPosReader.CountBlack(photo) / (double)(photo.Width * photo.Height), 1 - gray / 255.0 - 0.02, 1 - gray / 255.0 + 0.02);
            });
        }

        private static MonoBitmap Mono(FlowDocument document) => DocumentRasterizer.RenderMono(document, Width, Dots);

        private static FlowDocument Text(int lines)
        {
            var document = new FlowDocument { FontFamily = new FontFamily("Consolas"), FontSize = 11.77, PagePadding = new Thickness(0) };
            for (int i = 0; i < lines; i++) document.Blocks.Add(new Paragraph(new Run("Toplam 12,50")) { Margin = new Thickness(0) });
            return document;
        }

        private static FlowDocument GrayBox(byte gray, object? tag)
        {
            var box = new Border { Width = Width, Height = 200 * Dot, Background = new SolidColorBrush(Color.FromRgb(gray, gray, gray)), Tag = tag };
            return new FlowDocument(new BlockUIContainer(box) { Margin = new Thickness(0) });
        }
    }
}
