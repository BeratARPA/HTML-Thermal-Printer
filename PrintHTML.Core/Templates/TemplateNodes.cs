using System.Collections.Generic;

namespace PrintHTML.Core.Templates
{
    /// <summary>A part of a parsed template.</summary>
    internal abstract class TemplateNode(int position)
    {
        /// <summary>Index in the template, for error messages.</summary>
        public int Position { get; } = position;
    }

    internal sealed class TextNode(int position, string text) : TemplateNode(position)
    {
        public string Text { get; set; } = text;
    }

    /// <summary><c>{{path:format}}</c>, or <c>{{{path:format}}}</c> without escaping.</summary>
    internal sealed class ValueNode(int position, TemplatePath path, string? format, bool raw) : TemplateNode(position)
    {
        public TemplatePath Path { get; } = path;

        public string? Format { get; } = format;

        public bool Raw { get; } = raw;
    }

    /// <summary>Everything from <c>{{#name}}</c> to <c>{{/name}}</c>. The first branch that applies is printed.</summary>
    internal sealed class BlockNode(int position, string name) : TemplateNode(position)
    {
        /// <summary>What the closing tag has to repeat.</summary>
        public string Name { get; } = name;

        /// <summary>The block itself, followed by its <c>{{else if}}</c> and <c>{{else}}</c> parts.</summary>
        public List<TemplateBranch> Branches { get; } = new List<TemplateBranch>();
    }

    internal enum BranchKind { If, Unless, Each, Section }

    /// <summary>A part of a block and the condition that decides whether it is printed.</summary>
    internal sealed class TemplateBranch(int position, BranchKind kind, TemplateCondition condition) : TemplateNode(position)
    {
        public BranchKind Kind { get; } = kind;

        public TemplateCondition Condition { get; } = condition;

        public List<TemplateNode> Nodes { get; } = new List<TemplateNode>();
    }
}
