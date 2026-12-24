using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PrintHTML.Core.Markup
{
    internal readonly struct CssDeclaration
    {
        public CssDeclaration(string property, string value, bool important = false)
        {
            Property = property;
            Value = value;
            Important = important;
        }

        public string Property { get; }
        public string Value { get; }
        public bool Important { get; }

        /// <summary>Reads <c>name: value; name: value</c>. Parts that make no sense are skipped.</summary>
        public static List<CssDeclaration> ParseList(string text)
        {
            var result = new List<CssDeclaration>();
            foreach (string part in CssValue.Split(text, ';'))
            {
                int colon = part.IndexOf(':');
                if (colon <= 0) continue;
                string value = part.Substring(colon + 1).Trim();
                bool important = false;
                int mark = value.LastIndexOf('!');
                if (mark >= 0 && value.Substring(mark + 1).Trim().Equals("important", StringComparison.OrdinalIgnoreCase))
                {
                    important = true;
                    value = value.Substring(0, mark).TrimEnd();
                }
                if (value.Length > 0) result.Add(new CssDeclaration(part.Substring(0, colon).Trim().ToLowerInvariant(), value, important));
            }
            return result;
        }
    }

    internal sealed class CssRule
    {
        public CssRule(Selector selector, List<CssDeclaration> declarations, int order)
        {
            Selector = selector;
            Declarations = declarations;
            Order = order;
        }

        public Selector Selector { get; }
        public List<CssDeclaration> Declarations { get; }
        public int Order { get; }
    }

    /// <summary>The rules of a style sheet that apply to print.</summary>
    internal sealed class Stylesheet
    {
        private const int MaxRules = 5000;
        private static readonly Regex Comments = new Regex(@"/\*.*?(\*/|\z)|<!--|-->", RegexOptions.Singleline | RegexOptions.CultureInvariant);

        private readonly Dictionary<string, List<CssRule>> _byTag = new Dictionary<string, List<CssRule>>(StringComparer.Ordinal);
        private readonly List<CssRule> _others = new List<CssRule>();
        private readonly double _viewport;
        private int _count;

        private Stylesheet(double viewport) { _viewport = viewport; }

        /// <param name="viewport">Paper width in pixels, for width conditions in media queries.</param>
        public static Stylesheet Parse(string css, double viewport)
        {
            var sheet = new Stylesheet(viewport);
            sheet.ReadRules(Comments.Replace(css, " "), 0);
            return sheet;
        }

        /// <summary>All matching rules, the strongest last.</summary>
        public IEnumerable<CssRule> Match(HtmlNode node)
        {
            IEnumerable<CssRule> candidates = _others;
            if (_byTag.TryGetValue(node.Name, out List<CssRule>? own)) candidates = own.Concat(_others);
            return candidates.Where(rule => rule.Selector.Matches(node))
                .OrderBy(rule => rule.Selector.Specificity).ThenBy(rule => rule.Order);
        }

        private void ReadRules(string css, int depth)
        {
            int pos = 0;
            while (_count < MaxRules)
            {
                int open = IndexOf(css, pos, '{', ';');
                if (open < 0) return;
                string head = css.Substring(pos, open - pos).Trim();
                pos = open + 1;
                if (css[open] == ';') continue; // @import, @charset or garbage

                int close = BlockEnd(css, pos);
                string body = css.Substring(pos, close - pos);
                pos = Math.Min(close + 1, css.Length);

                if (head.StartsWith("@", StringComparison.Ordinal))
                {
                    if (depth < 5 && head.StartsWith("@media", StringComparison.OrdinalIgnoreCase) && AppliesToPrint(head.Substring(6))) ReadRules(body, depth + 1);
                    continue;
                }

                List<CssDeclaration> declarations = CssDeclaration.ParseList(body);
                if (declarations.Count == 0) continue;
                foreach (string text in CssValue.Split(head, ','))
                {
                    Selector? selector = Selector.Parse(text);
                    if (selector == null || ++_count > MaxRules) continue;
                    var rule = new CssRule(selector, declarations, _count);
                    if (selector.Tag == null) _others.Add(rule);
                    else if (_byTag.TryGetValue(selector.Tag, out List<CssRule>? list)) list.Add(rule);
                    else _byTag[selector.Tag] = new List<CssRule> { rule };
                }
            }
        }

        private static int IndexOf(string css, int pos, char first, char second)
        {
            char quote = '\0';
            for (; pos < css.Length; pos++)
            {
                char c = css[pos];
                if (quote != '\0') { if (c == quote || c == '\n') quote = '\0'; }
                else if (c == '"' || c == '\'') quote = c;
                else if (c == first || c == second) return pos;
            }
            return -1;
        }

        private static int BlockEnd(string css, int pos)
        {
            int depth = 1;
            while (true)
            {
                pos = IndexOf(css, pos, '{', '}');
                if (pos < 0) return css.Length;
                depth += css[pos] == '{' ? 1 : -1;
                if (depth == 0) return pos;
                pos++;
            }
        }

        private bool AppliesToPrint(string query)
            => CssValue.Split(query, ',').Any(part => part.Split(new[] { " and " }, StringSplitOptions.None).All(IsTrue));

        private bool IsTrue(string condition)
        {
            condition = condition.Trim().ToLowerInvariant();
            if (condition.StartsWith("only ", StringComparison.Ordinal)) condition = condition.Substring(5).Trim();
            if (condition == "print" || condition == "all") return true;

            Match match = Regex.Match(condition, @"^\((min|max)-width\s*:\s*([^)]+)\)$");
            return match.Success
                && CssValue.TryLength(match.Groups[2].Value, 16, 16, _viewport, out Length width)
                && (match.Groups[1].Value == "min" ? _viewport >= width.Resolve(0) : _viewport <= width.Resolve(0));
        }
    }

    /// <summary>One CSS selector such as <c>table.items &gt; tr:first-child td</c>.</summary>
    internal sealed class Selector
    {
        private const int MaxParts = 12;

        // Backtracking over deeply nested elements could take very long for a hostile style sheet.
        private const int MaxSteps = 2000;

        private readonly List<Compound> _parts = new List<Compound>();
        private readonly List<char> _combinators = new List<char>(); // [i] stands between part i and part i + 1

        /// <summary>Element name of the last part, or null when any element can match.</summary>
        public string? Tag => _parts[_parts.Count - 1].Tag;

        public int Specificity { get; private set; }

        /// <summary>Returns null for selectors that are not supported; their rules never apply.</summary>
        public static Selector? Parse(string text)
        {
            var selector = new Selector();
            Compound? current = null;
            char combinator = '\0';
            int pos = 0;
            while (pos < text.Length)
            {
                char c = text[pos];
                if (char.IsWhiteSpace(c))
                {
                    if (combinator == '\0') combinator = ' ';
                    pos++;
                    continue;
                }
                if (c == '>' || c == '+')
                {
                    combinator = c;
                    pos++;
                    continue;
                }
                if (current == null || combinator != '\0')
                {
                    if (current != null) selector._combinators.Add(combinator);
                    else if (combinator == '>' || combinator == '+') return null;
                    current = new Compound();
                    selector._parts.Add(current);
                    combinator = '\0';
                }
                if (!current.Read(text, ref pos)) return null;
            }
            if (current == null || selector._parts.Count > MaxParts || combinator == '>' || combinator == '+') return null;
            selector.Specificity = selector._parts.Sum(part => part.Specificity);
            return selector;
        }

        public bool Matches(HtmlNode node)
        {
            int steps = MaxSteps;
            return Matches(node, _parts.Count - 1, ref steps);
        }

        private bool Matches(HtmlNode node, int index, ref int steps)
        {
            if (--steps < 0 || !_parts[index].Matches(node)) return false;
            if (index == 0) return true;

            switch (_combinators[index - 1])
            {
                case '>':
                    return node.Parent != null && Matches(node.Parent, index - 1, ref steps);
                case '+':
                    return node.PreviousElement != null && Matches(node.PreviousElement, index - 1, ref steps);
                default:
                    for (HtmlNode? ancestor = node.Parent; ancestor != null; ancestor = ancestor.Parent)
                        if (Matches(ancestor, index - 1, ref steps)) return true;
                    return false;
            }
        }

        /// <summary>The conditions for a single element, such as <c>td.price:last-child</c>.</summary>
        private sealed class Compound
        {
            private readonly List<Func<HtmlNode, bool>> _conditions = new List<Func<HtmlNode, bool>>();

            public string? Tag { get; private set; }
            public int Specificity { get; private set; }

            public bool Matches(HtmlNode node)
            {
                if (Tag != null && Tag != node.Name) return false;
                foreach (Func<HtmlNode, bool> condition in _conditions)
                    if (!condition(node)) return false;
                return true;
            }

            public bool Read(string text, ref int pos)
            {
                char c = text[pos];
                if (c == '*')
                {
                    pos++;
                    return true;
                }
                if (c == '[') return ReadAttribute(text, ref pos);
                if (c == ':') return ReadPseudoClass(text, ref pos);
                if (c == '.' || c == '#') pos++;

                string name = ReadName(text, ref pos);
                if (name.Length == 0) return false;
                if (c == '.') Add(node => node.HasClass(name), 100);
                else if (c == '#') Add(node => string.Equals(node["id"], name, StringComparison.OrdinalIgnoreCase), 10000);
                else
                {
                    if (Tag != null) return false;
                    Tag = name.ToLowerInvariant();
                    Specificity++;
                }
                return true;
            }

            private void Add(Func<HtmlNode, bool> condition, int specificity)
            {
                _conditions.Add(condition);
                Specificity += specificity;
            }

            private bool ReadAttribute(string text, ref int pos)
            {
                int end = text.IndexOf(']', pos);
                if (end < 0) return false;
                string body = text.Substring(pos + 1, end - pos - 1);
                pos = end + 1;

                int equals = body.IndexOf('=');
                string name = (equals < 0 ? body : body.Substring(0, equals)).Trim();
                if (name.Length == 0 || !name.All(IsNameCharacter)) return false; // ~= ^= $= *= are not supported
                if (equals < 0) Add(node => node[name] != null, 100);
                else
                {
                    string value = body.Substring(equals + 1).Trim().Trim('"', '\'');
                    Add(node => string.Equals(node[name], value, StringComparison.OrdinalIgnoreCase), 100);
                }
                return true;
            }

            private bool ReadPseudoClass(string text, ref int pos)
            {
                pos++;
                string name = ReadName(text, ref pos).ToLowerInvariant();
                string argument = "";
                if (pos < text.Length && text[pos] == '(')
                {
                    int depth = 0, start = pos + 1;
                    do
                    {
                        if (text[pos] == '(') depth++;
                        else if (text[pos] == ')') depth--;
                        pos++;
                    }
                    while (depth > 0 && pos < text.Length);
                    if (depth > 0) return false;
                    argument = text.Substring(start, pos - start - 1).Trim();
                }

                switch (name)
                {
                    case "root": Add(node => node.Name == "html", 100); return true;
                    case "first-child": Add(node => node.ElementIndex == 1, 100); return true;
                    case "last-child": Add(node => node.ElementIndex == node.SiblingCount, 100); return true;
                    case "only-child": Add(node => node.SiblingCount == 1, 100); return true;
                    case "nth-child":
                        if (!TryReadNth(argument.ToLowerInvariant(), out int step, out int offset)) return false;
                        Add(node => step == 0 ? node.ElementIndex == offset : (node.ElementIndex - offset) % step == 0 && (node.ElementIndex - offset) / step >= 0, 100);
                        return true;
                    case "not":
                        var inner = new Compound();
                        int innerPos = 0;
                        if (argument.Length == 0) return false;
                        while (innerPos < argument.Length)
                            if (argument.StartsWith(":not", StringComparison.OrdinalIgnoreCase) || !inner.Read(argument, ref innerPos)) return false;
                        Add(node => !inner.Matches(node), inner.Specificity);
                        return true;
                    default: return false; // :hover, ::before and others never apply on paper
                }
            }

            private static bool TryReadNth(string text, out int step, out int offset)
            {
                step = 0;
                offset = 0;
                if (text == "odd") { step = 2; offset = 1; return true; }
                if (text == "even") { step = 2; return true; }

                Match match = Regex.Match(text, @"^([+-]?\d{0,6})n(?:\s*([+-])\s*(\d{1,6}))?$");
                if (!match.Success) return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out offset);
                string factor = match.Groups[1].Value;
                step = factor == "" || factor == "+" ? 1 : factor == "-" ? -1 : int.Parse(factor, CultureInfo.InvariantCulture);
                if (match.Groups[3].Success) offset = int.Parse(match.Groups[2].Value + match.Groups[3].Value, CultureInfo.InvariantCulture);
                return true;
            }

            private static string ReadName(string text, ref int pos)
            {
                int start = pos;
                while (pos < text.Length && IsNameCharacter(text[pos])) pos++;
                return text.Substring(start, pos - start);
            }

            private static bool IsNameCharacter(char c) => char.IsLetterOrDigit(c) || c == '-' || c == '_' || c > 127;
        }
    }
}
