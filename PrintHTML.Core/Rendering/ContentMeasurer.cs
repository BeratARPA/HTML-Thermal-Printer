using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using PrintHTML.Core.Markup;

namespace PrintHTML.Core.Rendering
{
    /// <summary>Finds out how much width content needs, before it is laid out. Columns get their widths from this.</summary>
    internal sealed class ContentMeasurer
    {
        // Text layout rounds to 1/300 pixel; without a little reserve the last letter could wrap.
        private const double Slack = 0.1;

        private const double DefaultQrSize = 150;
        private const double DefaultBarcodeWidth = 300;
        private const double DefaultBarcodeHeight = 100;

        private readonly RenderContext _context;
        private readonly RenderResources _resources;
        private readonly Dictionary<HtmlNode, ColumnSize> _content = new Dictionary<HtmlNode, ColumnSize>();
        private readonly Dictionary<HtmlNode, TableGrid> _grids = new Dictionary<HtmlNode, TableGrid>();
        private readonly Dictionary<TableGrid, ColumnSize[]> _columns = new Dictionary<TableGrid, ColumnSize[]>();

        public ContentMeasurer(RenderContext context, RenderResources resources)
        {
            _context = context;
            _resources = resources;
        }

        public double MeasureText(string text, ComputedStyle style)
            => FontMetrics.Measure(text, style.FontFamily, style.FontSize, style.FontWeight, style.FontStyle) * style.Stretch;

        public double CharacterWidth(ComputedStyle style) => MeasureText("0", style);

        /// <summary>Width of an element with its margins, borders and padding.</summary>
        public ColumnSize MeasureBox(HtmlNode node)
        {
            if (node.IsText) return MeasureContent(node);

            ComputedStyle style = node.Style;
            ColumnSize size = style.Display == DisplayKind.Table ? Sum(GetColumns(GetGrid(node)), 0)
                : style.Display == DisplayKind.Flex && !style.FlexColumn ? MeasureFlex(node)
                : MeasureContent(node);

            Thickness padding = Padding(node, 0);
            double insets = style.BorderLeft.Width + style.BorderRight.Width + padding.Left + padding.Right;
            double min = size.Min + insets, max = size.Max + insets;
            if (!style.Width.IsAuto && !style.Width.IsPercent)
            {
                max = style.Width.Resolve(0);
                min = Math.Min(min, max);
            }
            if (!style.MaxWidth.IsAuto && !style.MaxWidth.IsPercent) max = Math.Min(max, style.MaxWidth.Resolve(0));

            double margins = style.MarginLeft.Resolve(0) + style.MarginRight.Resolve(0);
            return new ColumnSize(min + margins, max + margins);
        }

        /// <summary>Width of what is inside an element.</summary>
        public ColumnSize MeasureContent(HtmlNode node)
        {
            if (_content.TryGetValue(node, out ColumnSize size)) return size;

            var line = new Line();
            if (node.IsText)
            {
                AddText(line, node);
            }
            else
            {
                line.AddWord(node.Style.TextIndent.Resolve(0));
                foreach (HtmlNode child in node.Children) AddNode(line, child);
            }
            line.End();
            return _content[node] = new ColumnSize(line.Min, line.Max);
        }

        private void AddNode(Line line, HtmlNode node)
        {
            ComputedStyle style = node.Style;
            if (node.IsText)
            {
                AddText(line, node);
                return;
            }
            if (style.Display == DisplayKind.None) return;

            switch (node.Name)
            {
                case "br":
                    line.End();
                    return;
                case "wbr":
                    line.EndWord();
                    return;
                case "img":
                case "ph-qr":
                case "ph-barcode":
                    line.AddBox(MeasureObject(node));
                    return;
                case "ph-fill":
                    line.AddBox(new ColumnSize(0, MeasureText(node["pattern"] ?? "-", style)));
                    return;
                case "ph-ascii":
                    double width = AsciiArt.Render(node["text"] ?? "").Select(art => art.Length).DefaultIfEmpty().Max() * CharacterWidth(style);
                    line.AddBox(new ColumnSize(width / 2, width)); // it shrinks when there is not enough room
                    return;
            }

            if (style.Display == DisplayKind.Inline && style.Float == FloatKind.None)
            {
                foreach (HtmlNode child in node.Children) AddNode(line, child);
                return;
            }

            ColumnSize box = MeasureBox(node);
            bool ownLine = !style.IsInline && style.Float == FloatKind.None;
            if (ownLine) line.End();
            line.AddBox(style.Float == FloatKind.None ? box : new ColumnSize(box.Min, box.Max + CharacterWidth(style)));
            if (ownLine) line.End();
        }

        private void AddText(Line line, HtmlNode node)
        {
            ComputedStyle style = node.Style;
            string text = style.ApplyCase(node.Text, _context.Culture);
            bool keep = style.WhiteSpace == WhiteSpaceKind.PreWrap;
            double blank = MeasureText(" ", style);
            int start = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                char c = i < text.Length ? text[i] : '\0';
                if (i < text.Length && c != ' ' && c != '\n' && c != '\t') continue;

                if (i > start) line.AddWord(MeasureText(text.Substring(start, i - start), style));
                start = i + 1;
                if (i == text.Length) break;
                if (c == '\n' && (keep || style.WhiteSpace == WhiteSpaceKind.PreLine)) line.End();
                else if (style.WhiteSpace == WhiteSpaceKind.NoWrap) line.AddGlue(blank);
                else line.AddSpace(blank, keep);
            }
        }

        /// <summary>The non-blank children of a flex container.</summary>
        public static List<HtmlNode> FlexItems(IEnumerable<HtmlNode> children)
            => children.Where(child => !child.IsBlankText && (child.IsText || child.Style.Display != DisplayKind.None)).ToList();

        private ColumnSize MeasureFlex(HtmlNode node)
        {
            ColumnSize[] items = FlexItems(node.Children).Select(MeasureBox).ToArray();
            double gap = node.Name == "ph-row" ? CharacterWidth(node.Style) : node.Style.Gap;
            ColumnSize size = Sum(items, gap);
            return node.Style.FlexWrap && items.Length > 0 ? new ColumnSize(items.Max(item => item.Min), size.Max) : size;
        }

        private static ColumnSize Sum(IReadOnlyCollection<ColumnSize> columns, double gap)
        {
            double gaps = gap * Math.Max(0, columns.Count - 1);
            return new ColumnSize(columns.Sum(column => column.Min) + gaps, columns.Sum(column => column.Width.IsPercent ? column.Max : column.Preferred(0)) + gaps);
        }

        /// <summary>Room for the numbers or bullets of a list whose padding is not set; 0 for other elements.</summary>
        public double ListIndent(HtmlNode node)
        {
            List<HtmlNode> items = node.Children.Where(child => !child.IsText && child.Style.Display == DisplayKind.ListItem).ToList();
            return items.Count == 0 ? 0 : MarkerWidth(items, StartNumber(node));
        }

        /// <summary>Width of the widest number or bullet with the distance to the text.</summary>
        public double MarkerWidth(List<HtmlNode> items, int start)
        {
            ComputedStyle style = items[0].Style;
            int last = start + items.Count - 1, characters;
            switch (style.ListStyle)
            {
                case TextMarkerStyle.None: return 0;
                case TextMarkerStyle.Decimal: characters = last.ToString(CultureInfo.InvariantCulture).Length + 1; break;
                case TextMarkerStyle.LowerLatin: case TextMarkerStyle.UpperLatin: characters = last > 26 ? 3 : 2; break;
                case TextMarkerStyle.LowerRoman: case TextMarkerStyle.UpperRoman: characters = RomanLength(start, last) + 1; break;
                default: characters = 1; break;
            }
            return (characters + 1) * CharacterWidth(style);
        }

        /// <summary>Length of the longest Roman number in a range.</summary>
        private static int RomanLength(int first, int last)
        {
            int[] digits = { 0, 1, 2, 3, 2, 1, 2, 3, 4, 2 }; // "", I, II, III, IV, V, VI, VII, VIII, IX
            int longest = 1;
            for (int number = first; number <= Math.Min(last, first + 1000); number++)
                longest = Math.Max(longest, number / 1000 + digits[number / 100 % 10] + digits[number / 10 % 10] + digits[number % 10]);
            return longest;
        }

        public static int StartNumber(HtmlNode list)
            => int.TryParse(list["start"], NumberStyles.None, CultureInfo.InvariantCulture, out int start) && start > 0 && start < 100000 ? start : 1;

        // ---------------------------------------------------------------- tables

        public TableGrid GetGrid(HtmlNode table)
        {
            if (!_grids.TryGetValue(table, out TableGrid? grid)) _grids[table] = grid = new TableGrid(table.Style, table.Children);
            return grid;
        }

        public ColumnSize[] GetColumns(TableGrid grid)
        {
            if (_columns.TryGetValue(grid, out ColumnSize[]? columns)) return columns;

            columns = new ColumnSize[grid.ColumnCount];
            for (int i = 0; i < columns.Length; i++)
            {
                columns[i].Width = i < grid.Columns.Count ? grid.Columns[i].Width : Length.Auto;
                columns[i].Grow = i < grid.Columns.Count ? grid.Columns[i].FlexGrow : 0;
            }

            foreach (GridCell cell in grid.Cells.OrderBy(cell => cell.ColumnSpan))
            {
                Thickness insets = CellPadding(grid, cell);
                double inset = insets.Left + insets.Right + grid.VerticalBorder(cell.Column, cell.Row).Width + Slack;
                if (cell.EndColumn == grid.ColumnCount) inset += grid.VerticalBorder(cell.EndColumn, cell.Row).Width;
                ColumnSize content = MeasureContent(cell.Node);
                Spread(columns, cell, content.Min + inset, (ref ColumnSize column) => ref column.Min);
                Spread(columns, cell, content.Max + inset, (ref ColumnSize column) => ref column.Max);

                if (cell.ColumnSpan == 1 && IsCell(cell)) columns[cell.Column].Width = Prefer(columns[cell.Column].Width, cell.Node.Style.Width);
            }
            for (int i = 0; i < columns.Length; i++) columns[i].Max = Math.Max(columns[i].Min, columns[i].Max);
            return _columns[grid] = columns;
        }

        private delegate ref double Field(ref ColumnSize column);

        /// <summary>Widens the columns below a cell until it fits.</summary>
        private static void Spread(ColumnSize[] columns, GridCell cell, double needed, Field field)
        {
            double present = 0, weight = 0;
            for (int i = cell.Column; i < cell.EndColumn; i++)
            {
                present += field(ref columns[i]);
                weight += columns[i].Max;
            }
            if (needed <= present) return;
            for (int i = cell.Column; i < cell.EndColumn; i++)
                field(ref columns[i]) += (needed - present) * (cell.ColumnSpan > 1 && weight > 0 ? columns[i].Max / weight : 1.0 / cell.ColumnSpan);
        }

        private static Length Prefer(Length first, Length second)
        {
            if (first.IsAuto || second.IsAuto) return first.IsAuto ? second : first;
            if (first.IsPercent != second.IsPercent) return first.IsPercent ? first : second;
            return second.Resolve(100) > first.Resolve(100) ? second : first;
        }

        private static bool IsCell(GridCell cell) => !cell.Node.IsText && cell.Node.Style.Display == DisplayKind.Cell;

        /// <summary>Padding of a box. Lists have room for bullets and numbers where their lines start.</summary>
        /// <param name="available">What percentages refer to.</param>
        public Thickness Padding(HtmlNode node, double available)
        {
            ComputedStyle style = node.Style;
            double indent = ListIndent(node);
            return new Thickness(
                style.PaddingLeft?.Resolve(available) ?? (style.IsRightToLeft ? 0 : indent),
                style.PaddingTop?.Resolve(available) ?? 0,
                style.PaddingRight?.Resolve(available) ?? (style.IsRightToLeft ? indent : 0),
                style.PaddingBottom?.Resolve(available) ?? 0);
        }

        /// <summary>
        /// Padding of a cell. Unless the author says otherwise there is only room beside borders. Columns without a line between them
        /// are always one character apart, or "1" and "250,00" would read as "1250,00".
        /// </summary>
        public Thickness CellPadding(TableGrid grid, GridCell cell)
        {
            const double besideBorder = 3;
            ComputedStyle style = IsCell(cell) ? cell.Node.Style : ComputedStyle.Default;
            double spacing = grid.Spacing / 2;
            double start = PaddingBefore(grid, style) ?? (grid.VerticalBorder(cell.Column, cell.Row).IsVisible ? besideBorder : 0);
            bool hasLineAfter = grid.VerticalBorder(cell.EndColumn, cell.Row).IsVisible;
            double end = (grid.IsMirrored ? style.PaddingLeft : style.PaddingRight)?.Resolve(0) ?? (hasLineAfter ? besideBorder : 0);
            if (!hasLineAfter && !grid.IsCssGrid && cell.EndColumn < grid.ColumnCount)
            {
                double next = grid.CellAt(cell.Row, cell.EndColumn) is GridCell neighbor && IsCell(neighbor) ? PaddingBefore(grid, neighbor.Node.Style) ?? 0 : 0;
                end = Math.Max(end, CharacterWidth(cell.Node.Style) - next - 2 * spacing);
            }
            double vertical = cell.Node.Name == "ph-td" ? 0 : 1;
            return new Thickness(
                (grid.IsMirrored ? end : start) + spacing,
                (style.PaddingTop?.Resolve(0) ?? vertical) + spacing,
                (grid.IsMirrored ? start : end) + spacing,
                (style.PaddingBottom?.Resolve(0) ?? vertical) + spacing);
        }

        private static double? PaddingBefore(TableGrid grid, ComputedStyle style) => (grid.IsMirrored ? style.PaddingRight : style.PaddingLeft)?.Resolve(0);

        // ---------------------------------------------------------------- pictures and codes

        private ColumnSize MeasureObject(HtmlNode node)
        {
            Size size;
            if (node.Name == "img")
            {
                BitmapSource? bitmap = _resources.GetImage(node["src"], out string? error);
                if (bitmap == null) return new ColumnSize(0, MeasureText("[" + error + "]", node.Style));
                size = ImageSize(node, bitmap, bitmap.PixelWidth);
                if (node.Style.Width.IsPercent || node.Style.MaxWidth.IsPercent) return new ColumnSize(0, size.Width);
            }
            else size = CodeSize(node, _context.ContentWidth);
            return new ColumnSize(size.Width, size.Width);
        }

        /// <summary>
        /// Size of a picture. It always keeps its proportions: width and height name the space it has to fit into. Browsers would distort it,
        /// but receipts of version 1 have logos with sizes such as w:150 h:150, whatever their shape.
        /// </summary>
        public static Size ImageSize(HtmlNode node, BitmapSource bitmap, double available)
        {
            ComputedStyle style = node.Style;
            double scale = double.PositiveInfinity;
            if (!style.Width.IsAuto) scale = style.Width.Resolve(available) / bitmap.PixelWidth;
            if (!style.Height.IsAuto && !style.Height.IsPercent) scale = Math.Min(scale, style.Height.Resolve(0) / bitmap.PixelHeight);
            if (double.IsPositiveInfinity(scale)) scale = 1;

            double limit = style.MaxWidth.IsAuto ? available : Math.Min(available, style.MaxWidth.Resolve(available));
            scale = Math.Min(scale, limit / bitmap.PixelWidth);
            return new Size(bitmap.PixelWidth * scale, bitmap.PixelHeight * scale);
        }

        /// <summary>Size of a QR code or barcode as asked for with w and h, never wider than the available width.</summary>
        public static Size CodeSize(HtmlNode node, double available)
        {
            bool isQr = node.Name == "ph-qr";
            double? w = ReadSize(node["w"], available), h = ReadSize(node["h"], available);
            double width = w ?? (isQr ? h ?? DefaultQrSize : DefaultBarcodeWidth);
            double height = h ?? (isQr ? width : DefaultBarcodeHeight);
            if (isQr) width = height = Math.Max(width, height);
            width = Math.Min(width, available);
            return new Size(width, isQr ? width : height);
        }

        private static double? ReadSize(string? text, double available)
            => text != null && CssValue.TryLength(text, 12, 12, available, out Length length) && !length.IsAuto && length.Resolve(available) >= 1
                ? Math.Min(2000, length.Resolve(available))
                : (double?)null;

        /// <summary>Adds up words to lines.</summary>
        private sealed class Line
        {
            private double _width, _word, _space, _glue;

            /// <summary>The longest word.</summary>
            public double Min { get; private set; }

            /// <summary>The longest line.</summary>
            public double Max { get; private set; }

            public void AddWord(double width)
            {
                _word += _glue + width;
                _glue = 0;
            }

            /// <summary>A space where the line must not wrap.</summary>
            public void AddGlue(double width)
            {
                if (_word > 0) _glue = width;
                else AddSpace(width, false);
            }

            public void AddSpace(double width, bool keep)
            {
                EndWord();
                if (keep) _space += width;
                else if (_space == 0 && _width > 0) _space = width;
            }

            public void AddBox(ColumnSize size)
            {
                EndWord();
                _width += _space + size.Max;
                _space = 0;
                Min = Math.Max(Min, size.Min);
            }

            public void EndWord()
            {
                if (_word <= 0) return;
                _width += _space + _word;
                Min = Math.Max(Min, _word);
                _space = _word = _glue = 0;
            }

            public void End()
            {
                EndWord();
                Max = Math.Max(Max, _width);
                _width = _space = 0;
            }
        }
    }
}
