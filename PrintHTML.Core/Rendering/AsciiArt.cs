using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace PrintHTML.Core.Rendering
{
    /// <summary>Large letters made of characters, drawn with the FIGlet font "Standard".</summary>
    internal static class AsciiArt
    {
        /// <summary>A blank that belongs to the character and must not be covered, such as the one that makes up a space.</summary>
        private const char HardBlank = '\u00A0';

        /// <summary>Characters that merge when they meet; those further back win over those further in front.</summary>
        private static readonly string[] Hierarchy = { "_", "|", "/\\", "[]", "{}", "()", "<>" };

        private static readonly Lazy<Dictionary<char, string[]>> Font = new Lazy<Dictionary<char, string[]>>(LoadFont);

        /// <summary>Returns the lines of the drawing, without trailing blanks and without blank lines.</summary>
        public static string[] Render(string text)
        {
            Dictionary<char, string[]> font = Font.Value;
            StringBuilder[] lines = font[' '].Select(_ => new StringBuilder()).ToArray();
            foreach (char c in text)
            {
                if (font.TryGetValue(c, out string[]? glyph)) Append(lines, glyph);
            }
            return lines.Select(line => line.Replace(HardBlank, ' ').ToString().TrimEnd()).Where(line => line.Length > 0).ToArray();
        }

        /// <summary>Adds a character, moved as far to the left as it can go without covering anything.</summary>
        private static void Append(StringBuilder[] lines, string[] glyph)
        {
            int overlap = lines[0].Length == 0 ? 0 : glyph[0].Length;
            for (int row = 0; row < lines.Length; row++) overlap = Math.Min(overlap, FreeColumns(lines[row], glyph[row], overlap));

            for (int row = 0; row < lines.Length; row++)
            {
                StringBuilder line = lines[row];
                int start = line.Length - overlap;
                for (int i = Math.Max(0, -start); i < overlap; i++) line[start + i] = Merge(line[start + i], glyph[row][i]);
                line.Append(glyph[row], overlap, glyph[row].Length - overlap);
            }
        }

        /// <summary>
        /// Columns that the next part of a row can move to the left. The whole line counts, not only its last character:
        /// the digit after a low comma could otherwise run into the one before it.
        /// </summary>
        private static int FreeColumns(StringBuilder line, string next, int limit)
        {
            int right = 0, left = 0;
            while (right < limit && right < line.Length && line[line.Length - 1 - right] == ' ') right++;
            while (left < next.Length && next[left] == ' ') left++;

            bool merge = right < line.Length && left < next.Length && Merge(line[line.Length - 1 - right], next[left]) != '\0';
            return right + left + (merge ? 1 : 0);
        }

        /// <summary>
        /// The character that replaces two overlapping ones, or 0 when they must not overlap.
        /// These are the "smushing" rules 1 to 4 of the FIGfont standard, the ones this font asks for.
        /// </summary>
        private static char Merge(char left, char right)
        {
            if (left == ' ') return right;
            if (right == ' ') return left;
            if (left == HardBlank || right == HardBlank) return '\0';
            if (left == right) return left;

            int leftRank = Rank(left), rightRank = Rank(right);
            if (leftRank < 0 || rightRank < 0) return '\0';
            if (leftRank != rightRank) return leftRank > rightRank ? left : right;
            return "[]{}()".IndexOf(left) >= 0 ? '|' : '\0';
        }

        private static int Rank(char c) => Array.FindIndex(Hierarchy, group => group.IndexOf(c) >= 0);

        private static Dictionary<char, string[]> LoadFont()
        {
            using Stream stream = typeof(AsciiArt).Assembly.GetManifestResourceStream("standard.flf")!;
            using var reader = new StreamReader(stream);

            // "flf2a$ 6 5 16 15 15 ...": hard blank, height, base line, longest row, layout, number of comment lines
            string[] header = reader.ReadLine()!.Split(' ');
            char hardBlank = header[0][5];
            int height = int.Parse(header[1], CultureInfo.InvariantCulture);
            for (int i = int.Parse(header[5], CultureInfo.InvariantCulture); i > 0; i--) reader.ReadLine();

            // Every row ends with an end mark, the last row of a character with two.
            string[] ReadGlyph() => Enumerable.Range(0, height)
                .Select(_ => reader.ReadLine()!.TrimEnd('@').Replace(hardBlank, HardBlank)).ToArray();

            // The first characters have a fixed order, all others follow a line such as "0x011F  LATIN SMALL LETTER G WITH BREVE".
            var font = new Dictionary<char, string[]>();
            for (char c = ' '; c <= '~'; c++) font[c] = ReadGlyph();
            foreach (char c in "ÄÖÜäöüß") font[c] = ReadGlyph();
            while (reader.ReadLine() is string line)
            {
                string code = line.Split(' ')[0];
                font[(char)Convert.ToInt32(code, code.StartsWith("0x", StringComparison.Ordinal) ? 16 : 10)] = ReadGlyph();
            }
            return font;
        }
    }
}
