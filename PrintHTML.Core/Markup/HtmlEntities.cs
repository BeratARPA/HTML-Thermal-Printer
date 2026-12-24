using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;

namespace PrintHTML.Core.Markup
{
    /// <summary>Decodes <c>&amp;entities;</c>. Anything that is not an entity stays as it is, so "A&amp;B Market" is safe.</summary>
    internal static class HtmlEntities
    {
        // Letters and signs that WebUtility (HTML 4) does not know.
        private static readonly Dictionary<string, string> Extra = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Gbreve"] = "Ğ", ["gbreve"] = "ğ", ["Idot"] = "İ", ["imath"] = "ı", ["inodot"] = "ı",
            ["Scedil"] = "Ş", ["scedil"] = "ş", ["apos"] = "'", ["check"] = "✓", ["cross"] = "✗",
            ["star"] = "☆", ["starf"] = "★", ["phone"] = "☎", ["hyphen"] = "‐", ["lsqb"] = "[", ["rsqb"] = "]",
            ["num"] = "#", ["percnt"] = "%", ["dollar"] = "$", ["commat"] = "@", ["ast"] = "*", ["plus"] = "+",
            ["colon"] = ":", ["semi"] = ";", ["excl"] = "!", ["quest"] = "?", ["sol"] = "/", ["bsol"] = "\\",
            ["lpar"] = "(", ["rpar"] = ")", ["comma"] = ",", ["period"] = ".", ["equals"] = "=", ["lowbar"] = "_",
            ["vert"] = "|", ["verbar"] = "|", ["Tab"] = "\t", ["NewLine"] = "\n"
        };

        // Browsers accept these without the semicolon.
        private static readonly string[] Legacy = { "nbsp", "amp", "lt", "gt", "quot", "copy", "reg" };

        // What &#128; to &#159; mean in practice (Windows-1252).
        private const string Windows1252 = "€\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008DŽ\u008F\u0090‘’“”•–—˜™š›œ\u009DžŸ";

        public static string Decode(string text)
        {
            int amp = text.IndexOf('&');
            if (amp < 0) return text;

            var result = new StringBuilder(text.Length);
            int pos = 0;
            while (amp >= 0)
            {
                result.Append(text, pos, amp - pos);
                int length = text.Length > amp + 1 && text[amp + 1] == '#'
                    ? DecodeNumber(text, amp, result)
                    : DecodeName(text, amp, result);
                if (length == 0)
                {
                    result.Append('&');
                    length = 1;
                }
                pos = amp + length;
                amp = text.IndexOf('&', pos);
            }
            return result.Append(text, pos, text.Length - pos).ToString();
        }

        private static int DecodeNumber(string text, int amp, StringBuilder result)
        {
            int pos = amp + 2;
            bool hex = pos < text.Length && (text[pos] == 'x' || text[pos] == 'X');
            if (hex) pos++;

            int start = pos;
            while (pos < text.Length && (hex ? Uri.IsHexDigit(text[pos]) : text[pos] >= '0' && text[pos] <= '9')) pos++;
            if (pos == start) return 0;

            NumberStyles style = hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None;
            if (!int.TryParse(text.Substring(start, pos - start), style, CultureInfo.InvariantCulture, out int code)) code = 0;

            if (code >= 0x80 && code <= 0x9F) result.Append(Windows1252[code - 0x80]);
            else if (code <= 0 || code > 0x10FFFF || (code >= 0xD800 && code <= 0xDFFF)) result.Append('\uFFFD');
            else if (code >= 0x20 || code == '\t' || code == '\n') result.Append(char.ConvertFromUtf32(code));

            return (pos < text.Length && text[pos] == ';' ? pos + 1 : pos) - amp;
        }

        private static int DecodeName(string text, int amp, StringBuilder result)
        {
            int pos = amp + 1;
            while (pos < text.Length && pos - amp <= 32 && IsLetterOrDigit(text[pos])) pos++;
            string name = text.Substring(amp + 1, pos - amp - 1);
            if (name.Length == 0) return 0;

            if (pos < text.Length && text[pos] == ';')
            {
                if (!Extra.TryGetValue(name, out string? value))
                {
                    string entity = "&" + name + ";";
                    value = WebUtility.HtmlDecode(entity);
                    if (value == entity) return 0;
                }
                result.Append(value);
                return pos + 1 - amp;
            }

            // "&copy=1" in a web address is not a copyright sign.
            if (Array.IndexOf(Legacy, name) < 0 || (pos < text.Length && text[pos] == '=')) return 0;
            result.Append(WebUtility.HtmlDecode("&" + name + ";"));
            return pos - amp;
        }

        private static bool IsLetterOrDigit(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
    }
}
