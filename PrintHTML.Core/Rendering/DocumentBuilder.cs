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
        /// <summary>Two widths that differ by less than this are equal.</summary>
        private const double Rounding = 0.01;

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
            foreach (ReceiptSegment segment in _segments) LetterRoom.Add(segment.Document.Blocks);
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
                List<HtmlNode> beside = TakeBlocksBesideFloats(children, ref i, flow);
                if (beside.Count > 0)
                {
                    AddFloatRow(flow, TakeText(flow), beside);
                    continue;
                }
                List<HtmlNode> group = TakeGroup(children, ref i);
                if (group.Count == 0) AddNode(children[i], flow);
                else if (group[0].Style.Display == DisplayKind.ListItem) AddList(group, flow);
                else if (group[0].Style.Display == DisplayKind.InlineBlock)
                {
                    if (group.Count > 1 && flow.Text.IsAtLineStart && flow.Floats.Count == 0 && !flow.IsInlineBox) AddBoxesInLine(group, flow);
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
                default: return node.Style.IsTablePart ? 3 : 0;
            }
        }

        private void AddNode(HtmlNode node, Flow flow)
        {
            ComputedStyle style = node.Style;
            if (node.IsText)
            {
                Continue(node, flow);
                AddText(node.Text, style, flow);
                return;
            }
            if (style.Display == DisplayKind.None || RunCommand(node, flow)) return;

            if (node.Name == "br") EndLine(flow);
            else if (node.Name == "wbr") flow.Text.AddText("\u200B", style);
            else if (style.Float != FloatKind.None) AddFloat(node, flow);
            else if (!style.IsInline) AddBlock(node, flow);
            else if (ContentMeasurer.IsObject(node))
            {
                Continue(node, flow);
                AddObject(node, flow);
            }
            else if (!style.IsRunning) AddInlineBox(node, flow);
            else
            {
                Thickness gaps = ContentMeasurer.Gaps(node, flow.Width);
                flow.Text.AddGap(gaps.Left);
                AddChildren(node.Children, flow);
                flow.Text.AddGap(gaps.Right);
            }
        }

        private void AddText(string text, ComputedStyle style, Flow flow)
        {
            flow.Text.AddText(text, style);
            _printed |= !flow.Text.IsEmpty;
        }

        private void AddNotice(string text, ComputedStyle style, Flow flow) => AddText("[" + text + "]", style, flow);

        private static Paragraph? TakeText(Flow flow)
        {
            flow.StartLine();
            return flow.Text.Finish();
        }

        public void EndParagraph(Flow flow)
        {
            Paragraph? paragraph = TakeText(flow);
            if (flow.Floats.Count > 0) AddFloatRow(flow, paragraph, new List<HtmlNode>());
            else if (paragraph != null) AddTo(flow, paragraph);
            if (_cutPending && flow.CanCut) Cut(flow); // from a box in this line
        }

        private void AddTo(Flow flow, Block block)
        {
            flow.Add(block);
            _printed = true;
        }

        private void EndLine(Flow flow)
        {
            double line = ContentMeasurer.LineHeight(flow.Style);
            if (flow.Floats.Count > 0) flow.FloatRoom -= line;

            if (flow.Floats.Count > 0 && flow.FloatRoom < line / 2) EndParagraph(flow);
            else if (flow.EndsWithBoxes && flow.Text.IsEmpty) flow.EndsWithBoxes = false; // they had the line for themselves
            else flow.Text.AddLineBreak();
            flow.StartLine();
            _printed = true;
        }

        // ---------------------------------------------------------------- blocks

        /// <param name="fillWidth">The element already has its width, for example as a column; do not apply it once more.</param>
        private void AddBlock(HtmlNode node, Flow flow, bool fillWidth = false)
        {
            ComputedStyle style = node.Style;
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
            bool isObject = ContentMeasurer.IsObject(node);
            if (isObject)
            {
                // A picture on a line of its own: automatic margins decide where it stands.
                style.Display = DisplayKind.Block;
                style.TextAlign = style.MarginLeft.IsAuto ? (style.MarginRight.IsAuto ? TextAlignment.Center : TextAlignment.Right)
                    : flow.Style.CenterBlocks ? TextAlignment.Center : TextAlignment.Left;
                if (fillWidth && style.Width.IsPercent) style.Width = Length.Percent(100);
                if (fillWidth && style.MaxWidth.IsPercent) style.MaxWidth = Length.Percent(100);
                fillWidth = true;
            }
            Flow box = OpenBox(node, flow, fillWidth);
            if (isObject) AddObject(node, box);
            else if (style.Display == DisplayKind.Table) AddTable(style, node.Children, box, node);
            else if (style.Display == DisplayKind.Flex) AddFlex(node, box);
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
                bool fitsContent = style.IsInline || style.FitsContent; // a box is inline when it was too large for its line of text
                ColumnSize content = fitsContent || style.Display == DisplayKind.Table || !style.Width.IsAuto ? _measurer.MeasureBox(node) : default;
                double least = Math.Max(style.MinWidth.Resolve(parent.Width), content.Min - left - right); // at least its amounts stay whole
                if (!style.Width.IsAuto) width = style.Width.Resolve(parent.Width);
                else if (fitsContent) width = content.Max - left - right + 0.1;
                if (!style.MaxWidth.IsAuto) width = Math.Min(width, style.MaxWidth.Resolve(parent.Width));
                width = Math.Max(1, Math.Min(available, Math.Max(least, width)));

                double free = available - width;
                TextAlignment align = style.IsInline ? parent.Style.TextAlign : TextAlignment.Left;
                bool center = align == TextAlignment.Center || (style.MarginLeft.IsAuto && style.MarginRight.IsAuto)
                    || (parent.Style.CenterBlocks && !style.MarginLeft.IsAuto && !style.MarginRight.IsAuto && left == 0 && right == 0);
                bool startsAtRight = parent.Style.IsRightToLeft != (align == TextAlignment.Right);
                if (center) left += free / 2;
                else if (style.MarginLeft.IsAuto || (startsAtRight && !style.MarginRight.IsAuto)) left += free;
                right = Math.Max(0, parent.Width - left - width);
            }
            parent.AddSpace(style.MarginTop.Resolve(parent.Width));

            var margin = parent.MirrorsMargins ? new Thickness(right, 0, left, 0) : new Thickness(left, 0, right, 0);
            if (style.Display == DisplayKind.Table) return OpenBox(parent, style, width, margin, new Thickness(0), default, default, default, default);
            return OpenBox(parent, style, width, margin, BoxPadding(node, parent.Width, width), style.BorderLeft, style.BorderTop, style.BorderRight, style.BorderBottom);
        }

        /// <summary>The padding of a box. On narrow paper it gets smaller before words are cut, as in the cells of a table.</summary>
        private Thickness BoxPadding(HtmlNode node, double available, double width)
        {
            Thickness padding = _measurer.Padding(node, available);
            double empty = padding.Left + padding.Right;
            if (empty == 0) return padding;

            ColumnSize content = _measurer.MeasureBox(node);
            double missing = content.Min - content.Margins - width + 0.5; // the rest is for rounding in the text layout
            if (missing <= 0.5 || missing > empty) return padding;
            padding.Left -= missing * padding.Left / empty;
            padding.Right -= missing * padding.Right / empty;
            return padding;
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
            // Bullets and numbers stand in the padding of the list. Make room if there is too little, or they would be cut off.
            Thickness room = flow.Box?.Padding ?? default;
            double indent = Math.Max(0, _measurer.MarkerWidth(items[0].Parent!) - (items[0].Style.IsRightToLeft ? room.Right : room.Left));
            List? list = null;
            ComputedStyle? listStyle = null;
            int next = 0;
            double space = 0;
            foreach (HtmlNode item in items)
            {
                ComputedStyle style = item.Style;
                space = Math.Max(space, style.MarginTop.Resolve(flow.Width));
                if (list == null) flow.AddSpace(space);
                else if (space > 0) list.ListItems.LastListItem.Blocks.Add(Flow.CreateSpace(space));
                space = style.MarginBottom.Resolve(flow.Width);
                int number = _measurer.ItemNumber(item);
                if (list == null || number != next || listStyle!.ListStyle != style.ListStyle)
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
                next = number + 1;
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
            if (flow.IsEmpty && stack == Flow.ListStack) AddBlankLine(node.Style, flow); // the number needs it
            else if (flow.IsEmpty) flow.Add(Flow.CreateSpace(node.IsText || node.Style.Height.IsPercent ? 0 : node.Style.Height.Resolve(0)));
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
                LetterRoom.Add(cell.Blocks);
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
            if (!node.IsText) node.Style.Float = FloatKind.None; // it stands at its place now, AddNode must not move it again
            if (node.IsText || node.Name.StartsWith("ph-", StringComparison.Ordinal) && node.Name != "ph-part") AddNode(node, flow);
            else AddBlock(node, flow, fillWidth: true);
        }

        private void AddFlex(HtmlNode node, Flow flow)
        {
            ComputedStyle style = node.Style;
            List<HtmlNode> items = ContentMeasurer.FlexItems(node.Children);
            if (node.Name == "ph-row")
            {
                double gap = _measurer.CharacterWidth(style);
                List<List<HtmlNode>> lines = WordsFit(items, gap, flow.Width) ? new List<List<HtmlNode>> { items } : OneByOne(items);
                foreach (List<HtmlNode> line in lines)
                {
                    AlignBaselines(line);
                    AddAligned(line, item => item.Style.TextAlign, gap, flow);
                }
            }
            else if (!style.FlexColumn) AddItemsInLine(items, flow, style.Justify, style.Gap, style.FlexWrap);
            else foreach (HtmlNode item in items)
            {
                if (item != items[0]) flow.AddSpace(style.Gap);
                if (style.AlignItems == JustifyKind.Start) AddItem(item, flow);
                else AddItemsInLine(new List<HtmlNode> { item }, flow, style.AlignItems, 0, false);
            }
        }

        /// <summary>The parts of a line can have different sizes. They stand on one line all the same, like the words of a sentence.</summary>
        private void AlignBaselines(List<HtmlNode> parts)
        {
            double Baseline(HtmlNode part)
            {
                FontFamily font = _resources.GetFont(part.Style.FontFamily);
                return ContentMeasurer.LineHeight(part.Style) * font.Baseline / font.LineSpacing;
            }
            double lowest = parts.Select(Baseline).DefaultIfEmpty().Max();
            foreach (HtmlNode part in parts) part.Style.PaddingTop = Length.Pixels(lowest - Baseline(part));
        }

        private void AddBoxesInLine(List<HtmlNode> boxes, Flow flow)
        {
            EndParagraph(flow);
            TextAlignment align = flow.Style.TextAlign;
            JustifyKind justify = align == TextAlignment.Center ? JustifyKind.Center : align == TextAlignment.Right ? JustifyKind.End : JustifyKind.Start;
            AddItemsInLine(boxes, flow, justify, 0, true);
            flow.EndsWithBoxes = true;
        }

        private void AddItemsInLine(List<HtmlNode> items, Flow flow, JustifyKind justify, double gap, bool wrap)
        {
            if (items.Count == 0) return;
            double least = items.All(item => item.IsText || (item.Style.Width.IsAuto && item.Style.FlexBasis.IsAuto))
                ? _measurer.LeastGap(items, justify, gap, flow.Style) : Math.Max(gap, _measurer.CharacterWidth(flow.Style));
            List<List<HtmlNode>> lines = items.Count == 2 && !WordsFit(items, least, flow.Width) ? OneByOne(items)
                : wrap ? SplitIntoLines(items, gap, flow.Width)
                : new List<List<HtmlNode>> { items };

            // An amount that found no room beside its text still stands at the right edge.
            bool isSpread = !wrap && (justify == JustifyKind.SpaceBetween || (!items[0].IsText && items[0].Style.FlexGrow > 0));
            foreach (List<HtmlNode> line in lines)
            {
                bool endsAtEdge = line != lines[0] && line.Count == 1 && (isSpread || (!line[0].IsText && line[0].Style.TextAlign == TextAlignment.Right));
                if (wrap && line != lines[0]) flow.AddSpace(gap);
                AddLineOfItems(line, flow, endsAtEdge ? JustifyKind.End : justify, gap);
            }
        }

        /// <summary>
        /// False when words would have to be cut to put the items side by side although every item has room on a line of its own:
        /// a total in large letters and its amount on narrow paper.
        /// </summary>
        private bool WordsFit(List<HtmlNode> items, double gap, double available)
        {
            double[] words = items.Select(item => ItemSize(item, available).Min).ToArray();
            return words.Length < 2 || words.Sum() + gap * (words.Length - 1) < available + Rounding || words.Max() > available;
        }

        private static List<List<HtmlNode>> OneByOne(List<HtmlNode> items) => items.Select(item => new List<HtmlNode> { item }).ToList();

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
            ColumnSize size = _measurer.MeasureBox(item, ofContent: true);
            double margins = item.IsText ? 0 : item.Style.MarginLeft.Resolve(available) + item.Style.MarginRight.Resolve(available);
            double more = margins - size.Margins + 0.1; // percentages are only known here; the rest is for rounding in the text layout
            size.Min += more;
            size.Max += more;
            size.Least += more;
            size.Margins = margins;
            if (item.IsText) return size;
            if (item.Style.MaxWidth.IsPercent) size.Max = Math.Max(size.Min, Math.Min(size.Max, item.Style.MaxWidth.Resolve(available) + margins));
            Length basis = item.Style.FlexBasis.IsAuto ? item.Style.Width : item.Style.FlexBasis;
            if (basis.IsPercent || !ContentMeasurer.IsObject(item)) size.Width = basis;
            return size;
        }

        private void AddLineOfItems(List<HtmlNode> items, Flow flow, JustifyKind justify, double gap)
        {
            ColumnSize[] sizes = items.Select(item => ItemSize(item, flow.Width)).ToArray();
            double blank = _measurer.CharacterWidth(flow.Style);
            if (gap > blank && items.Count > 1) // on narrow paper it gets smaller before words are cut
                gap = Math.Max(blank, Math.Min(gap, (flow.Width - sizes.Sum(size => size.Min)) / (items.Count - 1)));
            double available = Math.Max(1, flow.Width - gap * (items.Count - 1));
            double[] widths = ColumnLayout.Fit(sizes, available);
            ColumnLayout.Grow(widths, sizes, items.Select(item => item.IsText ? 0 : item.Style.FlexGrow).ToArray(), available);

            double[] spaces = Spaces(items, justify, gap, Math.Max(0, available - widths.Sum()), flow.Style.IsRightToLeft);
            KeepApart(items, sizes, widths, spaces, justify, flow);
            AddRow(items.Select((item, i) => new Piece { Node = item, Space = spaces[i], Width = widths[i] }).ToList(), flow);
        }

        /// <summary>
        /// Leaves a blank between texts that touch each other as soon as a line gets full: "Fanta 33" and "12,50" must not read as "Fanta 3312,50".
        /// </summary>
        private void KeepApart(List<HtmlNode> items, ColumnSize[] sizes, double[] widths, double[] spaces, JustifyKind justify, Flow flow)
        {
            bool mirrored = flow.Style.IsRightToLeft;
            double[] stretch = Spaces(items, justify, 0, 1, mirrored);
            bool IsAsWideAsText(int i) => sizes[i].Width.IsAuto && (items[i].IsText || items[i].Style.FlexGrow == 0) && widths[i] > sizes[i].Max - Rounding;

            // The empty room between the text of an item and one of its edges, for lines that begin at the left (or at the right when mirrored).
            double Room(int i, bool atEnd, double rest)
            {
                if (items[i].IsText) return atEnd ? rest : 0;
                bool atRight = atEnd != mirrored;
                TextAlignment align = items[i].Style.TextAlign;
                Thickness insets = _measurer.SideInsets(items[i]);
                return (atRight ? insets.Right : insets.Left) + (align == TextAlignment.Center ? rest / 2 : (align == TextAlignment.Right) == atRight ? 0 : rest);
            }

            double blank = _measurer.CharacterWidth(flow.Style), behind = flow.Width - widths.Sum() - spaces.Sum(), tooMuch = double.PositiveInfinity;
            for (int i = 1; i < items.Count; i++)
            {
                if (!ContentMeasurer.MayMerge(items[i - 1], items[i])) continue;
                if (stretch[i] == 0 && IsAsWideAsText(i - 1) && (IsAsWideAsText(i) || Room(i, false, 1) == 0)) continue; // the author has put them together

                double before = Room(i - 1, true, Math.Max(0, widths[i - 1] - sizes[i - 1].Max)), after = Room(i, false, Math.Max(0, widths[i] - sizes[i].Max));
                double missing = blank - before - spaces[i] - after;
                if (missing <= 0 || missing >= tooMuch) continue;

                // First all words stay whole, then at least the amounts. What does not fit anyway may as well be cut a little earlier.
                bool IsCut(int c) => widths[c] < sizes[c].Min - Rounding;
                int narrower = FindRoom(widths, i, c => widths[c] - missing >= sizes[c].Min);
                if (narrower < 0 && behind < missing) narrower = FindRoom(widths, i, c => widths[c] - missing >= sizes[c].Least && (IsCut(c) || missing > blank / 2));
                if (narrower < 0 && behind < missing) narrower = FindRoom(widths, i, c => IsCut(c) && widths[c] > 4 * missing);

                if (narrower >= 0) widths[narrower] -= missing;
                else if (behind >= missing) behind -= missing;
                else
                {
                    tooMuch = missing;
                    continue;
                }
                spaces[i] += missing;
            }
        }

        /// <summary>The column that can be narrower: one of the two at a place, so that the others stay where they are, or else the widest one that has room.</summary>
        private static int FindRoom(double[] widths, int place, Func<int, bool> hasRoom)
            => new[] { place - 1, place }.Concat(Enumerable.Range(0, widths.Length).OrderByDescending(c => widths[c])).Where(hasRoom).DefaultIfEmpty(-1).First();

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
            Paragraph? lines = flow.Text.FinishPreviousLines();
            if (lines != null && flow.Floats.Count > 0) AddFloatRow(flow, lines, new List<HtmlNode>());
            else if (lines != null) AddTo(flow, lines);

            // An amount in large letters can be too wide to stand beside the text of its line. Then it gets the next line, like in a browser.
            foreach (HtmlNode item in flow.Line) flow.LongestWord = Math.Max(flow.LongestWord, _measurer.MeasureBox(item).Min);
            flow.Line.Clear();
            double word = flow.LongestWord, width = ItemSize(node, flow.Width).Preferred(flow.Width), blank = _measurer.CharacterWidth(flow.Style);
            if (word > 0 && word <= flow.Width && word > flow.Width - flow.FloatWidth - width - blank) EndParagraph(flow);

            flow.Floats.Add(node);
            flow.FloatWidth += width + blank;
            flow.FloatRoom = Math.Max(flow.FloatRoom, _measurer.EstimateHeight(node, width));
            _printed = true;
        }

        /// <summary>Takes blocks as long as there is room for them beside the floats of the flow. Next to a logo that can be a whole address.</summary>
        private List<HtmlNode> TakeBlocksBesideFloats(List<HtmlNode> children, ref int index, Flow flow)
        {
            var blocks = new List<HtmlNode>();
            if (flow.Floats.Count == 0) return blocks;

            double line = ContentMeasurer.LineHeight(flow.Style);
            double width = flow.Width - flow.FloatWidth;
            double room = flow.FloatRoom - (flow.Text.IsAtLineStart ? 0 : line);
            for (int i = index; i < children.Count; i++)
            {
                HtmlNode child = children[i];
                if (child.IsBlankText) continue;
                if (child.IsText || child.Style.Display != DisplayKind.Block || child.Style.Float != FloatKind.None || child.Style.Clear || child.Style.BreakBefore) break;
                bool isFirst = blocks.Count == 0 && flow.Text.IsEmpty;
                if ((room < line / 2 && !isFirst) || Math.Max(1, _measurer.MeasureBox(child).Min) > width) break;
                blocks.Add(child);
                index = i;
                room -= _measurer.EstimateHeight(child, width);
            }
            return blocks;
        }

        /// <summary>
        /// Continues the current line. Beside a logo every line that wraps needs room as well, and a line with a word that is too long for this
        /// place goes below the logo.
        /// </summary>
        private void Continue(HtmlNode item, Flow flow)
        {
            if (item.IsBlankText) return;
            if (flow.Floats.Count > 0)
            {
                double line = ContentMeasurer.LineHeight(flow.Style), width = flow.Width - flow.FloatWidth, word = _measurer.MeasureBox(item).Min;
                if (word <= width) flow.FloatRoom -= Math.Max(0, _measurer.EstimateHeight(item, width) - line);
                else
                {
                    // A price is only one line high. It stays beside a word that has to be cut anyway.
                    Paragraph? lines = flow.Text.FinishPreviousLines();
                    if (lines != null || flow.FloatRoom > 1.5 * line || (word <= flow.Width && flow.Text.IsAtLineStart)) AddFloatRow(flow, lines, new List<HtmlNode>());
                }
            }
            flow.Line.Add(item);
        }

        /// <summary>Prints the floats of a flow at the edges, and text and blocks between them.</summary>
        private void AddFloatRow(Flow flow, Paragraph? text, List<HtmlNode> beside)
        {
            bool IsAtStart(HtmlNode item) => (item.Style.Float == FloatKind.Left) != flow.Style.IsRightToLeft;
            // The first one is the outermost. Of those that the author has placed it is the one that is nearest to the edge.
            List<HtmlNode> floats = flow.Floats.OrderBy(item => item.Style.Right).ToList();
            flow.Floats.Clear();
            flow.FloatRoom = flow.FloatWidth = 0;

            double gap = _measurer.CharacterWidth(flow.Style);
            ColumnSize[] sizes = floats.Select(item => ItemSize(item, flow.Width)).ToArray();
            double rest = flow.Width - sizes.Sum(size => size.Preferred(flow.Width) + gap);
            if (beside.Count == 0 && (text == null || rest < 2 * gap))
            {
                // Nothing beside them: as many as fit go side by side. The first one on each side is the outermost.
                foreach (List<HtmlNode> line in SplitIntoLines(floats, 0, flow.Width))
                    AddAligned(line.Where(IsAtStart).Concat(line.Where(item => !IsAtStart(item)).Reverse()),
                        item => IsAtStart(item) ? TextAlignment.Left : TextAlignment.Right, 0, flow);
                if (text != null) AddTo(flow, text);
                return;
            }

            double needed = text != null ? Math.Max(2 * gap, Math.Min(flow.Width / 4, rest)) : 0;
            needed = Math.Max(needed, beside.Select(node => _measurer.MeasureBox(node).Min).DefaultIfEmpty().Max());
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
            if (text != null) LimitBoxes(text.Inlines, middle.Width);
            middle.Fill = content =>
            {
                if (text != null) content.Add(text);
                AddChildren(beside, content);
            };
            AddRow(before.Concat(new[] { middle }).Concat(after).ToList(), flow);
        }

        /// <summary>The boxes in a line that is shorter because of a float: their text wraps.</summary>
        private static void LimitBoxes(InlineCollection inlines, double width)
        {
            foreach (Inline inline in inlines)
            {
                if (!(inline is InlineUIContainer container && container.Child is Border frame && frame.Child is TextBlock text)) continue;
                double most = Math.Max(1, width - frame.Margin.Left - frame.Margin.Right - 0.1);
                if (frame.Width <= most) continue;
                frame.Width = most;
                LimitBoxes(text.Inlines, most - frame.Padding.Left - frame.Padding.Right - frame.BorderThickness.Left - frame.BorderThickness.Right);
            }
        }

        /// <summary>An inline-block or a framed piece of text: a small box inside the line. What does not fit there becomes a block.</summary>
        private void AddInlineBox(HtmlNode node, Flow flow)
        {
            ComputedStyle style = node.Style;
            double margins = style.MarginLeft.Resolve(flow.Width) + style.MarginRight.Resolve(flow.Width);
            double width = (style.Width.IsPercent ? style.Width.Resolve(flow.Width) + margins : _measurer.MeasureBox(node).Max) + 0.1;
            if (flow.IsInlineBox && !flow.CanNest)
            {
                AddChildren(node.Children, flow);
                return;
            }
            if (!flow.IsInlineBox && (ContentMeasurer.HasBlocks(node) || width >= flow.Width - 1 || !flow.CanNest))
            {
                AddBlock(node, flow);
                return;
            }

            Continue(node, flow);
            width = Math.Min(width, flow.Width);
            Border frame = CreateFrame(node, flow.Width);
            frame.Width = Math.Max(1, width - margins);
            double inner = Math.Max(1, frame.Width - frame.Padding.Left - frame.Padding.Right - frame.BorderThickness.Left - frame.BorderThickness.Right);
            ParagraphBuilder content = NewText(style, inner);
            Flow box = Flow.Cell(flow, Flow.InlineBoxStack, new Section().Blocks, style, inner, content);
            box.IsInlineBox = true;
            AddChildren(node.Children, box);
            Paragraph? paragraph = content.Finish();
            if (paragraph != null)
            {
                var text = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = style.TextAlign, FlowDirection = style.Direction };
                text.FontFamily = paragraph.FontFamily;
                text.FontSize = paragraph.FontSize;
                text.FontWeight = paragraph.FontWeight;
                text.FontStyle = paragraph.FontStyle;
                text.Foreground = paragraph.Foreground;
                // Without a line height of its own the text would take over the one around the box, but only after it was measured here.
                bool isSpaced = style.Display == DisplayKind.InlineBlock && paragraph.LineHeight > text.FontSize * text.FontFamily.LineSpacing;
                text.LineHeight = isSpaced ? paragraph.LineHeight : double.NaN;
                text.LineStackingStrategy = paragraph.LineStackingStrategy;
                foreach (Inline inline in paragraph.Inlines.ToList())
                {
                    paragraph.Inlines.Remove(inline);
                    text.Inlines.Add(inline);
                }
                frame.Child = text;
                frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                TextBlock.SetBaselineOffset(frame, text.BaselineOffset + frame.Margin.Top + frame.BorderThickness.Top + frame.Padding.Top);
            }
            else if (style.VerticalAlign == BaselineAlignment.Baseline)
            {
                // A line to sign on can stand alone in its line of text. That line is as high as any other, so there is room to write.
                Thickness margin = frame.Margin;
                frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                margin.Top += Math.Max(0, _resources.GetFont(style.FontFamily).Baseline * style.FontSize - frame.DesiredSize.Height);
                frame.Margin = margin;
            }
            flow.Text.AddObject(frame, style);
            _printed = true;
        }

        /// <summary>The margins, borders, padding and background of something that stands in a line of text.</summary>
        private Border CreateFrame(HtmlNode node, double available)
        {
            ComputedStyle style = node.Style;
            var frame = new Border
            {
                FlowDirection = FlowDirection.LeftToRight, // see StopMirroring
                Margin = new Thickness(style.MarginLeft.Resolve(available), style.MarginTop.Resolve(available),
                    style.MarginRight.Resolve(available), style.MarginBottom.Resolve(available)),
                Padding = _measurer.Padding(node, available),
                BorderThickness = new Thickness(style.BorderLeft.Width, style.BorderTop.Width, style.BorderRight.Width, style.BorderBottom.Width),
                BorderBrush = _resources.GetBrush(style.BorderLeft.Color ?? style.BorderTop.Color ?? style.BorderBottom.Color ?? style.Color),
                MinHeight = style.Height.IsPercent || ContentMeasurer.IsObject(node) ? 0 : style.Height.Resolve(0)
            };
            if (style.Background != null) frame.Background = _resources.GetBrush(style.Background.Value);
            return frame;
        }

        // ---------------------------------------------------------------- pictures, codes and line tags

        private void AddObject(HtmlNode node, Flow flow)
        {
            // In a line of text it brings its margins and borders along, as a block it stands in a box that has them.
            Border? frame = node.Style.IsInline ? CreateFrame(node, flow.Width) : null;
            double available = frame == null ? flow.Width : Math.Max(1, flow.Width - frame.Margin.Left - frame.Margin.Right
                - frame.Padding.Left - frame.Padding.Right - frame.BorderThickness.Left - frame.BorderThickness.Right);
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
                Size size = ContentMeasurer.ImageSize(node, bitmap, available);
                if (size.Width < 0.5 || size.Height < 0.5) return;
                element = new Image { Source = bitmap, Width = size.Width, Height = size.Height, Stretch = Stretch.Fill, Tag = DocumentRasterizer.PhotoTag };
                RenderOptions.SetBitmapScalingMode(element, BitmapScalingMode.HighQuality);
            }
            else
            {
                Size size = ContentMeasurer.CodeSize(node, available);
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
            if (frame != null) frame.Child = element;
            flow.Text.AddObject(frame ?? element, node.Style);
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
                    if (!flow.IsInlineBox) EndParagraph(flow); // a paragraph that ends in there would be lost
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
