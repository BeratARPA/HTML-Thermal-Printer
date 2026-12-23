using System;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using PrintHTML.Core.Markup;

namespace PrintHTML.Core.Rendering
{
    /// <summary>
    /// Fills a WPF table with exact column widths and borders that are shared between cells.
    /// The order matters for the speed: rows and cells are added to their parent before they are filled, but the table gets them last.
    /// Any other way makes WPF several times slower with long tables.
    /// </summary>
    internal sealed class TableBuilder
    {
        private readonly DocumentBuilder _builder;
        private readonly ContentMeasurer _measurer;
        private readonly RenderResources _resources;

        public TableBuilder(DocumentBuilder builder, ContentMeasurer measurer, RenderResources resources)
        {
            _builder = builder;
            _measurer = measurer;
            _resources = resources;
        }

        /// <param name="justify">Equal gaps between the columns (&lt;J&gt;) instead of columns that share the free space.</param>
        public void Fill(Table table, TableGrid grid, ComputedStyle style, Flow flow, bool justify)
        {
            ColumnSize[] columns = _measurer.GetColumns(grid, flow.Width);
            double[] widths = justify ? ColumnLayout.Justify(columns, flow.Width) : ColumnLayout.Fill(columns, flow.Width);
            table.FontSize = style.FontSize;
            foreach (double column in widths) table.Columns.Add(new TableColumn { Width = new GridLength(column) });

            // Dashed, dotted and double lines get a row of their own.
            var ruled = new bool[grid.Rows.Count + 1];
            for (int row = 0; row < ruled.Length; row++)
                ruled[row] = Enumerable.Range(0, grid.ColumnCount).Any(column => grid.HorizontalBorder(row, column).IsPattern);

            var group = new TableRowGroup();
            ILookup<int, GridCell> cells = grid.Cells.ToLookup(cell => cell.Row);
            for (int i = 0; i < grid.Rows.Count; i++)
            {
                if (ruled[i]) AddRuleRow(group, grid, i, widths, style);
                var row = new TableRow();
                group.Rows.Add(row);
                Color? background = grid.Rows[i].Style?.Background ?? grid.Rows[i].Group?.Background;
                if (background != null) row.Background = _resources.GetBrush(background.Value);
                foreach (GridCell cell in cells[i])
                {
                    double padding = justify && cell.EndColumn < grid.ColumnCount ? widths[cell.Column] - columns[cell.Column].Max : 0;
                    AddCell(row, grid, cell, widths, ruled, Math.Max(0, padding), flow);
                }
            }
            if (ruled[grid.Rows.Count]) AddRuleRow(group, grid, grid.Rows.Count, widths, style);
            table.RowGroups.Add(group);
        }

        private void AddCell(TableRow row, TableGrid grid, GridCell cell, double[] widths, bool[] ruled, double extraPadding, Flow flow)
        {
            ComputedStyle style = cell.Node.Style;
            BorderSide left = Strongest(cell.Row, cell.EndRow, i => grid.VerticalBorder(cell.Column, i));
            BorderSide right = cell.EndColumn == grid.ColumnCount ? Strongest(cell.Row, cell.EndRow, i => grid.VerticalBorder(cell.EndColumn, i)) : default;
            if (grid.IsMirrored) (left, right) = (right, left);
            BorderSide top = ruled[cell.Row] ? default : Strongest(cell.Column, cell.EndColumn, column => grid.HorizontalBorder(cell.Row, column));
            BorderSide bottom = cell.EndRow == grid.Rows.Count && !ruled[cell.EndRow]
                ? Strongest(cell.Column, cell.EndColumn, column => grid.HorizontalBorder(cell.EndRow, column))
                : default;

            Thickness padding = _measurer.CellPadding(grid, cell);
            if (grid.IsMirrored) padding.Left += extraPadding;
            else padding.Right += extraPadding;
            int rules = Enumerable.Range(cell.Row + 1, cell.RowSpan - 1).Count(boundary => ruled[boundary]);
            var result = new TableCell
            {
                ColumnSpan = cell.ColumnSpan,
                RowSpan = cell.RowSpan + rules,
                Padding = padding,
                BorderThickness = new Thickness(left.Width, top.Width, right.Width, bottom.Width),
                BorderBrush = _builder.BorderBrush(left, top, right, bottom, style.Color)
            };
            if (grid.IsMirrored) DocumentBuilder.StopMirroring(result);
            if (!cell.Node.IsText && style.Display == DisplayKind.Cell && style.Background != null) result.Background = _resources.GetBrush(style.Background.Value);

            double width = widths.Skip(cell.Column).Take(cell.ColumnSpan).Sum() - padding.Left - padding.Right - left.Width - right.Width;
            row.Cells.Add(result);
            _builder.FillCell(cell.Node, result.Blocks, Math.Max(1, width), flow, Flow.TableStack, grid.IsMirrored);
            LetterRoom.Add(result.Blocks, padding.Top + top.Width, padding.Bottom + bottom.Width);
        }

        /// <summary>A row that holds only the lines between two rows. Neighbours with the same line share it, so that the dashes stay regular.</summary>
        private void AddRuleRow(TableRowGroup group, TableGrid grid, int boundary, double[] widths, ComputedStyle style)
        {
            var row = new TableRow { FontSize = 1 };
            group.Rows.Add(row);
            for (int column = 0; column < grid.ColumnCount;)
            {
                GridCell? above = grid.CellAt(boundary - 1, column);
                if (above != null && above == grid.CellAt(boundary, column))
                {
                    column = above.EndColumn; // this cell goes through
                    continue;
                }

                BorderSide side = grid.HorizontalBorder(boundary, column);
                int end = column + 1;
                while (end < grid.ColumnCount && IsSame(side, grid.HorizontalBorder(boundary, end)) && !Continues(grid, boundary, end)) end++;

                var cell = new TableCell { ColumnSpan = end - column, Padding = new Thickness(0) };
                row.Cells.Add(cell);
                cell.Blocks.Add(_builder.CreateRule(side, style.Color, widths.Skip(column).Take(end - column).Sum()));
                column = end;
            }
        }

        private static bool Continues(TableGrid grid, int boundary, int column)
            => grid.CellAt(boundary, column) is GridCell cell && cell == grid.CellAt(boundary - 1, column);

        private static bool IsSame(BorderSide a, BorderSide b) => a.Kind == b.Kind && a.Width == b.Width && a.Color == b.Color;

        private static BorderSide Strongest(int start, int end, Func<int, BorderSide> border)
        {
            BorderSide result = default;
            for (int i = start; i < end; i++)
            {
                BorderSide side = border(i);
                if (side.Width > result.Width) result = side;
            }
            return result;
        }
    }
}
