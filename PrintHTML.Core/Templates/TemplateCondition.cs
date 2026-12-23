using System.Globalization;
using System.Text.RegularExpressions;

namespace PrintHTML.Core.Templates
{
    /// <summary>A single value, or two values and an operator. A value is a <see cref="TemplatePath"/> or a constant.</summary>
    internal sealed class TemplateCondition(object? left, string? comparison = null, object? right = null)
    {
        /// <summary>The condition of <c>{{else}}</c>.</summary>
        public static readonly TemplateCondition Always = new TemplateCondition(true);

        // A text in quotes, or anything without blanks and operators. A name in square brackets may contain both.
        private const string Value = @"( ""[^""]*"" | '[^']*' | ( \[[^\]]*\] | [^\s""'=!<>\[] )+ )";

        private static readonly Regex Syntax = new Regex(
            $@"^ (?<left> {Value} ) ( \s* (?<operator> [=!<>]= | [<>] ) \s* (?<right> {Value} ) )? \z",
            RegexOptions.IgnorePatternWhitespace | RegexOptions.ExplicitCapture);

        public object? Left { get; } = left;

        /// <summary><c>==</c> <c>!=</c> <c>&gt;</c> <c>&gt;=</c> <c>&lt;</c> <c>&lt;=</c>, or null when there is only one value.</summary>
        public string? Operator { get; } = comparison;

        public object? Right { get; } = right;

        /// <summary>Returns null when the text is not a condition.</summary>
        public static TemplateCondition? Parse(string text)
        {
            Match match = Syntax.Match(text);
            if (!match.Success || !TryParseValue(match.Groups["left"].Value, out object? left)) return null;
            if (!match.Groups["operator"].Success) return new TemplateCondition(left);
            if (!TryParseValue(match.Groups["right"].Value, out object? right)) return null;
            return new TemplateCondition(left, match.Groups["operator"].Value, right);
        }

        private static bool TryParseValue(string text, out object? value)
        {
            value = null;
            switch (text.ToLowerInvariant())
            {
                case "null": return true;
                case "true": value = true; return true;
                case "false": value = false; return true;
            }
            if (text[0] == '"' || text[0] == '\'')
            {
                value = text.Substring(1, text.Length - 2);
                return true;
            }
            if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number))
            {
                value = number;
                return true;
            }
            value = TemplatePath.Parse(text, out string rest);
            return value != null && rest.Length == 0;
        }
    }
}
