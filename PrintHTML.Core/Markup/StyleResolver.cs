using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace PrintHTML.Core.Markup
{
    /// <summary>Works out the style of every element: built-in rules, HTML attributes, style sheets and style attributes.</summary>
    internal sealed class StyleResolver
    {
        private const double MinFontSize = 1;
        private const double MaxFontSize = 500;
        private const double MaxLength = 2000; // half a meter; more is a mistake that would waste paper
        private const int MaxGrids = 10;       // inside each other; every one divides the paper again and needs a lot of the stack

        private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");
        private static readonly Regex Slash = new Regex(@"\s*/\s*", RegexOptions.CultureInvariant);

        private static readonly Lazy<Stylesheet> BuiltIn = new Lazy<Stylesheet>(() => Stylesheet.Parse(BuiltInRules, 0));

        private const string BuiltInRules = @"
html, body, div, header, footer, section, article, main, nav, aside, address, figure, figcaption, fieldset, legend, details, summary,
form, center, dl, dt, dd, p, h1, h2, h3, h4, h5, h6, hr, pre, blockquote, ul, ol, menu, dir, xmp,
ph-root, ph-line, ph-part, ph-box, ph-fill, ph-ascii, ph-feed { display: block }
head, title, style, script, template, noscript, select, textarea, input, button, iframe, object, embed, svg, math, video, audio,
canvas, datalist, dialog, param, source, track, meta, link, base, area, [hidden] { display: none }
li { display: list-item }
table, ph-table { display: table; text-indent: 0 }
caption { display: table-caption; text-align: center }
thead, tbody, tfoot { display: table-row-group }
tr, ph-tr { display: table-row }
td, th, ph-td { display: table-cell }
col, colgroup { display: table-column }
ph-row { display: flex }
[dir=rtl] { direction: rtl }
[dir=ltr] { direction: ltr }
b, strong, th, ph-bold { font-weight: bold }
i, em, cite, dfn, var, address { font-style: italic }
u, ins, a[href] { text-decoration: underline }
s, strike, del { text-decoration: line-through }
small, sub, sup { font-size: smaller }
big { font-size: larger }
sub { vertical-align: sub }
sup { vertical-align: super }
mark { background: #000; color: #fff }
code, kbd, samp, tt, pre, ph-ascii { font-family: monospace }
center { text-align: -webkit-center }
nobr { white-space: nowrap }
pre, ph-line, ph-row, ph-box { white-space: pre-wrap }
p, pre, ul, ol, menu, dir, dl { margin: 1em 0 }
ul ul, ul ol, ol ul, ol ol { margin: 0 }
ul { list-style-type: disc }
ul ul, ol ul { list-style-type: circle }
ol { list-style-type: decimal }
h1, h2, h3, h4, h5, h6 { font-weight: bold; margin: .5em 0 }
h1 { font-size: 2.2em }
h2 { font-size: 1.9em }
h3 { font-size: 1.7em }
h4 { font-size: 1.5em }
h5 { font-size: 1.2em }
blockquote { margin: .5em 16px }
dd { margin-left: 16px }
fieldset { border: 1px solid; padding: 4px 6px }
hr { border-top: 1px solid; margin: .5em 0 }
ph-box { border: 1px solid; padding: 2px 6px }";

        private readonly Stylesheet _author;
        private readonly ComputedStyle _initial;
        private readonly double _viewport;
        private double _rootFontSize;

        private StyleResolver(string styleSheet, ComputedStyle initial, double viewport)
        {
            _author = Stylesheet.Parse(styleSheet, viewport);
            _initial = initial;
            _viewport = viewport;
            _rootFontSize = initial.FontSize;
        }

        /// <summary>Sets <see cref="HtmlNode.Style"/> for the whole document.</summary>
        public static void Apply(HtmlDocument document, string fontFamily, double fontSize, double width)
        {
            var initial = new ComputedStyle { FontFamily = fontFamily, FontSize = fontSize };
            new StyleResolver(document.StyleSheet, initial, width).Resolve(document.Root, initial);
        }

        private void Resolve(HtmlNode node, ComputedStyle parent)
        {
            ComputedStyle style = ComputedStyle.Inherit(parent);
            List<CssDeclaration> declarations = Collect(node);
            ReplaceVariables(style, declarations);

            // Lengths in em need the final font size, so it comes first. Alignment depends on the direction.
            foreach (CssDeclaration declaration in declarations) SetFontSizeAndDirection(style, parent, declaration.Property, declaration.Value);
            foreach (CssDeclaration declaration in declarations) Set(style, parent, declaration.Property, declaration.Value);
            SetPosition(style, declarations);
            // A browser would cut this text and show three dots. On paper it wraps, so that nothing is lost.
            if (style.WhiteSpace == WhiteSpaceKind.NoWrap && declarations.Exists(item => item.Property == "text-overflow" && item.Value != "clip"))
                style.WhiteSpace = WhiteSpaceKind.Normal;
            // Floating elements and the items of a flex container are blocks, and only pictures have a size in the middle of a text.
            if (style.IsInline && (style.Float != FloatKind.None || parent.Display == DisplayKind.Flex)) style.Display = DisplayKind.Block;
            if (style.Display == DisplayKind.Inline && node.Name != "img") style.Width = style.MinWidth = style.MaxWidth = style.Height = Length.Auto;
            if (node["lang"] is string language) style.Language = GetLanguage(language);
            node.Style = style;
            if (node.Name == "html") _rootFontSize = style.FontSize;

            HtmlNode? previous = null;
            int count = 0;
            foreach (HtmlNode child in node.Children)
            {
                if (child.IsText || child.Name.StartsWith("ph-", StringComparison.Ordinal)) continue;
                child.PreviousElement = previous;
                child.ElementIndex = ++count;
                previous = child;
            }
            foreach (HtmlNode child in node.Children)
            {
                child.SiblingCount = count;
                if (child.IsText) child.Style = style;
                else Resolve(child, style);
            }
            if (style.Display == DisplayKind.Table && node.Children.Exists(IsContent)
                && !node.Children.Exists(child => IsContent(child) && !child.IsText && child.Style.IsTablePart))
            {
                // "display: table" for something without cells: a box that is as wide as its content, often to put it in the middle.
                style.Display = DisplayKind.Block;
                style.FitsContent = style.Width.IsAuto;
            }
            string? columns = style.GridColumns;
            if (columns != null && style.Display == DisplayKind.Block && GridsAround(node) < MaxGrids) ArrangeGrid(node, columns);
            style.GridColumns = null; // only the table that is built from the grid has them
        }

        private static bool IsContent(HtmlNode node) => node.IsText ? !node.IsBlankText : node.Style.Display != DisplayKind.None;

        /// <summary>Takes over custom properties such as <c>--color: #000</c> and fills them in where var(--color) stands.</summary>
        private static void ReplaceVariables(ComputedStyle style, List<CssDeclaration> declarations)
        {
            Dictionary<string, string>? own = null;
            foreach (CssDeclaration declaration in declarations)
            {
                if (!declaration.Property.StartsWith("--", StringComparison.Ordinal) || declaration.Value.Length > 200) continue;
                own ??= style.Variables == null
                    ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(style.Variables, StringComparer.OrdinalIgnoreCase);
                own[declaration.Property] = declaration.Value;
            }
            if (own != null) style.Variables = own;

            for (int i = declarations.Count - 1; i >= 0; i--)
            {
                CssDeclaration declaration = declarations[i];
                if (declaration.Value.IndexOf("var(", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string? value = CssValue.ReplaceVariables(declaration.Value, style.Variables);
                if (value == null) declarations.RemoveAt(i);
                else declarations[i] = new CssDeclaration(declaration.Property, value);
            }
        }

        /// <summary>
        /// Paper without an end has no positions. What an author puts at the right edge floats there, and other text at least keeps its
        /// distance, because "2" and "12,50" without a blank would read as another amount.
        /// </summary>
        private void SetPosition(ComputedStyle style, List<CssDeclaration> declarations)
        {
            string Last(string property)
            {
                string value = "auto";
                foreach (CssDeclaration declaration in declarations)
                    if (declaration.Property == property) value = declaration.Value.ToLowerInvariant();
                return value;
            }

            string position = Last("position");
            if ((position != "absolute" && position != "fixed") || style.Float != FloatKind.None) return;
            if (Last("right") != "auto" && Last("left") == "auto")
            {
                style.Float = FloatKind.Right;
                if (TryLength(style, Last("right"), out Length distance)) style.Right = distance.Resolve(_viewport);
                if (style.MarginRight.Resolve(1) == 0) style.MarginRight = Length.Pixels(Math.Min(style.Right, style.FontSize / 2));
            }
            else if (style.IsInline && style.MarginLeft.Resolve(1) == 0) style.MarginLeft = Length.Pixels(style.FontSize / 2);
        }

        // ---------------------------------------------------------------- grid

        private static int GridsAround(HtmlNode node)
        {
            int count = 0;
            for (HtmlNode? outer = node.Parent; outer != null; outer = outer.Parent)
                if (outer.Style.GridColumns != null) count++; // its own children are not finished yet
            return count;
        }

        /// <summary>A grid is laid out as a table: its items become cells, a row for every set of columns.</summary>
        private void ArrangeGrid(HtmlNode node, string columns)
        {
            var tracks = new List<ComputedStyle>();
            ReadTracks(node.Style, columns, tracks);
            if (tracks.Count < 2) return;

            ComputedStyle NewStyle(DisplayKind display)
            {
                ComputedStyle style = ComputedStyle.Inherit(node.Style);
                style.Background = null;
                style.Display = display;
                return style;
            }

            var grid = new HtmlNode("ph-grid") { Style = NewStyle(DisplayKind.Table) };
            grid.Style.GridColumns = columns;
            foreach (ComputedStyle track in tracks) grid.Append(new HtmlNode("col") { Style = track });

            HtmlNode? row = null;
            int used = 0;
            foreach (HtmlNode item in node.Children)
            {
                if (!IsContent(item)) continue;
                int span = item.IsText ? 1 : item.Style.GridSpan;
                if (span == 0 || span > tracks.Count) span = tracks.Count;
                if (row == null || used + span > tracks.Count)
                {
                    row = grid.Append(new HtmlNode("ph-tr") { Style = NewStyle(DisplayKind.Row) });
                    used = 0;
                }
                HtmlNode cell = row.Append(new HtmlNode("ph-td") { Style = NewStyle(DisplayKind.Cell) });
                if (used > 0) cell.Style.PaddingLeft = Length.Pixels(node.Style.Gap);
                cell["colspan"] = span.ToString(CultureInfo.InvariantCulture);
                if (!item.IsText && item.Style.IsInline) item.Style.Display = DisplayKind.Block;
                cell.Append(item);
                used += span;
            }
            node.Children.Clear();
            node.Append(grid);
        }

        /// <summary>Reads the column widths, for example <c>1fr 80px repeat(2, auto)</c>.</summary>
        private void ReadTracks(ComputedStyle style, string value, List<ComputedStyle> tracks)
        {
            foreach (string part in CssValue.Split(value.ToLowerInvariant(), ' '))
            {
                if (tracks.Count >= 40) return;
                if (part.StartsWith("repeat(", StringComparison.Ordinal))
                {
                    int comma = part.IndexOf(',');
                    if (comma < 0 || !int.TryParse(part.Substring(7, comma - 7), NumberStyles.AllowLeadingWhite, CultureInfo.InvariantCulture, out int count)) continue;
                    string repeated = part.Substring(comma + 1).TrimEnd(')', ' ');
                    if (repeated.StartsWith("repeat(", StringComparison.Ordinal)) continue;
                    for (int i = 0; i < Math.Min(count, 40); i++) ReadTracks(style, repeated, tracks);
                    continue;
                }

                // minmax(80px, 1fr) counts as its larger value.
                string size = part.StartsWith("minmax(", StringComparison.Ordinal) ? part.Substring(part.IndexOf(',') + 1).TrimEnd(')').Trim() : part;
                var track = new ComputedStyle { Display = DisplayKind.Column };
                if (size.EndsWith("fr", StringComparison.Ordinal) && CssValue.TryNumber(size.Substring(0, size.Length - 2), out double share)) track.FlexGrow = Math.Max(0, share);
                else SetSize(style, size, ref track.Width);
                tracks.Add(track);
            }
        }

        /// <summary>Reads how many columns an item takes: <c>span 2</c>, <c>1 / 3</c> or <c>1 / -1</c> for the whole row.</summary>
        private static int ReadGridSpan(string value)
        {
            string[] lines = value.Split('/');
            if (lines.Length == 2 && CssValue.TryNumber(lines[0].Trim(), out double start) && CssValue.TryNumber(lines[1].Trim(), out double end))
                return end < 0 ? 0 : (int)Math.Max(1, Math.Min(40, end - start));
            string last = lines[lines.Length - 1].Trim();
            return last.StartsWith("span ", StringComparison.Ordinal) && CssValue.TryNumber(last.Substring(5).Trim(), out double span)
                ? (int)Math.Max(1, Math.Min(40, span))
                : 1;
        }

        /// <summary>The language matters for upper and lower case, where Turkish and Azerbaijani are special.</summary>
        private static CultureInfo GetLanguage(string code)
        {
            string name = code.Trim().Split('-', '_')[0].ToLowerInvariant();
            return name == "tr" || name == "az" ? Turkish : CultureInfo.InvariantCulture;
        }

        /// <summary>All declarations for the element, the strongest last.</summary>
        private List<CssDeclaration> Collect(HtmlNode node)
        {
            var normal = new List<CssDeclaration>();
            var important = new List<CssDeclaration>();
            foreach (CssRule rule in BuiltIn.Value.Match(node)) normal.AddRange(rule.Declarations);
            AddAttributes(node, normal);

            void AddAll(List<CssDeclaration> declarations)
            {
                foreach (CssDeclaration declaration in declarations) (declaration.Important ? important : normal).Add(declaration);
            }
            foreach (CssRule rule in _author.Match(node)) AddAll(rule.Declarations);
            string? own = node["style"];
            if (own != null) AddAll(CssDeclaration.ParseList(own));

            normal.AddRange(important);
            return normal;
        }

        /// <summary>Translates HTML attributes such as align, width and bgcolor.</summary>
        private static void AddAttributes(HtmlNode node, List<CssDeclaration> declarations)
        {
            void Add(string property, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value)) declarations.Add(new CssDeclaration(property, value!));
            }

            // Tables, columns and cells ignore a width of zero.
            void AddWidth() => Add("width", node["width"]?.Trim().TrimStart('0') is "" or "%" or "px" ? null : node["width"]);

            string? align = node["align"]?.ToLowerInvariant();
            switch (node.Name)
            {
                case "font":
                    Add("color", node["color"]);
                    Add("font-family", node["face"]);
                    Add("font-size", FontSizeOf(node["size"]));
                    return;
                case "img":
                    Add("width", node["width"]);
                    Add("height", node["height"]);
                    if (align == "left" || align == "right") Add("float", align);
                    return;
                case "ol":
                case "ul":
                case "li":
                    Add("list-style-type", node["type"]);
                    return;
                case "hr":
                    Add("border-top-width", node["size"]);
                    Add("border-color", node["color"]);
                    Add("width", node["width"]);
                    if (align != "left") Add("margin-left", "auto");
                    if (align != "right") Add("margin-right", "auto");
                    return;
                case "table":
                    AddWidth();
                    Add("background-color", node["bgcolor"]);
                    if (align == "center" || align == "right") Add("margin-left", "auto");
                    if (align == "center") Add("margin-right", "auto");
                    Add("border-spacing", node["cellspacing"]);
                    if (HasBorder(node)) Add("border", "1px solid");
                    return;
                case "col":
                case "colgroup":
                    AddWidth();
                    return;
                case "td":
                case "th":
                    AddWidth();
                    if (node["nowrap"] != null) Add("white-space", "nowrap");
                    HtmlNode? table = node.Parent;
                    while (table != null && table.Name != "table") table = table.Parent;
                    if (table != null)
                    {
                        Add("padding", table["cellpadding"]);
                        if (HasBorder(table)) Add("border", "1px solid");
                    }
                    break;
            }
            Add("text-align", align == "middle" || align == "center" ? "-webkit-center" : align);
            Add("background-color", node["bgcolor"]);
            Add("height", node["height"]);
        }

        private static bool HasBorder(HtmlNode table) => table["border"] is string border && border.Trim() != "0";

        private static string? FontSizeOf(string? size)
        {
            if (string.IsNullOrWhiteSpace(size) || !CssValue.TryNumber(size!.Trim(), out double number)) return null;
            if (size.Trim()[0] == '+' || size.Trim()[0] == '-') number += 3;
            string[] names = { "x-small", "small", "medium", "large", "x-large", "xx-large", "xxx-large" };
            return names[(int)Math.Max(1, Math.Min(7, number)) - 1];
        }

        private void SetFontSizeAndDirection(ComputedStyle style, ComputedStyle parent, string property, string value)
        {
            switch (property)
            {
                case "font":
                    int size = FindFontSize(SplitFont(value), parent);
                    if (size >= 0) SetFontSize(style, parent, SplitFont(value)[size].Split('/')[0]);
                    break;
                case "font-size":
                    SetFontSize(style, parent, value);
                    break;
                case "direction":
                    style.Direction = value.Equals("rtl", StringComparison.OrdinalIgnoreCase) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                    break;
            }
        }

        private bool SetFontSize(ComputedStyle style, ComputedStyle parent, string value)
        {
            double size;
            switch (value.ToLowerInvariant())
            {
                case "xx-small": size = _initial.FontSize * 0.6; break;
                case "x-small": size = _initial.FontSize * 0.7; break;
                case "small": size = _initial.FontSize * 0.85; break;
                case "medium": case "initial": size = _initial.FontSize; break;
                case "large": size = _initial.FontSize * 1.2; break;
                case "x-large": size = _initial.FontSize * 1.5; break;
                case "xx-large": size = _initial.FontSize * 2; break;
                case "xxx-large": size = _initial.FontSize * 3; break;
                case "smaller": size = parent.FontSize / 1.2; break;
                case "larger": size = parent.FontSize * 1.2; break;
                case "inherit": size = parent.FontSize; break;
                default:
                    if (!CssValue.TryLength(value, parent.FontSize, _rootFontSize, _viewport, out Length length) || length.IsAuto) return false;
                    size = length.Resolve(parent.FontSize);
                    break;
            }
            style.FontSize = Math.Max(MinFontSize, Math.Min(MaxFontSize, size));
            return true;
        }

        private void Set(ComputedStyle style, ComputedStyle parent, string property, string value)
        {
            string keyword = value.ToLowerInvariant();
            if (keyword == "inherit" || keyword == "initial")
            {
                Copy(property, keyword == "inherit" ? parent : _initial, style);
                return;
            }

            switch (property)
            {
                case "color":
                    if (CssValue.TryColor(value, out Color? color)) style.Color = color ?? Colors.White;
                    break;
                case "background":
                    foreach (string part in CssValue.Split(value, ' '))
                    {
                        if (part == "none") style.Background = null;
                        else if (CssValue.TryColor(part, out color)) style.Background = color;
                    }
                    break;
                case "background-color":
                    if (CssValue.TryColor(value, out color)) style.Background = color;
                    break;

                case "font": SetFont(style, parent, value); break;
                case "font-family":
                    if (CssValue.TryFontFamily(value, _initial.FontFamily, out string family)) style.FontFamily = family;
                    break;
                case "font-weight": SetFontWeight(style, parent, keyword); break;
                case "font-style":
                    if (keyword == "normal") style.FontStyle = FontStyles.Normal;
                    else if (keyword == "italic" || keyword.StartsWith("oblique", StringComparison.Ordinal)) style.FontStyle = FontStyles.Italic;
                    break;
                case "line-height": SetLineHeight(style, keyword); break;
                case "-ph-stretch":
                    if (CssValue.TryNumber(value, out double stretch) && stretch > 0) style.Stretch = stretch;
                    break;

                case "text-align": SetTextAlign(style, keyword); break;
                case "text-indent":
                    if (TryLength(style, value, out Length indent)) style.TextIndent = indent;
                    break;
                case "text-decoration":
                case "text-decoration-line":
                    bool none = keyword.Contains("none");
                    style.Underline = !none && (parent.Underline || keyword.Contains("underline"));
                    style.Overline = !none && (parent.Overline || keyword.Contains("overline"));
                    style.LineThrough = !none && (parent.LineThrough || keyword.Contains("line-through"));
                    break;
                case "text-transform":
                    style.TextTransform = keyword == "uppercase" ? CaseKind.Upper : keyword == "lowercase" ? CaseKind.Lower
                        : keyword == "capitalize" ? CaseKind.Capitalize : CaseKind.None;
                    break;
                case "white-space":
                    style.WhiteSpace = keyword == "nowrap" ? WhiteSpaceKind.NoWrap : keyword == "pre-line" ? WhiteSpaceKind.PreLine
                        : keyword.StartsWith("pre", StringComparison.Ordinal) || keyword == "break-spaces" ? WhiteSpaceKind.PreWrap : WhiteSpaceKind.Normal;
                    break;
                case "vertical-align":
                    style.VerticalAlign = keyword == "sub" ? BaselineAlignment.Subscript : keyword == "super" ? BaselineAlignment.Superscript
                        : keyword == "middle" ? BaselineAlignment.Center : keyword.EndsWith("top", StringComparison.Ordinal) ? BaselineAlignment.Top
                        : keyword.EndsWith("bottom", StringComparison.Ordinal) ? BaselineAlignment.Bottom : BaselineAlignment.Baseline;
                    break;
                case "list-style":
                case "list-style-type":
                    foreach (string part in CssValue.Split(value, ' ')) SetListStyle(style, part);
                    break;

                case "display": SetDisplay(style, keyword); break;
                case "float":
                    style.Float = keyword == "left" ? FloatKind.Left : keyword == "right" ? FloatKind.Right : FloatKind.None;
                    break;
                case "clear": style.Clear = keyword != "none"; break;
                case "width":
                    style.FitsContent = keyword == "fit-content" || keyword == "max-content";
                    if (style.FitsContent) style.Width = Length.Auto;
                    else SetSize(style, value, ref style.Width);
                    break;
                case "min-width": SetSize(style, value, ref style.MinWidth); break;
                case "max-width": SetSize(style, value, ref style.MaxWidth); break;
                case "height": SetSize(style, value, ref style.Height); break;

                case "margin": SetSides(value, (side, part) => Set(style, parent, "margin-" + side, part)); break;
                case "margin-left": SetMargin(style, value, ref style.MarginLeft); break;
                case "margin-top": SetMargin(style, value, ref style.MarginTop); break;
                case "margin-right": SetMargin(style, value, ref style.MarginRight); break;
                case "margin-bottom": SetMargin(style, value, ref style.MarginBottom); break;

                case "padding": SetSides(value, (side, part) => Set(style, parent, "padding-" + side, part)); break;
                case "padding-left": SetPadding(style, value, ref style.PaddingLeft); break;
                case "padding-top": SetPadding(style, value, ref style.PaddingTop); break;
                case "padding-right": SetPadding(style, value, ref style.PaddingRight); break;
                case "padding-bottom": SetPadding(style, value, ref style.PaddingBottom); break;

                case "border-collapse": style.CollapseBorders = keyword == "collapse"; break;
                case "border-spacing":
                    if (TryLength(style, CssValue.Split(value, ' ')[0], out Length spacing)) style.BorderSpacing = spacing.Resolve(0);
                    break;

                case "justify-content": SetJustify(ref style.Justify, keyword); break;
                case "align-items": SetJustify(ref style.AlignItems, keyword); break;
                case "flex-direction":
                case "flex-wrap":
                case "flex-flow":
                    if (keyword.Contains("row")) style.FlexColumn = false;
                    if (keyword.Contains("column")) style.FlexColumn = true;
                    if (keyword.Contains("wrap")) style.FlexWrap = !keyword.Contains("nowrap");
                    break;
                case "gap":
                case "column-gap":
                    List<string> gaps = CssValue.Split(value, ' ');
                    if (TryLength(style, gaps[gaps.Count - 1], out Length gap)) style.Gap = gap.Resolve(_viewport);
                    break;
                case "grid-template-columns": style.GridColumns = value; break;
                case "grid-column": style.GridSpan = ReadGridSpan(keyword); break;
                case "flex": SetFlex(style, keyword); break;
                case "flex-grow":
                    if (CssValue.TryNumber(value, out double grow)) style.FlexGrow = Math.Max(0, grow);
                    break;
                case "flex-basis": SetSize(style, value, ref style.FlexBasis); break;

                case "page-break-before": case "break-before": style.BreakBefore = IsBreak(keyword); break;
                case "page-break-after": case "break-after": style.BreakAfter = IsBreak(keyword); break;

                default:
                    if (property.StartsWith("border", StringComparison.Ordinal)) SetBorder(style, property, value);
                    break;
            }
        }

        private static bool IsBreak(string keyword) => keyword == "always" || keyword == "page" || keyword == "left" || keyword == "right" || keyword == "all";

        /// <summary>Handles "inherit" and "initial" for the properties where they make a difference.</summary>
        private static void Copy(string property, ComputedStyle from, ComputedStyle to)
        {
            switch (property)
            {
                case "color": to.Color = from.Color; break;
                case "font-family": to.FontFamily = from.FontFamily; break;
                case "font-weight": to.FontWeight = from.FontWeight; break;
                case "font-style": to.FontStyle = from.FontStyle; break;
                case "font":
                    to.FontFamily = from.FontFamily;
                    to.FontWeight = from.FontWeight;
                    to.FontStyle = from.FontStyle;
                    break;
                case "text-align": to.TextAlign = from.TextAlign; break;
                case "text-indent": to.TextIndent = from.TextIndent; break;
                case "text-transform": to.TextTransform = from.TextTransform; break;
                case "white-space": to.WhiteSpace = from.WhiteSpace; break;
                case "list-style": case "list-style-type": to.ListStyle = from.ListStyle; break;
                case "background": case "background-color": to.Background = from.Background; break;
                case "width": to.Width = from.Width; break;
                case "line-height":
                    to.LineHeight = from.LineHeight;
                    to.LineHeightFactor = from.LineHeightFactor;
                    break;
                case "text-decoration": case "text-decoration-line":
                    to.Underline = from.Underline;
                    to.Overline = from.Overline;
                    to.LineThrough = from.LineThrough;
                    break;
            }
        }

        /// <summary>Reads "italic bold 12px/1.5 Arial, sans-serif". The size was already set in the first round.</summary>
        private void SetFont(ComputedStyle style, ComputedStyle parent, string value)
        {
            List<string> parts = SplitFont(value);
            int size = FindFontSize(parts, parent);
            if (size < 0) return;

            style.FontWeight = FontWeights.Normal;
            style.FontStyle = FontStyles.Normal;
            style.LineHeight = style.LineHeightFactor = double.NaN;
            for (int i = 0; i < size; i++)
            {
                Set(style, parent, "font-style", parts[i]);
                Set(style, parent, "font-weight", parts[i]);
            }
            int slash = parts[size].IndexOf('/');
            if (slash > 0) SetLineHeight(style, parts[size].Substring(slash + 1).ToLowerInvariant());
            Set(style, parent, "font-family", string.Join(" ", parts.GetRange(size + 1, parts.Count - size - 1)));
        }

        private static List<string> SplitFont(string value) => CssValue.Split(Slash.Replace(value, "/"), ' ');

        /// <summary>Position of the size, or -1 when the value is not valid: size and family are required.</summary>
        private int FindFontSize(List<string> parts, ComputedStyle parent)
        {
            int size = parts.FindIndex(part =>
                !CssValue.TryNumber(part, out _) && SetFontSize(new ComputedStyle(), parent, part.Split('/')[0])); // "700" is a weight
            return size == parts.Count - 1 ? -1 : size;
        }

        private static void SetFontWeight(ComputedStyle style, ComputedStyle parent, string keyword)
        {
            int weight = parent.FontWeight.ToOpenTypeWeight();
            switch (keyword)
            {
                case "normal": weight = 400; break;
                case "bold": weight = 700; break;
                case "bolder": weight = weight < 350 ? 400 : weight < 550 ? 700 : 900; break;
                case "lighter": weight = weight < 550 ? 100 : weight < 750 ? 400 : 700; break;
                default:
                    if (!CssValue.TryNumber(keyword, out double number) || number < 1 || number > 999) return;
                    weight = (int)number;
                    break;
            }
            style.FontWeight = FontWeight.FromOpenTypeWeight(weight);
        }

        private void SetLineHeight(ComputedStyle style, string value)
        {
            if (value == "normal")
            {
                style.LineHeight = style.LineHeightFactor = double.NaN;
            }
            else if (CssValue.TryNumber(value, out double factor))
            {
                if (factor >= 0) style.LineHeightFactor = Math.Min(20, factor);
            }
            else if (TryLength(style, value, out Length height) && !height.IsAuto)
            {
                style.LineHeight = Math.Min(MaxLength, height.Resolve(style.FontSize));
                style.LineHeightFactor = double.NaN;
            }
        }

        private static void SetTextAlign(ComputedStyle style, string keyword)
        {
            style.CenterBlocks = keyword == "-webkit-center";
            switch (keyword)
            {
                case "start": style.TextAlign = TextAlignment.Left; break;
                case "end": style.TextAlign = TextAlignment.Right; break;
                case "left": style.TextAlign = style.IsRightToLeft ? TextAlignment.Right : TextAlignment.Left; break;
                case "right": style.TextAlign = style.IsRightToLeft ? TextAlignment.Left : TextAlignment.Right; break;
                case "center": case "-webkit-center": style.TextAlign = TextAlignment.Center; break;
                case "justify": style.TextAlign = TextAlignment.Justify; break;
            }
        }

        private static void SetListStyle(ComputedStyle style, string value)
        {
            switch (value) // case matters: type="a" and type="A"
            {
                case "A": style.ListStyle = TextMarkerStyle.UpperLatin; return;
                case "a": style.ListStyle = TextMarkerStyle.LowerLatin; return;
                case "I": style.ListStyle = TextMarkerStyle.UpperRoman; return;
                case "i": style.ListStyle = TextMarkerStyle.LowerRoman; return;
                case "1": style.ListStyle = TextMarkerStyle.Decimal; return;
            }
            switch (value.ToLowerInvariant())
            {
                case "none": style.ListStyle = TextMarkerStyle.None; break;
                case "disc": style.ListStyle = TextMarkerStyle.Disc; break;
                case "circle": style.ListStyle = TextMarkerStyle.Circle; break;
                case "square": style.ListStyle = TextMarkerStyle.Square; break;
                case "decimal": case "decimal-leading-zero": style.ListStyle = TextMarkerStyle.Decimal; break;
                case "lower-alpha": case "lower-latin": style.ListStyle = TextMarkerStyle.LowerLatin; break;
                case "upper-alpha": case "upper-latin": style.ListStyle = TextMarkerStyle.UpperLatin; break;
                case "lower-roman": style.ListStyle = TextMarkerStyle.LowerRoman; break;
                case "upper-roman": style.ListStyle = TextMarkerStyle.UpperRoman; break;
            }
        }

        private static void SetDisplay(ComputedStyle style, string keyword)
        {
            switch (keyword)
            {
                case "none": style.Display = DisplayKind.None; break;
                case "inline": case "contents": style.Display = DisplayKind.Inline; break;
                case "inline-block": style.Display = DisplayKind.InlineBlock; break;
                case "block": case "flow-root": case "grid": case "inline-grid": style.Display = DisplayKind.Block; break;
                case "list-item": style.Display = DisplayKind.ListItem; break;
                case "flex": case "inline-flex": style.Display = DisplayKind.Flex; break;
                case "table": case "inline-table": style.Display = DisplayKind.Table; break;
                case "table-caption": style.Display = DisplayKind.Caption; break;
                case "table-row-group": case "table-header-group": case "table-footer-group": style.Display = DisplayKind.RowGroup; break;
                case "table-row": style.Display = DisplayKind.Row; break;
                case "table-cell": style.Display = DisplayKind.Cell; break;
                case "table-column": case "table-column-group": style.Display = DisplayKind.Column; break;
            }
        }

        private static void SetJustify(ref JustifyKind justify, string keyword)
        {
            switch (keyword)
            {
                case "center": justify = JustifyKind.Center; break;
                case "end": case "flex-end": case "right": justify = JustifyKind.End; break;
                case "space-between": justify = JustifyKind.SpaceBetween; break;
                case "space-around": justify = JustifyKind.SpaceAround; break;
                case "space-evenly": justify = JustifyKind.SpaceEvenly; break;
                default: justify = JustifyKind.Start; break;
            }
        }

        private void SetFlex(ComputedStyle style, string keyword)
        {
            style.FlexGrow = keyword == "auto" ? 1 : 0;
            style.FlexBasis = Length.Auto;
            int numbers = 0;
            foreach (string part in CssValue.Split(keyword, ' '))
            {
                if (CssValue.TryNumber(part, out double number))
                {
                    // The first number is flex-grow, the second flex-shrink, a third one the basis.
                    if (++numbers == 1)
                    {
                        style.FlexGrow = Math.Max(0, number);
                        style.FlexBasis = Length.Zero;
                    }
                }
                else SetSize(style, part, ref style.FlexBasis);
            }
        }

        private bool TryLength(ComputedStyle style, string value, out Length length)
            => CssValue.TryLength(value, style.FontSize, _rootFontSize, _viewport, out length) && length.Resolve(1) <= MaxLength;

        private void SetSize(ComputedStyle style, string value, ref Length size)
        {
            if (value.Equals("none", StringComparison.OrdinalIgnoreCase)) size = Length.Auto;
            else if (TryLength(style, value, out Length length)) size = length;
        }

        private void SetMargin(ComputedStyle style, string value, ref Length margin)
        {
            if (TryLength(style, value, out Length length)) margin = length;
        }

        private void SetPadding(ComputedStyle style, string value, ref Length? padding)
        {
            if (TryLength(style, value, out Length length) && !length.IsAuto) padding = length;
        }

        /// <summary>Splits "1px 2px 3px 4px" and its short forms into top, right, bottom and left.</summary>
        private static void SetSides(string value, Action<string, string> set)
        {
            List<string> parts = CssValue.Split(value, ' ');
            if (parts.Count == 0 || parts.Count > 4) return;
            set("top", parts[0]);
            set("right", parts[parts.Count > 1 ? 1 : 0]);
            set("bottom", parts[parts.Count > 2 ? 2 : 0]);
            set("left", parts[parts.Count > 3 ? 3 : parts.Count > 1 ? 1 : 0]);
        }

        /// <summary>Handles border, border-top, border-width, border-left-color and so on.</summary>
        private void SetBorder(ComputedStyle style, string property, string value)
        {
            string[] name = property.Split('-');
            string part = name[name.Length - 1];
            if (part == "radius") return; // "border-top-left-radius: 8px" is no border of 8 pixels
            if (name.Length == 2 && (part == "width" || part == "style" || part == "color"))
            {
                SetSides(value, (side, sideValue) => SetBorder(style, "border-" + side + "-" + part, sideValue));
                return;
            }
            if (name.Length == 1)
            {
                foreach (string side in new[] { "top", "right", "bottom", "left" }) SetBorder(style, "border-" + side, value);
                return;
            }

            switch (name[1])
            {
                case "left": SetBorderSide(style, ref style.BorderLeft, name, value); break;
                case "top": SetBorderSide(style, ref style.BorderTop, name, value); break;
                case "right": SetBorderSide(style, ref style.BorderRight, name, value); break;
                case "bottom": SetBorderSide(style, ref style.BorderBottom, name, value); break;
            }
        }

        private void SetBorderSide(ComputedStyle style, ref BorderSide border, string[] name, string value)
        {
            if (name.Length == 2) border = new BorderSide(BorderKind.None, null, null); // "border-top: 1px" resets what is not named
            foreach (string part in CssValue.Split(value, ' '))
            {
                if (TryBorderKind(part, out BorderKind kind)) border = border.With(kind);
                else if (TryBorderWidth(style, part, out double width)) border = border.With(width);
                else if (CssValue.TryColor(part, out Color? color)) border = border.With(color ?? Colors.Transparent);
            }
        }

        private static bool TryBorderKind(string value, out BorderKind kind)
        {
            switch (value.ToLowerInvariant())
            {
                case "none": case "hidden": kind = BorderKind.None; return true;
                case "solid": case "groove": case "ridge": case "inset": case "outset": kind = BorderKind.Solid; return true;
                case "dashed": kind = BorderKind.Dashed; return true;
                case "dotted": kind = BorderKind.Dotted; return true;
                case "double": kind = BorderKind.Double; return true;
                default: kind = BorderKind.None; return false;
            }
        }

        private bool TryBorderWidth(ComputedStyle style, string value, out double width)
        {
            width = 0;
            switch (value.ToLowerInvariant())
            {
                case "thin": width = 1; return true;
                case "medium": width = 3; return true;
                case "thick": width = 5; return true;
            }
            if (!TryLength(style, value, out Length length) || length.IsAuto || length.IsPercent) return false;
            width = Math.Min(100, length.Resolve(0));
            return true;
        }
    }
}
