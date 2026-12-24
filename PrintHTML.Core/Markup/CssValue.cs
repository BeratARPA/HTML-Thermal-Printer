using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Media;

namespace PrintHTML.Core.Markup
{
    /// <summary>Reads single CSS values. Everything returns false for values it does not understand.</summary>
    internal static class CssValue
    {
        private static readonly Dictionary<string, Color> ColorNames = ReadColorNames();

        private static Dictionary<string, Color> ReadColorNames()
        {
            var names = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Reflection.PropertyInfo property in typeof(Colors).GetProperties())
                if (property.GetValue(null) is Color color)
                {
                    names[property.Name] = color;
                    names[property.Name.Replace("Gray", "Grey")] = color;
                }
            names["rebeccapurple"] = Color.FromRgb(0x66, 0x33, 0x99);
            return names;
        }

        /// <summary>Splits at the separator, but not inside quotes or brackets.</summary>
        public static List<string> Split(string text, char separator)
        {
            var parts = new List<string>();
            int start = 0, depth = 0;
            char quote = '\0';
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quote != '\0')
                {
                    if (c == '\\') i++;
                    else if (c == quote) quote = '\0';
                }
                else if (c == '"' || c == '\'') quote = c;
                else if (c == '(' || c == '[') depth++;
                else if (c == ')' || c == ']') depth--;
                else if (depth <= 0 && (c == separator || (separator == ' ' && char.IsWhiteSpace(c))))
                {
                    if (i > start) parts.Add(text.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }
            if (start < text.Length) parts.Add(text.Substring(start).Trim());
            parts.RemoveAll(part => part.Length == 0);
            return parts;
        }

        /// <summary>Replaces <c>var(--name, fallback)</c>. Returns null when there is no value for it.</summary>
        public static string? ReplaceVariables(string value, IReadOnlyDictionary<string, string>? variables)
        {
            // Variables may refer to each other, so the number of steps and the length need a limit.
            for (int step = 0; step < 20 && value.Length < 1000; step++)
            {
                int start = value.IndexOf("var(", StringComparison.OrdinalIgnoreCase);
                if (start < 0) return value;
                int end = start + 4;
                for (int depth = 1; end < value.Length; end++)
                {
                    if (value[end] == '(') depth++;
                    else if (value[end] == ')' && --depth == 0) break;
                }
                if (end == value.Length) return null;

                string inner = value.Substring(start + 4, end - start - 4);
                int comma = inner.IndexOf(',');
                string name = (comma < 0 ? inner : inner.Substring(0, comma)).Trim();
                if (variables == null || !variables.TryGetValue(name, out string? replacement))
                {
                    if (comma < 0) return null;
                    replacement = inner.Substring(comma + 1).Trim();
                }
                value = value.Substring(0, start) + replacement + value.Substring(end + 1);
            }
            return null;
        }

        public static bool TryNumber(string text, out double value)
            => double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
               && Math.Abs(value) < 1e6;

        /// <summary>Reads a length. A number without a unit counts as pixels.</summary>
        public static bool TryLength(string text, double fontSize, double rootFontSize, double viewport, out Length length)
        {
            length = Length.Zero;
            text = text.Trim().ToLowerInvariant();
            if (text == "auto")
            {
                length = Length.Auto;
                return true;
            }

            int unitStart = text.Length;
            while (unitStart > 0 && (char.IsLetter(text[unitStart - 1]) || text[unitStart - 1] == '%')) unitStart--;
            if (!TryNumber(text.Substring(0, unitStart), out double number)) return false;

            double factor;
            switch (text.Substring(unitStart))
            {
                case "": case "px": factor = 1; break;
                case "pt": factor = 96 / 72.0; break;
                case "pc": factor = 16; break;
                case "in": factor = 96; break;
                case "cm": factor = 96 / 2.54; break;
                case "mm": factor = 96 / 25.4; break;
                case "q": factor = 96 / 101.6; break;
                case "em": factor = fontSize; break;
                case "rem": factor = rootFontSize; break;
                case "ch": factor = fontSize * 0.55; break;
                case "ex": factor = fontSize * 0.5; break;
                case "vw": factor = viewport / 100; break;
                case "%":
                    length = Length.Percent(number);
                    return true;
                default: return false;
            }
            length = Length.Pixels(number * factor);
            return true;
        }

        /// <summary>Reads a color; null stands for transparent.</summary>
        public static bool TryColor(string text, out Color? color)
        {
            color = null;
            text = text.Trim();
            if (text.Length == 0) return false;
            if (text[0] == '#') return TryHexColor(text.Substring(1), out color);
            if (ColorNames.TryGetValue(text, out Color named))
            {
                if (named.A > 0) color = named;
                return true;
            }

            int open = text.IndexOf('(');
            if (open < 0 || text[text.Length - 1] != ')') return false;
            string function = text.Substring(0, open).Trim().ToLowerInvariant();
            string[] parts = text.Substring(open + 1, text.Length - open - 2)
                .Split(new[] { ' ', '\t', '\n', ',', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return false;

            double alpha = 1;
            if (parts.Length > 3 && !TryPart(parts[3], 1, out alpha)) return false;

            double red, green, blue;
            if (function == "rgb" || function == "rgba")
            {
                if (!TryPart(parts[0], 255, out red) || !TryPart(parts[1], 255, out green) || !TryPart(parts[2], 255, out blue)) return false;
            }
            else if (function == "hsl" || function == "hsla")
            {
                string hueText = parts[0].EndsWith("deg", StringComparison.OrdinalIgnoreCase) ? parts[0].Substring(0, parts[0].Length - 3) : parts[0];
                if (!TryNumber(hueText, out double hue) || !TryPart(parts[1], 1, out double saturation) || !TryPart(parts[2], 1, out double lightness)) return false;
                hue = (hue % 360 + 360) % 360;
                double chroma = saturation * Math.Min(lightness, 1 - lightness);
                double Channel(double n)
                {
                    double k = (n + hue / 30) % 12;
                    return 255 * (lightness - chroma * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)));
                }
                red = Channel(0);
                green = Channel(8);
                blue = Channel(4);
            }
            else return false;

            if (alpha > 0) color = Color.FromArgb(ToByte(alpha * 255), ToByte(red), ToByte(green), ToByte(blue));
            return true;
        }

        private static bool TryPart(string text, double full, out double value)
        {
            bool percent = text.EndsWith("%", StringComparison.Ordinal);
            if (!TryNumber(percent ? text.Substring(0, text.Length - 1) : text, out value)) return false;
            if (percent) value = value / 100 * full;
            value = Math.Max(0, Math.Min(full, value));
            return true;
        }

        private static byte ToByte(double value) => (byte)Math.Round(Math.Max(0, Math.Min(255, value)));

        private static bool TryHexColor(string hex, out Color? color)
        {
            color = null;
            if (hex.Length == 3 || hex.Length == 4)
            {
                string doubled = "";
                foreach (char c in hex) doubled += new string(c, 2);
                hex = doubled;
            }
            if (hex.Length == 6) hex += "FF";
            if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgba)) return false;
            if ((byte)rgba > 0) color = Color.FromArgb((byte)rgba, (byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8));
            return true;
        }

        /// <summary>
        /// Reads a list of font names. Only plain names pass: WPF would also accept file and network locations here.
        /// </summary>
        public static bool TryFontFamily(string text, string baseFont, out string family)
        {
            var names = new List<string>();
            foreach (string part in Split(text, ','))
            {
                string name = part.Trim('"', '\'', ' ');
                switch (name.ToLowerInvariant())
                {
                    case "monospace": case "ui-monospace": name = baseFont; break;
                    case "sans-serif": case "system-ui": case "ui-sans-serif": case "-apple-system": case "blinkmacsystemfont": name = "Arial"; break;
                    case "serif": case "ui-serif": name = "Times New Roman"; break;
                    case "cursive": case "fantasy": name = "Comic Sans MS"; break;
                }
                if (name.Length > 0 && name.Length <= 64 && IsPlainName(name)) names.Add(name);
            }
            bool found = names.Count > 0;
            if (!names.Contains(baseFont)) names.Add(baseFont); // for fonts that are not installed here
            family = string.Join(", ", names);
            return found;
        }

        private static bool IsPlainName(string name)
        {
            foreach (char c in name)
                if (!char.IsLetterOrDigit(c) && " -_,".IndexOf(c) < 0) return false;
            return true;
        }
    }
}
