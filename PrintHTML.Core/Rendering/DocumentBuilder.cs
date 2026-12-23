using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using PrintHTML.Core.Markup;
using PrintHTML.Core.Printing;
using List = System.Windows.Documents.List;

namespace PrintHTML.Core.Rendering
{
    /// <summary>Builds WPF documents from the styled element tree.</summary>
    internal sealed class DocumentBuilder
    {
        private readonly RenderContext _context;
        private readonly RenderResources _resources;
        private readonly ContentMeasurer _measurer;
        private readonly TableBuilder _tables;
        private readonly List<ReceiptSegment> _segments = new List<ReceiptSegment>();
        private bool _printed;     // something was printed since the last cut
        private bool _cutPending;  // a cut inside a table has to wait for the end of the table

        public DocumentBuilder(RenderContext context)
        {
            _context = context;
            _resources = new RenderResources(context.Images);
            _measurer = new ContentMeasurer(context, _resources);
            _tables = new TableBuilder(this, _measurer, _resources);
        }

        public IReadOnlyList<ReceiptSegment> Build(HtmlNode root)
        {
            StartSegment(root.Style);
            Flow paper = Flow.Paper(Segment.Document.Blocks, root.Style, _context.ContentWidth, NewText(root.Style, _context.ContentWidth));
            AddChildren(root.Children, paper);
            EndParagraph(paper);
            if (_cutPending) Cut(paper);
            Segment.HasContent = _printed;
            if (_segments.Count > 1 && !_printed && Segment.Before.Count == 0) _segments.RemoveAt(_segments.Count - 1);
            return _segments;
        }

        private ReceiptSegment Segment => _segments[_segments.Count - 1];

        private void StartSegment(ComputedStyle style)
        {
            var document = new FlowDocument
            {
                PagePadding = new Thickness(0),
                ColumnWidth = double.PositiveInfinity,
                IsOptimalParagraphEnabled = false,
                IsHyphenationEnabled = false,
                TextAlignment = TextAlignment.Left,
                FontFamily = _resources.GetFont(style.FontFamily),
                FontSize = style.FontSize,
                Foreground = Brushes.Black,
                Background = Brushes.White
            };
            _segments.Add(new ReceiptSegment(document));
            _printed = false;
        }

        private ParagraphBuilder NewText(ComputedStyle style, double width) => new ParagraphBuilder(style, width, _resources, _context.Culture);

        // ---------------------------------------------------------------- content

        public void AddChildren(List<HtmlNode> children, Flow flow)
        {
            for (int i = 0; i < children.Count; i++)
            {
                List<HtmlNode> group = TakeGroup(children, ref i);
                if (group.Count == 0) AddNode(children[i], flow);
                else if (group[0].Style.Display == DisplayKind.ListItem) AddList(group, flow);
                else if (group[0].Style.Display == DisplayKind.InlineBlock)
                {
                    if (group.Count > 1 && flow.Text.IsAtLineStart && flow.Floats.Count == 0) AddBoxesInLine(group, flow);
                    else foreach (HtmlNode node in group) AddNode(node, flow);
                }
                else AddTable(flow.Style, group, flow);
            }
        }

        /// <summary>
        /// Takes neighbours that have to be laid out together: list items, table cells without a table, and boxes side by side.
        /// Returns an empty list when the element stands for itself.
        /// </summary>
        private static List<HtmlNode> TakeGroup(List<HtmlNode> children, ref int index)
        {
            var group = new List<HtmlNode>();
            int kind = GroupKind(children[index]);
            if (kind == 0) return group;

            int last = index;
            for (int i = index; i < children.Count; i++)
            {
                if (children[i].IsBlankText) continue;
                if (GroupKind(children[i]) != kind) break;
                group.Add(children[i]);
                last = i;
            }
            index = last;
            return group;
        }

        private static int GroupKind(HtmlNode node)
        {
            if (node.IsText || node.Style.Float != FloatKind.None) return 0;
            switch (node.Style.Display)
            {
                case DisplayKind.ListItem: return 1;
                case DisplayKind.InlineBlock: return node.Style.Width.IsAuto ? 0 : 2;
                case DisplayKind.Caption: case DisplayKind.RowGroup: case DisplayKind.Row: case DisplayKind.Cell: case DisplayKind.Column: return 3;
                default: return 0;
            }
        }

        private static bool IsObject(HtmlNode node) => node.Name == "img" || node.Name == "ph-qr" || node.Name == "ph-barcode";

        private void AddNode(HtmlNode node, Flow flow)
        {
            ComputedStyle style = node.Style;
            if (node.IsText)
            {
                AddText(node.Text, style, flow);
                return;
            }
            if (style.Display == DisplayKind.None || RunCommand(node, flow)) return;

            if (node.Name == "br") EndLine(flow);
            else if (node.Name == "wbr") flow.Text.AddText("\u200B", style);
            else if (style.Float != FloatKind.None) AddFloat(node, flow);
            else if (!style.IsInline) AddBlock(node, flow);
            else if (IsObject(node)) AddObject(node, flow);
            else if (style.Display == DisplayKind.InlineBlock) AddInlineBox(node, flow);
            else AddChildren(node.Children, flow);
        }

        private void AddText(string text, ComputedStyle style, Flow flow)
        {
            flow.Text.AddText(text, style);
            _printed |= !flow.Text.IsEmpty;
        }

        private void AddNotice(string text, ComputedStyle style, Flow flow) => AddText("[" + text + "]", style, flow);

        public void EndParagraph(Flow flow)
        {
            if (flow.Floats.Count > 0)
            {
                AddFloatRow(flow, null);
                return;
            }
            Paragraph? paragraph = flow.Text.Finish();
            if (paragraph != null) AddTo(flow, paragraph);
        }

        private void AddTo(Flow flow, Block block)
        {
            flow.Add(block);
            _printed = true;
        }

        private void EndLine(Flow flow)
        {
            if (flow.Floats.Count > 0) EndParagraph(flow);
            else flow.Text.AddLineBreak();
            _printed = true;
        }

        // ---------------------------------------------------------------- blocks

        /// <param name="fillWidth">The element already has its width, for example as a column; do not apply it once more.</param>
        private void AddBlock(HtmlNode node, Flow flow, bool fillWidth = false)
        {
            ComputedStyle style = node.Style;
            if (flow.Floats.Count > 0 && !style.Clear && flow.Text.IsEmpty && FitsBesideFloats(node, flow))
            {
                AddFloatRow(flow, node);
                return;
            }
            EndParagraph(flow);
            if (style.BreakBefore) RequestCut(flow);

            switch (node.Name)
            {
                case "ph-fill": AddFill(node, flow); break;
                case "ph-ascii": AddAsciiArt(node, flow); break;
                case "ph-feed":
                    for (int i = int.Parse(node["value"]!, CultureInfo.InvariantCulture); i > 0; i--) AddBlankLine(style, flow);
                    break;
                default: AddBox(node, flow, fillWidth); break;
            }

            if (_cutPending && flow.CanCut) Cut(flow);
            if (style.BreakAfter) RequestCut(flow);
        }

        private void AddBox(HtmlNode node, Flow flow, bool fillWidth)
        {
            ComputedStyle style = node.Style;
            if (IsObject(node))
            {
                // A picture on a line of its own: automatic margins decide where it stands.
                style.TextAlign = style.MarginLeft.IsAuto ? (style.MarginRight.IsAuto ? TextAlignment.Center : TextAlignment.Right)
                    : flow.Style.CenterBlocks ? TextAlignment.Center : TextAlignment.Left;
                if (fillWidth && style.Width.IsPercent) style.Width = Length.Percent(100);
                fillWidth = true;
            }
            Flow box = OpenBox(node, flow, fillWidth);
            if (IsObject(node)) AddObject(node, box);
            else if (style.Display == DisplayKind.Table) AddTable(style, node.Children, box, node);
            else if (style.Display == DisplayKind.Flex && !style.FlexColumn) AddFlex(node, box);
            else if (style.Display == DisplayKind.Flex) foreach (HtmlNode item in ContentMeasurer.FlexItems(node.Children)) AddItem(item, box);
            else AddChildren(node.Children, box);

            bool isBlankLine = node.Name == "ph-line" && box.Text.IsEmpty && !node.Children.Any(child => !child.IsText);
            if (isBlankLine) AddBlankLine(style, box);
            CloseBox(box, flow);
        }

        /// <summary>Opens an element with its margins, borders, padding and background.</summary>
        private Flow OpenBox(HtmlNode node, Flow parent, bool fillWidth)
        {
            ComputedStyle style = node.Style;
            double left = style.MarginLeft.Resolve(parent.Width), right = style.MarginRight.Resolve(parent.Width);
            if (parent.Width - left - right < Math.Min(20, parent.Width)) left = right = 0;

            double available = parent.Width - left - right, width = available;
            if (!fillWidth)
            {
                if (!style.Width.IsAuto) width = Math.Min(available, style.Width.Resolve(parent.Width));
                if (!style.MaxWidth.IsAuto) width = Math.Min(width, style.MaxWidth.Resolve(parent.Width));
                width = Math.Max(1, width);
                double free = available - width;
                bool center = style.MarginLeft.IsAuto && style.MarginRight.IsAuto
                    || (parent.Style.CenterBlocks && !style.MarginLeft.IsAuto && !style.MarginRight.IsAuto && left == 0 && right == 0);
                if (center) left += free / 2;
                else if (style.MarginLeft.IsAuto || (parent.Style.IsRightToLeft && !style.MarginRight.IsAuto)) left += free;
                right = Math.Max(0, parent.Width - left - width);
            }
            parent.AddSpace(style.MarginTop.Resolve(parent.Width));

            var margin = parent.MirrorsMargins ? new Thickness(right, 0, left, 0) : new Thickness(left, 0, right, 0);
            if (style.Display == DisplayKind.Table) return OpenBox(parent, style, width, margin, new Thickness(0), default, default, default, default);
            return OpenBox(parent, style, width, margin, _measurer.Padding(node, parent.Width), style.BorderLeft, style.BorderTop, style.BorderRight, style.BorderBottom);
        }

        private Flow OpenBox(Flow parent, ComputedStyle style, double width, Thickness margin, Thickness padding,
            BorderSide left, BorderSide top, BorderSide right, BorderSide bottom)
        {
            if (!parent.CanNest) return Flow.Inside(parent, null, style, parent.Width, NewText(style, parent.Width));
            if (new[] { left, top, right, bottom }.All(side => side.Kind == BorderKind.Double && side.IsPattern))
            {
                // A double frame is a box inside a box.
                BorderSide line = top.With(BorderKind.Solid).With(top.Width / 3);
                Flow frame = OpenBox(parent, style, width, margin, new Thickness(line.Width), line, line, line, line);
                return OpenBox(frame, style, frame.Width, new Thickness(0), padding, line, line, line, line);
            }

            var border = new Thickness(left.Width, top.IsPattern ? 0 : top.Width, right.Width, bottom.IsPattern ? 0 : bottom.Width);
            width = Math.Max(1, width - border.Left - border.Right);
            double inner = Math.Max(1, width - padding.Left - padding.Right);
            bool isRuled = top.IsPattern || bottom.IsPattern;
            if (IsNothing(margin) && IsNothing(border) && IsNothing(padding) && !isRuled && style.Background == null)
                return Flow.Inside(parent, null, style, width, NewText(style, width));

            var box = new Section { Margin = margin, BorderThickness = border, Padding = isRuled ? new Thickness(0) : padding };
            if (!IsNothing(border)) box.BorderBrush = BorderBrush(left, top, right, bottom, style.Color);
            if (style.Background != null) box.Background = _resources.GetBrush(style.Background.Value);
            if (!isRuled)
            {
                Flow flow = Flow.Inside(parent, box, style, inner, NewText(style, inner));
                flow.IsClosedAtTop = border.Top + padding.Top > 0;
                flow.IsClosedAtBottom = border.Bottom + padding.Bottom > 0;
                return flow;
            }

            // Dashed and dotted lines are drawn as lines of their own, so the padding goes into a second box.
            Flow outer = Flow.Inside(parent, box, style, width, NewText(style, width));
            outer.IsClosedAtTop = top.IsVisible;
            outer.IsClosedAtBottom = bottom.IsVisible;
            if (top.IsPattern) AddTo(outer, CreateRule(top, style.Color, width));
            if (bottom.IsPattern) outer.BottomRule = bottom;

            Section? paddingBox = IsNothing(padding) ? null : new Section { Margin = new Thickness(0), Padding = padding };
            Flow content = Flow.Inside(outer, paddingBox, style, inner, NewText(style, inner));
            content.IsClosedAtTop = padding.Top > 0;
            content.IsClosedAtBottom = padding.Bottom > 0;
            return content;
        }

        private void CloseBox(Flow box, Flow parent)
        {
            EndParagraph(box);
            double height = box.Style.Height.IsPercent ? 0 : box.Style.Height.Resolve(0);
            for (Flow flow = box; flow != parent; flow = flow.Parent!)
            {
                // An empty element is printed only if it has a height of its own: lines, spacers, bars.
                if (flow.IsEmpty && (height > 0 || flow.IsClosedAtTop || (flow.IsClosedAtBottom && !flow.BottomRule.IsVisible))) AddTo(flow, Flow.CreateSpace(height));
                if (flow.BottomRule.IsVisible) AddTo(flow, CreateRule(flow.BottomRule, flow.Style.Color, flow.Width));
                flow.Close(flow.Parent == parent ? flow.Style.MarginBottom.Resolve(parent.Width) : 0);
            }
        }

        /// <summary>
        /// In right-to-left text WPF exchanges left and right of everything. Only lines, lists and the order of columns should be
        /// reversed: "padding-left" is at the left in every language.
        /// </summary>
        public static void StopMirroring(TextElement element) => element.SetValue(FrameworkElement.FlowDirectionProperty, FlowDirection.LeftToRight);

        private static bool IsNothing(Thickness thickness)
            => thickness.Left < 0.01 && thickness.Top < 0.01 && thickness.Right < 0.01 && thickness.Bottom < 0.01;

        private void AddBlankLine(ComputedStyle style, Flow flow)
        {
            ParagraphBuilder text = NewText(style, flow.Width);
            text.AddLineBreak();
            AddTo(flow, text.Finish()!);
        }

        /// <summary>One brush has to do for all four sides, WPF has no other way.</summary>
        public Brush BorderBrush(BorderSide left, BorderSide top, BorderSide right, BorderSide bottom, Color textColor)
        {
            BorderSide first = left.IsVisible ? left : right.IsVisible ? right : top.IsVisible && !top.IsPattern ? top : bottom;
            Color color = first.Color ?? textColor;
            bool horizontalSolid = (top.IsVisible && !top.IsPattern) || (bottom.IsVisible && !bottom.IsPattern);
            if (horizontalSolid || (first.Kind != BorderKind.Dashed && first.Kind != BorderKind.Dotted)) return _resources.GetBrush(color);

            // Dashes from top to bottom: a color pattern that repeats itself.
            double dash = first.Width * (first.Kind == BorderKind.Dotted ? 1 : 3), gap = first.Width * (first.Kind == BorderKind.Dotted ? 1 : 2);
            double turn = dash / (dash + gap);
            Color transparent = Color.FromArgb(0, color.R, color.G, color.B);
            var brush = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                SpreadMethod = GradientSpreadMethod.Repeat,
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, dash + gap),
                GradientStops = { new GradientStop(color, 0), new GradientStop(color, turn), new GradientStop(transparent, turn), new GradientStop(transparent, 1) }
            };
            brush.Freeze();
            return brush;
        }

        /// <summary>A horizontal line for borders that WPF does not have.</summary>
        public Block CreateRule(BorderSide side, Color textColor, double width)
        {
            Brush brush = _resources.GetBrush(side.Color ?? textColor);
            double height = side.Width;
            FrameworkElement line;
            if (side.Kind == BorderKind.Dashed || side.Kind == BorderKind.Dotted)
                line = new Line
                {
                    X2 = width,
                    Y1 = height / 2,
                    Y2 = height / 2,
                    Stroke = brush,
                    StrokeThickness = height,
                    StrokeDashArray = side.Kind == BorderKind.Dotted ? new DoubleCollection { 1, 1 } : new DoubleCollection { 3, 2 }
                };
            else if (side.Kind == BorderKind.Double)
                line = new Border { BorderBrush = brush, BorderThickness = new Thickness(0, height / 3, 0, height / 3) };
            else line = new Border { Background = brush };

            line.Width = width;
            line.Height = height;
            line.HorizontalAlignment = HorizontalAlignment.Left;
            return new BlockUIContainer(line) { Margin = new Thickness(0) };
        }

        // ---------------------------------------------------------------- lists and tables

        private void AddList(List<HtmlNode> items, Flow flow)
        {
            EndParagraph(flow);
            if (!flow.CanNest)
            {
                foreach (HtmlNode item in items) AddContent(item, flow);
                return;
            }
            HtmlNode? parent = items[0].Parent;
            bool hasParent = parent != null && (parent.Name == "ul" || parent.Name == "ol");
            int number = hasParent ? ContentMeasurer.StartNumber(parent!) : 1;

            // Bullets and numbers stand in the padding of the list. Make room if there is too little, or they would be cut off.
            Thickness room = flow.Box?.Padding ?? default;
            double indent = Math.Max(0, _measurer.MarkerWidth(items, number) - (items[0].Style.IsRightToLeft ? room.Right : room.Left));
            List? list = null;
            ComputedStyle? listStyle = null;
            double space = 0;
            foreach (HtmlNode item in items)
            {
                ComputedStyle style = item.Style;
                space = Math.Max(space, style.MarginTop.Resolve(flow.Width));
                if (list == null) flow.AddSpace(space);
                else if (space > 0) list.ListItems.LastListItem.Blocks.Add(Flow.CreateSpace(space));
                space = style.MarginBottom.Resolve(flow.Width);
                if (int.TryParse(item["value"], NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value > 0 && value < 100000)
                {
                    number = value;
                    list = null;
                }
                if (list == null || listStyle!.ListStyle != style.ListStyle)
                {
                    listStyle = style;
                    list = new List
                    {
                        Margin = new Thickness(0),
                        Padding = new Thickness(indent, 0, 0, 0),
                        MarkerStyle = style.ListStyle,
                        MarkerOffset = _measurer.CharacterWidth(style) / 2,
                        StartIndex = number,
                        FontFamily = _resources.GetFont(style.FontFamily),
                        FontSize = style.FontSize,
                        Foreground = _resources.GetBrush(style.Color),
                        FlowDirection = style.Direction
                    };
                    AddTo(flow, list);
                }
                var listItem = new ListItem { Margin = new Thickness(0), Padding = new Thickness(0), FontWeight = style.FontWeight };
                if (style.IsRightToLeft) StopMirroring(listItem);
                list.ListItems.Add(listItem);
                FillCell(item, listItem.Blocks, Math.Max(1, flow.Width - indent), flow, Flow.ListStack);
                number++;
            }
            flow.AddSpace(space);
        }

        private void AddTable(ComputedStyle style, List<HtmlNode> parts, Flow flow, HtmlNode? node = null)
        {
            EndParagraph(flow);
            TableGrid grid = node != null ? _measurer.GetGrid(node) : new TableGrid(ComputedStyle.Inherit(style), parts);
            AddChildren(grid.Captions, flow, asBlocks: true);
            EndParagraph(flow);
            if (!flow.CanNest)
            {
                foreach (GridCell cell in grid.Cells) AddContent(cell.Node, flow);
                return;
            }
            if (grid.ColumnCount > 0) _tables.Fill(AddEmptyTable(flow, style.Direction), grid, style, flow, justify: node?.Name == "ph-table");
        }

        private Table AddEmptyTable(Flow flow, FlowDirection direction)
        {
            var table = new Table { CellSpacing = 0, Margin = new Thickness(0), Padding = new Thickness(0), FlowDirection = direction };
            AddTo(flow, table);
            return table;
        }

        private void AddChildren(List<HtmlNode> nodes, Flow flow, bool asBlocks)
        {
            foreach (HtmlNode node in nodes)
            {
                if (asBlocks && !node.IsText && node.Style.Display == DisplayKind.Caption) AddBlock(node, flow);
                else AddNode(node, flow);
            }
        }

        /// <summary>Fills a table cell or list item with the box and the children of an element.</summary>
        /// <param name="outside">The flow that holds the table or list.</param>
        /// <param name="stack">See <see cref="Flow.Cell"/>.</param>
        /// <param name="mirrorsMargins">True in tables that start at the right.</param>
        public void FillCell(HtmlNode node, BlockCollection blocks, double width, Flow outside, int stack, bool mirrorsMargins = false)
        {
            Flow flow = Flow.Cell(outside, stack, blocks, node.Style, width, NewText(node.Style, width), mirrorsMargins);
            AddContent(node, flow);
            if (flow.IsEmpty) flow.Add(Flow.CreateSpace(node.IsText || node.Style.Height.IsPercent ? 0 : node.Style.Height.Resolve(0)));
        }

        private void AddContent(HtmlNode node, Flow flow)
        {
            if (node.IsText) AddNode(node, flow);
            else if (node.Style.Display == DisplayKind.Cell) AddChildren(node.Children, flow);
            else AddBox(node, flow, true);
            EndParagraph(flow);
        }

        // ---------------------------------------------------------------- things side by side

        /// <summary>One piece of a line that is divided into columns.</summary>
        private sealed class Piece
        {
            public HtmlNode? Node;
            public Action<Flow>? Fill;
            public double Space; // empty room in front of it
            public double Width;
        }

        private void AddRow(IReadOnlyList<Piece> pieces, Flow flow)
        {
            if (!flow.CanNest)
            {
                foreach (Piece piece in pieces) AddPiece(piece, flow);
                return;
            }
            bool mirrored = flow.Style.IsRightToLeft;
            double rest = flow.Width - pieces.Sum(piece => piece.Space + piece.Width);
            // WPF puts a narrow table at the left, so an empty piece takes the rest.
            if (mirrored && rest > 0) pieces = pieces.Concat(new[] { new Piece { Width = rest, Fill = content => { } } }).ToList();

            Table table = AddEmptyTable(flow, flow.Style.Direction);
            foreach (Piece piece in pieces) table.Columns.Add(new TableColumn { Width = new GridLength(piece.Space + piece.Width) });
            var row = new TableRow();
            var group = new TableRowGroup();
            table.RowGroups.Add(group);
            group.Rows.Add(row);
            foreach (Piece piece in pieces)
            {
                var cell = new TableCell { Padding = mirrored ? new Thickness(0, 0, piece.Space, 0) : new Thickness(piece.Space, 0, 0, 0) };
                if (mirrored) StopMirroring(cell);
                row.Cells.Add(cell);
                ComputedStyle style = piece.Node?.Style ?? flow.Style;
                Flow content = Flow.Cell(flow, Flow.TableStack, cell.Blocks, style, piece.Width, NewText(style, piece.Width), mirrored);
                AddPiece(piece, content);
                if (content.IsEmpty) content.Add(Flow.CreateSpace(0));
            }
        }

        private void AddPiece(Piece piece, Flow flow)
        {
            if (piece.Fill != null) piece.Fill(flow);
            else AddItem(piece.Node!, flow);
            EndParagraph(flow);
        }

        /// <summary>Adds an element that became a column; its width was already taken into account.</summary>
        private void AddItem(HtmlNode node, Flow flow)
        {
            if (node.IsText || node.Name.StartsWith("ph-", StringComparison.Ordinal) && node.Name != "ph-part") AddNode(node, flow);
            else AddBlock(node, flow, fillWidth: true);
        }

        private void AddFlex(HtmlNode node, Flow flow)
        {
            ComputedStyle style = node.Style;
            List<HtmlNode> items = ContentMeasurer.FlexItems(node.Children);
            if (node.Name == "ph-row") AddAligned(items, item => item.Style.TextAlign, _measurer.CharacterWidth(style), flow);
            else AddItemsInLine(items, flow, style.Justify, style.Gap, style.FlexWrap);
        }

        private void AddBoxesInLine(List<HtmlNode> boxes, Flow flow)
        {
            EndParagraph(flow);
            TextAlignment align = flow.Style.TextAlign;
            JustifyKind justify = align == TextAlignment.Center ? JustifyKind.Center : align == TextAlignment.Right ? JustifyKind.End : JustifyKind.Start;
            AddItemsInLine(boxes, flow, justify, 0, true);
        }

        private void AddItemsInLine(List<HtmlNode> items, Flow flow, JustifyKind justify, double gap, bool wrap)
        {
            if (items.Count == 0) return;
            foreach (List<HtmlNode> line in wrap ? SplitIntoLines(items, gap, flow.Width) : new List<List<HtmlNode>> { items })
                AddLineOfItems(line, flow, justify, gap);
        }

        private List<List<HtmlNode>> SplitIntoLines(List<HtmlNode> items, double gap, double available)
        {
            var lines = new List<List<HtmlNode>>();
            double used = 0;
            foreach (HtmlNode item in items)
            {
                double width = ItemSize(item, available).Preferred(available);
                if (lines.Count == 0 || used + gap + width > available + 0.5)
                {
                    lines.Add(new List<HtmlNode>());
                    used = -gap;
                }
                used += gap + width;
                lines[lines.Count - 1].Add(item);
            }
            return lines;
        }

        /// <summary>Puts elements at the left edge, in the middle of the paper and at the right edge of one line.</summary>
        private void AddAligned(IEnumerable<HtmlNode> items, Func<HtmlNode, TextAlignment> alignment, double gap, Flow flow)
        {
            List<HtmlNode> line = items.OrderBy(item => alignment(item) == TextAlignment.Right ? 2 : alignment(item) == TextAlignment.Center ? 1 : 0).ToList();
            if (line.Count == 0) return;
            double[] widths = ColumnLayout.Fit(line.Select(item => ItemSize(item, flow.Width)).ToArray(), Math.Max(1, flow.Width - gap * (line.Count - 1)));
            double free = Math.Max(0, flow.Width - gap * (line.Count - 1) - widths.Sum());

            List<Piece> pieces = line.Select((item, i) => new Piece { Node = item, Width = widths[i], Space = i > 0 ? gap : 0 }).ToList();
            int center = line.FindIndex(item => alignment(item) == TextAlignment.Center), right = line.FindIndex(item => alignment(item) == TextAlignment.Right);
            if (center >= 0)
            {
                int end = right >= 0 ? right : line.Count;
                double before = pieces.Take(center + 1).Sum(piece => piece.Space) + widths.Take(center).Sum();
                double middle = widths.Skip(center).Take(end - center).Sum() + gap * (end - center - 1);
                double shift = Math.Max(0, Math.Min(free, (flow.Width - middle) / 2 - before));
                pieces[center].Space += shift;
                free -= shift;
            }
            if (right >= 0) pieces[right].Space += free;
            AddRow(pieces, flow);
        }

        private ColumnSize ItemSize(HtmlNode item, double available)
        {
            ColumnSize size = _measurer.MeasureBox(item);
            size.Max += 0.1; // rounding in the text layout
            if (item.IsText) return size;
            Length basis = item.Style.FlexBasis.IsAuto ? item.Style.Width : item.Style.FlexBasis;
            if (basis.IsPercent) size.Width = basis;
            else if (!basis.IsAuto)
            {
                // "flex: 1" starts at zero and grows; anything else is a real width.
                double width = basis.Resolve(available);
                if (width == 0) size.Min = 0;
                size.Width = basis;
            }
            return size;
        }

        private void AddLineOfItems(List<HtmlNode> items, Flow flow, JustifyKind justify, double gap)
        {
            ColumnSize[] sizes = items.Select(item => ItemSize(item, flow.Width)).ToArray();
            double available = Math.Max(1, flow.Width - gap * (items.Count - 1));
            double[] widths = ColumnLayout.Fit(sizes, available);
            double free = Math.Max(0, available - widths.Sum());

            double[] grow = items.Select(item => item.IsText ? 0 : item.Style.FlexGrow).ToArray();
            double totalGrow = grow.Sum();
            if (free > 0 && totalGrow > 0)
            {
                for (int i = 0; i < widths.Length; i++) widths[i] += free * grow[i] / Math.Max(1, totalGrow);
                free = Math.Max(0, available - widths.Sum());
            }

            double[] spaces = Spaces(items, justify, gap, free, flow.Style.IsRightToLeft);
            AddRow(items.Select((item, i) => new Piece { Node = item, Space = spaces[i], Width = widths[i] }).ToList(), flow);
        }

        /// <summary>Divides the free room of a line as justify-content or automatic margins ask for.</summary>
        private static double[] Spaces(List<HtmlNode> items, JustifyKind justify, double gap, double free, bool mirrored)
        {
            bool IsAutoBefore(ComputedStyle style) => (mirrored ? style.MarginRight : style.MarginLeft).IsAuto;
            bool IsAutoAfter(ComputedStyle style) => (mirrored ? style.MarginLeft : style.MarginRight).IsAuto;

            var spaces = new double[items.Count];
            for (int i = 1; i < spaces.Length; i++) spaces[i] = gap;

            int autoMargins = items.Sum(item => item.IsText ? 0 : (IsAutoBefore(item.Style) ? 1 : 0) + (IsAutoAfter(item.Style) ? 1 : 0));
            if (autoMargins > 0)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i].IsText) continue;
                    if (IsAutoBefore(items[i].Style)) spaces[i] += free / autoMargins;
                    if (IsAutoAfter(items[i].Style) && i + 1 < items.Count) spaces[i + 1] += free / autoMargins;
                }
                return spaces;
            }

            int count = items.Count;
            double first = 0, between = 0;
            switch (justify)
            {
                case JustifyKind.End: first = free; break;
                case JustifyKind.Center: first = free / 2; break;
                case JustifyKind.SpaceBetween: between = count > 1 ? free / (count - 1) : 0; break;
                case JustifyKind.SpaceAround: between = free / count; first = between / 2; break;
                case JustifyKind.SpaceEvenly: first = between = free / (count + 1); break;
            }
            spaces[0] += first;
            for (int i = 1; i < count; i++) spaces[i] += between;
            return spaces;
        }

        private void AddFloat(HtmlNode node, Flow flow)
        {
            // Finished lines above the float are not affected by it.
            Paragraph? paragraph = flow.Text.FinishPreviousLines();
            if (paragraph != null) AddTo(flow, paragraph);
            flow.Floats.Add(node);
            _printed = true;
        }

        private bool FitsBesideFloats(HtmlNode node, Flow flow)
        {
            double used = flow.Floats.Sum(item => ItemSize(item, flow.Width).Preferred(flow.Width));
            return node.Style.Display == DisplayKind.Block && flow.Width - used >= Math.Max(1, _measurer.MeasureBox(node).Min);
        }

        /// <summary>Prints floats at the edges and the text of the line, or the given element, between them.</summary>
        private void AddFloatRow(Flow flow, HtmlNode? beside)
        {
            bool IsAtStart(HtmlNode item) => (item.Style.Float == FloatKind.Left) != flow.Style.IsRightToLeft;
            List<HtmlNode> floats = flow.Floats.ToList();
            flow.Floats.Clear();
            Paragraph? text = flow.Text.Finish();

            if (text == null && beside == null)
            {
                // Only floats: as many as fit go side by side. The first one on each side is the outermost.
                foreach (List<HtmlNode> line in SplitIntoLines(floats, 0, flow.Width))
                    AddAligned(line.Where(IsAtStart).Concat(line.Where(item => !IsAtStart(item)).Reverse()),
                        item => IsAtStart(item) ? TextAlignment.Left : TextAlignment.Right, 0, flow);
                return;
            }

            double gap = _measurer.CharacterWidth(flow.Style);
            ColumnSize[] sizes = floats.Select(item => ItemSize(item, flow.Width)).ToArray();
            double needed = beside != null ? _measurer.MeasureBox(beside).Min : flow.Width / 4;
            double[] widths = ColumnLayout.Fit(sizes, Math.Max(1, flow.Width - needed - gap * floats.Count));

            var before = new List<Piece>();
            var after = new List<Piece>();
            for (int i = 0; i < floats.Count; i++)
            {
                if (IsAtStart(floats[i])) before.Add(new Piece { Node = floats[i], Width = widths[i], Space = before.Count > 0 ? gap : 0 });
                else after.Insert(0, new Piece { Node = floats[i], Width = widths[i], Space = gap });
            }
            var middle = new Piece { Space = before.Count > 0 ? gap : 0 };
            middle.Width = Math.Max(1, flow.Width - middle.Space - before.Concat(after).Sum(piece => piece.Space + piece.Width));
            middle.Fill = content =>
            {
                if (beside != null) AddBlock(beside, content);
                else content.Add(text!);
            };
            AddRow(before.Concat(new[] { middle }).Concat(after).ToList(), flow);
        }

        /// <summary>An inline-block with text only: a small box inside the line.</summary>
        private void AddInlineBox(HtmlNode node, Flow flow)
        {
            ComputedStyle style = node.Style;
            ColumnSize size = _measurer.MeasureBox(node);
            double width = Math.Min(flow.Width, style.Width.IsAuto ? size.Max + 0.1 : style.Width.Resolve(flow.Width));
            if (HasBlocks(node) || width >= flow.Width - 1 || !flow.CanNest)
            {
                AddBlock(node, flow);
                return;
            }

            ParagraphBuilder content = NewText(style, width);
            AddChildren(node.Children, Flow.Cell(flow, Flow.InlineBoxStack, new Section().Blocks, style, width, content));
            Paragraph? paragraph = content.Finish();
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = style.TextAlign, FlowDirection = style.Direction };
            if (paragraph != null)
            {
                text.FontFamily = paragraph.FontFamily;
                text.FontSize = paragraph.FontSize;
                text.FontWeight = paragraph.FontWeight;
                text.FontStyle = paragraph.FontStyle;
                text.Foreground = paragraph.Foreground;
                foreach (Inline inline in paragraph.Inlines.ToList())
                {
                    paragraph.Inlines.Remove(inline);
                    text.Inlines.Add(inline);
                }
            }

            var border = new Border
            {
                Child = text,
                FlowDirection = FlowDirection.LeftToRight, // see StopMirroring
                Width = Math.Max(1, width - style.MarginLeft.Resolve(flow.Width) - style.MarginRight.Resolve(flow.Width)),
                Margin = Sides(style.MarginLeft, style.MarginTop, style.MarginRight, style.MarginBottom, flow.Width),
                Padding = Sides(style.PaddingLeft ?? Length.Zero, style.PaddingTop ?? Length.Zero, style.PaddingRight ?? Length.Zero, style.PaddingBottom ?? Length.Zero, flow.Width),
                BorderThickness = new Thickness(style.BorderLeft.Width, style.BorderTop.Width, style.BorderRight.Width, style.BorderBottom.Width),
                BorderBrush = _resources.GetBrush(style.BorderLeft.Color ?? style.BorderTop.Color ?? style.BorderBottom.Color ?? style.Color)
            };
            if (style.Background != null) border.Background = _resources.GetBrush(style.Background.Value);
            border.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            TextBlock.SetBaselineOffset(border, text.BaselineOffset + border.Margin.Top + border.BorderThickness.Top + border.Padding.Top);
            flow.Text.AddObject(border, style);
            _printed = true;
        }

        private static Thickness Sides(Length left, Length top, Length right, Length bottom, double width)
            => new Thickness(left.Resolve(width), top.Resolve(width), right.Resolve(width), bottom.Resolve(width));

        private static bool HasBlocks(HtmlNode node)
            => node.Children.Any(child => !child.IsText && child.Style.Display != DisplayKind.None && (!child.Style.IsInline || child.Style.Float != FloatKind.None || HasBlocks(child)));

        // ---------------------------------------------------------------- pictures, codes and line tags

        private void AddObject(HtmlNode node, Flow flow)
        {
            FrameworkElement? element;
            string? error;
            if (node.Name == "img")
            {
                BitmapSource? bitmap = _resources.GetImage(node["src"], out error);
                if (bitmap == null)
                {
                    AddNotice(error ?? "Image not found", node.Style, flow);
                    return;
                }
                Size size = ContentMeasurer.ImageSize(node, bitmap, flow.Width);
                if (size.Width < 0.5 || size.Height < 0.5) return;
                element = new Image { Source = bitmap, Width = size.Width, Height = size.Height, Stretch = Stretch.Fill, Tag = DocumentRasterizer.PhotoTag };
                RenderOptions.SetBitmapScalingMode(element, BitmapScalingMode.HighQuality);
                if (node.Style.IsInline) element.Margin = Sides(node.Style.MarginLeft, node.Style.MarginTop, node.Style.MarginRight, node.Style.MarginBottom, flow.Width);
            }
            else
            {
                Size size = ContentMeasurer.CodeSize(node, flow.Width);
                string text = node.Children[0].Text;
                bool isQr = node.Name == "ph-qr";
                element = isQr
                    ? CodeImage.CreateQr(text, size.Width, node["ecc"], _context.Dpi, out error)
                    : CodeImage.CreateBarcode(text, node["type"], size.Width, size.Height, node["text"] != "0", _context.Dpi, out error);
                if (element == null)
                {
                    AddNotice((isQr ? "QR: " : "Barcode: ") + error, node.Style, flow);
                    return;
                }
            }
            element.FlowDirection = FlowDirection.LeftToRight; // never mirror a code
            flow.Text.AddObject(element, node.Style);
            _printed = true;
        }

        /// <summary>&lt;F&gt;: repeats a pattern until the line is full.</summary>
        private void AddFill(HtmlNode node, Flow flow)
        {
            ComputedStyle style = node.Style;
            var parts = new List<string>();
            TextElementEnumerator elements = StringInfo.GetTextElementEnumerator(string.IsNullOrEmpty(node["pattern"]) ? "-" : node["pattern"]!);
            while (elements.MoveNext() && parts.Count < 200) parts.Add(elements.GetTextElement());
            double[] widths = parts.Select(part => _measurer.MeasureText(part, style)).ToArray();

            var line = new StringBuilder();
            double used = 0;
            for (int i = 0; i < 1000; i++)
            {
                used += widths[i % widths.Length];
                if (used > flow.Width) break;
                line.Append(parts[i % parts.Count]);
            }
            AddLines(new[] { line.ToString() }, style, flow);
        }

        private void AddAsciiArt(HtmlNode node, Flow flow)
        {
            string[] lines = AsciiArt.Render(node["text"] ?? "");
            if (lines.Length == 0)
            {
                AddBlankLine(node.Style, flow);
                return;
            }

            ComputedStyle style = ComputedStyle.Inherit(node.Style);
            style.Stretch = 1;
            int widest = lines.Max(line => line.Length);
            double needed = widest * _measurer.CharacterWidth(style);
            if (needed > flow.Width) style.FontSize = Math.Max(1, Math.Floor(style.FontSize * flow.Width / needed * 100) / 100);
            style.LineHeightFactor = 1; // the lines of the drawing have to touch
            AddLines(lines.Select(line => line.PadRight(widest)), style, flow);
        }

        /// <summary>Adds lines that are known to fit and must not wrap or lose their blanks.</summary>
        private void AddLines(IEnumerable<string> lines, ComputedStyle style, Flow flow)
        {
            ParagraphBuilder text = NewText(style, flow.Width);
            bool first = true;
            foreach (string line in lines)
            {
                if (!first) text.AddLineBreak();
                text.AddText(line.Replace(' ', '\u00A0'), style);
                first = false;
            }
            Paragraph? paragraph = text.Finish();
            if (paragraph != null) AddTo(flow, paragraph);
        }

        // ---------------------------------------------------------------- printer commands

        /// <summary>Handles elements that control the printer instead of printing something.</summary>
        private bool RunCommand(HtmlNode node, Flow flow)
        {
            switch (node.Name)
            {
                case "ph-cut":
                    EndParagraph(flow);
                    RequestCut(flow);
                    return true;
                case "ph-drawer":
                    _segments[0].Before.Insert(0, EscPos.OpenDrawer(node["value"] == "2" ? 2 : 1));
                    return true;
                case "ph-beep":
                    AddCommand(EscPos.Beep(int.Parse(node["value"]!, CultureInfo.InvariantCulture)));
                    return true;
                case "ph-raw":
                    byte[] bytes = ReadHex(node["value"] ?? "");
                    if (bytes.Length > 0) AddCommand(bytes);
                    return true;
                default:
                    return false;
            }
        }

        private void AddCommand(byte[] command) => (_printed ? Segment.After : Segment.Before).Add(command);

        /// <summary>Reads "1B 70 00" or "1B7000". Anything that is not a pair of hex digits ends the command.</summary>
        private static byte[] ReadHex(string text)
        {
            var bytes = new List<byte>();
            string digits = new string(text.Where(c => c != ' ' && c != ',').ToArray());
            for (int i = 0; i + 1 < digits.Length; i += 2)
            {
                if (!byte.TryParse(digits.Substring(i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte value)) break;
                bytes.Add(value);
            }
            return bytes.ToArray();
        }

        private void RequestCut(Flow flow)
        {
            if (flow.CanCut) Cut(flow);
            else _cutPending = true;
        }

        /// <summary>Ends the receipt here. Boxes that are open continue on the next piece of paper.</summary>
        private void Cut(Flow flow)
        {
            _cutPending = false;
            bool hasCommands = Segment.Before.Count + Segment.After.Count > 0;
            if (!_printed && !hasCommands && _segments.Count > 1) return; // the paper was cut just before

            if (_context.Preview)
            {
                if (!_printed) return;
                flow.AddSpace(8);
                flow.Add(CreateRule(new BorderSide(BorderKind.Dashed, 1, Colors.Gray), Colors.Gray, flow.Width));
                flow.AddSpace(8);
                return;
            }

            Segment.HasContent = _printed;
            Segment.Cut = true;
            Flow paper = flow;
            while (paper.Parent != null) paper = paper.Parent;
            StartSegment(paper.Style);
            for (Flow? open = flow; open != null; open = open.Parent) open.StartOver(open == paper ? Segment.Document.Blocks : null);
        }
    }
}
