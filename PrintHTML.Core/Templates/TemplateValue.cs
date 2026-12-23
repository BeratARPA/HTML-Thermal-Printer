using System;
using System.Collections;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace PrintHTML.Core.Templates
{
    /// <summary>How single values are compared and printed.</summary>
    internal static class TemplateValue
    {
        private static readonly char[] SpecialCharacters = { '&', '<', '>', '"', '\'', '|', '\r', '\n' };

        // A date alone, or the start of one with a time. The rest is left to the parser of .NET.
        private static readonly Regex IsoDate = new Regex(@"^\d{4}-\d\d-\d\d([T ]\d\d:\d\d|\z)");

        // "N2", "C" and "#,##0.00" are formats for numbers, "HH:mm" and "t" for dates, "D", "F" and "G" for both.
        private static readonly Regex NumberFormat = new Regex(@"^[CDEFGNPcdefgnp][0-9]*\z|[0#]");
        private static readonly Regex DateFormat = new Regex(@"^[DGoOrRTuUY]\z|[dfFghHKmMstyz]");

        public static bool IsNumber(object value)
        {
            TypeCode type = Type.GetTypeCode(value.GetType());
            return type >= TypeCode.SByte && type <= TypeCode.Decimal;
        }

        /// <summary>
        /// Compares as numbers if both are numbers, as dates if both are dates, and as text otherwise. Numbers and ISO dates in strings count, too.
        /// Returns a number below, equal to or above 0, or null when the values are different but have no order.
        /// </summary>
        public static int? Compare(object? left, object? right)
        {
            if (left == null || right == null) return left == right ? 0 : (int?)null;
            left = Normalize(left);
            right = Normalize(right);
            if (IsNumber(left) && IsNumber(right)) return CompareNumbers(left, right);
            if (left is string leftText && right is string rightText) return string.CompareOrdinal(leftText, rightText);
            if (left.GetType() == right.GetType() && left is IComparable comparable) return comparable.CompareTo(right);
            // An enum and its name, for example. A list has no text, but that does not make it equal to "".
            string leftName = Format(left, null, CultureInfo.InvariantCulture);
            return leftName.Length > 0 && leftName == Format(right, null, CultureInfo.InvariantCulture) ? 0 : (int?)null;
        }

        private static int CompareNumbers(object left, object right)
        {
            CultureInfo culture = CultureInfo.InvariantCulture;
            double x = Convert.ToDouble(left, culture), y = Convert.ToDouble(right, culture);
            // As decimals 0.1 + 0.2 and 0.3 are equal, but their range is limited.
            return Math.Abs(x) < 1e28 && Math.Abs(y) < 1e28
                ? Convert.ToDecimal(left, culture).CompareTo(Convert.ToDecimal(right, culture))
                : x.CompareTo(y);
        }

        /// <summary>Reads strings and brings dates to local time.</summary>
        private static object Normalize(object value)
        {
            switch (value)
            {
                case string text: return ReadText(text);
                case DateTimeOffset date: return date.LocalDateTime;
                case DateTime date when date.Kind == DateTimeKind.Utc: return date.ToLocalTime();
                default: return value;
            }
        }

        /// <summary>
        /// Reads an ISO date (as local time when it names its time zone) or a number with a decimal point.
        /// Returns the string itself when it is something else.
        /// </summary>
        private static object ReadText(string text)
        {
            // Longer strings are neither, and reading them again and again in a loop would take long.
            if (text.Length > 40) return text;
            if (IsoDate.IsMatch(text) && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date)) return date;
            // No thousands separators, because "12,50" would become 1250.
            if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number)) return number;
            return text;
        }

        /// <summary>
        /// Reads the date or number that the format is made for. Anything else stays as it is:
        /// "2026" is no date for dd.MM.yyyy, and the order number "1.250" no integer for D6.
        /// </summary>
        private static object ReadText(string text, string format)
        {
            switch (ReadText(text))
            {
                case DateTime date when DateFormat.IsMatch(format): return date;
                case decimal number when NumberFormat.IsMatch(format) && (number % 1 == 0 || !IsIntegerFormat(format)): return number;
                default: return text;
            }
        }

        private static bool IsIntegerFormat(string format) => format[0] == 'D' || format[0] == 'd';

        /// <summary>Lists and dictionaries have no text of their own and print nothing.</summary>
        /// <exception cref="FormatException">The format does not fit the value. Strings ignore such a format.</exception>
        public static string Format(object? value, string? format, CultureInfo culture)
        {
            if (format != null && value is string readable) value = ReadText(readable, format);
            switch (value)
            {
                case null: return "";
                case string text: return text;
                case bool flag: return flag ? "true" : "false";
                case DateTime _:
                case DateTimeOffset _: format ??= "g"; break;
                // Numbers in JSON are decimals, but the format D exists only for integers.
                case decimal number when format != null && IsIntegerFormat(format) && number % 1 == 0: value = new BigInteger(number); break;
            }
            if (value is IFormattable formattable) return formattable.ToString(format, culture);
            return value is IEnumerable ? "" : value.ToString() ?? "";
        }

        /// <summary>Makes a value safe inside HTML, the columns of &lt;J&gt; lines and other line tags.</summary>
        public static string Escape(string text)
        {
            if (text.IndexOfAny(SpecialCharacters) < 0) return text;
            var result = new StringBuilder(text.Length + 20);
            for (int i = 0; i < text.Length; i++)
            {
                switch (text[i])
                {
                    case '&': result.Append("&amp;"); break;
                    case '<': result.Append("&lt;"); break;
                    case '>': result.Append("&gt;"); break;
                    case '"': result.Append("&quot;"); break;
                    case '\'': result.Append("&#39;"); break;
                    case '|': result.Append("&#124;"); break;
                    case '\r' when i + 1 < text.Length && text[i + 1] == '\n': break;
                    case '\r':
                    case '\n': result.Append("<br data-soft/>"); break; // see HtmlParser.NewLine
                    default: result.Append(text[i]); break;
                }
            }
            return result.ToString();
        }
    }
}
