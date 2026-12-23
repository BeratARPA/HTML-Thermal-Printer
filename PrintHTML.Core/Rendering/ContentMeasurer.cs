using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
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

        /// <summary>Chinese, Japanese and Korean text has few blanks or none and may wrap between any two characters.</summary>
        private static readonly Regex Ideographs = new Regex("[\u2E80-\u9FFF\uAC00-\uD7AF\uF900-\uFAFF\uFF00-\uFFEF]+", RegexOptions.CultureInvariant);

        private readonly RenderContext _context;
        private readonly RenderResources _resources;
        private readonly Dictionary<HtmlNode, ColumnSize> _content = new Dictionary<HtmlNode, ColumnSize>();
        private readonly Dictionary<HtmlNode, double> _markers = new Dictionary<HtmlNode, double>(); // by list
        private readonly Dictionary<HtmlNode, int> _numbers = new Dictionary<HtmlNode, int>();       // by list item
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

        /// <summary>Pictures and codes: elements that are drawn as a whole.</summary>
        public static bool IsObject(HtmlNode node) => node.Name == "img" || node.Name == "ph-qr" || node.Name == "ph-barcode";

        /// <summary>
        /// True for two texts that would read as one when they touch. A colon keeps them apart, and what is coloured, framed or a picture
        /// stands as close to the next element as the author wants.
        /// </summary>
        public static bool MayMerge(HtmlNode item, HtmlNode next) => IsPlain(item) && IsPlain(next) && !EndsWithColon(item);

        private static bool IsPlain(HtmlNode node) => node.IsText || (!IsObject(node) && !node.Style.HasBorder && node.Style.Background == null);

        private static bool EndsWithColon(HtmlNode node)
        {
            if (node.IsText) return node.Text.TrimEnd().EndsWith(":", StringComparison.Ordinal);
            HtmlNode? last = node.Children.FindLast(child => !child.IsBlankText);
            return last != null && EndsWithColon(last);
        }

        /// <summary>Width of an element with its margins, borders and padding.</summary>
        /// <param name="ofContent">What the content needs, even if the element has a width of its own.</param>
        public ColumnSize MeasureBox(HtmlNode node, bool ofContent = false)
        {
            if (node.IsText) return MeasureContent(node);

            ComputedStyle style = node.Style;
            ColumnSize size = style.Display == DisplayKind.Table ? Sum(GetColumns(GetGrid(node)), 0)
                : style.Display == DisplayKind.Flex && !style.FlexColumn ? MeasureFlex(node)
                : MeasureContent(node);

            Thickness padding = Padding(node, 0);
            double insets = style.BorderLeft.Width + style.BorderRight.Width + padding.Left + padding.Right;
            double min = size.Min + insets, max = size.Max + insets;
            if (!IsObject(node)) // pictures and codes have already got their size
            {
                if (!style.Width.IsAuto && !style.Width.IsPercent)
                {
                    // No table is narrower than its words, and no other box than its amounts.
                    if (style.Display != DisplayKind.Table) min = Math.Min(min, Math.Max(style.Width.Resolve(0), size.Least + insets));
                    if (!ofContent) max = style.Width.Resolve(0);
                }
                if (!style.MaxWidth.IsAuto && !style.MaxWidth.IsPercent) max = Math.Min(max, style.MaxWidth.Resolve(0));
            }

            min = Math.Max(min, style.MinWidth.Resolve(0));
            double margins = style.MarginLeft.Resolve(0) + style.MarginRight.Resolve(0);
            return new ColumnSize(min + margins, Math.Max(min, max) + margins) { Margins = margins, Least = Math.Min(min, size.Least + insets) + margins };
        }

        /// <summary>The distance between the left and right edge of an element and its content.</summary>
        public Thickness SideInsets(HtmlNode node)
        {
            ComputedStyle style = node.Style;
            Thickness padding = Padding(node, 0);
            return new Thickness(
                style.MarginLeft.Resolve(0) + style.BorderLeft.Width + padding.Left, 0,
                style.MarginRight.Resolve(0) + style.BorderRight.Width + padding.Right, 0);
        }

        /// <summary>Width of what is inside an element.</summary>
        public ColumnSize MeasureContent(HtmlNode node)
        {
            if (_content.TryGetValue(node, out ColumnSize size)) return size;

            var line = new Line();
            if (node.IsText) AddText(line, node);
            else if (IsObject(node)) line.AddBox(MeasureObject(node));
            else
            {
                if (!node.Style.IsInline) line.AddWord(node.Style.TextIndent.Resolve(0));
                foreach (HtmlNode child in node.Children) AddNode(line, child);
            }
            line.End();
            return _content[node] = new ColumnSize(line.Min, line.Max) { Least = line.Least };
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
                case "ph-fill":
                    line.AddBox(new ColumnSize(0, MeasureText(node["pattern"] ?? "-", style)));
                    return;
                case "ph-ascii":
                    double width = AsciiArt.Render(node["text"] ?? "").Select(art => art.Length).DefaultIfEmpty().Max() * CharacterWidth(style);
                    line.AddBox(new ColumnSize(width / 2, width)); // it shrinks when there is not enough room
                    return;
            }

            if (style.IsRunning && !IsObject(node))
            {
                Thickness gaps = Gaps(node, 0);
                line.AddGap(gaps.Left);
                foreach (HtmlNode child in node.Children) AddNode(line, child);
                line.AddGap(gaps.Right);
                return;
            }

            ColumnSize box = MeasureBox(node);
            bool ownLine = !style.IsInline && style.Float == FloatKind.None;
            if (ownLine) line.End();
            else box.Max += style.Float == FloatKind.None ? 2 * Slack : CharacterWidth(style) + Slack;
            line.AddBox(box);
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

                if (i > start) AddWord(line, text.Substring(start, i - start), style);
                start = i + 1;
                if (i == text.Length) break;
                if (c == '\n' && (keep || style.WhiteSpace == WhiteSpaceKind.PreLine)) line.End();
                else if (style.WhiteSpace == WhiteSpaceKind.NoWrap) line.AddGlue(blank);
                else line.AddSpace(blank, keep);
            }
        }

        private void AddWord(Line line, string word, ComputedStyle style)
        {
            double width = MeasureText(word, style), letters = 1.5 * style.FontSize * style.Stretch;
            string[] parts = style.WhiteSpace == WhiteSpaceKind.NoWrap ? Array.Empty<string>() : Ideographs.Split(word);
            if (parts.Length < 2) line.AddWord(width, IsAmount(word) ? double.PositiveInfinity : letters);
            else line.AddBox(new ColumnSize(Math.Min(width, Math.Max(letters, parts.Max(part => MeasureText(part, style)))), width));
        }

        /// <summary>True for "12,50", "2x" or "10%", but not for "SKU-00012-RED".</summary>
        private static bool IsAmount(string word)
        {
            int digits = word.Count(char.IsDigit);
            return digits > 0 && digits >= word.Count(char.IsLetter);
        }

        /// <summary>The non-blank children of a flex container.</summary>
        public static List<HtmlNode> FlexItems(IEnumerable<HtmlNode> children)
            => children.Where(child => !child.IsBlankText && (child.IsText || child.Style.Display != DisplayKind.None)).ToList();

        private ColumnSize MeasureFlex(HtmlNode node)
        {
            List<HtmlNode> items = FlexItems(node.Children);
            ColumnSize[] sizes = items.Select(item => MeasureBox(item)).ToArray();
            double gap = node.Name == "ph-row" ? CharacterWidth(node.Style) : LeastGap(items, node.Style.Justify, node.Style.Gap, node.Style);
            ColumnSize size = Sum(sizes, gap + Slack); // every item needs it, and the box around them has got it once
            if (!node.Style.FlexWrap || sizes.Length == 0) return size;
            return new ColumnSize(sizes.Max(item => item.Min), size.Max) { Least = sizes.Max(item => item.Least) };
        }

        /// <summary>The gap of a line of items. Where free room can be, at least a blank stays: the author did not mean the texts to touch.</summary>
        public double LeastGap(List<HtmlNode> items, JustifyKind justify, double gap, ComputedStyle style)
        {
            bool isSpread = justify is JustifyKind.SpaceBetween or JustifyKind.SpaceAround or JustifyKind.SpaceEvenly
                || items.Any(item => !item.IsText && (item.Style.FlexGrow > 0 || item.Style.MarginLeft.IsAuto || item.Style.MarginRight.IsAuto));
            return isSpread ? Math.Max(gap, CharacterWidth(style)) : gap;
        }

        private static ColumnSize Sum(IReadOnlyCollection<ColumnSize> columns, double gap)
        {
            double gaps = gap * Math.Max(0, columns.Count - 1);
            return new ColumnSize(columns.Sum(column => column.Min) + gaps, columns.Sum(column => column.Width.IsPercent ? column.Max : column.Preferred(0)) + gaps)
            {
                Least = columns.Sum(column => column.Least) + gaps
            };
        }

        /// <summary>
        /// The distance that margins and padding leave in front of the text of an inline element and behind it. There is none around blocks,
        /// which begin on a new line anyway.
        /// </summary>
        /// <param name="available">What percentages refer to.</param>
        public static Thickness Gaps(HtmlNode node, double available)
        {
            ComputedStyle style = node.Style;
            double left = style.MarginLeft.Resolve(available) + (style.PaddingLeft ?? Length.Zero).Resolve(available);
            double right = style.MarginRight.Resolve(available) + (style.PaddingRight ?? Length.Zero).Resolve(available);
            if ((left == 0 && right == 0) || HasBlocks(node)) return default;
            return style.IsRightToLeft ? new Thickness(right, 0, left, 0) : new Thickness(left, 0, right, 0);
        }

        public static bool HasBlocks(HtmlNode node)
            => node.Children.Any(child => !child.IsText && child.Style.Display != DisplayKind.None && (!child.Style.IsInline || HasBlocks(child)));

        // ---------------------------------------------------------------- lists

        private static IEnumerable<HtmlNode> ListItems(HtmlNode list)
            => list.Children.Where(child => !child.IsText && child.Style.Display == DisplayKind.ListItem);

        /// <summary>The number of a list item. All items of the list count, whatever stands between them.</summary>
        public int ItemNumber(HtmlNode item)
        {
            if (_numbers.TryGetValue(item, out int number)) return number;

            number = ReadNumber(item.Parent!["start"]) ?? 1;
            foreach (HtmlNode sibling in ListItems(item.Parent!))
            {
                number = ReadNumber(sibling["value"]) ?? number;
                _numbers[sibling] = number++;
            }
            return _numbers[item];
        }

        private static int? ReadNumber(string? text)
            => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0 && number < 100000 ? number : (int?)null;

        /// <summary>Room for the widest number or bullet of a list with the distance to the text; 0 for elements without list items.</summary>
        public double MarkerWidth(HtmlNode list)
        {
            if (!_markers.TryGetValue(list, out double width))
                _markers[list] = width = ListItems(list).Select(item => MarkerWidth(item.Style, ItemNumber(item))).DefaultIfEmpty().Max();
            return width;
        }

        private double MarkerWidth(ComputedStyle style, int number)
        {
            int characters;
            switch (style.ListStyle)
            {
                case TextMarkerStyle.None: return 0;
                case TextMarkerStyle.Decimal: characters = number.ToString(CultureInfo.InvariantCulture).Length + 1; break;
                case TextMarkerStyle.LowerLatin: case TextMarkerStyle.UpperLatin: characters = number > 26 ? 3 : 2; break;
                case TextMarkerStyle.LowerRoman: case TextMarkerStyle.UpperRoman: characters = RomanLength(number) + 1; break;
                default: characters = 1; break;
            }
            return (characters + 1) * CharacterWidth(style);
        }

        private static int RomanLength(int number)
        {
            int[] digits = { 0, 1, 2, 3, 2, 1, 2, 3, 4, 2 }; // "", I, II, III, IV, V, VI, VII, VIII, IX
            return number / 1000 + digits[number / 100 % 10] + digits[number / 10 % 10] + digits[number % 10];
        }

        // ---------------------------------------------------------------- heights

        /// <summary>Height of a line of text. Without a line height of its own it depends on the font, so this is not exact.</summary>
        public static double LineHeight(ComputedStyle style) => double.IsNaN(style.EffectiveLineHeight) ? style.FontSize * 1.2 : style.EffectiveLineHeight;

        /// <summary>Roughly how high an element gets. It decides how many lines stand beside a floating logo.</summary>
        public double EstimateHeight(HtmlNode node, double width)
        {
            ComputedStyle style = node.Style;
            if (node.IsText) return node.IsBlankText ? 0 : LineHeight(style) * Math.Ceiling(MeasureContent(node).Max / Math.Max(1, width));

            Thickness padding = Padding(node, 0);
            double height = Math.Max(style.MarginTop.Resolve(0), style.MarginBottom.Resolve(0))
                + style.BorderTop.Width + padding.Top + padding.Bottom + style.BorderBottom.Width;
            if (IsObject(node)) return height + ObjectSize(node, width).Height;

            double line = 0;
            foreach (HtmlNode child in node.Children)
            {
                if (!child.IsText && child.Style.Display == DisplayKind.None) continue;
                double own = child.Name == "br" ? (line > 0 ? 0 : LineHeight(style)) : EstimateHeight(child, width);
                bool sharesLine = child.IsText || (child.Style.IsInline && child.Name != "br") || child.Style.Display == DisplayKind.Cell
                    || child.Style.Float != FloatKind.None || (style.Display == DisplayKind.Flex && !style.FlexColumn);
                if (sharesLine) line = Math.Max(line, own);
                else
                {
                    height += line + own;
                    line = 0;
                }
            }
            return height + line;
        }

        // ---------------------------------------------------------------- tables

        public TableGrid GetGrid(HtmlNode table)
        {
            if (!_grids.TryGetValue(table, out TableGrid? grid)) _grids[table] = grid = new TableGrid(table.Style, table.Children);
            return grid;
        }

        /// <summary>
        /// The columns of a table that has to fit into the given width. Tables made for wide paper often have more padding than text;
        /// before the words are cut, the padding gets smaller.
        /// </summary>
        public ColumnSize[] GetColumns(TableGrid grid, double available)
        {
            while (grid.PaddingScale > 0 && GetColumns(grid).Sum(column => column.Min) > available)
            {
                grid.PaddingScale = Math.Max(0, grid.PaddingScale - 0.1);
                _columns.Remove(grid);
            }
            return GetColumns(grid);
        }

        private ColumnSize[] GetColumns(TableGrid grid)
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
                // A cell with "display: flex" is a box inside the cell.
                ColumnSize content = cell.Node.IsText || IsCell(cell) ? MeasureContent(cell.Node) : MeasureBox(cell.Node, ofContent: true);
                double least = IsCell(cell) ? cell.Node.Style.MinWidth.Resolve(0) : 0;
                Spread(columns, cell, Math.Max(least, content.Min + inset), (ref ColumnSize column) => ref column.Min);
                Spread(columns, cell, Math.Max(least, content.Max + inset), (ref ColumnSize column) => ref column.Max);
                Spread(columns, cell, content.Least + inset, (ref ColumnSize column) => ref column.Least);

                if (cell.ColumnSpan == 1 && IsCell(cell)) columns[cell.Column].Width = Prefer(columns[cell.Column].Width, cell.Node.Style.Width);
            }
            for (int i = 0; i < columns.Length; i++)
            {
                columns[i].Max = Math.Max(columns[i].Min, columns[i].Max);
                columns[i].Least = Math.Min(columns[i].Min, columns[i].Least);
            }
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
            double indent = MarkerWidth(node);
            return new Thickness(
                style.PaddingLeft?.Resolve(available) ?? (style.IsRightToLeft ? 0 : indent),
                style.PaddingTop?.Resolve(available) ?? 0,
                style.PaddingRight?.Resolve(available) ?? (style.IsRightToLeft ? indent : 0),
                style.PaddingBottom?.Resolve(available) ?? 0);
        }

        /// <summary>
        /// Padding of a cell. Unless the author says otherwise there is only room beside borders. Columns without a line between them
        /// are always about one character apart, or "1" and "250,00" would read as "1250,00".
        /// </summary>
        public Thickness CellPadding(TableGrid grid, GridCell cell)
        {
            const double besideBorder = 3, least = 2, leastBlank = 0.6;
            double Scale(double padding) => Math.Max(Math.Min(padding, least), padding * grid.PaddingScale);
            ComputedStyle style = IsCell(cell) ? cell.Node.Style : ComputedStyle.Default;
            double spacing = grid.Spacing / 2;
            double start = Scale(PaddingBefore(grid, style) ?? (grid.VerticalBorder(cell.Column, cell.Row).IsVisible ? besideBorder : 0));
            bool hasLineAfter = grid.VerticalBorder(cell.EndColumn, cell.Row).IsVisible;
            double end = Scale((grid.IsMirrored ? style.PaddingLeft : style.PaddingRight)?.Resolve(0) ?? (hasLineAfter ? besideBorder : 0));
            if (!hasLineAfter && cell.EndColumn < grid.ColumnCount)
            {
                GridCell? neighbor = grid.CellAt(cell.Row, cell.EndColumn);
                double next = neighbor != null && IsCell(neighbor) ? Scale(PaddingBefore(grid, neighbor.Node.Style) ?? 0) : 0;
                double missing = CharacterWidth(cell.Node.Style) * Math.Max(leastBlank, grid.PaddingScale) - next - 2 * spacing;
                if (grid.IsCssGrid) missing = neighbor == null ? 0 : missing - RoomBetween(cell.Node.Children[0], neighbor.Node.Children[0], grid.IsMirrored);
                end = Math.Max(end, missing);
            }
            double vertical = cell.Node.Name == "ph-td" ? 0 : 1;
            return new Thickness(
                (grid.IsMirrored ? end : start) + spacing,
                (style.PaddingTop?.Resolve(0) ?? vertical) + spacing,
                (grid.IsMirrored ? start : end) + spacing,
                (style.PaddingBottom?.Resolve(0) ?? vertical) + spacing);
        }

        /// <summary>The empty room between the texts of two items in "display: grid"; there is always enough when they cannot merge.</summary>
        private double RoomBetween(HtmlNode item, HtmlNode next, bool mirrored)
        {
            if (!MayMerge(item, next)) return double.PositiveInfinity;
            Thickness before = item.IsText ? default : SideInsets(item), after = next.IsText ? default : SideInsets(next);
            return mirrored ? before.Left + after.Right : before.Right + after.Left;
        }

        private static double? PaddingBefore(TableGrid grid, ComputedStyle style) => (grid.IsMirrored ? style.PaddingRight : style.PaddingLeft)?.Resolve(0);

        // ---------------------------------------------------------------- pictures and codes

        private ColumnSize MeasureObject(HtmlNode node)
        {
            if (node.Name == "img" && _resources.GetImage(node["src"], out string? error) == null)
                return new ColumnSize(0, MeasureText("[" + error + "]", node.Style));

            // What percentages refer to is not known yet. Such a picture can get smaller, and would like to have its natural size.
            bool shrinks = node.Style.Width.IsPercent || node.Style.MaxWidth.IsPercent;
            double width = node.Style.Width.IsPercent && node.Name == "img"
                ? Math.Min(_context.ContentWidth, _resources.GetImage(node["src"], out _)!.PixelWidth)
                : ObjectSize(node, _context.ContentWidth).Width;
            return new ColumnSize(shrinks ? 0 : width, width) { Least = shrinks ? 0 : width / 2 };
        }

        private Size ObjectSize(HtmlNode node, double available)
        {
            if (node.Name != "img") return CodeSize(node, available);
            BitmapSource? bitmap = _resources.GetImage(node["src"], out _);
            return bitmap == null ? new Size(0, LineHeight(node.Style)) : ImageSize(node, bitmap, available);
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
            private double _part, _least; // of a word that contains glue

            /// <summary>The longest word.</summary>
            public double Min { get; private set; }

            /// <summary>What stays of the words when they have to be cut. Then a line may also wrap where it should not.</summary>
            public double Least { get; private set; }

            /// <summary>The longest line.</summary>
            public double Max { get; private set; }

            public void AddWord(double width, double least = 0)
            {
                _word += _glue + width;
                _part += width;
                _least = Math.Max(_least, least);
                _glue = 0;
            }

            private void EndPart()
            {
                Least = Math.Max(Least, Math.Min(_part, _least));
                _part = _least = 0;
            }

            /// <summary>A space where the line must not wrap.</summary>
            public void AddGlue(double width)
            {
                EndPart();
                if (_word > 0) _glue = width;
                else AddSpace(width, false);
            }

            public void AddSpace(double width, bool keep)
            {
                EndWord();
                if (keep) _space += width;
                else if (_space == 0 && _width > 0) _space = width;
            }

            /// <summary>A distance without a blank, for example the padding of an inline element.</summary>
            public void AddGap(double width)
            {
                if (width > 0) AddBox(new ColumnSize(width, width));
            }

            public void AddBox(ColumnSize size)
            {
                EndWord();
                _width += _space + size.Max;
                _space = 0;
                Min = Math.Max(Min, size.Min);
                Least = Math.Max(Least, size.Least);
            }

            public void EndWord()
            {
                EndPart();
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
