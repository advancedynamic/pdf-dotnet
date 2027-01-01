using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using PdfLib.Exception;

namespace PdfLib.Html
{
    /// <summary>
    /// Parses HTML into elements with their styles. Nothing is loaded while parsing. External style sheets and scripts
    /// are ignored.
    /// </summary>
    internal sealed class HtmlParser
    {
        private const int MaxLength = 10_000_000;
        private const int MaxTextLength = 5_000_000;
        private const int MaxElements = 100_000;

        private static readonly HashSet<string> Skipped = new HashSet<string>(
            ("script style head meta link title base template iframe object embed applet svg math canvas video audio select " +
            "input datalist").Split(' '), StringComparer.Ordinal);

        private static readonly string[] Attributes =
        {
            "href", "src", "width", "height", "alt", "colspan", "rowspan", "start", "value", "border", "cellpadding",
        };

        /// <summary>Other styles are drawn as solid lines. This has to be above the list that uses it.</summary>
        private static readonly string[] BorderStyles = { "none", "hidden", "solid", "dashed", "dotted", "inherit", "initial" };

        /// <summary>Properties that have no effect, with the values that do not need one.</summary>
        private static readonly Dictionary<string, string[]> Unsupported = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["float"] = new[] { "none", "left", "right" },
            ["position"] = new[] { "static", "relative", "absolute", "fixed" },
            ["display"] = ("none inline block list-item flow-root inline-block table inline-table table-row table-cell " +
                "table-caption table-header-group table-row-group table-footer-group table-column table-column-group " +
                "inherit initial").Split(' '),
            ["transform"] = new[] { "none" },
            ["word-spacing"] = new[] { "normal", "0", "0px" },
            ["box-shadow"] = new[] { "none" },
            ["background-image"] = new[] { "none" },
            ["column-count"] = new[] { "auto", "1" },
            ["writing-mode"] = new[] { "horizontal-tb" },
            ["min-width"] = new[] { "auto", "0", "0px" },
            ["max-width"] = new[] { "none", "100%" },
            ["min-height"] = new[] { "auto", "0", "0px" },
            ["max-height"] = new[] { "none", "100%" },
            ["border-top-style"] = BorderStyles,
            ["border-right-style"] = BorderStyles,
            ["border-bottom-style"] = BorderStyles,
            ["border-left-style"] = BorderStyles,
        };

        private readonly string _html;
        private readonly StyleSheet _styleSheet;
        private readonly List<string> _unsupported = new List<string>();
        private readonly List<string> _warnings = new List<string>();
        private int _count;
        private int _textLength;

        /// <param name="html">The document, or a part of one.</param>
        /// <param name="media">Media type for "@media" rules.</param>
        public HtmlParser(string html, string media = "print")
        {
            _html = html;
            _styleSheet = new StyleSheet(media);
        }

        /// <summary>Gets the styles of the html and body elements. Available after <see cref="Parse"/>.</summary>
        public Dictionary<string, string> RootStyles { get; private set; } = new Dictionary<string, string>();

        /// <summary>Gets the declarations of "@page". Available after <see cref="Parse"/>.</summary>
        public Dictionary<string, string> PageStyles => _styleSheet.PageStyles;

        /// <summary>Gets messages about styles that are not supported. Available after <see cref="Parse"/>.</summary>
        public IReadOnlyList<string> Warnings => _warnings;

        /// <summary>Gets the title of the document, or null. Available after <see cref="Parse"/>.</summary>
        public string? Title { get; private set; }

        /// <summary>Parses the HTML and returns its elements. It can be called once.</summary>
        /// <exception cref="ConversionException">The HTML is too large or nested too deeply.</exception>
        public List<HtmlElement> Parse()
        {
            if (_html.Length > MaxLength)
                throw new ConversionException("The HTML has more than " + MaxLength + " characters");

            var (root, body) = MarkupParser.Parse(_html.Replace("\0", "").TrimStart('\uFEFF'));
            ReadHead(root);

            RootStyles = GetStyles(root);
            if (body != root)
                Css.Replace(RootStyles, GetStyles(body));

            var elements = ParseChildren(body, true);
            if (_unsupported.Count > 0)
                _warnings.Add("CSS without effect: " + string.Join(", ", _unsupported));
            if (_styleSheet.Ignored.Count > 0)
                _warnings.Add("CSS rules without effect: " + string.Join(", ", _styleSheet.Ignored));

            return elements;
        }

        private void ReadHead(MarkupNode node)
        {
            foreach (var child in node.Children)
            {
                if (child.Name == "style")
                {
                    var css = string.Concat(child.Children.Select(text => text.Text));
                    FindFunctions(css);
                    _styleSheet.Add(css, child.GetAttribute("media") ?? "");
                }
                else if (child.Name == "title" && Title == null)
                {
                    var words = Css.Words(TextRun.Clean(string.Concat(child.Children.Select(text => text.Text))));
                    Title = words.Length == 0 ? null : string.Join(" ", words);
                }
                else
                {
                    ReadHead(child);
                }
            }
        }

        private void AddUnsupported(string name)
        {
            if (_unsupported.Count < 30 && !_unsupported.Contains(name))
                _unsupported.Add(name);
        }

        private void FindFunctions(string css)
        {
            foreach (var function in new[] { "var(", "calc(" })
            {
                if (css.IndexOf(function, StringComparison.OrdinalIgnoreCase) >= 0)
                    AddUnsupported(function + ")");
            }
        }

        private void CountText(int length)
        {
            _textLength += length;
            if (_textLength > MaxTextLength)
                throw new ConversionException("The HTML has more than " + MaxTextLength + " characters of text");
        }

        private void CountElement()
        {
            if (++_count > MaxElements)
                throw new ConversionException("The HTML has more than " + MaxElements + " elements");
        }

        /// <param name="node">The parent.</param>
        /// <param name="isBlock">Whether spaces next to block elements can be dropped.</param>
        private List<HtmlElement> ParseChildren(MarkupNode node, bool isBlock)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            var elements = new List<HtmlElement>();
            HtmlElement? space = null;

            foreach (var child in node.Children)
            {
                if (child.IsText)
                {
                    CountText(child.Text.Length);
                    var text = new HtmlElement(HtmlElement.Text, child.Text);
                    if (!isBlock || !IsBlank(child.Text))
                    {
                        if (space != null)
                            elements.Add(space);
                        elements.Add(text);
                        space = null;
                    }
                    else if (elements.Count > 0 && !IsOnOwnLine(elements[elements.Count - 1]))
                    {
                        // Kept if another inline element follows
                        space = text;
                    }
                    continue;
                }

                var element = ParseElement(child);
                if (element == null)
                    continue;
                if (space != null && !IsOnOwnLine(element))
                    elements.Add(space);
                space = null;
                elements.Add(element);
            }

            return elements;
        }

        private static bool IsBlank(string text)
        {
            foreach (var c in text)
            {
                if (!Css.IsSpace(c))
                    return false;
            }
            return true;
        }

        /// <summary>Checks if spaces next to an element have no effect.</summary>
        private static bool IsOnOwnLine(HtmlElement element) => element.IsBlock &&
            !(element.Styles.TryGetValue("display", out var display) &&
                display.StartsWith("inline", StringComparison.OrdinalIgnoreCase));

        private HtmlElement? ParseElement(MarkupNode node)
        {
            var tag = node.Name;
            if (Skipped.Contains(tag))
                return null;
            CountElement();

            var element = new HtmlElement(tag, tag == "img" ? node.GetAttribute("src") ?? "" : "");
            foreach (var name in Attributes)
            {
                if (node.GetAttribute(name) is string value)
                    element.SetAttribute(name, value);
            }
            element.Styles = GetStyles(node);
            FindUnsupported(element.Styles, tag);
            if (tag == "br" || tag == "img")
                return element;

            var isBlock = tag != "pre" && (element.IsBlock || element.IsTableCell || tag == "thead" || tag == "tbody" || tag == "tfoot");
            AddPseudoElement(element, node, "before");
            foreach (var child in ParseChildren(node, isBlock))
                element.Add(child);
            AddPseudoElement(element, node, "after");

            return element;
        }

        private void FindUnsupported(Dictionary<string, string> styles, string tag)
        {
            foreach (var style in styles)
            {
                if (!Unsupported.TryGetValue(style.Key, out var harmless))
                    continue;
                var property = style.Key;
                var value = Css.Trim(style.Value).ToLowerInvariant();
                if (Array.IndexOf(harmless, value) >= 0 || (tag == "img" && (property == "max-width" || property == "max-height")) ||
                    (property == "min-width" && HasContentWidth(styles)) ||
                    (property == "transform" && Matrix.Parse(value, 1, 1, 1, 1) != null))
                    continue;
                if (property.StartsWith("border-", StringComparison.Ordinal))
                    property = "border-style: " + StyleSheet.Shorten(TextRun.Clean(value), 30);
                AddUnsupported(property == "display" || property == "position" || property == "transform"
                    ? property + ": " + StyleSheet.Shorten(TextRun.Clean(value), 30)
                    : property);
            }
        }

        /// <summary>Checks if the width of a box depends on its content.</summary>
        private static bool HasContentWidth(Dictionary<string, string> styles) => styles.ContainsKey("float") ||
            (styles.TryGetValue("display", out var display) && display.StartsWith("inline-", StringComparison.OrdinalIgnoreCase));

        /// <summary>Adds the element for "::before" or "::after", if the style sheets have content for it.</summary>
        private void AddPseudoElement(HtmlElement parent, MarkupNode node, string name)
        {
            if (!_styleSheet.HasPseudoElements)
                return;
            var (styles, important) = _styleSheet.Match(node, name);
            Css.Replace(styles, important);
            var content = styles.TryGetValue("content", out var value) ? Css.Trim(value) : "";
            if (content.Length == 0 || content.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                content.Equals("normal", StringComparison.OrdinalIgnoreCase))
                return;
            styles.Remove("content");

            CountText(content.Length);
            var element = new HtmlElement("span") { Styles = styles };
            FindUnsupported(styles, "span");
            for (var position = 0; position < content.Length;)
            {
                if (Css.IsSpace(content[position]))
                {
                    position++;
                    continue;
                }
                var child = ParseContent(content, ref position, node);
                if (child == null)
                    continue;
                CountElement();
                element.Add(child);
            }
            parent.Add(element);
        }

        /// <summary>Parses one part of the property "content": a string, counter() or attr().</summary>
        private HtmlElement? ParseContent(string content, ref int position, MarkupNode node)
        {
            var start = position;
            if (content[start] == '"' || content[start] == '\'')
            {
                var end = start + 1;
                while (end < content.Length && content[end] != content[start])
                    end += content[end] == '\\' ? 2 : 1;
                if (end < content.Length)
                {
                    position = end + 1;
                    return new HtmlElement(HtmlElement.Text, Unescape(content.Substring(start + 1, end - start - 1)));
                }
            }

            var open = content.IndexOf('(', start);
            var close = open < 0 ? -1 : content.IndexOf(')', open);
            if (close >= 0)
            {
                var function = content.Substring(start, open - start).ToLowerInvariant();
                var argument = content.Substring(open + 1, close - open - 1);
                var counter = Css.Trim(argument.Split(',')[0]).ToLowerInvariant();
                if (function == "counter" && (counter == "page" || counter == "pages"))
                {
                    position = close + 1;
                    return new HtmlElement(HtmlElement.Counter, counter);
                }
                argument = Css.Trim(argument);
                if (function == "attr" && argument.Length > 0 && argument.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_'))
                {
                    position = close + 1;
                    var text = node.GetAttribute(argument.ToLowerInvariant()) ?? "";
                    CountText(text.Length);
                    return new HtmlElement(HtmlElement.Text, text);
                }
            }

            while (position < content.Length && !Css.IsSpace(content[position]))
                position++;
            AddUnsupported("content: " + StyleSheet.Shorten(TextRun.Clean(content.Substring(start, Math.Min(100, position - start))), 30));
            return null;
        }

        /// <summary>Replaces the escape sequences of a CSS string.</summary>
        private static string Unescape(string text)
        {
            if (text.IndexOf('\\') < 0)
                return text;

            var result = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] != '\\' || i + 1 == text.Length)
                {
                    result.Append(text[i]);
                    continue;
                }

                var end = i + 1;
                while (end < text.Length && end < i + 7 && Uri.IsHexDigit(text[end]))
                    end++;
                if (end == i + 1)
                {
                    result.Append(text[++i]);
                    continue;
                }
                var code = int.Parse(text.Substring(i + 1, end - i - 1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
                result.Append(code == 0 || code > 0x10FFFF || (code >= 0xD800 && code <= 0xDFFF) ? "\uFFFD" : char.ConvertFromUtf32(code));
                i = end < text.Length && Css.IsSpace(text[end]) ? end : end - 1;
            }

            return result.ToString();
        }

        /// <summary>Gets styles from attributes, style sheets and the style attribute, with shorthands replaced.</summary>
        private Dictionary<string, string> GetStyles(MarkupNode node)
        {
            var (normal, important) = _styleSheet.Match(node);
            var style = node.GetAttribute("style") ?? "";
            FindFunctions(style);
            var (inline, inlineImportant) = Css.ParseDeclarations(style);

            var result = GetAttributeStyles(node);
            Css.Replace(result, normal);
            Css.Replace(result, inline);
            Css.Replace(result, important);
            Css.Replace(result, inlineImportant);
            return result;
        }

        /// <summary>Gets styles for presentational attributes.</summary>
        private static Dictionary<string, string> GetAttributeStyles(MarkupNode node)
        {
            var styles = new Dictionary<string, string>(StringComparer.Ordinal);
            void Set(string attribute, string property)
            {
                if (node.GetAttribute(attribute) is string value && value.Length <= 1000)
                    styles[property] = value;
            }

            if (node.Name != "table" && node.Name != "img")
                Set("align", "text-align");
            Set("valign", "vertical-align");
            Set("bgcolor", "background-color");

            switch (node.Name)
            {
                case "table":
                    var border = GetTableBorder(node);
                    if (border > 0)
                        styles["border"] = border.ToString(CultureInfo.InvariantCulture) + "px solid #000000";
                    var spacing = Css.Trim(node.GetAttribute("cellspacing") ?? "");
                    if (spacing.Length > 0 && spacing[0] >= '0' && spacing[0] <= '9')
                        styles["border-spacing"] = Css.ParseInteger(spacing).ToString(CultureInfo.InvariantCulture) + "px";
                    var align = Css.Trim(node.GetAttribute("align") ?? "").ToLowerInvariant();
                    if (align == "center" || align == "right")
                    {
                        styles["margin-left"] = "auto";
                        styles["margin-right"] = align == "center" ? "auto" : "0";
                    }
                    break;

                case "td":
                case "th":
                    var table = node.Parent;
                    while (table != null && table.Name != "table")
                        table = table.Parent;
                    if (table != null && GetTableBorder(table) > 0)
                        styles["border"] = "1px solid #000000";
                    break;

                case "font":
                    Set("color", "color");
                    Set("face", "font-family");
                    break;

                case "center":
                    styles["text-align"] = "center";
                    break;

                case "ol":
                    if (node.GetAttribute("type") is string type)
                    {
                        styles["list-style-type"] = type == "a" ? "lower-alpha" : type == "A" ? "upper-alpha"
                            : type == "i" ? "lower-roman" : type == "I" ? "upper-roman" : "decimal";
                    }
                    break;
            }

            return styles.Count == 0 ? styles : Css.Expand(styles);
        }

        /// <summary>Gets the border attribute of a table. Without a number it means one pixel.</summary>
        private static int GetTableBorder(MarkupNode table)
        {
            if (!(table.GetAttribute("border") is string value))
                return 0;
            value = Css.Trim(value);
            var digit = value.StartsWith("+", StringComparison.Ordinal) ? 1 : 0;
            return value.Length > digit && value[digit] >= '0' && value[digit] <= '9'
                ? Math.Min(1000, Css.ParseInteger(value))
                : value.StartsWith("-", StringComparison.Ordinal) ? 0 : 1;
        }
    }
}
