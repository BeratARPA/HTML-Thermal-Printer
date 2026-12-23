using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PrintHTML.Core.Markup;

namespace PrintHTML.Core.Rendering
{
    /// <summary>Collects text, line breaks and pictures and turns them into a paragraph. White space is handled as in CSS.</summary>
    internal sealed class ParagraphBuilder
    {
        private const int TabSize = 8;
        private static readonly char[] Blanks = { ' ', '\n', '\t' };

        private readonly ComputedStyle _block;
        private readonly double _width;
        private readonly RenderResources _resources;
        private readonly CultureInfo _culture;

        private readonly List<Inline> _inlines = new List<Inline>();
        private readonly StringBuilder _text = new StringBuilder();
        private ComputedStyle? _textStyle;
        private ComputedStyle? _pendingSpace; // a blank that is printed only if something follows on the line
        private bool _lineIsEmpty = true;
        private int _lineStart;
        private int _column;
        private double _lineHeight = double.NaN;
        private bool _keepsHeight; // the line is never lower than what stands in it
        private bool _isFirst = true;
        private bool _fitsOnLine; // of text that should not wrap

        /// <param name="block">Style of the block the text stands in.</param>
        /// <param name="width">Width of the block; wide letters have to be split by hand when they do not fit.</param>
        public ParagraphBuilder(ComputedStyle block, double width, RenderResources resources, CultureInfo culture)
        {
            _block = block;
            _width = width;
            _resources = resources;
            _culture = culture;
        }

        /// <summary>True when nothing was added since the last paragraph.</summary>
        public bool IsEmpty => _inlines.Count == 0 && _text.Length == 0;

        /// <summary>True when nothing was printed on the current line yet.</summary>
        public bool IsAtLineStart => _lineIsEmpty;

        public void AddText(string text, ComputedStyle style)
        {
            bool keepSpaces = style.WhiteSpace == WhiteSpaceKind.PreWrap;
            bool keepBreaks = keepSpaces || style.WhiteSpace == WhiteSpaceKind.PreLine;
            text = style.ApplyCase(text, _culture);
            if (style.WhiteSpace == WhiteSpaceKind.NoWrap)
                _fitsOnLine = Measure(string.Join(" ", text.Split(Blanks, StringSplitOptions.RemoveEmptyEntries)), style) <= _width;
            foreach (char c in text)
            {
                if (c == '\n' && keepBreaks) AddLineBreak();
                else if (c == ' ' || c == '\n' || c == '\t')
                {
                    if (keepSpaces) Append(' ', c == '\t' ? TabSize - _column % TabSize : 1, style);
                    else if (!_lineIsEmpty) _pendingSpace ??= style;
                }
                else Append(c, 1, style);
            }
        }

        public void AddLineBreak()
        {
            EndRun();
            _inlines.Add(new LineBreak());
            StartLine();
        }

        /// <summary>Adds empty room that is no blank: a line can start with it, and a blank before it still counts.</summary>
        public void AddGap(double width)
        {
            if (width <= 0) return;
            EndRun();
            _inlines.Add(new InlineUIContainer(new Border { Width = width }));
        }

        /// <summary>Adds a picture, a code or a box that behaves like a big letter.</summary>
        public void AddObject(FrameworkElement element, ComputedStyle style)
        {
            FlushSpace();
            EndRun();
            _inlines.Add(new InlineUIContainer(element) { BaselineAlignment = style.IsInline ? style.VerticalAlign : BaselineAlignment.Baseline });
            _lineIsEmpty = false;
            _keepsHeight = true;
        }

        /// <summary>Returns the collected content and starts anew; null when there is none.</summary>
        public Paragraph? Finish()
        {
            EndRun();
            Paragraph? paragraph = Take(_inlines.Count);
            StartLine();
            return paragraph;
        }

        /// <summary>Like <see cref="Finish"/>, but the current line stays.</summary>
        public Paragraph? FinishPreviousLines()
        {
            Paragraph? paragraph = Take(_lineStart);
            _lineStart = 0;
            return paragraph;
        }

        private Paragraph? Take(int count)
        {
            if (count == 0) return null;

            List<Inline> inlines = _inlines.GetRange(0, count);
            _inlines.RemoveRange(0, count);
            // A line break ends its line. As the last thing in a paragraph it does not start another one.
            if (inlines[count - 1] is LineBreak) inlines.RemoveAt(count - 1);
            if (inlines.Count == 0) inlines.Add(new Run("\u00A0"));

            var paragraph = new Paragraph { Margin = new Thickness(0), TextAlignment = _block.TextAlign, FlowDirection = _block.Direction };
            SetFont(paragraph, _block, null);
            paragraph.Inlines.AddRange(inlines);
            if (_isFirst) paragraph.TextIndent = Indent();
            _isFirst = false;
            double lineHeight = double.IsNaN(_lineHeight) ? _block.EffectiveLineHeight : _lineHeight;
            if (lineHeight >= 0.1)
            {
                paragraph.LineHeight = lineHeight;
                // An exact line height would cut off pictures, codes and raised text.
                paragraph.LineStackingStrategy = _keepsHeight ? LineStackingStrategy.MaxHeight : LineStackingStrategy.BlockLineHeight;
            }
            if (_inlines.Count == 0)
            {
                _lineHeight = double.NaN;
                _keepsHeight = false;
            }
            return paragraph;
        }

        /// <summary>A negative indent needs a margin or padding to hang out into; without one the first letters would be cut off.</summary>
        private double Indent()
        {
            Length margin = _block.IsRightToLeft ? _block.MarginRight : _block.MarginLeft;
            Length padding = (_block.IsRightToLeft ? _block.PaddingRight : _block.PaddingLeft) ?? Length.Zero;
            return Math.Max(_block.TextIndent.ResolveSigned(_width), -margin.Resolve(_width) - padding.Resolve(_width));
        }

        private void StartLine()
        {
            _lineStart = _inlines.Count;
            _lineIsEmpty = true;
            _pendingSpace = null;
            _column = 0;
        }

        private void FlushSpace()
        {
            if (_pendingSpace == null) return;
            ComputedStyle style = _pendingSpace;
            _pendingSpace = null;
            Append(' ', 1, style);
        }

        private void Append(char c, int count, ComputedStyle style)
        {
            FlushSpace();
            if (_textStyle != style)
            {
                EndRun();
                _textStyle = style;
            }
            // Text that is too long for one line at least wraps between its words and not in the middle of them.
            _text.Append(c == ' ' && style.WhiteSpace == WhiteSpaceKind.NoWrap && _fitsOnLine ? '\u00A0' : c, count);
            _column += count;
            _lineIsEmpty = false;
        }

        private void EndRun()
        {
            if (_text.Length == 0) return;
            string text = _text.ToString();
            _text.Clear();

            ComputedStyle style = _textStyle!;
            double lineHeight = style.EffectiveLineHeight;
            if (!double.IsNaN(lineHeight)) _lineHeight = double.IsNaN(_lineHeight) ? lineHeight : Math.Max(_lineHeight, lineHeight);

            if (Math.Abs(style.Stretch - 1) < 0.01) AddRun(text, style, 1);
            else AddStretched(text, style);
        }

        private void AddRun(string text, ComputedStyle style, double scale)
        {
            var run = new Run(text);
            SetFont(run, style, _block);
            if (scale != 1) run.FontSize = Math.Max(0.1, style.FontSize * scale);
            if (style.IsRunning)
            {
                // Those of a block or a box are not meant for its text: the box draws its background itself.
                if (style.Background != null) run.Background = _resources.GetBrush(style.Background.Value);
                if (style.VerticalAlign != BaselineAlignment.Baseline)
                {
                    run.BaselineAlignment = style.VerticalAlign;
                    _keepsHeight = true;
                }
            }
            TextDecorationCollection? decorations = Decorations(style);
            if (decorations != null) run.TextDecorations = decorations;
            _inlines.Add(run);
        }

        /// <summary>WPF cannot make letters wider or narrower inside a paragraph, so every word becomes a scaled picture of itself.</summary>
        private void AddStretched(string text, ComputedStyle style)
        {
            string[] words = text.Split(' ');
            for (int i = 0; i < words.Length;)
            {
                // The words of the other writing direction run the other way. For WPF pictures have no direction, so it has to be told.
                int start = _inlines.Count, end = FindForeignEnd(words, i);
                bool rightToLeft = _block.IsRightToLeft != end > 0;
                for (int first = i; i < Math.Max(end, first + 1); i++)
                {
                    if (i > first) AddStretchedBlank(style);
                    AddStretchedWord(words[i], style);
                    // An invisible letter with a direction. Without one WPF searches the whole paragraph for it, again for every word.
                    AddRun(rightToLeft ? "\u200F" : "\u200E", style, 0);
                }
                if (end > 0) Turn(start);
                if (i < words.Length) AddStretchedBlank(style);
            }
        }

        /// <summary>Finds the end of a group of words that run against the direction of the paragraph; 0 when none starts here.</summary>
        private int FindForeignEnd(string[] words, int start)
        {
            bool? foreign = !_block.IsRightToLeft;
            int end = 0;
            for (int i = start; i < words.Length; i++)
            {
                bool? direction = IsRightToLeft(words[i]);
                if (direction == foreign) end = i + 1;
                else if (end == 0 || direction != null) break;
                else if (words[i].Any(char.IsDigit)) end = i + 1; // numbers belong to the words before them
            }
            return end;
        }

        /// <summary>The direction of the first letter, null when there is none.</summary>
        private static bool? IsRightToLeft(string word)
        {
            foreach (char c in word)
                if (char.IsLetter(c)) return (c >= '\u0590' && c <= '\u08FF') || (c >= '\uFB1D' && c <= '\uFEFC');
            return null;
        }

        /// <summary>Lets everything that was added since then run in the other direction.</summary>
        private void Turn(int start)
        {
            var span = new Span { FlowDirection = _block.IsRightToLeft ? FlowDirection.LeftToRight : FlowDirection.RightToLeft };
            span.Inlines.AddRange(_inlines.GetRange(start, _inlines.Count - start));
            _inlines.RemoveRange(start, _inlines.Count - start);
            _inlines.Add(span);
        }

        private void AddStretchedBlank(ComputedStyle style)
        {
            double width = style.Stretch;
            for (; width >= 1; width--) AddRun(" ", style, 1);
            if (width > 0.05) AddRun(" ", style, width);
        }

        private void AddStretchedWord(string word, ComputedStyle style)
        {
            _keepsHeight |= word.Length > 0;
            for (int start = 0; start < word.Length;)
            {
                // A word that is wider than the paper has to be cut, otherwise its end would be lost.
                int end = start;
                while (end < word.Length)
                {
                    int next = end + (char.IsHighSurrogate(word[end]) && end + 1 < word.Length ? 2 : 1);
                    if (end > start && Measure(word.Substring(start, next - start), style) > _width) break;
                    end = next;
                }

                var text = new TextBlock
                {
                    Text = word.Substring(start, end - start),
                    FontFamily = _resources.GetFont(style.FontFamily),
                    FontSize = style.FontSize,
                    FontWeight = style.FontWeight,
                    FontStyle = style.FontStyle,
                    Foreground = _resources.GetBrush(style.Color),
                    LayoutTransform = new ScaleTransform(style.Stretch, 1)
                };
                if (style.IsRunning && style.Background != null) text.Background = _resources.GetBrush(style.Background.Value);
                TextDecorationCollection? decorations = Decorations(style);
                if (decorations != null) text.TextDecorations = decorations;
                _inlines.Add(new InlineUIContainer(text) { BaselineAlignment = style.IsRunning ? style.VerticalAlign : BaselineAlignment.Baseline });
                start = end;
            }
        }

        private static double Measure(string text, ComputedStyle style)
            => FontMetrics.Measure(text, style.FontFamily, style.FontSize, style.FontWeight, style.FontStyle) * style.Stretch;

        /// <summary>Sets the font properties that differ from the surrounding element.</summary>
        private void SetFont(TextElement element, ComputedStyle style, ComputedStyle? outer)
        {
            if (style.FontFamily != outer?.FontFamily) element.FontFamily = _resources.GetFont(style.FontFamily);
            if (style.FontSize != outer?.FontSize) element.FontSize = style.FontSize;
            if (style.FontWeight != outer?.FontWeight) element.FontWeight = style.FontWeight;
            if (style.FontStyle != outer?.FontStyle) element.FontStyle = style.FontStyle;
            if (style.Color != outer?.Color) element.Foreground = _resources.GetBrush(style.Color);
        }

        private static TextDecorationCollection? Decorations(ComputedStyle style)
        {
            if (!style.Underline && !style.Overline && !style.LineThrough) return null;
            var decorations = new TextDecorationCollection();
            if (style.Underline) decorations.Add(TextDecorations.Underline);
            if (style.Overline) decorations.Add(TextDecorations.OverLine);
            if (style.LineThrough) decorations.Add(TextDecorations.Strikethrough);
            decorations.Freeze();
            return decorations;
        }
    }
}
