using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using PrintHTML.Core.Markup;

namespace PrintHTML.Core.Rendering
{
    /// <summary>
    /// A place that takes blocks one below the other: the paper, a box, a list item or a table cell.
    /// It joins vertical margins like CSS does. WPF would do that too, but it repeats a margin after every table that follows.
    /// </summary>
    internal sealed class Flow
    {
        /// <summary>What WPF needs for one level of nesting, in KB of stack (rounded up, see RobustnessTests).</summary>
        public const int BoxStack = 5, ListStack = 9, TableStack = 11, InlineBoxStack = 7;

        private const int MaxStack = 256; // a normal thread has 1024, and the program around needs some of it

        private readonly int _stack;
        private BlockCollection? _blocks;
        private double _space; // printed only if something follows

        private Flow(Flow? parent, int stack, BlockCollection? blocks, ComputedStyle style, double width, bool canCut, ParagraphBuilder text)
        {
            Parent = parent;
            _stack = stack;
            _blocks = blocks;
            Style = style;
            Width = width;
            CanCut = canCut;
            Text = text;
        }

        /// <summary>The paper itself.</summary>
        public static Flow Paper(BlockCollection blocks, ComputedStyle style, double width, ParagraphBuilder text)
            => new Flow(null, 0, blocks, style, width, true, text);

        /// <summary>A cell or list item. The paper cannot be cut in the middle of it.</summary>
        /// <param name="outside">The flow that holds the table or list.</param>
        /// <param name="stack">The cost of the table or list, for example <see cref="TableStack"/>.</param>
        /// <param name="mirrorsMargins">True in tables that start at the right, see <see cref="MirrorsMargins"/>.</param>
        public static Flow Cell(Flow outside, int stack, BlockCollection blocks, ComputedStyle style, double width, ParagraphBuilder text, bool mirrorsMargins = false)
            => new Flow(null, outside._stack + stack, blocks, style, width, false, text) { MirrorsMargins = mirrorsMargins };

        /// <summary>A block inside another one. Without a box it only brings its own style for the text.</summary>
        public static Flow Inside(Flow parent, Section? box, ComputedStyle style, double width, ParagraphBuilder text)
            => new Flow(parent, parent._stack + (box == null ? 0 : BoxStack), null, style, width, parent.CanCut, text)
            {
                Box = box,
                MirrorsMargins = box == null && parent.MirrorsMargins
            };

        public Flow? Parent { get; }

        /// <summary>
        /// False when too many boxes, lists and tables lie around this flow. WPF lays them out with nested calls, and a stack overflow would end
        /// the whole program without a message. What lies deeper is printed without them, one thing below the other.
        /// </summary>
        public bool CanNest => _stack < MaxStack;

        /// <summary>Style for text that stands directly in this flow.</summary>
        public ComputedStyle Style { get; }

        public double Width { get; }
        public bool CanCut { get; }

        /// <summary>True when WPF exchanges the left and right margin of the boxes in here.</summary>
        public bool MirrorsMargins { get; private set; }

        /// <summary>The paragraph that is being written.</summary>
        public ParagraphBuilder Text { get; }

        /// <summary>True inside a box in a line of text. There is only room for one paragraph, blocks would be lost.</summary>
        public bool IsInlineBox { get; set; }

        /// <summary>The texts, pictures and boxes of the current line that nobody has measured yet.</summary>
        public List<HtmlNode> Line { get; } = new List<HtmlNode>();

        /// <summary>The width of the longest word in the measured part of the current line.</summary>
        public double LongestWord { get; set; }

        /// <summary>Floating elements that belong to the current line.</summary>
        public List<HtmlNode> Floats { get; } = new List<HtmlNode>();

        /// <summary>The width of the floats, each with a blank beside it.</summary>
        public double FloatWidth { get; set; }

        /// <summary>The height that is left beside the floats for more lines.</summary>
        public double FloatRoom { get; set; }

        /// <summary>True when the last thing was a row of boxes. It ends its line, so a line break behind it has nothing to do.</summary>
        public bool EndsWithBoxes { get; set; }

        /// <summary>The element with indents, borders, padding and background around this flow, if it needs one.</summary>
        public Section? Box { get; private set; }

        /// <summary>A dashed or dotted line that closes the box.</summary>
        public BorderSide BottomRule { get; set; }

        /// <summary>Borders and padding keep the margins of the content inside.</summary>
        public bool IsClosedAtTop { get; set; }

        public bool IsClosedAtBottom { get; set; }

        /// <summary>True until the first block arrives.</summary>
        public bool IsEmpty { get; private set; } = true;

        /// <summary>Forgets what stood in the line before.</summary>
        public void StartLine()
        {
            Line.Clear();
            LongestWord = 0;
        }

        public void Add(Block block)
        {
            EndsWithBoxes = false;
            if (Box != null && _blocks == null)
            {
                Parent!.Add(Box);
                _blocks = Box.Blocks;
            }

            if (_blocks == null) Parent!.Add(block);
            else
            {
                // No margin at the beginning of the paper or of a cell.
                if (_space > 0 && (!IsEmpty || IsClosedAtTop)) _blocks.Add(CreateSpace(_space));
                _space = 0;
                _blocks.Add(block);
            }
            IsEmpty = false;
        }

        /// <summary>Leaves room before the next block. The larger of two margins counts, not their sum.</summary>
        public void AddSpace(double height)
        {
            bool passOn = Parent != null && (Box == null || (IsEmpty && !IsClosedAtTop));
            if (passOn) Parent!.AddSpace(height);
            else _space = Math.Max(_space, height);
        }

        /// <summary>Ends a block inside another one.</summary>
        public void Close(double marginBottom)
        {
            if (Box != null && !IsEmpty)
            {
                if (_space > 0 && IsClosedAtBottom) _blocks!.Add(CreateSpace(_space));
                else marginBottom = Math.Max(marginBottom, _space);
            }
            Parent!.AddSpace(marginBottom);
        }

        /// <summary>Continues on new paper after a cut.</summary>
        public void StartOver(BlockCollection? blocks)
        {
            _blocks = blocks;
            _space = 0;
            IsEmpty = true;
            if (Box == null) return;
            Box = new Section
            {
                Margin = Box.Margin,
                BorderThickness = Box.BorderThickness,
                BorderBrush = Box.BorderBrush,
                Padding = Box.Padding,
                Background = Box.Background
            };
        }

        public static Block CreateSpace(double height) => new BlockUIContainer(new Border { Height = height }) { Margin = new Thickness(0) };
    }
}
