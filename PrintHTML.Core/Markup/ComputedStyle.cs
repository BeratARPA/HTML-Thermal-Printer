using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace PrintHTML.Core.Markup
{
    internal enum DisplayKind { Inline, InlineBlock, Block, ListItem, Flex, Table, Caption, RowGroup, Row, Cell, Column, None }
    internal enum WhiteSpaceKind { Normal, NoWrap, PreWrap, PreLine }
    internal enum BorderKind { None, Solid, Dashed, Dotted, Double }
    internal enum FloatKind { None, Left, Right }
    internal enum JustifyKind { Start, Center, End, SpaceBetween, SpaceAround, SpaceEvenly }
    internal enum CaseKind { None, Upper, Lower, Capitalize }

    /// <summary>A CSS length whose font-relative units are already pixels; only percentages wait for the layout.</summary>
    internal readonly struct Length
    {
        private readonly double _value;

        private Length(double value, bool percent, bool auto)
        {
            _value = value;
            IsPercent = percent;
            IsAuto = auto;
        }

        public static readonly Length Auto = new Length(0, false, true);
        public static readonly Length Zero = new Length(0, false, false);
        public static Length Pixels(double value) => new Length(value, false, false);
        public static Length Percent(double value) => new Length(value, true, false);

        public bool IsAuto { get; }
        public bool IsPercent { get; }

        /// <summary>The length in pixels; percentages count from <paramref name="basis"/>, auto is 0. Never negative.</summary>
        public double Resolve(double basis) => Math.Max(0, ResolveSigned(basis));

        /// <summary>For text-indent, which is negative when the first line begins to the left of the others.</summary>
        public double ResolveSigned(double basis) => IsPercent ? _value * basis / 100 : _value;
    }

    internal readonly struct BorderSide
    {
        private const double Medium = 3;
        private readonly double? _width;

        public BorderSide(BorderKind kind, double? width, Color? color)
        {
            Kind = kind;
            _width = width;
            Color = color;
        }

        public BorderKind Kind { get; }

        /// <summary>Width in pixels, 0 when there is no border.</summary>
        public double Width => Kind == BorderKind.None ? 0 : _width ?? Medium;

        /// <summary>Null means the text color.</summary>
        public Color? Color { get; }

        public bool IsVisible => Width > 0;

        /// <summary>WPF draws solid borders only; the others need lines of their own. A thin double line looks like a solid one.</summary>
        public bool IsPattern => Kind == BorderKind.Dashed || Kind == BorderKind.Dotted ? IsVisible : Kind == BorderKind.Double && Width >= 2;

        public BorderSide With(BorderKind kind) => new BorderSide(kind, _width, Color);
        public BorderSide With(double width) => new BorderSide(Kind, width, Color);
        public BorderSide With(Color? color) => new BorderSide(Kind, _width, color);
    }

    /// <summary>The final style of one element.</summary>
    internal sealed class ComputedStyle
    {
        public static readonly ComputedStyle Default = new ComputedStyle();

        // Inherited by child elements
        public string FontFamily = "Consolas";
        public double FontSize = 12;
        public FontWeight FontWeight = FontWeights.Normal;
        public FontStyle FontStyle = FontStyles.Normal;
        public Color Color = Colors.Black;
        public TextAlignment TextAlign = TextAlignment.Left;   // as in WPF, "left" is the side where the text starts
        public Length TextIndent;                              // of the first line
        public bool CenterBlocks;                              // <center> also centers tables and boxes, text-align: center does not
        public FlowDirection Direction = FlowDirection.LeftToRight;
        public double LineHeight = double.NaN;                 // pixels; NaN = decided by the font
        public double LineHeightFactor = double.NaN;           // multiplied by the font size of each element; wins over LineHeight
        public WhiteSpaceKind WhiteSpace;
        public CaseKind TextTransform;
        public CultureInfo? Language;                          // from the lang attribute; null = the language of the receipt
        public TextMarkerStyle ListStyle = TextMarkerStyle.Disc;
        public double Stretch = 1;                             // horizontal scale of the characters
        public bool Underline, Overline, LineThrough;
        public Dictionary<string, string>? Variables;          // custom properties; shared with the parent, never changed in place

        // Inherited only inside a line of text
        public Color? Background;
        public BaselineAlignment VerticalAlign = BaselineAlignment.Baseline;

        // Not inherited
        public DisplayKind Display;
        public Length MarginLeft, MarginTop, MarginRight, MarginBottom;
        public Length? PaddingLeft, PaddingTop, PaddingRight, PaddingBottom;

        /// <summary>True when lines, lists and table columns start at the right.</summary>
        public bool IsRightToLeft => Direction == FlowDirection.RightToLeft;
        public BorderSide BorderLeft, BorderTop, BorderRight, BorderBottom;
        public Length Width = Length.Auto, MinWidth, MaxWidth = Length.Auto, Height = Length.Auto;
        public bool FitsContent;                               // width: fit-content
        public bool CollapseBorders;
        public double BorderSpacing;
        public FloatKind Float;
        public double Right;                                   // of a float that the author has placed: its distance to the right edge
        public bool Clear;
        public JustifyKind Justify;
        public JustifyKind AlignItems;                         // only of a flex column; Start also stands for the default, which fills the width
        public bool FlexColumn, FlexWrap;
        public double FlexGrow;
        public Length FlexBasis = Length.Auto;
        public double Gap;
        public string? GridColumns;
        public int GridSpan = 1;                               // 0 = the whole row
        public bool BreakBefore, BreakAfter;

        /// <summary>Line height in pixels, NaN when the font decides.</summary>
        public double EffectiveLineHeight => double.IsNaN(LineHeightFactor) ? LineHeight : LineHeightFactor * FontSize;

        public bool IsInline => Display == DisplayKind.Inline || Display == DisplayKind.InlineBlock;
        public bool IsTablePart => Display >= DisplayKind.Caption && Display <= DisplayKind.Column;

        public bool HasBorder => BorderLeft.IsVisible || BorderTop.IsVisible || BorderRight.IsVisible || BorderBottom.IsVisible;

        /// <summary>
        /// True for an inline element whose text simply runs on in the line. One with a border, or with a background that is larger than
        /// the text, becomes a small box.
        /// </summary>
        public bool IsRunning => Display == DisplayKind.Inline && !HasBorder
            && (Background == null || (PaddingLeft ?? Length.Zero).Resolve(1) + (PaddingRight ?? Length.Zero).Resolve(1) == 0);

        /// <summary>Applies text-transform.</summary>
        public string ApplyCase(string text, CultureInfo culture)
        {
            switch (TextTransform)
            {
                case CaseKind.Upper: return ToUpper(text, Language ?? culture);
                case CaseKind.Lower: return (Language ?? culture).TextInfo.ToLower(text).Replace('\u0130', 'i');
                case CaseKind.Capitalize:
                    var result = new StringBuilder(text.Length);
                    for (int i = 0; i < text.Length; i++)
                        result.Append(i == 0 || char.IsWhiteSpace(text[i - 1]) ? ToUpper(text[i].ToString(), Language ?? culture) : text[i].ToString());
                    return result.ToString();
                default: return text;
            }
        }

        // Outside of Turkish, .NET leaves the dotless i and the dotted I as they are.
        private static string ToUpper(string text, CultureInfo culture) => culture.TextInfo.ToUpper(text).Replace('\u0131', 'I');

        /// <summary>The style an element starts with: inherited values from the parent, defaults for the rest.</summary>
        public static ComputedStyle Inherit(ComputedStyle parent)
        {
            var style = new ComputedStyle
            {
                FontFamily = parent.FontFamily,
                FontSize = parent.FontSize,
                FontWeight = parent.FontWeight,
                FontStyle = parent.FontStyle,
                Color = parent.Color,
                TextAlign = parent.TextAlign,
                TextIndent = parent.TextIndent,
                CenterBlocks = parent.CenterBlocks,
                Direction = parent.Direction,
                LineHeight = parent.LineHeight,
                LineHeightFactor = parent.LineHeightFactor,
                WhiteSpace = parent.WhiteSpace,
                TextTransform = parent.TextTransform,
                Language = parent.Language,
                ListStyle = parent.ListStyle,
                Stretch = parent.Stretch,
                Underline = parent.Underline,
                Overline = parent.Overline,
                LineThrough = parent.LineThrough,
                Variables = parent.Variables
            };
            if (parent.IsRunning)
            {
                // <mark>one <b>two</b></mark>: the background lies behind the inner element as well.
                style.Background = parent.Background;
                style.VerticalAlign = parent.VerticalAlign;
            }
            return style;
        }
    }
}
