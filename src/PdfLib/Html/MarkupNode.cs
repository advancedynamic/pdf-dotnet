using System;
using System.Collections.Generic;

namespace PdfLib.Html
{
    /// <summary>An element or a text in a parsed HTML document.</summary>
    internal sealed class MarkupNode
    {
        private static readonly List<MarkupNode> NoChildren = new List<MarkupNode>();

        private List<KeyValuePair<string, string>>? _attributes;
        private List<MarkupNode>? _children;
        private string[]? _classes;

        private MarkupNode(string name, string text)
        {
            Name = name;
            Text = text;
        }

        /// <summary>Gets the tag name in lower case, which is empty for text.</summary>
        public string Name { get; }

        public string Text { get; private set; }

        public bool IsText => Name.Length == 0;

        public MarkupNode? Parent { get; private set; }

        /// <summary>Gets the children, which must only be changed with <see cref="Add"/>.</summary>
        public List<MarkupNode> Children => _children ?? NoChildren;

        /// <summary>
        /// Gets or sets the place among the siblings and those of the same type, from both ends.
        /// </summary>
        public int[]? Positions { get; set; }

        /// <summary>Gets the names in the class attribute.</summary>
        public string[] Classes
        {
            get
            {
                if (_classes == null)
                {
                    var value = GetAttribute("class") ?? "";
                    _classes = Css.Words(value.Length > 2048 ? value.Substring(0, 2048) : value);
                }
                return _classes;
            }
        }

        public static MarkupNode CreateElement(string name) => new MarkupNode(name, "");

        public void Add(MarkupNode child)
        {
            child.Parent = this;
            (_children ??= new List<MarkupNode>()).Add(child);
        }

        public void AddText(string text)
        {
            if (text.Length == 0)
                return;
            var last = Children.Count > 0 ? Children[Children.Count - 1] : null;
            // Text is only divided by markup that is dropped, which is rare.
            if (last != null && last.IsText)
                last.Text += text;
            else
                Add(new MarkupNode("", text));
        }

        /// <summary>Moves all children to another node.</summary>
        public void MoveChildrenTo(MarkupNode other)
        {
            var children = Children;
            _children = null;
            foreach (var child in children)
                other.Add(child);
        }

        public string? GetAttribute(string name)
        {
            if (_attributes != null)
            {
                foreach (var attribute in _attributes)
                {
                    if (string.Equals(attribute.Key, name, StringComparison.Ordinal))
                        return attribute.Value;
                }
            }

            return null;
        }

        /// <summary>Adds an attribute. The first one of a name counts.</summary>
        public void AddAttribute(string name, string value)
        {
            if (GetAttribute(name) == null)
                (_attributes ??= new List<KeyValuePair<string, string>>()).Add(new KeyValuePair<string, string>(name, value));
        }
    }
}
