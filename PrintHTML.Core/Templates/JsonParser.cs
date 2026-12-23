using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PrintHTML.Core.Templates
{
    /// <summary>A small JSON reader, so that no package is needed for template data.</summary>
    public static class JsonParser
    {
        // Every level uses stack space, and a stack overflow cannot be caught.
        private const int MaxDepth = 100;

        /// <summary>
        /// Parses JSON. Objects become <c>Dictionary&lt;string, object?&gt;</c>, arrays <c>List&lt;object?&gt;</c>,
        /// numbers <c>decimal</c> (or <c>double</c> when out of range), and the rest <c>string</c>, <c>bool</c> or null.
        /// </summary>
        /// <exception cref="TemplateException">The text is not valid JSON.</exception>
        public static object? Parse(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            // Files often start with a byte order mark.
            return new Reader(json.StartsWith("\uFEFF", StringComparison.Ordinal) ? json.Substring(1) : json).Read();
        }

        private sealed class Reader
        {
            private readonly string _json;
            private int _position;
            private int _depth;

            public Reader(string json) { _json = json; }

            public object? Read()
            {
                object? value = ReadValue();
                Peek();
                if (_position < _json.Length) throw Unexpected("the end of the text");
                return value;
            }

            private object? ReadValue()
            {
                char c = Peek();
                switch (c)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': return ReadWord("true", true);
                    case 'f': return ReadWord("false", false);
                    case 'n': return ReadWord("null", null);
                    default: return c == '-' || IsDigit(c) ? ReadNumber() : throw Unexpected("a value");
                }
            }

            private Dictionary<string, object?> ReadObject()
            {
                var result = new Dictionary<string, object?>();
                Enter();
                if (Peek() != '}')
                {
                    do
                    {
                        if (Peek() != '"') throw Unexpected("a name in double quotes");
                        string name = ReadString();
                        if (Peek() != ':') throw Unexpected("':'");
                        _position++;
                        result[name] = ReadValue();
                    } while (NextItem('}'));
                }
                Leave();
                return result;
            }

            private List<object?> ReadArray()
            {
                var result = new List<object?>();
                Enter();
                if (Peek() != ']')
                {
                    do result.Add(ReadValue());
                    while (NextItem(']'));
                }
                Leave();
                return result;
            }

            private void Enter()
            {
                if (++_depth > MaxDepth) throw Error(_position, $"more than {MaxDepth} levels are nested");
                _position++;
            }

            private void Leave()
            {
                _depth--;
                _position++;
            }

            /// <summary>Skips the comma in front of the next item, or stops at the closing bracket.</summary>
            private bool NextItem(char close)
            {
                char c = Peek();
                if (c == close) return false;
                if (c != ',') throw Unexpected($"',' or '{close}'");
                _position++;
                return true;
            }

            private string ReadString()
            {
                int start = _position++;
                int copied = _position;
                StringBuilder? result = null; // only needed when there are escapes
                while (_position < _json.Length)
                {
                    char c = _json[_position];
                    if (c == '"')
                    {
                        string rest = _json.Substring(copied, _position++ - copied);
                        return result == null ? rest : result.Append(rest).ToString();
                    }
                    if (c < ' ') throw Error(_position, "a line break or control character inside a string has to be written as an escape like \\n");
                    if (c == '\\' && _position + 1 < _json.Length)
                    {
                        result ??= new StringBuilder();
                        result.Append(_json, copied, _position - copied).Append(ReadEscape());
                        copied = _position;
                    }
                    else
                    {
                        _position++;
                    }
                }
                throw Error(start, "this string is never closed");
            }

            private char ReadEscape()
            {
                int start = _position;
                char c = _json[start + 1];
                _position += 2;
                switch (c)
                {
                    case '"': case '\\': case '/': return c;
                    case 'b': return '\b';
                    case 'f': return '\f';
                    case 'n': return '\n';
                    case 'r': return '\r';
                    case 't': return '\t';
                    case 'u':
                        string hex = _json.Substring(_position, Math.Min(4, _json.Length - _position));
                        if (hex.Length < 4 || !hex.All(Uri.IsHexDigit)) break;
                        _position += 4;
                        return (char)Convert.ToInt32(hex, 16);
                }
                throw Error(start, "this escape is not known; a backslash itself is written as \\\\");
            }

            private object? ReadWord(string word, object? value)
            {
                if (string.CompareOrdinal(_json, _position, word, 0, word.Length) != 0) throw Unexpected("a value");
                _position += word.Length;
                return value;
            }

            private object ReadNumber()
            {
                int start = _position;
                Skip('-');
                if (!Skip('0')) SkipDigits();
                if (Skip('.')) SkipDigits();
                if (Skip('e') || Skip('E'))
                {
                    if (!Skip('+')) Skip('-');
                    SkipDigits();
                }

                string text = _json.Substring(start, _position - start);
                if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number)) return number;
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double huge) && !double.IsInfinity(huge)) return huge;
                throw Error(start, "this number is too large");
            }

            private bool Skip(char c)
            {
                if (_position == _json.Length || _json[_position] != c) return false;
                _position++;
                return true;
            }

            private void SkipDigits()
            {
                int start = _position;
                while (_position < _json.Length && IsDigit(_json[_position])) _position++;
                if (_position == start) throw Unexpected("a digit");
            }

            private static bool IsDigit(char c) => c >= '0' && c <= '9'; // char.IsDigit also accepts Arabic digits, for example

            /// <summary>Skips white space and returns the next character without consuming it; '\0' at the end.</summary>
            private char Peek()
            {
                while (_position < _json.Length)
                {
                    char c = _json[_position];
                    if (c != ' ' && c != '\n' && c != '\r' && c != '\t') return c;
                    _position++;
                }
                return '\0';
            }

            private TemplateException Unexpected(string expected)
            {
                string found = "the end of the text";
                if (_position < _json.Length)
                {
                    char c = _json[_position];
                    // Blanks and curly quotes would be hard to recognize.
                    found = c > ' ' && c <= '~' ? $"'{c}'" : $"the character U+{(int)c:X4}";
                }
                return Error(_position, $"expected {expected} but found {found}");
            }

            private TemplateException Error(int position, string message)
                => TemplateException.At(_json, position, "The JSON data is not valid: " + message);
        }
    }
}
