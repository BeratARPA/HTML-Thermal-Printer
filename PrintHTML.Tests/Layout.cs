using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using PrintHTML.Core.Rendering;

namespace PrintHTML.Tests
{
    /// <summary>
    /// Renders a receipt and reads back what WPF laid out: every piece of text and every shape with its place on the paper.
    /// Numbers are CSS pixels from the top left corner. The content is 272 pixels (72 mm) wide unless a test says otherwise.
    /// </summary>
    internal sealed class Layout
    {
        public const double PaperWidth = 272;

        private const double PageHeight = 500000;

        private readonly List<Piece> _pieces = new List<Piece>();

        private Layout() { }

        /// <summary>A run of characters with the same font.</summary>
        internal sealed class Piece
        {
            public string Text = "";
            public double[] Edges = Array.Empty<double>(); // left edge of every character and the end of the last one
            public double Baseline;
            public double FontSize;
            public bool Bold;
            public bool Italic;
            public Color Color;
        }

        /// <summary>Text that was found, with its left and right edge.</summary>
        internal readonly struct Match
        {
            public Match(Piece piece, int start, int length)
            {
                Piece = piece;
                Left = piece.Edges[start];
                Right = piece.Edges[start + length];
            }

            public Piece Piece { get; }
            public double Left { get; }
            public double Right { get; }
            public double Center => (Left + Right) / 2;
            public double Baseline => Piece.Baseline;
        }

        public double Height { get; private set; }

        /// <summary>Borders, lines, backgrounds and pictures.</summary>
        public List<Rect> Shapes { get; } = new List<Rect>();

        /// <summary>Only the pictures.</summary>
        public List<Rect> Pictures { get; } = new List<Rect>();

        /// <summary>The printed lines from top to bottom. Two blanks stand for a gap between columns.</summary>
        public List<string> Lines { get; } = new List<string>();

        public string Text => string.Join("\n", Lines);

        public Match this[string text]
        {
            get
            {
                foreach (Piece piece in _pieces)
                {
                    int index = piece.Text.IndexOf(text, StringComparison.Ordinal);
                    if (index >= 0) return new Match(piece, index, text.Length);
                }
                throw new InvalidOperationException("'" + text + "' was not printed. The receipt is:\n" + Text);
            }
        }

        /// <summary>Renders content that is not cut into several pieces.</summary>
        public static Layout Of(string markup, double width = PaperWidth, string? culture = null) => All(markup, width, culture).Single();

        /// <summary>Renders content and returns one layout for every piece of paper.</summary>
        public static List<Layout> All(string markup, double width = PaperWidth, string? culture = null, bool preview = false, int characters = 42)
            => Sta.Run(() => Render(markup, width, preview, characters), culture);

        /// <summary>Must be called on an STA thread.</summary>
        public static List<Layout> Render(string markup, double width = PaperWidth, bool preview = false, int characters = 42)
            => Segments(markup, width, preview, characters).Select(segment => Read(segment.Document, width)).ToList();

        /// <summary>Must be called on an STA thread.</summary>
        public static IReadOnlyList<ReceiptSegment> Segments(string markup, double width = PaperWidth, bool preview = false, int characters = 42)
        {
            var context = new RenderContext
            {
                ContentWidth = width,
                FontSize = FontMetrics.FitFontSize("Consolas, Courier New", width, characters),
                FontFamily = "Consolas, Courier New",
                Culture = CultureInfo.CurrentCulture,
                Preview = preview
            };
            return ReceiptRenderer.Render(markup, context);
        }

        private static Layout Read(FlowDocument document, double width)
        {
            var end = new BlockUIContainer(new System.Windows.Controls.Border()) { Margin = new Thickness(0) };
            document.Blocks.Add(end);
            DocumentPaginator paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
            paginator.PageSize = new Size(width, PageHeight);
            Visual page = paginator.GetPage(0).Visual;

            var layout = new Layout { Height = ((Visual)end.Child).TransformToAncestor(page).Transform(new Point(0, 0)).Y };
            layout.Collect(page, Matrix.Identity);
            layout.ReadLines();
            return layout;
        }

        private void Collect(Visual visual, Matrix parent)
        {
            Matrix matrix = (VisualTreeHelper.GetTransform(visual)?.Value ?? Matrix.Identity);
            Vector offset = VisualTreeHelper.GetOffset(visual);
            matrix.Translate(offset.X, offset.Y);
            matrix.Append(parent);

            DrawingGroup drawing = VisualTreeHelper.GetDrawing(visual);
            if (drawing != null) Collect(drawing, matrix);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
                if (VisualTreeHelper.GetChild(visual, i) is Visual child) Collect(child, matrix);
        }

        private void Collect(Drawing drawing, Matrix matrix)
        {
            switch (drawing)
            {
                case DrawingGroup group:
                    Matrix inner = group.Transform?.Value ?? Matrix.Identity;
                    inner.Append(matrix);
                    foreach (Drawing child in group.Children) Collect(child, inner);
                    break;
                case GlyphRunDrawing text when text.GlyphRun != null:
                    AddText(text, matrix);
                    break;
                case GeometryDrawing area when area.Bounds.Height >= PageHeight || (area.Brush == null && area.Pen?.Thickness == 0):
                    break; // the paper itself, and borders without a width
                default:
                    Rect bounds = drawing.Bounds;
                    if (bounds.IsEmpty) break;
                    bounds.Transform(matrix);
                    Shapes.Add(bounds);
                    if (drawing is ImageDrawing) Pictures.Add(bounds);
                    break;
            }
        }

        private void AddText(GlyphRunDrawing drawing, Matrix matrix)
        {
            GlyphRun run = drawing.GlyphRun;
            string text = new string((run.Characters ?? Array.Empty<char>()).ToArray());
            if (text == "\u200E" || text == "\u200F") return; // only tells the direction of its neighbors
            var edges = new double[text.Length + 1];
            double x = run.BaselineOrigin.X;
            for (int i = 0; i <= text.Length; i++)
            {
                edges[i] = matrix.Transform(new Point(x, run.BaselineOrigin.Y)).X;
                if (i < run.AdvanceWidths.Count) x += run.AdvanceWidths[i];
            }
            _pieces.Add(new Piece
            {
                Text = text,
                Edges = edges,
                Baseline = matrix.Transform(run.BaselineOrigin).Y,
                FontSize = run.FontRenderingEmSize * matrix.M22,
                Bold = run.GlyphTypeface.Weight.ToOpenTypeWeight() >= 600 || (run.GlyphTypeface.StyleSimulations & StyleSimulations.BoldSimulation) != 0,
                Italic = run.GlyphTypeface.Style != FontStyles.Normal || (run.GlyphTypeface.StyleSimulations & StyleSimulations.ItalicSimulation) != 0,
                Color = (drawing.ForegroundBrush as SolidColorBrush)?.Color ?? Colors.Black
            });
        }

        private void ReadLines()
        {
            foreach (IGrouping<double, Piece> line in _pieces.GroupBy(piece => Math.Round(piece.Baseline)).OrderBy(group => group.Key))
            {
                string text = "";
                double end = 0;
                foreach (Piece piece in line.OrderBy(piece => piece.Edges[0]))
                {
                    if (text.Length > 0 && piece.Edges[0] - end > 1) text = text.TrimEnd() + "  ";
                    text += piece.Text;
                    end = piece.Edges[piece.Edges.Length - 1];
                }
                Lines.Add(text.Replace('\u00A0', ' ').TrimEnd());
            }
        }
    }
}
