using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PrintHTML
{
    /// <summary>Writes JSON; <see cref="PrintHTML.Core.Templates.JsonParser"/> reads it.</summary>
    internal static class Json
    {
        /// <summary>Writes a text, number, truth value or list of texts.</summary>
        public static string Write(object? value)
        {
            switch (value)
            {
                case null: return "null";
                case bool truth: return truth ? "true" : "false";
                case IEnumerable<string> list: return "[" + string.Join(", ", list.Select(Quote)) + "]";
                case string text: return Quote(text);
                case IFormattable number: return number.ToString(null, CultureInfo.InvariantCulture);
                default: throw new ArgumentException("JSON cannot hold " + value.GetType().Name);
            }
        }

        /// <summary>The text in quotes, or null.</summary>
        public static string Quote(string? text)
        {
            if (text == null) return "null";
            var result = new StringBuilder(text.Length + 2).Append('"');
            foreach (char c in text)
            {
                switch (c)
                {
                    case '"': result.Append("\\\""); break;
                    case '\\': result.Append("\\\\"); break;
                    case '\n': result.Append("\\n"); break;
                    case '\r': result.Append("\\r"); break;
                    case '\t': result.Append("\\t"); break;
                    default:
                        // Half a surrogate pair would not survive the way through UTF-8.
                        if (c < ' ' || char.IsSurrogate(c) || c == '\u2028' || c == '\u2029') result.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else result.Append(c);
                        break;
                }
            }
            return result.Append('"').ToString();
        }
    }
}
