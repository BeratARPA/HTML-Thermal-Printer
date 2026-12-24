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
                // Characters from fallback fonts, surrogate pairs and letters that join their neighbours need the real text engine.
                if (IsJoined(c) || !font.CharacterToGlyphMap.TryGetValue(c, out ushort glyph)) return MeasureSlowly(text, family, size, weight, style);
                width += font.AdvanceWidths[glyph];
            }
            return width * size;
        }

        /// <summary>How far the letters of a text rise above the line they stand on and fall below it.</summary>
        public static (double Above, double Below) MeasureHeight(string text, FontFamily family, double size, FontWeight weight, FontStyle style)
        {
            GlyphTypeface? font = Find(family.Source, weight, style);
            double above = 0, below = 0;
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c)) continue;
                double rise = family.Baseline, fall = family.LineSpacing - family.Baseline; // for letters from fallback fonts
                if (font != null && !IsJoined(c) && font.CharacterToGlyphMap.TryGetValue(c, out ushort glyph))
                {
                    fall = font.DistancesFromHorizontalBaselineToBlackBoxBottom[glyph];
                    rise = font.AdvanceHeights[glyph] - font.TopSideBearings[glyph] - font.BottomSideBearings[glyph] - fall;
                }
                above = Math.Max(above, rise);
                below = Math.Max(below, fall);
            }
            return (above * size, below * size);
        }

        /// <summary>Accents that sit on the letter before them, Hebrew, Arabic, the scripts of India and South-East Asia, and Khmer.</summary>
        private static bool IsJoined(char c)
            => c >= '\u0300' && (c <= '\u036F' || (c >= '\u0590' && c <= '\u109F') || (c >= '\u1780' && c <= '\u17FF')
                || (c >= '\uFB1D' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFE'));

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
