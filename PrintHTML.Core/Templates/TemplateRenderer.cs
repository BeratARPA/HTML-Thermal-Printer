using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace PrintHTML.Core.Templates
{
    /// <summary>Prints a parsed template with its data.</summary>
    internal sealed class TemplateRenderer
    {
        // A hostile template must not run forever. Everything that takes time is paid from one budget:
        // 1 for a character of output or a compared name, 5 for a part of the template, and 20 for a step of a loop.
        private const int Part = 5, LoopStep = 20;
        private int _budget = 20_000_000;

        private readonly string _template;
        private readonly CultureInfo _culture;
        private readonly TemplateData _data;
        private readonly DateTime _now = DateTime.Now; // the same everywhere on the receipt
        private readonly StringBuilder _output = new StringBuilder();
        private object? _root;
        private int _position; // of the current tag, for error messages

        public TemplateRenderer(string template, CultureInfo culture)
        {
            _template = template;
            _culture = culture;
            _data = new TemplateData(Spend);
        }

        /// <exception cref="TemplateException">A value cannot be printed, or the template runs too long.</exception>
        public string Render(List<TemplateNode> nodes, object? data)
        {
            try
            {
                _root = _data.ToPlain(data);
                RenderNodes(nodes, new Scope(_root, null));
            }
            catch (Exception ex) when (!(ex is TemplateException))
            {
                // A wrong format, or an error in the code behind the data (properties, queries, ToString).
                Exception cause = (ex as TargetInvocationException)?.InnerException ?? ex;
                throw Error("This value cannot be printed: " + cause.Message, cause);
            }
            return _output.ToString();
        }

        private void RenderNodes(List<TemplateNode> nodes, Scope scope)
        {
            foreach (TemplateNode node in nodes)
            {
                Enter(node);
                switch (node)
                {
                    case TextNode text: Write(text.Text); break;
                    case ValueNode value: RenderValue(value, scope); break;
                    case BlockNode block:
                        foreach (TemplateBranch branch in block.Branches)
                        {
                            if (RenderBranch(branch, scope)) break;
                        }
                        break;
                }
            }
        }

        /// <summary>Pays for a part of the template and remembers its position for error messages.</summary>
        private void Enter(TemplateNode part)
        {
            _position = part.Position;
            Spend(Part);
        }

        private void RenderValue(ValueNode node, Scope scope)
        {
            Spend(node.Format?.Length ?? 0);
            string text = TemplateValue.Format(Find(node.Path, scope), node.Format, _culture);
            Write(node.Raw ? text : TemplateValue.Escape(text));
        }

        /// <summary>Returns false when the branch does not apply, so that the next one has to be tried.</summary>
        private bool RenderBranch(TemplateBranch branch, Scope scope)
        {
            Enter(branch);
            object? value = Evaluate(branch.Condition, scope);
            bool isSection = branch.Kind == BranchKind.Section;
            if (branch.Kind == BranchKind.Each || (isSection && _data.IsList(value))) return RenderLoop(branch, value, scope);
            if (_data.IsTrue(value) == (branch.Kind == BranchKind.Unless)) return false;

            // The value of a section is the scope of its content, but a plain "true" only switches the content on.
            RenderNodes(branch.Nodes, isSection && !(value is bool) ? new Scope(value, scope) : scope);
            return true;
        }

        private bool RenderLoop(TemplateBranch branch, object? list, Scope scope)
        {
            using IEnumerator<KeyValuePair<object?, object?>> items = _data.Items(list).GetEnumerator();
            if (!items.MoveNext()) return false;
            bool isLast = false;
            for (int index = 0; !isLast; index++)
            {
                _position = branch.Position;
                Spend(LoopStep);
                KeyValuePair<object?, object?> item = items.Current;
                isLast = !items.MoveNext();
                RenderNodes(branch.Nodes, new Scope(item.Value, scope, index, isLast, item.Key));
            }
            return true;
        }

        /// <summary>Returns true or false for a comparison, and the value itself when there is nothing to compare.</summary>
        private object? Evaluate(TemplateCondition condition, Scope scope)
        {
            object? left = Read(condition.Left, scope);
            if (condition.Operator == null) return left;
            object? right = Read(condition.Right, scope);
            if (left is string text) Spend(text.Length / 100); // comparing is fast, but not for free
            int? order = TemplateValue.Compare(left, right);
            switch (condition.Operator)
            {
                case "==": return order == 0;
                case "!=": return order != 0;
                case ">": return order > 0;
                case ">=": return order >= 0;
                case "<": return order < 0;
                default: return order <= 0;
            }
        }

        private object? Read(object? value, Scope scope) => value is TemplatePath path ? Find(path, scope) : value;

        /// <summary>Returns null when there is no such value.</summary>
        private object? Find(TemplatePath path, Scope scope)
        {
            Scope? start = scope;
            for (int i = 0; i < path.Up && start != null; i++) start = start.Parent;
            if (start == null) return null;

            object? value = path.IsVariable ? FindVariable(path.Head, start) : FindName(path.Head, start);
            foreach (string name in path.Rest) _data.TryGet(value, name, out value);
            return value is DBNull ? null : value;
        }

        private object? FindVariable(string name, Scope scope)
        {
            if (name == "." || name == "this") return scope.Value;
            if (name == "@root") return _root;

            Scope? loop = scope;
            while (loop != null && loop.Index < 0) loop = loop.Parent;
            if (loop == null) return null;
            switch (name)
            {
                case "@index": return loop.Index;
                case "@number": return loop.Index + 1;
                case "@first": return loop.Index == 0;
                case "@last": return loop.IsLast;
                default: return loop.Key;
            }
        }

        private object? FindName(string name, Scope scope)
        {
            for (Scope? current = scope; current != null; current = current.Parent)
            {
                if (_data.TryGet(current.Value, name, out object? value, inScope: true)) return value;
            }
            return name.Equals("now", StringComparison.OrdinalIgnoreCase) ? _now : null;
        }

        private void Write(string text)
        {
            Spend(text.Length);
            _output.Append(text);
        }

        private void Spend(int work)
        {
            _budget -= work;
            if (_budget < 0) throw Error("The template runs too long: the limit is about a million loop steps or 20 million characters");
        }

        private TemplateException Error(string message, Exception? innerException = null)
            => TemplateException.At(_template, _position, message, innerException);

        /// <summary>A value whose names can be used without a path. The index is -1 outside of loops.</summary>
        private sealed class Scope(object? value, Scope? parent, int index = -1, bool isLast = false, object? key = null)
        {
            public object? Value { get; } = value;

            public Scope? Parent { get; } = parent;

            public int Index { get; } = index;

            public bool IsLast { get; } = isLast;

            public object? Key { get; } = key;
        }
    }
}
