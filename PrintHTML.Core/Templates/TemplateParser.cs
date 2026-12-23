using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PrintHTML.Core.Templates
{
    /// <summary>Turns a template into a tree.</summary>
    internal sealed class TemplateParser
    {
        // The renderer calls itself for every level, and a stack overflow cannot be caught.
        private const int MaxDepth = 100;

        // "N999999999" would create a text with a billion digits. .NET reads up to the end or a \0.
        private static readonly Regex HugePrecision = new Regex(@"^[A-Za-z][0-9]{3,}(\0|\z)");

        private static readonly char[] LineEnds = { '\r', '\n' };

        private readonly string _template;
        private readonly List<TemplateNode> _root = new List<TemplateNode>();
        private readonly Stack<BlockNode> _open = new Stack<BlockNode>();

        // The current line: its white space is dropped when it holds nothing else but block tags and comments.
        private readonly List<TextNode> _blanks = new List<TextNode>();
        private bool _hasBlockTag;
        private bool _hasContent;

        private TemplateParser(string template) { _template = template; }

        /// <exception cref="TemplateException">The template is not valid.</exception>
        public static List<TemplateNode> Parse(string template) => new TemplateParser(template).Parse();

        /// <summary>Where new nodes belong.</summary>
        private List<TemplateNode> Nodes => _open.Count == 0 ? _root : _open.Peek().Branches.Last().Nodes;

        private List<TemplateNode> Parse()
        {
            int position = 0;
            int tag;
            while ((tag = _template.IndexOf("{{", position, StringComparison.Ordinal)) >= 0)
            {
                // \{{ prints {{ and \\{{ is a backslash followed by a tag.
                bool backslash = tag > position && _template[tag - 1] == '\\';
                bool literal = backslash && !(tag - 1 > position && _template[tag - 2] == '\\');
                AddText(position, backslash ? tag - 1 : tag);
                if (literal) AddText(tag, tag + 2);
                position = literal ? tag + 2 : ReadTag(tag);
            }
            AddText(position, _template.Length);
            EndLine();
            if (_open.Count > 0) throw Error(_open.Peek().Position, "This block is never closed");
            return _root;
        }

        /// <summary>Adds text line by line, because a block tag depends on what else is on its line.</summary>
        private void AddText(int start, int end)
        {
            while (start < end)
            {
                int lineEnd = _template.IndexOfAny(LineEnds, start, end - start);
                int next = lineEnd < 0 ? end : lineEnd + 1;
                if (lineEnd >= 0 && _template[lineEnd] == '\r' && next < end && _template[next] == '\n') next++;

                var node = new TextNode(start, _template.Substring(start, next - start));
                Nodes.Add(node);
                if (string.IsNullOrWhiteSpace(node.Text)) _blanks.Add(node);
                else _hasContent = true;
                if (lineEnd >= 0) EndLine();
                start = next;
            }
        }

        private void EndLine()
        {
            if (_hasBlockTag && !_hasContent)
            {
                foreach (TextNode blank in _blanks) blank.Text = "";
            }
            _blanks.Clear();
            _hasBlockTag = _hasContent = false;
        }

        /// <summary>Reads the tag at the index and returns the index behind it.</summary>
        private int ReadTag(int start)
        {
            if (IsAt(start, "{{!--"))
            {
                int commentEnd = _template.IndexOf("--}}", start + 3, StringComparison.Ordinal);
                if (commentEnd < 0) throw Error(start, "This comment is not closed with --}}");
                _hasBlockTag = true;
                return commentEnd + 4;
            }

            bool raw = IsAt(start, "{{{");
            string close = raw ? "}}}" : "}}";
            int contentStart = start + close.Length;
            int end = _template.IndexOf("}}", contentStart, StringComparison.Ordinal);
            if (end < 0 || !IsAt(end, close) || _template.IndexOf("{{", contentStart, end - contentStart, StringComparison.Ordinal) >= 0)
                throw Error(start, "This tag is not closed with " + close);

            string content = _template.Substring(contentStart, end - contentStart).Trim();
            if (raw || !ReadBlockTag(start, content)) AddValue(start, content, raw);
            return end + close.Length;
        }

        private bool IsAt(int index, string text) => string.CompareOrdinal(_template, index, text, 0, text.Length) == 0;

        /// <summary>Returns false when the tag is neither a block tag nor a comment.</summary>
        private bool ReadBlockTag(int position, string content)
        {
            string rest = content.Length == 0 ? "" : content.Substring(1).Trim();
            switch (content.FirstOrDefault())
            {
                case '!': break;
                case '#': OpenBlock(position, rest); break;
                case '^': OpenBlock(position, rest, BranchKind.Unless, rest); break;
                case '/': CloseBlock(position, rest); break;
                default:
                    if (FirstWord(content, out rest) != "else") return false;
                    AddElse(position, rest);
                    break;
            }
            _hasBlockTag = true;
            return true;
        }

        private void OpenBlock(int position, string content)
        {
            string word = FirstWord(content, out string rest);
            switch (word)
            {
                case "each": OpenBlock(position, word, BranchKind.Each, rest); break;
                case "if": OpenBlock(position, word, BranchKind.If, rest); break;
                case "unless": OpenBlock(position, word, BranchKind.Unless, rest); break;
                default: OpenBlock(position, content, BranchKind.Section, content); break;
            }
        }

        private void OpenBlock(int position, string name, BranchKind kind, string condition)
        {
            if (_open.Count == MaxDepth) throw Error(position, $"More than {MaxDepth} blocks are nested");
            var block = new BlockNode(position, name);
            block.Branches.Add(new TemplateBranch(position, kind, ReadCondition(position, condition)));
            Nodes.Add(block);
            _open.Push(block);
        }

        private void AddElse(int position, string rest)
        {
            if (_open.Count == 0) throw Error(position, "{{else}} is only possible inside a block");
            List<TemplateBranch> branches = _open.Peek().Branches;
            if (branches.Last().Condition == TemplateCondition.Always) throw Error(position, "Only the end of the block can follow {{else}}");

            TemplateCondition condition = TemplateCondition.Always;
            if (rest.Length > 0)
            {
                if (FirstWord(rest, out rest) != "if") throw Error(position, "Expected {{else}} or {{else if ...}}");
                condition = ReadCondition(position, rest);
            }
            branches.Add(new TemplateBranch(position, BranchKind.If, condition));
        }

        private void CloseBlock(int position, string name)
        {
            if (_open.Count == 0) throw Error(position, "There is no open block to close");
            string expected = _open.Pop().Name;
            if (!name.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw Error(position, "Expected {{/" + Shorten(expected) + "}} but found {{/" + Shorten(name) + "}}");
        }

        private void AddValue(int position, string content, bool raw)
        {
            TemplatePath? path = TemplatePath.Parse(content, out string rest);
            rest = rest.TrimStart();
            if (path == null || (rest.Length > 0 && rest[0] != ':'))
                throw Invalid(position, content, "A name with blanks or symbols has to be written in square brackets: [order no]");

            string format = rest.Length == 0 ? "" : rest.Substring(1).Trim();
            if (HugePrecision.IsMatch(format)) throw Error(position, "A format can have at most 99 digits");
            Nodes.Add(new ValueNode(position, path, format.Length == 0 ? null : format, raw));
            _hasContent = true;
        }

        private TemplateCondition ReadCondition(int position, string text)
            => TemplateCondition.Parse(text) ?? throw Invalid(position, text, "Use a name, or compare two values with ==, !=, >, >=, < or <=");

        /// <summary>Returns the first word in lower case.</summary>
        private static string FirstWord(string text, out string rest)
        {
            string[] parts = text.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            rest = parts.Length < 2 ? "" : parts[1];
            return parts.Length == 0 ? "" : parts[0].ToLowerInvariant();
        }

        private static string Shorten(string text) => text.Length <= 60 ? text : text.Substring(0, 60) + "...";

        private TemplateException Invalid(int position, string text, string rule)
            => Error(position, $"'{Shorten(text)}' is not valid here. {rule}");

        private TemplateException Error(int position, string message) => TemplateException.At(_template, position, message);
    }
}
