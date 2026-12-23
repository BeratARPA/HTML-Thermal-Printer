using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using PrintHTML.Core.Services;

namespace PrintHTML.Core.Markup
{
    /// <summary>The parsed receipt: the element tree and the text of its style sheets.</summary>
    internal sealed class HtmlDocument
    {
        public HtmlDocument(HtmlNode root, string styleSheet)
        {
            Root = root;
            StyleSheet = styleSheet;
        }

        public HtmlNode Root { get; }
        public string StyleSheet { get; }
    }

    /// <summary>
    /// Reads HTML mixed with the line tags. No mistake in it is an error: what makes no sense as markup is printed as text or skipped,
    /// just like in a browser. The line tags become elements whose names start with "ph-".
    /// </summary>
    internal sealed class HtmlParser
    {
        // Layout and printing recurse through the tree, so its depth must not depend on the input.
        private const int MaxDepth = 100;
        private const int MaxReopened = 8;
        private const int MaxColumns = 40;
        private const int MaxBrokenTags = 100;
        private const int MaxSteps = 250000; // tags, texts and lines; the longest receipt needs less, and more would only use up the memory
        private const char ByteOrderMark = '\uFEFF';

        private static readonly HashSet<string> VoidElements = Set("area base br col embed hr img input link meta param source track wbr");
        private static readonly HashSet<string> RawTextElements = Set("script style title textarea xmp noembed noframes");
        private static readonly HashSet<string> Formatting = Set("a b big code em font i nobr s small strike strong tt u");
        private static readonly HashSet<string> CloseParagraph = Set(
            "address article aside blockquote center details dir div dl fieldset figcaption figure footer form h1 h2 h3 h4 h5 h6 " +
            "header hr main menu nav ol p pre section table ul ph-line ph-row ph-box ph-fill ph-ascii ph-table");

        // Together with the ones above and the parts of a table: elements that are more than a piece of a line.
        private static readonly HashSet<string> OtherBlocks = Set("body dd dt head html li noscript ph-part script select style template textarea title");

        private static readonly HashSet<string> HeadElements = Set("base link meta noscript script style template title");
        private static readonly HashSet<string> Cells = Set("td th caption");
        private static readonly HashSet<string> TableParts = Set("table caption colgroup thead tbody tfoot tr td th");
        private static readonly Regex LineBreak = new Regex(@"</?br\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// The author starts a new line with &lt;br&gt;. The line breaks of a value (<see cref="Templates.TemplateValue.Escape"/>) are marked and
        /// stay in their part of the line: "&lt;L&gt;Ship to:&lt;R&gt;{{address}}" puts the whole address at the right.
        /// </summary>
        private static readonly Regex NewLine = new Regex(@"</?br\b(?![^>]*\bdata-soft\b)[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex Comment = new Regex("<!--(-?>|.*?-->)", RegexOptions.Singleline | RegexOptions.CultureInvariant);

        private readonly string _text;
        private readonly int _lastCommentEnd;
        private int _lastBracket;
        private int _brokenTags;
        private readonly List<HtmlNode> _open;
        private readonly List<string> _lateEnds = new List<string>(); // end tags in a receipt line for elements that were opened before it
        private readonly Shared _shared;
        private readonly int _depth; // of the root
        private int _pos;
        private int _lineEnd = -1;
        private int _preDepth;
        private bool _bold;

        /// <summary>What the parser of the whole receipt and those of its lines have in common.</summary>
        private sealed class Shared
        {
            public readonly StringBuilder StyleSheet = new StringBuilder();
            public int Steps;
        }

        private HtmlParser(string text, HtmlNode root, int depth, Shared shared, bool bold)
        {
            _depth = depth;
            _text = text;
            _lastBracket = text.LastIndexOf('>');
            _lastCommentEnd = text.LastIndexOf("-->", StringComparison.Ordinal);
            _open = new List<HtmlNode> { root };
            _shared = shared;
            _bold = bold;
        }

        /// <exception cref="PrintException">The markup is far longer than any receipt.</exception>
        public static HtmlDocument Parse(string markup)
        {
            var root = new HtmlNode("ph-root");
            var shared = new Shared();
            new HtmlParser(Clean(markup), root, 0, shared, false).ParseDocument();
            AddMissingBody(root);
            return new HtmlDocument(root, shared.StyleSheet.ToString());
        }

        /// <summary>Like a browser, always provides html and body elements, because style sheets rely on them.</summary>
        private static void AddMissingBody(HtmlNode root)
        {
            HtmlNode? html = root.Children.Find(node => node.Name == "html");
            if (html == null) html = Wrap(root, "html", _ => true);
            if (!html.Children.Exists(node => node.Name == "body")) Wrap(html, "body", node => node.Name != "head");
        }

        /// <summary>Moves children of a node into a new element behind the others.</summary>
        private static HtmlNode Wrap(HtmlNode parent, string name, Predicate<HtmlNode> filter)
        {
            var wrapper = new HtmlNode(name);
            foreach (HtmlNode child in parent.Children.FindAll(filter)) wrapper.Append(child);
            parent.Children.RemoveAll(filter);
            return parent.Append(wrapper);
        }

        private static HashSet<string> Set(string names) => new HashSet<string>(names.Split(' '), StringComparer.Ordinal);

        /// <summary>Uses one kind of line break and drops control characters, which have no place on paper.</summary>
        private static string Clean(string text)
        {
            var result = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n') continue;
                    c = '\n';
                }
                if ((c >= ' ' && c != ByteOrderMark) || c == '\n' || c == '\t') result.Append(c);
            }
            return result.ToString();
        }

        private HtmlNode Current => _open[_open.Count - 1];

        private void ParseDocument()
        {
            bool plainText = FindTag(_text, 0) < 0;
            while (_pos < _text.Length)
            {
                if (++_shared.Steps > MaxSteps) throw new PrintException("The receipt is too long.");
                bool lineStart = _pos == 0 || _text[_pos - 1] == '\n';
                if (lineStart && _preDepth == 0 && ReadLine(plainText)) continue;
                if (_text[_pos] == '<') ReadMarkup();
                else ReadText();
            }
        }

        // ---------------------------------------------------------------- line tags

        /// <summary>Handles the line at the current position if it is a receipt line rather than HTML.</summary>
        private bool ReadLine(bool plainText)
        {
            int end = LineEnd();
            int next = SkipBlanks(_pos, end);
            var tags = new List<LineTag>();
            bool command = false;
            for (LineTag? tag = ReadLineTag(next, end); tag != null; tag = ReadLineTag(next, end))
            {
                if (AddCommand(tag)) command = true;
                else tags.Add(tag);
                _pos = tag.End; // the text starts right behind the last tag, blanks included
                next = SkipBlanks(_pos, end);
            }

            string line = WithoutComments(_text.Substring(_pos, end - _pos));
            if (tags.Count == 0)
            {
                bool nothingLeft = next == end;
                if (nothingLeft && command)
                {
                    // A line with nothing but <CUT>, <EB> and the like is not a blank line on paper.
                    _pos = Math.Min(end + 1, _text.Length);
                    return true;
                }
                if (nothingLeft ? !plainText : !IsTextLine(line)) return command;
            }

            AddReceiptLine(tags, line);
            _pos = Math.Min(end + 1, _text.Length);
            foreach (string name in _lateEnds) CloseElement(name);
            _lateEnds.Clear();
            return true;
        }

        private LineTag? ReadLineTag(int start, int end)
        {
            LineTag? tag = LineTag.Read(_text, start, end);
            if (tag == null) return null;

            int next = SkipBlanks(tag.End, end);
            switch (tag.Name)
            {
                case "picture":
                    // Also an HTML element; the receipt tag has its path right behind it.
                    return next < end && _text[next] != '<' ? tag : null;
                case "qr":
                case "barcode":
                    // With the text on the lines up to </qr> it is an element like any other.
                    return next == end && FindCodeEnd(tag, out _) ? null : tag;
                default:
                    return tag;
            }
        }

        /// <summary>
        /// True for lines without any HTML, and for text with aligned parts such as "&lt;b&gt;Total&lt;/b&gt;&lt;R&gt;100". When there is
        /// more than formatting around the parts, the line belongs to the HTML.
        /// </summary>
        private bool IsTextLine(string line)
        {
            int tag = FindTag(line, 0), close = -1;
            if (tag < 0) return _open.Count == 1;
            if (FindPart(line, 0) == null) return false;
            for (; tag >= 0; tag = FindTag(line, tag + 1))
            {
                if (close < tag && (close = line.IndexOf('>', tag)) < 0) return false;
                if (IsComment(line, tag) || IsBlock(ReadName(line, line[tag + 1] == '/' ? tag + 2 : tag + 1).ToLowerInvariant())) return false;
            }
            return true;
        }

        private static bool IsBlock(string name) => CloseParagraph.Contains(name) || TableParts.Contains(name) || OtherBlocks.Contains(name);

        private static string ReadName(string text, int start)
        {
            int end = start;
            while (end < text.Length && IsNameCharacter(text[end])) end++;
            return text.Substring(start, end - start);
        }

        /// <summary>Finds the next bracket that could start a tag; "5 &lt; 10" and "&lt;3" are only text.</summary>
        private static int FindTag(string text, int start)
        {
            for (int i = text.IndexOf('<', start); i >= 0; i = text.IndexOf('<', i + 1))
            {
                char next = i + 1 < text.Length ? text[i + 1] : ' ';
                if (IsLetter(next) || next == '/' || next == '!' || next == '?') return i;
            }
            return -1;
        }

        private void AddReceiptLine(List<LineTag> tags, string content)
        {
            string? align = null;
            LineTag? special = null;
            bool bold = false;
            int height = 0, width = 0;
            foreach (LineTag tag in tags)
            {
                height = Math.Max(height, tag.ExtraHeight);
                width = Math.Max(width, tag.ExtraWidth);
                if (tag.Name == "t") bold = true;
                else if (tag.Name == "l" || tag.Name == "c" || tag.Name == "r") align = AlignmentName(tag.Name[0]);
                else special ??= tag;
            }

            // Text inside <EB> ... <DB> is marked piece by piece; these two draw characters of their own.
            bold |= _bold && (special?.Name == "f" || special?.Name == "ascii");
            string style = SizeStyle(height, width, 0);
            if (bold) style += "font-weight:bold;";
            // Without <L>, <C> or <R> the line stands like the text around it.
            string place = align == null ? "" : "text-align:" + align;

            switch (special?.Name)
            {
                case null:
                    AddTextLine(align, height, style, content);
                    break;

                case "f":
                    HtmlNode fill = Add("ph-fill", style);
                    fill["pattern"] = HtmlEntities.Decode(StripClosingTag(content, "f"));
                    break;

                case "j":
                    AddColumns(special, style, content);
                    break;

                case "bx":
                    HtmlNode box = Add("ph-box", style + "text-align:" + (align ?? "center"));
                    ParseInto(box, StripClosingTag(content, "bx"));
                    break;

                case "ascii":
                    HtmlNode art = Add("ph-ascii", style + place);
                    art["text"] = HtmlEntities.Decode(LineBreak.Replace(StripClosingTag(content, "ascii"), " "));
                    break;

                case "picture":
                    HtmlNode image = Add("ph-line", place).Append(new HtmlNode("img"));
                    image["src"] = HtmlEntities.Decode(StripClosingTag(content, "picture"));
                    image["width"] = special.Option("w");
                    image["height"] = special.Option("h");
                    if (image["width"] == null && image["height"] == null) image["width"] = "200";
                    break;

                default: // qr, barcode
                    AddCode(Add("ph-line", place), special, StripClosingTag(content, special.Name));
                    break;
            }
        }

        /// <param name="lineHeight">What the size of the line is measured from: parts can have sizes of their own.</param>
        private static string SizeStyle(int extraHeight, int extraWidth, int lineHeight)
            => FormattableString.Invariant($"font-size:{(extraHeight + 1) * 100.0 / (lineHeight + 1)}%;-ph-stretch:{(extraWidth + 1.0) / (extraHeight + 1)};");

        private void AddTextLine(string? align, int height, string style, string content)
        {
            if (FindPart(content, 0) == null)
            {
                content = align == "-webkit-center" ? content.Trim() : content.TrimEnd();
                ParseInto(Add("ph-line", align == null ? style : style + "text-align:" + align), content);
                return;
            }

            // <L>Total<R>100,00: several parts share the line.
            string[] lines = NewLine.Split(content);
            var formatting = new List<HtmlNode>();
            for (int i = 0; i < lines.Length; i++)
            {
                HtmlNode row = Add("ph-row", style);
                formatting = AddParts(row, align ?? "start", height, lines[i], formatting);
                if (row.Children.Count == 0 && i < lines.Length - 1) row.Append(new HtmlNode("ph-part")).Append(new HtmlNode("br")); // an empty line
            }
        }

        private List<HtmlNode> AddParts(HtmlNode row, string align, int height, string line, List<HtmlNode> formatting)
        {
            string size = "";
            int pos = 0;
            while (true)
            {
                LineTag? part = FindPart(line, pos);
                int end = part?.Start ?? line.Length;
                HtmlNode cell = row.Append(new HtmlNode("ph-part"));
                cell["style"] = size + "text-align:" + align;
                formatting = ParseInto(cell, line.Substring(pos, end - pos).Trim(), formatting);
                if (!HasContent(cell)) row.Children.Remove(cell);
                if (part == null) return formatting;
                align = AlignmentName(part.Name[0]);
                size = part.ExtraHeight + part.ExtraWidth > 0 ? SizeStyle(part.ExtraHeight, part.ExtraWidth, height) : "";
                pos = part.End;
            }
        }

        private void AddColumns(LineTag tag, string style, string content)
        {
            string[] cells = content.Split(new[] { '|' }, MaxColumns);

            // Rows with the same number of columns belong to one table, so that their columns line up.
            HtmlNode? table = LastElement(Current);
            if (table == null || table.Name != "ph-table" || table["columns"] != cells.Length.ToString(CultureInfo.InvariantCulture))
            {
                table = Add("ph-table", null);
                table["columns"] = cells.Length.ToString(CultureInfo.InvariantCulture);
            }

            // <J:LRR> or <J:L,R,R>; the choice stays for the rest of the table.
            string alignment = tag.Value.ToLowerInvariant();
            if (alignment.IndexOf(',') >= 0) alignment = string.Concat(alignment.Split(',').Select(part => part.Trim().PadRight(1)[0]));
            if (alignment.Length > 0) table["alignment"] = alignment;
            else alignment = table["alignment"] ?? "";

            HtmlNode row = table.Append(new HtmlNode("ph-tr"));
            row["style"] = style;
            var formatting = new List<HtmlNode>();
            for (int i = 0; i < cells.Length; i++)
            {
                HtmlNode cell = row.Append(new HtmlNode("ph-td"));
                cell["style"] = "text-align:" + (i < alignment.Length ? AlignmentName(alignment[i]) : "start");
                formatting = ParseInto(cell, cells[i].Trim(), formatting);
            }
        }

        /// <summary>Handles the tags that print nothing themselves. They also work in the middle of HTML.</summary>
        private bool AddCommand(LineTag tag)
        {
            switch (tag.Name)
            {
                case "eb":
                    _bold = true;
                    return true;
                case "db":
                    _bold = false;
                    return true;
                case "cut":
                    Current.Append(new HtmlNode("ph-cut"));
                    return true;
                case "cashdrawer":
                    Current.Append(new HtmlNode("ph-drawer"))["value"] = tag.FirstValue;
                    return true;
                case "beep":
                    Current.Append(new HtmlNode("ph-beep"))["value"] = tag.Number(1, 1, 9).ToString(CultureInfo.InvariantCulture);
                    return true;
                case "feed":
                    Current.Append(new HtmlNode("ph-feed"))["value"] = tag.Number(1, 1, 100).ToString(CultureInfo.InvariantCulture);
                    return true;
                case "raw":
                    Current.Append(new HtmlNode("ph-raw"))["value"] = tag.Value;
                    return true;
                default:
                    return false;
            }
        }

        private static void AddCode(HtmlNode parent, LineTag tag, string content)
        {
            HtmlNode code = parent.Append(new HtmlNode("ph-" + tag.Name));
            code["type"] = tag.FirstValue ?? tag.Option("type");
            code["w"] = tag.Option("w") ?? tag.Option("width");
            code["h"] = tag.Option("h") ?? tag.Option("height");
            code["ecc"] = tag.Option("ecc");
            code["text"] = tag.Option("text");
            // Templates print the line breaks of a value as <br>. A contact or an address in a QR code needs them.
            code.Append(HtmlNode.CreateText(HtmlEntities.Decode(LineBreak.Replace(content.Trim(), "\n"))));
        }

        private void ParseInto(HtmlNode parent, string content) => ParseInto(parent, content, new List<HtmlNode>());

        /// <param name="formatting">Elements such as &lt;b&gt; that were opened in the part before and are not closed yet.</param>
        /// <returns>The formatting that goes on in the next part.</returns>
        private List<HtmlNode> ParseInto(HtmlNode parent, string content, List<HtmlNode> formatting)
        {
            var parser = new HtmlParser(content, parent, _depth + _open.Count, _shared, _bold);
            foreach (HtmlNode node in formatting) parser._open.Add(parser.Current.Append(node.CloneShallow()));
            while (parser._pos < content.Length)
            {
                if (content[parser._pos] == '<') parser.ReadMarkup();
                else parser.ReadText();
            }
            _bold = parser._bold;
            _lateEnds.AddRange(parser._lateEnds);
            return parser._open.FindAll(node => IsFormatting(node.Name));
        }

        /// <summary>False for a part with nothing but formatting, like the first one in "&lt;b&gt;&lt;R&gt;100&lt;/b&gt;".</summary>
        private static bool HasContent(HtmlNode node)
            => node.IsText ? !node.IsBlankText : node.Children.Count > 0 ? node.Children.Exists(HasContent) : !IsFormatting(node.Name) && node.Name != "ph-part";

        private static bool IsFormatting(string name) => Formatting.Contains(name) || name == "span";

        private HtmlNode Add(string name, string? style)
        {
            CloseImplied(name);
            HtmlNode node = Current.Append(new HtmlNode(name));
            node["style"] = style;
            return node;
        }

        /// <summary>Finds the next &lt;L&gt;, &lt;C&gt; or &lt;R&gt;.</summary>
        private static LineTag? FindPart(string text, int start)
        {
            for (int i = text.IndexOf('<', start); i >= 0; i = text.IndexOf('<', i + 1))
            {
                LineTag? tag = LineTag.Read(text, i, text.Length);
                if (tag != null && tag.Name.Length == 1 && "lcr".IndexOf(tag.Name[0]) >= 0) return tag;
            }
            return null;
        }

        private static string StripClosingTag(string content, string name)
        {
            int end = content.LastIndexOf("</" + name, StringComparison.OrdinalIgnoreCase);
            return (end < 0 ? content : content.Substring(0, end)).Trim();
        }

        private static string AlignmentName(char letter) => letter == 'r' ? "right" : letter == 'c' ? "-webkit-center" : "left";

        private static HtmlNode? LastElement(HtmlNode parent)
        {
            for (int i = parent.Children.Count - 1; i >= 0; i--)
                if (!parent.Children[i].IsBlankText) return parent.Children[i];
            return null;
        }

        // ---------------------------------------------------------------- HTML

        private void ReadText()
        {
            int end = _text.IndexOf('<', _pos);
            if (end < 0) end = _text.Length;
            int newLine = _text.IndexOf('\n', _pos, end - _pos);
            if (newLine >= 0) end = newLine + 1; // stop there, a line tag may follow
            if (newLine == _pos) CloseRightPart();
            else if (newLine > 0 && RightPart > 0) end = newLine;

            string text = _text.Substring(_pos, end - _pos);
            _pos = end;
            AddText(HtmlEntities.Decode(text));
        }

        /// <summary>The place of the element that holds what a &lt;R&gt; in the middle of HTML puts at the right edge.</summary>
        private int RightPart => _open.FindIndex(node => node.Name == "ph-part");

        /// <summary>Such a part ends with its line.</summary>
        private void CloseRightPart()
        {
            if (RightPart > 0) CloseTo(RightPart);
        }

        /// <summary>A line break ends the part at the right, unless it belongs to a block or a table in there: they have lines of their own.</summary>
        private void BreakRightPart()
        {
            if (_open.FindLast(node => !IsFormatting(node.Name))?.Name == "ph-part") CloseRightPart();
        }

        private void AddText(string text)
        {
            HtmlNode node = HtmlNode.CreateText(text);
            if (_bold && !node.IsBlankText) Current.Append(new HtmlNode("ph-bold")).Append(node);
            else Current.Append(node);
        }

        private void ReadMarkup()
        {
            char next = _pos + 1 < _text.Length ? _text[_pos + 1] : '\0';
            if (IsComment(_text, _pos))
            {
                int end = CommentEnd(_pos);
                _pos = end < 0 ? _text.Length : end;
            }
            else if ((next == '!' || next == '?') && _pos < _lastBracket) SkipPast(">", _pos);
            else if (next == '/' && _pos < _lastBracket) ReadEndTag();
            else if (!IsLetter(next) || _pos > _lastBracket || !ReadStartTag())
            {
                AddText("<"); // "5 < 10"
                _pos++;
            }
        }

        private void SkipPast(string terminator, int from)
        {
            int end = _text.IndexOf(terminator, from, StringComparison.Ordinal);
            _pos = end < 0 ? _text.Length : end + terminator.Length;
        }

        private bool ReadStartTag()
        {
            LineTag? tag = LineTag.Read(_text, _pos, LineEnd());
            if (tag != null)
            {
                if (AddCommand(tag))
                {
                    _pos = tag.End;
                    return true;
                }
                if (tag.Name == "qr" || tag.Name == "barcode")
                {
                    ReadInlineCode(tag);
                    return true;
                }
                if (tag.Name != "picture")
                {
                    // In the middle of HTML there are no parts of a line. What follows <R> stands at the right all the same.
                    if (tag.Name == "r") Open(new HtmlNode("ph-part") { ["style"] = "float:right;text-align:right" });
                    else if (_preDepth == 0) AddText(" ");
                    _pos = tag.End;
                    return true;
                }
            }

            string name = ReadName(_text, _pos + 1);
            var node = new HtmlNode(name.ToLowerInvariant());
            int pos = _pos + 1 + name.Length;
            if (!ReadAttributes(node, ref pos, out bool selfClosing)) return false;

            _pos = pos;
            CloseImplied(node.Name);
            if (node.Name == "br" && node["data-soft"] == null) BreakRightPart();
            if (RawTextElements.Contains(node.Name))
            {
                if (!selfClosing) ReadRawText(node);
                return true;
            }

            if (node.Name == "tr" && Current.Name == "table") Open(new HtmlNode("tbody")); // as in browsers, style sheets rely on it
            if (selfClosing || VoidElements.Contains(node.Name)) Current.Append(node);
            else if (Open(node) && node.Name == "pre")
            {
                _preDepth++;
                if (_pos < _text.Length && _text[_pos] == '\n') _pos++; // a line break right behind <pre> does not count
            }
            return true;
        }

        /// <summary>Appends an element that gets the content that follows. Returns false when it is nested too deeply to have any.</summary>
        private bool Open(HtmlNode node)
        {
            Current.Append(node);
            if (_depth + _open.Count >= MaxDepth) return false;
            _open.Add(node);
            return true;
        }

        private bool ReadAttributes(HtmlNode node, ref int pos, out bool selfClosing)
        {
            selfClosing = false;
            while (true)
            {
                while (pos < _text.Length && (IsBlank(_text[pos]) || _text[pos] == '\n' || _text[pos] == '/')) selfClosing = _text[pos++] == '/';
                if (pos >= _text.Length)
                {
                    // The tag never ends, so it is text. After many of them stop looking, it would take forever.
                    if (++_brokenTags > MaxBrokenTags) _lastBracket = -1;
                    return false;
                }
                if (_text[pos] == '>')
                {
                    pos++;
                    return true;
                }

                selfClosing = false;
                int start = pos++;
                while (pos < _text.Length && !IsAttributeEnd(_text[pos]) && _text[pos] != '=') pos++;
                string name = _text.Substring(start, pos - start);

                int equals = pos;
                while (equals < _text.Length && (IsBlank(_text[equals]) || _text[equals] == '\n')) equals++;
                string value = "";
                if (equals < _text.Length && _text[equals] == '=')
                {
                    pos = equals + 1;
                    value = ReadAttributeValue(ref pos);
                }
                if (node[name] == null) node[name] = value;
            }
        }

        private string ReadAttributeValue(ref int pos)
        {
            while (pos < _text.Length && (IsBlank(_text[pos]) || _text[pos] == '\n')) pos++;
            if (pos >= _text.Length) return "";

            int start = pos;
            char quote = _text[pos];
            if (quote == '"' || quote == '\'')
            {
                int end = _text.IndexOf(quote, pos + 1);
                if (end < 0) end = _text.Length;
                pos = Math.Min(end + 1, _text.Length);
                return HtmlEntities.Decode(_text.Substring(start + 1, end - start - 1));
            }
            while (pos < _text.Length && !IsBlank(_text[pos]) && _text[pos] != '\n' && _text[pos] != '>') pos++;
            return HtmlEntities.Decode(_text.Substring(start, pos - start));
        }

        private void ReadRawText(HtmlNode node)
        {
            int end = _text.IndexOf("</" + node.Name, _pos, StringComparison.OrdinalIgnoreCase);
            string content = _text.Substring(_pos, (end < 0 ? _text.Length : end) - _pos);
            if (node.Name == "style")
            {
                string? media = node["media"];
                _shared.StyleSheet.Append(string.IsNullOrWhiteSpace(media) ? content : "@media " + media + " {" + content + "}").Append('\n');
            }
            if (end < 0) _pos = _text.Length;
            else SkipPast(">", end);
        }

        private void ReadInlineCode(LineTag tag)
        {
            bool closed = FindCodeEnd(tag, out int end);
            AddCode(Current, tag, _text.Substring(tag.End, end - tag.End));
            _pos = end;
            if (closed) SkipPast(">", end);
        }

        /// <summary>
        /// Finds the end of the text of an inline code: its closing tag when that is the next tag or on the same line,
        /// otherwise the next tag of any kind.
        /// </summary>
        private bool FindCodeEnd(LineTag tag, out int end)
        {
            string closing = "</" + tag.Name;
            end = _text.IndexOf('<', tag.End);
            if (end < 0) end = _text.Length;
            if (string.Compare(_text, end, closing, 0, closing.Length, StringComparison.OrdinalIgnoreCase) == 0) return true;

            int lineEnd = Math.Max(LineEnd(), tag.End);
            int sameLine = _text.IndexOf(closing, tag.End, lineEnd - tag.End, StringComparison.OrdinalIgnoreCase);
            if (sameLine < 0) return false;
            end = sameLine;
            return true;
        }

        private void ReadEndTag()
        {
            string name = ReadName(_text, _pos + 2).ToLowerInvariant();
            SkipPast(">", _pos + 2 + name.Length);

            if (name == "br")
            {
                BreakRightPart();
                Current.Append(new HtmlNode("br"));
            }
            else CloseElement(name);
        }

        private void CloseElement(string name)
        {
            bool tablePart = TableParts.Contains(name);
            int index = _open.Count - 1;
            while (index > 0 && _open[index].Name != name)
            {
                // </div> in a cell must not close a <div> around the table, </tr> not a row of the outer table.
                string open = _open[index].Name;
                if (tablePart ? open == "table" : Cells.Contains(open)) return;
                index--;
            }
            if (index <= 0)
            {
                if (_depth > 0) _lateEnds.Add(name);
                return;
            }

            // <b>one<i>two</b>three</i>: "three" is still italic.
            var reopen = new List<HtmlNode>();
            for (int i = index + 1; i < _open.Count && !tablePart && reopen.Count < MaxReopened; i++)
                if (Formatting.Contains(_open[i].Name) && !reopen.Exists(n => n.Name == _open[i].Name)) reopen.Add(_open[i].CloneShallow());

            CloseTo(index);
            foreach (HtmlNode node in reopen) _open.Add(Current.Append(node));
        }

        /// <summary>Closes the elements that end where the new one begins, such as an open &lt;td&gt; before the next &lt;td&gt;.</summary>
        private void CloseImplied(string name)
        {
            if (Current.Name == "head" && !HeadElements.Contains(name)) CloseTo(_open.Count - 1); // </head> is optional
            if (CloseParagraph.Contains(name)) CloseOpen(n => n == "p", n => n != "p" && !Formatting.Contains(n) && n != "span");

            switch (name)
            {
                case "li":
                    CloseOpen(n => n == "li", n => n == "ul" || n == "ol" || n == "table");
                    break;
                case "dt":
                case "dd":
                    CloseOpen(n => n == "dt" || n == "dd", n => n == "dl" || n == "table");
                    break;
                case "td":
                case "th":
                    CloseOpen(n => n == "td" || n == "th" || n == "caption" || n == "colgroup", n => n == "table" || n == "tr");
                    break;
                case "tr":
                    CloseOpen(n => n == "tr" || n == "caption" || n == "colgroup", n => n == "table");
                    break;
                case "thead":
                case "tbody":
                case "tfoot":
                case "colgroup":
                case "caption":
                    CloseOpen(n => n == "tr" || n == "thead" || n == "tbody" || n == "tfoot" || n == "colgroup" || n == "caption", n => n == "table");
                    break;
            }
        }

        private void CloseOpen(Predicate<string> target, Predicate<string> barrier)
        {
            for (int i = _open.Count - 1; i > 0; i--)
            {
                string name = _open[i].Name;
                if (target(name))
                {
                    // An open <tr> may sit inside a <tbody> that has to be closed as well.
                    while (i > 1 && target(_open[i - 1].Name)) i--;
                    CloseTo(i);
                    return;
                }
                if (barrier(name)) return;
            }
        }

        private void CloseTo(int index)
        {
            for (int i = index; i < _open.Count; i++)
                if (_open[i].Name == "pre") _preDepth--;
            _open.RemoveRange(index, _open.Count - index);
        }

        private int LineEnd()
        {
            if (_lineEnd < _pos) _lineEnd = FindLineEnd(_pos);
            return _lineEnd;
        }

        /// <summary>Finds the next line break outside of comments.</summary>
        private int FindLineEnd(int start)
        {
            int end = _text.IndexOf('\n', start);
            while (end >= 0 && start < end)
            {
                int comment = _text.IndexOf("<!--", start, end - start, StringComparison.Ordinal);
                if (comment < 0 || (start = CommentEnd(comment)) < 0) return end;
                if (start > end) end = _text.IndexOf('\n', start);
            }
            return end < 0 ? _text.Length : end;
        }

        private static bool IsComment(string text, int pos) => string.CompareOrdinal(text, pos, "<!--", 0, 4) == 0;

        /// <summary>Returns the position behind the comment that starts at the given one, or -1 when it is never closed.</summary>
        private int CommentEnd(int start) => start > _lastCommentEnd ? -1 : _text.IndexOf("-->", start + 2, StringComparison.Ordinal) + 3;

        /// <summary>Takes the closed comments out of a line, so that nothing in them is taken for a column or a part of it.</summary>
        private static string WithoutComments(string line)
        {
            int end = line.LastIndexOf("-->", StringComparison.Ordinal) + 3; // behind it no comment is closed, do not search there
            return end < 3 ? line : Comment.Replace(line.Substring(0, end), "") + line.Substring(end);
        }

        /// <summary>Skips blanks and comments.</summary>
        private int SkipBlanks(int pos, int end)
        {
            while (pos < end)
            {
                int comment = IsComment(_text, pos) ? CommentEnd(pos) : -1;
                if (comment >= 0) pos = comment;
                else if (IsBlank(_text[pos])) pos++;
                else break;
            }
            return pos;
        }

        private static bool IsBlank(char c) => c == ' ' || c == '\t';
        private static bool IsLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        private static bool IsNameCharacter(char c) => IsLetter(c) || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == ':';
        private static bool IsAttributeEnd(char c) => IsBlank(c) || c == '\n' || c == '>' || c == '/';
    }
}
