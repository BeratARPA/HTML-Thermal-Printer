using System;
using System.Collections.Generic;
using System.Linq;
using PrintHTML.Core.Markup;

namespace PrintHTML.Core.Rendering
{
    /// <summary>What a column needs: its longest word, its longest line and the width the author asked for.</summary>
    internal struct ColumnSize
    {
        public ColumnSize(double min, double max)
        {
            Min = min;
            Max = Math.Max(min, max);
            Width = Length.Auto;
            Grow = 0;
        }

        public double Min;
        public double Max;
        public Length Width;

        /// <summary>Share of the free width, for columns in "fr" units.</summary>
        public double Grow;

        /// <summary>The width the column would like to have.</summary>
        public double Preferred(double available) => Width.IsAuto ? Max : Math.Max(Min, Width.Resolve(available));
    }

    /// <summary>Shares the width of the paper between columns.</summary>
    internal static class ColumnLayout
    {
        /// <summary>Table columns: they fill the whole width, longer columns get more of the free space.</summary>
        public static double[] Fill(IReadOnlyList<ColumnSize> columns, double available)
        {
            double shares = columns.Sum(column => column.Grow);
            if (shares > 0)
            {
                double rest = Math.Max(0, available - columns.Sum(column => column.Grow > 0 ? 0 : column.Preferred(available)));
                columns = columns.Select(column =>
                {
                    if (column.Grow > 0) column.Width = Length.Pixels(rest * column.Grow / shares);
                    return column;
                }).ToArray();
            }

            double[] widths = Fit(columns, available);
            double free = available - widths.Sum();
            if (free <= 0) return widths;

            bool anyAuto = columns.Any(column => column.Width.IsAuto);
            double[] weights = columns.Select((column, i) => anyAuto && !column.Width.IsAuto ? 0 : widths[i]).ToArray();
            double total = weights.Sum();
            for (int i = 0; i < widths.Length; i++)
                widths[i] += total > 0 ? free * weights[i] / total : free / widths.Length;
            return widths;
        }

        /// <summary>Equal gaps between the columns, the last one ends at the right edge.</summary>
        public static double[] Justify(IReadOnlyList<ColumnSize> columns, double available)
        {
            double[] widths = Fit(columns, available);
            double free = available - widths.Sum();
            if (widths.Length == 1) widths[0] = available;
            else if (free > 0)
                for (int i = 0; i < widths.Length - 1; i++) widths[i] += free / (widths.Length - 1);
            return widths;
        }

        /// <summary>The preferred widths, reduced when they need more than there is.</summary>
        public static double[] Fit(IReadOnlyList<ColumnSize> columns, double available)
        {
            double[] widths = columns.Select(column => column.Preferred(available)).ToArray();
            double excess = widths.Sum() - available;
            if (excess <= 0) return widths;

            double[] smallest = columns.Select(column => column.Min).ToArray();
            double slack = widths.Sum() - smallest.Sum();
            if (slack >= excess)
            {
                for (int i = 0; i < widths.Length; i++) widths[i] -= excess * (widths[i] - smallest[i]) / slack;
                return widths;
            }

            // Not even the longest words fit. Cut the widest columns down so that prices and quantities stay in one piece.
            double limit = FindLimit(smallest, available);
            return smallest.Select(width => Math.Min(width, limit)).ToArray();
        }

        /// <summary>The limit at which min(width, limit) of all columns adds up to the available width.</summary>
        private static double FindLimit(double[] widths, double available)
        {
            double[] sorted = widths.OrderBy(width => width).ToArray();
            double rest = available;
            for (int i = 0; i < sorted.Length; i++)
            {
                double share = rest / (sorted.Length - i);
                if (sorted[i] > share) return share;
                rest -= sorted[i];
            }
            return available;
        }
    }
}
