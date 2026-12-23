using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PrintHTML.Core.Rendering
{
    /// <summary>Exact text widths from the font files, the same numbers WPF uses for its layout.</summary>
    internal static class FontMetrics
    {
        public const double MinFontSize = 6;
        public const double MaxFontSize = 20;

        private static readonly ConcurrentDictionary<string, GlyphTypeface?> Cache = new ConcurrentDictionary<string, GlyphTypeface?>();

        /// <summary>The largest font size at which the given number of characters still fits on one line.</summary>
        public static double FitFontSize(string family, double width, int columns)
        {
            double advance = Measure("0", family, 100, FontWeights.Normal, FontStyles.Normal) / 100;
            columns = Math.Max(1, columns);
            // WPF rounds the width of every character to 1/300 px. Without the margin a full line could wrap.
            double size = Math.Floor((width - 0.01 - columns / 600.0) / (columns * advance) * 100) / 100;
            return Math.Max(MinFontSize, Math.Min(MaxFontSize, size));
        }

        /// <summary>Width of a single line of text.</summary>
        public static double Measure(string text, string family, double size, FontWeight weight, FontStyle style)
        {
            GlyphTypeface? font = Find(family, weight, style);
            if (font == null) return MeasureSlowly(text, family, size, weight, style);

            double width = 0;
            foreach (char c in text)
            {
                // Characters from fallback fonts and surrogate pairs need the real text engine.
                if (!font.CharacterToGlyphMap.TryGetValue(c, out ushort glyph)) return MeasureSlowly(text, family, size, weight, style);
                width += font.AdvanceWidths[glyph];
            }
            return width * size;
        }

        private static double MeasureSlowly(string text, string family, double size, FontWeight weight, FontStyle style)
        {
            var typeface = new Typeface(new FontFamily(family), style, weight, FontStretches.Normal);
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, Brushes.Black, 1)
                .WidthIncludingTrailingWhitespace;
        }

        private static GlyphTypeface? Find(string family, FontWeight weight, FontStyle style)
        {
            if (Cache.Count > 200) Cache.Clear(); // family names come from the content, so do not let them pile up
            return Cache.GetOrAdd(family + "|" + weight + "|" + style, _ =>
            {
                foreach (string name in family.Split(','))
                {
                    var typeface = new Typeface(new FontFamily(name.Trim()), style, weight, FontStretches.Normal);
                    if (typeface.TryGetGlyphTypeface(out GlyphTypeface found)) return found;
                }
                return null;
            });
        }
    }
}
