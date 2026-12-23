using System;
using System.Collections.Generic;

namespace PrintHTML.Core.Markup
{
    /// <summary>An element or a piece of text in the parsed receipt.</summary>
    internal sealed class HtmlNode
    {
        private const string TextName = "#text";
        private Dictionary<string, string>? _attributes;
        private string[]? _classes;

        public HtmlNode(string name) { Name = name; }

        public static HtmlNode CreateText(string text) => new HtmlNode(TextName) { Text = text };

        /// <summary>Tag name in lower case.</summary>
        public string Name { get; }

        /// <summary>Decoded text; only set for text nodes.</summary>
        public string Text { get; private set; } = "";

        public bool IsText => Name == TextName;

        /// <summary>True for text that consists of blanks and line breaks only. A &amp;nbsp; is not blank.</summary>
        public bool IsBlankText
        {
            get
            {
                if (!IsText) return false;
                foreach (char c in Text)
                    if (c != ' ' && c != '\n' && c != '\t') return false;
                return true;
            }
        }

        public HtmlNode? Parent { get; private set; }

        public List<HtmlNode> Children { get; } = new List<HtmlNode>();

        // The next four are set for the whole tree by StyleResolver.

        public ComputedStyle Style { get; set; } = ComputedStyle.Default;

        /// <summary>Position among the elements of the parent, starting at 1.</summary>
        public int ElementIndex { get; set; }

        /// <summary>Number of elements in the parent, this one included.</summary>
        public int SiblingCount { get; set; }

        public HtmlNode? PreviousElement { get; set; }

        public bool HasClass(string name)
        {
            _classes ??= (this["class"] ?? "").Split(new[] { ' ', '\t', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string own in _classes)
                if (own.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Attribute value, or null when the attribute is missing.</summary>
        public string? this[string attribute]
        {
            get => _attributes != null && _attributes.TryGetValue(attribute, out string? value) ? value : null;
            set
            {
                _attributes ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (value == null) _attributes.Remove(attribute);
                else _attributes[attribute] = value;
            }
        }

        public HtmlNode Append(HtmlNode child)
        {
            child.Parent = this;
            Children.Add(child);
            return child;
        }

        /// <summary>A copy with the same attributes but without children.</summary>
        public HtmlNode CloneShallow()
        {
            var clone = new HtmlNode(Name);
            if (_attributes != null) clone._attributes = new Dictionary<string, string>(_attributes, StringComparer.OrdinalIgnoreCase);
            return clone;
        }
    }
}
