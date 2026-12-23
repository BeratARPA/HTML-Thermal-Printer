using System;
using System.Collections.Generic;
using System.Globalization;

namespace PrintHTML.Core.Markup
{
    /// <summary>One of the receipt tags such as <c>&lt;C11&gt;</c>, <c>&lt;QR w:120&gt;</c> or <c>&lt;BARCODE:EAN13 h:50&gt;</c>.</summary>
    internal sealed class LineTag
    {
        private const int MaxLength = 4096;

        private static readonly HashSet<string> Names = new HashSet<string>(StringComparer.Ordinal)
        {
            "l", "c", "r", "t", "eb", "db", "f", "j", "bx", "ascii", "qr", "barcode", "picture",
            "cashdrawer", "cut", "beep", "feed", "raw"
        };

        private readonly string _options;

        private LineTag(string name, int extraHeight, int extraWidth, string options, int start, int end)
        {
            Name = name;
            Start = start;
            ExtraHeight = extraHeight;
            ExtraWidth = extraWidth;
            _options = options;
            End = end;
        }

        /// <summary>Name in lower case.</summary>
        public string Name { get; }

        /// <summary>First digit after the name: 1 means double height.</summary>
        public int ExtraHeight { get; }

        /// <summary>Second digit after the name: 1 means double width.</summary>
        public int ExtraWidth { get; }

        /// <summary>Position of the opening bracket.</summary>
        public int Start { get; }

        /// <summary>Position after the closing bracket.</summary>
        public int End { get; }

        /// <summary>Everything behind the colon of <c>&lt;NAME:value&gt;</c>, or an empty string.</summary>
        public string Value => _options.StartsWith(":", StringComparison.Ordinal) ? _options.Substring(1).Trim() : "";

        /// <summary>The value up to the first blank, such as EAN13 in <c>&lt;BARCODE:EAN13 w:200&gt;</c>.</summary>
        public string? FirstValue
        {
            get
            {
                string value = Value;
                int blank = value.IndexOf(' ');
                if (blank >= 0) value = value.Substring(0, blank);
                return value.Length == 0 || value.IndexOf(':') >= 0 || value.IndexOf('=') >= 0 ? null : value;
            }
        }

        /// <summary>Value of an option written as <c>key:value</c> or <c>key=value</c>, or null.</summary>
        public string? Option(string key)
        {
            foreach (string part in _options.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string option = part.TrimStart(':');
                if (option.Length > key.Length + 1
                    && option.StartsWith(key, StringComparison.OrdinalIgnoreCase)
                    && (option[key.Length] == ':' || option[key.Length] == '='))
                    return option.Substring(key.Length + 1).Trim('"', '\'');
            }
            return null;
        }

        /// <summary>The value as a number between the limits; the default when there is none.</summary>
        public int Number(int defaultValue, int min, int max)
            => int.TryParse(FirstValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)
                ? Math.Max(min, Math.Min(max, number))
                : defaultValue;

        /// <summary>Reads the tag that starts at <paramref name="start"/>, or returns null when there is no receipt tag.</summary>
        public static LineTag? Read(string text, int start, int lineEnd)
        {
            if (start >= lineEnd || text[start] != '<') return null;

            int pos = start + 1;
            while (pos < lineEnd && pos - start <= 11 && IsLetter(text[pos])) pos++;
            string name = text.Substring(start + 1, pos - start - 1).ToLowerInvariant();
            if (!Names.Contains(name)) return null;

            int height = 0, width = 0;
            if (pos + 2 < lineEnd && IsDigit(text[pos]) && IsDigit(text[pos + 1]))
            {
                height = Math.Min(7, text[pos] - '0');
                width = Math.Min(7, text[pos + 1] - '0');
                pos += 2;
            }

            // The name has to end here: <table> is not <t>, <code> is not <c>.
            if (pos >= lineEnd || !(text[pos] == '>' || text[pos] == ':' || text[pos] == '/' || text[pos] == ' ' || text[pos] == '\t')) return null;

            int close = text.IndexOf('>', pos, Math.Min(MaxLength, lineEnd - pos));
            if (close < 0) return null;
            return new LineTag(name, height, width, text.Substring(pos, close - pos).TrimEnd('/', ' '), start, close + 1);
        }

        private static bool IsLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        private static bool IsDigit(char c) => c >= '0' && c <= '9';
    }
}
