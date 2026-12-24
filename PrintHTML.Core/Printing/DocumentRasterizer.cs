using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PrintHTML.Core.Services;

namespace PrintHTML.Core.Printing
{
    /// <summary>Lays a receipt out on one endless page and turns it into pictures.</summary>
    internal static class DocumentRasterizer
    {
        /// <summary>
        /// Value of <c>FrameworkElement.Tag</c> that marks a photo. Photos are dithered when the picture is reduced to black and white;
        /// everything else keeps sharp edges.
        /// </summary>
        public const string PhotoTag = "photo";

        /// <summary>
        /// Darker than this prints black. A little above the middle: thin strokes stay connected and #999 lines still print,
        /// while white text on black stays readable and light backgrounds disappear.
        /// </summary>
        private const int Threshold = 156;

        /// <summary>About 50 m of paper, in CSS pixels.</summary>
        private const double MaxHeight = 200000;

        private const long MaxPicturePixels = 50000000;

        // WPF draws nothing below row 32768 of a bitmap; small bands also keep the memory use of long receipts low.
        private const int BandRows = 2048;

        /// <summary>Draws the document on white, exactly as wide as asked and as tall as its content.</summary>
        /// <param name="pageWidth">Page width in CSS pixels (1/96 inch), page padding included.</param>
        public static BitmapSource Render(FlowDocument document, double pageWidth, double dpi)
        {
            using (var page = new EndlessPage(document, pageWidth, (int)Math.Round(pageWidth * dpi / 96)))
            {
                if ((long)page.Width * page.Height > MaxPicturePixels)
                    throw new PrintException("The receipt is too long for one picture.");

                var picture = new WriteableBitmap(page.Width, page.Height, dpi, dpi, PixelFormats.Bgr32, null);
                foreach (Band band in page.Draw())
                    picture.WritePixels(new Int32Rect(0, band.Top, page.Width, band.Rows), band.Pixels, page.Width * 4, 0);
                picture.Freeze();
                return picture;
            }
        }

        /// <summary>Draws the document in black and white for an ESC/POS printer.</summary>
        /// <param name="dots">Width of the result in printer dots.</param>
        public static MonoBitmap RenderMono(FlowDocument document, double pageWidth, int dots)
        {
            using (var page = new EndlessPage(document, pageWidth, dots))
            {
                var result = new MonoBitmap(page.Width, page.Height);
                List<Int32Rect> photos = page.FindPhotos();
                var gray = new int[page.Width];
                var error = new int[page.Width + 2]; // error[x + 1] is what the row above left over for dot x
                var nextError = new int[page.Width + 2];
                foreach (Band band in page.Draw())
                {
                    for (int row = 0; row < band.Rows; row++)
                    {
                        int y = band.Top + row;
                        for (int x = 0, i = row * page.Width * 4; x < page.Width; x++, i += 4)
                        {
                            gray[x] = (band.Pixels[i] * 29 + band.Pixels[i + 1] * 150 + band.Pixels[i + 2] * 77) >> 8;
                            if (gray[x] < Threshold) result[x, y] = true;
                        }

                        foreach (Int32Rect photo in photos)
                        {
                            if (y >= photo.Y && y < photo.Y + photo.Height) Dither(gray, photo, result, y, error, nextError);
                        }
                        (error, nextError) = (nextError, error);
                        Array.Clear(nextError, 0, nextError.Length);
                    }
                }
                return result;
            }
        }

        /// <summary>Floyd-Steinberg error diffusion for the part of one row that belongs to a photo.</summary>
        private static void Dither(int[] gray, Int32Rect photo, MonoBitmap result, int y, int[] error, int[] nextError)
        {
            int carry = 0;
            for (int x = photo.X; x < photo.X + photo.Width; x++)
            {
                int wanted = gray[x] + carry + error[x + 1];
                bool black = wanted < 128;
                result[x, y] = black;

                int rest = black ? wanted : wanted - 255;
                carry = rest * 7 / 16;
                int left = rest * 3 / 16, below = rest * 5 / 16;
                nextError[x] += left;
                nextError[x + 1] += below;
                nextError[x + 2] += rest - carry - left - below;
            }
        }

        /// <summary>Some rows of the page: four bytes per pixel, blue first.</summary>
        private struct Band
        {
            public int Top;
            public int Rows;
            public byte[] Pixels;
        }

        /// <summary>The document on one page that is as tall as its content.</summary>
        private sealed class EndlessPage : IDisposable
        {
            private readonly FlowDocument _document;
            private readonly DocumentPage _page;
            private readonly double _dotsPerPixel;

            // WPF reports the whole page as used, so an empty element behind the last block tells where the content ends.
            private readonly BlockUIContainer _marker = new BlockUIContainer(new FrameworkElement()) { Margin = new Thickness(0) };

            public EndlessPage(FlowDocument document, double pageWidth, int width)
            {
                Width = width;
                _document = document;
                _dotsPerPixel = width / pageWidth;
                document.ColumnWidth = double.PositiveInfinity;
                if (double.IsNaN(document.PagePadding.Left)) document.PagePadding = new Thickness(0); // "Auto" would add margins
                document.Blocks.Add(_marker);
                try
                {
                    var paginator = (DynamicDocumentPaginator)((IDocumentPaginatorSource)document).DocumentPaginator;
                    paginator.IsBackgroundPaginationEnabled = false;
                    paginator.PageSize = new Size(pageWidth, MaxHeight);
                    _page = paginator.GetPage(0);

                    var end = (UIElement)_marker.Child;
                    if (!end.IsDescendantOf(_page.Visual)) throw new PrintException("The receipt is too long: it needs more than 50 m of paper.");
                    double height = end.TransformToAncestor(_page.Visual).Transform(new Point()).Y + document.PagePadding.Bottom;
                    Height = Math.Max(1, (int)Math.Ceiling(height * _dotsPerPixel - 0.01));
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public int Width { get; }
            public int Height { get; }

            /// <summary>Draws the page on white, band by band from top to bottom. All bands use the same array.</summary>
            public IEnumerable<Band> Draw()
            {
                double pixelsPerDot = 1 / _dotsPerPixel;
                var white = new DrawingVisual();
                using (DrawingContext context = white.RenderOpen())
                    context.DrawRectangle(Brushes.White, null, new Rect(0, 0, (Width + 1) * pixelsPerDot, (BandRows + 1) * pixelsPerDot));

                var content = new ContainerVisual();
                content.Children.Add(_page.Visual);
                try
                {
                    int bandRows = Math.Min(BandRows, Height);
                    var bitmap = new RenderTargetBitmap(Width, bandRows, 96 * _dotsPerPixel, 96 * _dotsPerPixel, PixelFormats.Pbgra32);
                    var pixels = new byte[Width * 4 * bandRows];
                    for (int top = 0; top < Height; top += bandRows)
                    {
                        bitmap.Render(white);
                        content.Offset = new Vector(0, -top * pixelsPerDot);
                        bitmap.Render(content);
                        bitmap.CopyPixels(pixels, Width * 4, 0);
                        yield return new Band { Top = top, Rows = Math.Min(bandRows, Height - top), Pixels = pixels };
                    }
                }
                finally
                {
                    content.Children.Clear();
                }
            }

            /// <summary>Finds the photos and where they are on the page, in dots.</summary>
            public List<Int32Rect> FindPhotos()
            {
                var photos = new List<Int32Rect>();
                var open = new Stack<DependencyObject>();
                open.Push(_page.Visual);
                while (open.Count > 0)
                {
                    DependencyObject current = open.Pop();
                    if (current is FrameworkElement element && PhotoTag.Equals(element.Tag))
                    {
                        Rect bounds = element.TransformToAncestor(_page.Visual).TransformBounds(new Rect(element.RenderSize));
                        bounds.Scale(_dotsPerPixel, _dotsPerPixel);
                        bounds.Intersect(new Rect(0, 0, Width, Height));
                        if (bounds.IsEmpty) continue;
                        int left = (int)Math.Floor(bounds.Left), top = (int)Math.Floor(bounds.Top);
                        photos.Add(new Int32Rect(left, top, (int)Math.Ceiling(bounds.Right) - left, (int)Math.Ceiling(bounds.Bottom) - top));
                        continue;
                    }
                    for (int i = VisualTreeHelper.GetChildrenCount(current) - 1; i >= 0; i--) open.Push(VisualTreeHelper.GetChild(current, i));
                }
                return photos;
            }

            public void Dispose()
            {
                _page?.Dispose();
                _document.Blocks.Remove(_marker);
            }
        }
    }
}
