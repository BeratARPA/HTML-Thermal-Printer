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
            Min = Least = min;
            Max = Math.Max(min, max);
            Width = Length.Auto;
            Margins = 0;
            Grow = 0;
        }

        public double Min;
        public double Max;

        /// <summary>
        /// What stays when not even the longest words fit: all of an amount, because part of it reads like another amount, and a few letters
        /// of any other word.
        /// </summary>
        public double Least;

        public Length Width;

        /// <summary>The margins at both sides. <see cref="Min"/> and <see cref="Max"/> contain them, <see cref="Width"/> does not.</summary>
        public double Margins;

        /// <summary>Share of the free width, for columns in "fr" units.</summary>
        public double Grow;

        /// <summary>The width the column would like to have.</summary>
        public double Preferred(double available) => Width.IsAuto ? Max : Math.Max(Min, Width.Resolve(available) + Margins);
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

        /// <summary>
        /// The preferred widths. When they need more than there is, first the empty room goes that columns with a width of their own have.
        /// Then the widest columns give way, so that prices and quantities stay in one piece. When not even the longest words fit,
        /// these are cut in the same way, amounts last.
        /// </summary>
        public static double[] Fit(IReadOnlyList<ColumnSize> columns, double available)
        {
            double[] wanted = columns.Select(column => column.Preferred(available)).ToArray();
            if (wanted.Sum() <= available) return wanted;

            double[] most = columns.Select((column, i) => Math.Min(wanted[i], column.Max)).ToArray();
            if (most.Sum() < available)
            {
                double share = (available - most.Sum()) / (wanted.Sum() - most.Sum());
                return most.Select((width, i) => width + (wanted[i] - width) * share).ToArray();
            }

            double[] least = columns.Select(column => column.Min).ToArray();
            if (least.Sum() > available)
            {
                most = least;
                least = columns.Select(column => column.Least).ToArray();
                if (least.Sum() > available) least = new double[most.Length];
            }

            // Look for the limit at which all columns together are as wide as they may be.
            double[] Limit(double width) => most.Select((max, i) => Math.Max(least[i], Math.Min(max, width))).ToArray();
            double low = 0, high = most.Max();
            for (int i = 0; i < 50; i++)
            {
                double middle = (low + high) / 2;
                if (Limit(middle).Sum() > available) high = middle;
                else low = middle;
            }
            return Limit(low);
        }

        /// <summary>Gives the free room to the columns that grow. None of them gets narrower than its longest word, however small its share is.</summary>
        /// <param name="widths">The result of <see cref="Fit"/>, which is changed.</param>
        /// <param name="shares">How strongly each column grows, 0 = not at all.</param>
        public static void Grow(double[] widths, IReadOnlyList<ColumnSize> columns, double[] shares, double available)
        {
            if (available - widths.Sum() < 0.01) return; // Fit had to make the columns narrower, what is left is a rounding error

            // "flex: 1" starts at zero, not at the width of the content.
            double Start(int i) => columns[i].Width.IsAuto ? columns[i].Max : columns[i].Width.Resolve(available) + columns[i].Margins;

            List<int> growing = Enumerable.Range(0, widths.Length).Where(i => shares[i] > 0).ToList();
            while (growing.Count > 0)
            {
                double free = available - widths.Where((_, i) => !growing.Contains(i)).Sum() - growing.Sum(Start);
                double unit = free / Math.Max(1, growing.Sum(i => shares[i]));
                int narrow = growing.FindIndex(i => Start(i) + unit * shares[i] < columns[i].Min);
                if (narrow < 0)
                {
                    foreach (int i in growing) widths[i] = Start(i) + unit * shares[i];
                    return;
                }
                widths[growing[narrow]] = columns[growing[narrow]].Min;
                growing.RemoveAt(narrow);
            }
        }
    }
}
