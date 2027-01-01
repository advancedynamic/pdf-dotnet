using System;
using System.Collections.Generic;
using System.Linq;

namespace PdfLib.Html
{
    /// <summary>An element with its styles, or a text.</summary>
    internal sealed class HtmlElement
    {
        /// <summary>Tag name of a text.</summary>
        public const string Text = "text";

        /// <summary>Tag name of a page number. HTML can not contain it.</summary>
        public const string Counter = "::counter";

        /// <summary>Attribute with the marker of a list item that is not numbered by its list. HTML can not contain it.</summary>
        public const string Marker = "::marker";

        private static readonly HashSet<string> Blocks = new HashSet<string>(
            ("div p h1 h2 h3 h4 h5 h6 ul ol li table tr blockquote pre hr header footer section article nav aside figure " +
            "figcaption main address dl dt dd form fieldset legend details summary center caption hgroup dialog search").Split(' '),
            StringComparer.Ordinal);

        private static readonly Dictionary<string, string> Nothing = new Dictionary<string, string>();

        private static readonly List<HtmlElement> NoChildren = new List<HtmlElement>();

        private Dictionary<string, string>? _attributes;
        private List<HtmlElement>? _children;

        public HtmlElement(string tag, string content = "")
        {
            Tag = tag;
            Content = content;
        }

        public string Tag { get; }

        /// <summary>Gets the text, the source of an image, or the kind of a counter.</summary>
        public string Content { get; }

        public HtmlElement? Parent { get; private set; }

        /// <summary>Gets the children, which must only be changed with <see cref="Add"/>.</summary>
        public List<HtmlElement> Children => _children ?? NoChildren;

        /// <summary>Gets or sets the declarations, without shorthands.</summary>
        public Dictionary<string, string> Styles { get; set; } = Nothing;

        public bool IsText => Tag == Text;

        public bool IsBlock => Blocks.Contains(Tag);

        public bool IsImage => Tag == "img";

        public bool IsHeading => Tag.Length == 2 && Tag[0] == 'h' && Tag[1] >= '1' && Tag[1] <= '6';

        public bool IsTableCell => Tag == "td" || Tag == "th";

        /// <summary>Gets the address of a link.</summary>
        public string? Href
        {
            get
            {
                var href = Tag == "a" ? Css.Trim(GetAttribute("href") ?? "") : "";
                return href.Length == 0 ? null : href;
            }
        }

        /// <summary>Gets the number of columns, from 1 to 1000.</summary>
        public int Colspan => Math.Max(1, Math.Min(1000, Css.ParseInteger(GetAttribute("colspan"))));

        /// <summary>Gets the number of rows, from 1 to 65534.</summary>
        public int Rowspan => Math.Max(1, Math.Min(65534, Css.ParseInteger(GetAttribute("rowspan"))));

        /// <summary>Gets the text of the element and everything in it.</summary>
        public string TextContent => IsText ? Content : string.Concat(Children.Select(child => child.TextContent));

        public void Add(HtmlElement child)
        {
            child.Parent = this;
            (_children ??= new List<HtmlElement>()).Add(child);
        }

        public string? GetAttribute(string name) =>
            _attributes != null && _attributes.TryGetValue(name, out var value) ? value : null;

        public void SetAttribute(string name, string value) =>
            (_attributes ??= new Dictionary<string, string>(StringComparer.Ordinal))[name] = value;
    }
}
