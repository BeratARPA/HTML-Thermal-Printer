using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PrintHTML.Core.Templates
{
    /// <summary>The way to a value: <c>total</c>, <c>customer.name</c>, <c>items[0].name</c>, <c>../x</c>, <c>@index</c>.</summary>
    internal sealed class TemplatePath
    {
        // A name has letters, digits, _, - and $. Any other name can be written in square brackets: [order no]
        private static readonly Regex Syntax = new Regex(@"^
            (?<up> \.\./ )*
            ( (?<variable> \.(?!\.) | ( this | @(root|index|number|first|last|key) )(?![\w$-]) )
            | (?<name> [\w$-]+ ) | \[ (?<name> [^\]""']+ ) \] )
            ( \. (?<rest> [\w$-]+ ) | \.? \[ (?<rest> [^\]""']+ ) \] )*",
            RegexOptions.IgnorePatternWhitespace | RegexOptions.ExplicitCapture | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private TemplatePath(Match match)
        {
            Up = match.Groups["up"].Captures.Count;
            IsVariable = match.Groups["variable"].Success;
            Head = IsVariable ? match.Groups["variable"].Value.ToLowerInvariant() : match.Groups["name"].Value;
            Rest = match.Groups["rest"].Captures.Cast<Capture>().Select(name => name.Value).ToArray();
        }

        /// <summary>Number of scopes to leave before the search starts.</summary>
        public int Up { get; }

        /// <summary>The path starts with <c>.</c>, <c>this</c>, <c>@root</c>, <c>@index</c>, ... and not with a name.</summary>
        public bool IsVariable { get; }

        public string Head { get; }

        /// <summary>The names behind the head.</summary>
        public IReadOnlyList<string> Rest { get; }

        /// <summary>Reads the path at the start of the text. Returns null when there is none.</summary>
        public static TemplatePath? Parse(string text, out string remainder)
        {
            Match match = Syntax.Match(text);
            remainder = text.Substring(match.Length);
            return match.Success ? new TemplatePath(match) : null;
        }
    }
}
