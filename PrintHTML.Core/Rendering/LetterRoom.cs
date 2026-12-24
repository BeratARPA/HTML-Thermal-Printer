using System;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace PrintHTML.Core.Rendering
{
    /// <summary>
    /// Keeps letters whole that are higher than their line. WPF cuts off what sticks out of a table cell or of the paper. With a small line
    /// height that would be the dots of "İ" and "Ö" in the first line and the tail of "Ş" in the last one.
    /// </summary>
    internal static class LetterRoom
    {
        /// <summary>Letters are fitted to the dots of the printer, which can make them this much higher.</summary>
        private const double Rounding = 0.5;

        /// <param name="above">The room that is already there above the first block, for example the padding of the cell.</param>
        /// <param name="below">The same below the last block.</param>
        public static void Add(BlockCollection blocks, double above = 0, double below = 0)
        {
            AddAbove(blocks.FirstBlock, above);
            AddBelow(blocks.LastBlock, below);
        }

        private static void AddAbove(Block? block, double room)
        {
            if (block is Section box) AddAbove(box.Blocks.FirstBlock, room + box.BorderThickness.Top + box.Padding.Top);
            else if (block is List list) AddAbove(list.ListItems.FirstListItem?.Blocks.FirstBlock, room);
            else if (block is Paragraph text)
            {
                double missing = Overhang(text).Above - room;
                if (missing > 0) text.Padding = new Thickness(0, missing, 0, text.Padding.Bottom);
            }
        }

        private static void AddBelow(Block? block, double room)
        {
            if (block is Section box) AddBelow(box.Blocks.LastBlock, room + box.BorderThickness.Bottom + box.Padding.Bottom);
            else if (block is List list) AddBelow(list.ListItems.LastListItem?.Blocks.LastBlock, room);
            else if (block is Paragraph text)
            {
                double missing = Overhang(text).Below - room;
                if (missing > 0) text.Padding = new Thickness(0, text.Padding.Top, 0, missing);
            }
        }

        /// <summary>How far letters rise above their line and fall below it.</summary>
        private static (double Above, double Below) Overhang(Paragraph paragraph)
        {
            double above = 0, below = 0;
            foreach (Run run in paragraph.Inlines.OfType<Run>())
            {
                FontFamily font = run.FontFamily;
                bool isExact = paragraph.LineStackingStrategy == LineStackingStrategy.BlockLineHeight;
                double line = isExact ? paragraph.LineHeight : run.FontSize * font.LineSpacing;
                double baseline = line * font.Baseline / font.LineSpacing; // this is where WPF puts the letters
                (double rise, double fall) = FontMetrics.MeasureHeight(run.Text, font, run.FontSize, run.FontWeight, run.FontStyle);
                above = Math.Max(above, rise + Rounding - baseline);
                below = Math.Max(below, fall + Rounding - (line - baseline));
            }
            return (above, below);
        }
    }
}
