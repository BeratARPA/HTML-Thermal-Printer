using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PrintHTML.Core.Markup;

namespace PrintHTML.Core.Rendering
{
    /// <summary>A cell with its place in the table.</summary>
    internal sealed class GridCell
    {
        public GridCell(HtmlNode node, int row, int column, int rowSpan, int columnSpan)
        {
            Node = node;
            Row = row;
            Column = column;
            RowSpan = rowSpan;
            ColumnSpan = columnSpan;
        }

        public HtmlNode Node { get; }
        public int Row { get; }
        public int Column { get; }
        public int RowSpan { get; }
        public int ColumnSpan { get; private set; }
        public int EndRow => Row + RowSpan;
        public int EndColumn => Column + ColumnSpan;

        public void EndAt(int column) => ColumnSpan = Math.Min(ColumnSpan, column - Column);
    }

    /// <summary>Finds out which cell of a table goes where and which border lies between two cells.</summary>
    internal sealed class TableGrid
    {
        private const int MaxColumns = 100;

        private readonly List<GridCell?[]> _slots = new List<GridCell?[]>();
        private readonly ComputedStyle _table;

        /// <param name="table">Style of the table; its borders become the outer edges.</param>
        /// <param name="parts">The children of the table: rows, row groups, cells without a row, columns and captions.</param>
        public TableGrid(ComputedStyle table, IEnumerable<HtmlNode> parts)
        {
            _table = table;
            var header = new List<GridRow>();
            var body = new List<GridRow>();
            var footer = new List<GridRow>();
            foreach (HtmlNode part in parts) Collect(part, null, part.Name == "thead" ? header : part.Name == "tfoot" ? footer : body);

            Rows = header.Concat(body).Concat(footer).Where(row => row.Cells.Count > 0).ToList();
            foreach (GridRow row in Rows) _slots.Add(Array.Empty<GridCell?>());
            int widest = Rows.Select(row => row.Cells.Sum(node => Span(node, "colspan") is int span && span < MaxColumns ? span : 1)).DefaultIfEmpty().Max();
            for (int i = 0; i < Rows.Count; i++) Place(i, widest);
            if (Cells.Count == 0) return;

            // colspan="10" in a table with three columns means all of them.
            ColumnCount = Math.Max(Cells.Max(cell => cell.Column) + 1, Math.Min(Columns.Count, Cells.Max(cell => cell.EndColumn)));
            foreach (GridCell cell in Cells) cell.EndAt(ColumnCount);
            for (int i = 0; i < _slots.Count; i++) _slots[i] = _slots[i].Take(ColumnCount).ToArray();
        }

        public List<HtmlNode> Captions { get; } = new List<HtmlNode>();
        public List<GridRow> Rows { get; }
        public List<GridCell> Cells { get; } = new List<GridCell>();
        public int ColumnCount { get; }

        /// <summary>Extra distance between cells; like in browsers it does not apply to collapsed borders.</summary>
        public double Spacing => _table.CollapseBorders ? 0 : _table.BorderSpacing;

        /// <summary>Less than 1 when the paper is too narrow for the padding at the sides of the cells.</summary>
        public double PaddingScale { get; set; } = 1;

        /// <summary>True when the first column stands at the right.</summary>
        public bool IsMirrored => _table.IsRightToLeft;

        /// <summary>True for "display: grid"; there the author alone decides about the distances.</summary>
        public bool IsCssGrid => _table.GridColumns != null;

        /// <summary>Styles of the col elements.</summary>
        public List<ComputedStyle> Columns { get; } = new List<ComputedStyle>();

        /// <summary>A row and the thead, tbody or tfoot around it.</summary>
        internal sealed class GridRow
        {
            public GridRow(ComputedStyle? style, ComputedStyle? group)
            {
                Style = style;
                Group = group;
            }

            public ComputedStyle? Style { get; }
            public ComputedStyle? Group { get; }
            public List<HtmlNode> Cells { get; } = new List<HtmlNode>();
        }

        private void Collect(HtmlNode part, ComputedStyle? group, List<GridRow> rows)
        {
            switch (part.IsText ? DisplayKind.Inline : part.Style.Display)
            {
                case DisplayKind.None:
                    break;
                case DisplayKind.Caption:
                    Captions.Add(part);
                    break;
                case DisplayKind.Column:
                    if (part.Children.Any(child => !child.IsText)) foreach (HtmlNode child in part.Children) Collect(child, group, rows);
                    else for (int i = 0; i < Span(part, "span") && Columns.Count < MaxColumns; i++) Columns.Add(part.Style);
                    break;
                case DisplayKind.RowGroup:
                    foreach (HtmlNode child in part.Children) Collect(child, part.Style, rows);
                    break;
                case DisplayKind.Row:
                    var row = new GridRow(part.Style, group);
                    foreach (HtmlNode child in part.Children)
                        if (!child.IsBlankText && (child.IsText || child.Style.Display != DisplayKind.None)) row.Cells.Add(child);
                    rows.Add(row);
                    break;
                case DisplayKind.Cell:
                    // Cells without a row share one, like in browsers.
                    if (rows.Count == 0 || rows[rows.Count - 1].Style != null) rows.Add(new GridRow(null, group));
                    rows[rows.Count - 1].Cells.Add(part);
                    break;
                default:
                    if (!part.IsBlankText) Captions.Add(part); // misplaced content is printed above the table, like in browsers
                    break;
            }
        }

        /// <param name="widest">The number of columns in the longest row.</param>
        private void Place(int row, int widest)
        {
            int column = 0, behind = Rows[row].Cells.Count;
            foreach (HtmlNode node in Rows[row].Cells)
            {
                behind--;
                while (CellAt(row, column) != null) column++;
                if (column >= MaxColumns) break;

                int columnSpan = Span(node, "colspan"), rowSpan = Math.Min(Span(node, "rowspan"), Rows.Count - row);
                if (columnSpan == MaxColumns)
                {
                    // "All columns": the cells behind it and in the rows below need a place too.
                    if (behind > 0) columnSpan = Math.Max(1, widest - column - behind);
                    rowSpan = 1;
                }
                columnSpan = Math.Min(columnSpan, MaxColumns - column);
                for (int i = 1; i < columnSpan; i++)
                    if (CellAt(row, column + i) != null) columnSpan = i;

                var cell = new GridCell(node, row, column, rowSpan, columnSpan);
                Cells.Add(cell);
                for (int r = row; r < cell.EndRow; r++)
                {
                    GridCell?[] slots = _slots[r];
                    if (slots.Length < cell.EndColumn) Array.Resize(ref slots, cell.EndColumn);
                    for (int c = column; c < cell.EndColumn; c++) slots[c] = cell;
                    _slots[r] = slots;
                }
                column = cell.EndColumn;
            }
        }

        private static int Span(HtmlNode node, string attribute)
        {
            // Browsers read the digits at the beginning, and many receipts have colspan="100%".
            string digits = new string((node[attribute] ?? "").Trim().TakeWhile(c => c >= '0' && c <= '9').ToArray());
            return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int span) ? Math.Max(1, Math.Min(MaxColumns, span))
                : digits.Length > 0 ? MaxColumns : 1;
        }

        public GridCell? CellAt(int row, int column)
            => row >= 0 && row < _slots.Count && column >= 0 && column < _slots[row].Length ? _slots[row][column] : null;

        /// <summary>The border above a row; <paramref name="boundary"/> = number of rows means the bottom of the table.</summary>
        public BorderSide HorizontalBorder(int boundary, int column)
        {
            GridCell? above = CellAt(boundary - 1, column), below = CellAt(boundary, column);
            if (above == null && below == null) return default;
            if (above == below) return default; // inside a cell that spans both rows

            BorderSide border = Stronger(CellStyle(above)?.BorderBottom, CellStyle(below)?.BorderTop);
            GridRow? rowAbove = boundary > 0 ? Rows[boundary - 1] : null, rowBelow = boundary < Rows.Count ? Rows[boundary] : null;
            border = Stronger(border, Stronger(rowAbove?.Style?.BorderBottom, rowBelow?.Style?.BorderTop));
            if (rowAbove?.Group != rowBelow?.Group) border = Stronger(border, Stronger(rowAbove?.Group?.BorderBottom, rowBelow?.Group?.BorderTop));
            if (boundary == 0) border = Stronger(border, _table.BorderTop);
            if (boundary == Rows.Count) border = Stronger(border, _table.BorderBottom);
            return border;
        }

        /// <summary>The border in front of a column; <paramref name="boundary"/> = number of columns means the last edge of the table.</summary>
        public BorderSide VerticalBorder(int boundary, int row)
        {
            GridCell? before = CellAt(row, boundary - 1), after = CellAt(row, boundary);
            if (before != null && before == after) return default;

            BorderSide border = Stronger(EndBorder(CellStyle(before)), StartBorder(CellStyle(after)));
            if (boundary == 0) border = Stronger(border, Stronger(StartBorder(Rows[row].Style), StartBorder(_table)));
            if (boundary == ColumnCount) border = Stronger(border, Stronger(EndBorder(Rows[row].Style), EndBorder(_table)));
            return border;
        }

        private BorderSide? StartBorder(ComputedStyle? style) => IsMirrored ? style?.BorderRight : style?.BorderLeft;

        private BorderSide? EndBorder(ComputedStyle? style) => IsMirrored ? style?.BorderLeft : style?.BorderRight;

        // A row can hold text or a <div> directly; such cells have the style of the row, whose borders are handled there.
        private static ComputedStyle? CellStyle(GridCell? cell)
            => cell != null && !cell.Node.IsText && cell.Node.Style.Display == DisplayKind.Cell ? cell.Node.Style : null;

        private static BorderSide Stronger(BorderSide? first, BorderSide? second)
        {
            BorderSide a = first ?? default, b = second ?? default;
            return b.Width > a.Width ? b : a;
        }
    }
}
