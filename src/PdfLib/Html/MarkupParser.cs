using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using PdfLib.Exception;

namespace PdfLib.Html
{
    /// <summary>
    /// Parses HTML of any quality into a tree. Missing end tags are added by the element that follows, and markup
    /// that makes no sense is skipped, so there are no errors except for limits.
    /// </summary>
    internal sealed class MarkupParser
    {
        private const int MaxElements = 100_000;
        private const int MaxAttributes = 500_000;
        private const int MaxAttributesPerTag = 256;
        private const int MaxDepth = 256;

        /// <summary>Elements without content and end tag.</summary>
        private static readonly HashSet<string> Empty = Set(
            "area base basefont bgsound br col embed frame hr img input keygen link meta param source track wbr");

        private static readonly string Blocks =
            "address article aside blockquote center dd details dialog dir div dl dt fieldset figcaption figure footer " +
            "form h1 h2 h3 h4 h5 h6 header hgroup hr li main menu nav ol p pre search section summary table ul";

        /// <summary>
        /// Elements that end at the start of certain others, by their name. These are the rules of libxml, so that documents
        /// without end tags look the same as in the PHP version of this library.
        /// </summary>
        private static readonly Dictionary<string, HashSet<string>> EndedBy = new Dictionary<string, HashSet<string>>
        {
            ["head"] = Set(Blocks + " body a abbr b bdo big br cite code del dfn em font i iframe img ins kbd label map mark q s " +
                "samp small span strike strong sub sup time tt u var"),
            ["a"] = Set("a fieldset table td th"),
            ["address"] = Set("dd dl dt form li ul"),
            ["b"] = Set("center p td th"),
            ["big"] = Set("p"),
            ["caption"] = Set("col colgroup tbody tfoot thead tr"),
            ["colgroup"] = Set("colgroup tbody tfoot thead tr"),
            ["dd"] = Set("dt"),
            ["dl"] = Set("form li"),
            ["dt"] = Set("dd dl"),
            ["font"] = Set("center td th"),
            ["form"] = Set("form"),
            ["h1"] = Set("fieldset form li p table"),
            ["i"] = Set("center p td th"),
            ["li"] = Set("li"),
            ["ol"] = Set("form ul"),
            ["p"] = Set("address blockquote caption center col colgroup dd div dl dt fieldset form h1 h2 h3 h4 h5 " +
                "h6 hr li ol p pre table tbody td tfoot th tr ul"),
            ["pre"] = Set("dd dl dt fieldset form li table ul"),
            ["s"] = Set("p"),
            ["small"] = Set("p"),
            ["span"] = Set("td th"),
            ["strike"] = Set("p"),
            ["tbody"] = Set("tbody tfoot"),
            ["td"] = Set("tbody td tfoot th tr"),
            ["tfoot"] = Set("tbody"),
            ["th"] = Set("tbody td tfoot th tr"),
            ["thead"] = Set("tbody tfoot"),
            ["tr"] = Set("tbody tfoot tr"),
            ["tt"] = Set("p"),
            ["u"] = Set("p td th"),
            ["ul"] = Set("address form ol pre"),
            ["option"] = Set("option optgroup"),
            ["optgroup"] = Set("optgroup"),
        };

        private readonly string _html;
        private readonly MarkupNode _root = MarkupNode.CreateElement("html");
        private readonly List<MarkupNode> _open = new List<MarkupNode>();
        private readonly StringBuilder _text = new StringBuilder();

        private MarkupNode? _body;
        private bool _hasHtml;
        private int _position;
        private int _elements;
        private int _attributes;

        private MarkupParser(string html)
        {
            _html = html;
            _open.Add(_root);
        }

        private MarkupNode Current => _open[_open.Count - 1];

        /// <summary>Parses a document or a part of one.</summary>
        /// <returns>The html element, and the element with the content, which can be the same.</returns>
        /// <exception cref="ConversionException">The HTML exceeds a limit.</exception>
        public static (MarkupNode Root, MarkupNode Body) Parse(string html)
        {
            var parser = new MarkupParser(html);
            parser.ParseContent();
            return (parser._root, parser.GetBody());
        }

        /// <summary>Replaces character references. Names need a semicolon.</summary>
        internal static string Decode(string text)
        {
            var position = text.IndexOf('&');
            if (position < 0)
                return text;

            var result = new StringBuilder(text.Length);
            var copied = 0;
            while (position >= 0)
            {
                var end = position + 1;
                var value = end < text.Length && text[end] == '#' ? ReadNumber(text, ref end) : ReadName(text, ref end);
                if (value != null)
                {
                    result.Append(text, copied, position - copied).Append(value);
                    copied = end;
                }
                position = text.IndexOf('&', Math.Max(end, position + 1));
            }

            return result.Append(text, copied, text.Length - copied).ToString();
        }

        private static string? ReadName(string text, ref int position)
        {
            var start = position;
            while (position < text.Length && position - start < 32 && IsNameCharacter(text[position]))
                position++;
            if (position == start || position >= text.Length || text[position] != ';')
                return null;

            var reference = text.Substring(start - 1, position - start + 2);
            var value = WebUtility.HtmlDecode(reference);
            if (value == reference)
                return null;
            position++;
            return value;
        }

        private static string? ReadNumber(string text, ref int position)
        {
            var digits = position + 1;
            var isHex = digits < text.Length && (text[digits] == 'x' || text[digits] == 'X');
            if (isHex)
                digits++;

            var end = digits;
            long value = 0;
            for (; end < text.Length; end++)
            {
                var digit = text[end] >= '0' && text[end] <= '9' ? text[end] - '0'
                    : isHex && text[end] >= 'a' && text[end] <= 'f' ? text[end] - 'a' + 10
                    : isHex && text[end] >= 'A' && text[end] <= 'F' ? text[end] - 'A' + 10 : -1;
                if (digit < 0)
                    break;
                value = Math.Min(0x110000, value * (isHex ? 16 : 10) + digit);
            }
            if (end == digits)
                return null;

            position = end < text.Length && text[end] == ';' ? end + 1 : end;
            return value == 0 ? "" : value > 0x10FFFF || (value >= 0xD800 && value <= 0xDFFF)
                ? "\uFFFD" : char.ConvertFromUtf32((int)value);
        }

        private MarkupNode GetBody()
        {
            if (_body != null)
                return _body;
            if (_hasHtml)
                return _root;

            // The selectors "body" and "body > p" also match in a part of a document.
            _body = MarkupNode.CreateElement("body");
            _root.MoveChildrenTo(_body);
            _root.Add(_body);
            return _body;
        }

        private void ParseContent()
        {
            while (_position < _html.Length)
            {
                var start = _html.IndexOf('<', _position);
                if (start < 0)
                    start = _html.Length;
                _text.Append(_html, _position, start - _position);
                _position = start;
                if (start == _html.Length)
                    break;

                var next = start + 1 < _html.Length ? _html[start + 1] : '\0';
                if (next == '!' || next == '?')
                {
                    SkipDeclaration();
                }
                else if (next == '/')
                {
                    ParseEndTag();
                }
                else if (IsLetter(next))
                {
                    ParseStartTag();
                }
                else
                {
                    // Text like "3 < 4"
                    _text.Append('<');
                    _position++;
                }
            }
            FlushText();
        }

        private void SkipDeclaration()
        {
            var isComment = string.CompareOrdinal(_html, _position, "<!--", 0, 4) == 0;
            var end = isComment
                ? _html.IndexOf("-->", _position + 2, StringComparison.Ordinal)
                : _html.IndexOf('>', _position + 2);
            _position = end < 0 ? _html.Length : end + (isComment ? 3 : 1);
        }

        private void ParseStartTag()
        {
            var name = ReadTagName(_position + 1);
            var node = MarkupNode.CreateElement(name);
            var isClosed = ReadAttributes(node);
            if (name == "script")
            {
                if (!isClosed)
                    SkipRawText(name);
                return;
            }
            if (name == "meta")
                return;
            CountElement();

            FlushText();
            if (name == "html" || (name == "body" && _body != null))
            {
                _hasHtml |= name == "html";
                CopyAttributes(node, name == "html" ? _root : _body!);
                return;
            }

            CloseFor(name);
            Open(node);
            if (name == "body")
                _body = node;

            if (name == "style" || name == "title" || name == "textarea")
            {
                var text = SkipRawText(name);
                node.AddText(name == "style" ? text : Decode(text));
                Close(node);
            }
            else if (isClosed || Empty.Contains(name))
            {
                Close(node);
            }
        }

        private void ParseEndTag()
        {
            var name = ReadTagName(_position + 2);
            var end = _html.IndexOf('>', _position);
            _position = end < 0 ? _html.Length : end + 1;
            // Content after the end of the body still belongs to it.
            if (name.Length == 0 || name == "body" || name == "html" || name == "script")
                return;

            FlushText();
            for (var i = _open.Count - 1; i > 0; i--)
            {
                if (_open[i].Name == name)
                {
                    _open.RemoveRange(i, _open.Count - i);
                    return;
                }
                // For example, </b> in a cell does not end the table around it.
                if (GetRank(_open[i].Name) > GetRank(name))
                    break;
            }
        }

        /// <summary>Ends the elements that can not contain another one.</summary>
        private void CloseFor(string name)
        {
            while (_open.Count > 1)
            {
                var current = Current.Name;
                if (current.Length == 2 && current[0] == 'h' && current[1] >= '1' && current[1] <= '6')
                    current = "h1";
                if (!EndedBy.TryGetValue(current, out var names) || !names.Contains(name))
                    return;
                _open.RemoveAt(_open.Count - 1);
            }
        }

        private void Open(MarkupNode node)
        {
            if (_open.Count >= MaxDepth)
                throw new ConversionException("The HTML has more than " + MaxDepth + " nested elements");
            Current.Add(node);
            _open.Add(node);
        }

        private void Close(MarkupNode node) => _open.Remove(node);

        private void FlushText()
        {
            if (_text.Length == 0)
                return;
            var text = Decode(_text.ToString());
            _text.Clear();

            if (Current.Name == "head" && Css.Words(text).Length > 0)
                _open.RemoveAt(_open.Count - 1);
            Current.AddText(text);
        }

        private void CountElement()
        {
            if (++_elements > MaxElements)
                throw new ConversionException("The HTML has more than " + MaxElements + " elements");
        }

        /// <summary>Reads the tag name in lower case.</summary>
        private string ReadTagName(int start)
        {
            var end = start;
            while (end < _html.Length && !IsSpace(_html[end]) && _html[end] != '/' && _html[end] != '>' && _html[end] != '<')
                end++;
            return _html.Substring(start, Math.Min(end - start, 100)).ToLowerInvariant();
        }

        /// <summary>Reads the attributes up to the end of the tag.</summary>
        /// <returns>Whether the tag ends with a slash.</returns>
        private bool ReadAttributes(MarkupNode node)
        {
            var position = _position + 1;
            while (position < _html.Length && !IsSpace(_html[position]) && _html[position] != '/' && _html[position] != '>' &&
                _html[position] != '<')
                position++;

            for (var count = 0; count <= MaxAttributesPerTag; count++)
            {
                while (position < _html.Length && (IsSpace(_html[position]) || _html[position] == '/'))
                    position++;
                if (position >= _html.Length || _html[position] == '>')
                {
                    _position = Math.Min(_html.Length, position + 1);
                    return position < _html.Length && _html[position - 1] == '/';
                }

                // A name can start with "="
                var nameStart = position++;
                while (position < _html.Length && !IsSpace(_html[position]) && _html[position] != '/' &&
                    _html[position] != '>' && _html[position] != '=')
                    position++;
                var name = _html.Substring(nameStart, position - nameStart).ToLowerInvariant();
                node.AddAttribute(name, ReadValue(ref position));
                if (++_attributes > MaxAttributes)
                    throw new ConversionException("The HTML has more than " + MaxAttributes + " attributes");
            }

            throw new ConversionException("A tag has more than " + MaxAttributesPerTag + " attributes");
        }

        private string ReadValue(ref int position)
        {
            var start = SkipSpaces(position);
            if (start >= _html.Length || _html[start] != '=')
                return "";

            start = SkipSpaces(start + 1);
            int end;
            if (start < _html.Length && (_html[start] == '"' || _html[start] == '\''))
            {
                end = _html.IndexOf(_html[start], start + 1);
                start++;
                if (end < 0)
                    end = _html.Length;
                position = Math.Min(_html.Length, end + 1);
            }
            else
            {
                end = start;
                while (end < _html.Length && !IsSpace(_html[end]) && _html[end] != '>')
                    end++;
                position = end;
            }

            return start >= end ? "" : Decode(_html.Substring(start, end - start));
        }

        /// <summary>Skips the content of an element that has no markup, with its end tag.</summary>
        private string SkipRawText(string name)
        {
            var start = _position;
            var end = _html.IndexOf("</" + name, start, StringComparison.OrdinalIgnoreCase);
            if (end < 0)
            {
                _position = _html.Length;
                return _html.Substring(start);
            }

            var close = _html.IndexOf('>', end);
            _position = close < 0 ? _html.Length : close + 1;
            return _html.Substring(start, end - start);
        }

        private int SkipSpaces(int position)
        {
            while (position < _html.Length && IsSpace(_html[position]))
                position++;
            return position;
        }

        private static void CopyAttributes(MarkupNode from, MarkupNode to)
        {
            foreach (var name in new[] { "id", "class", "style", "bgcolor", "align" })
            {
                if (from.GetAttribute(name) is string value)
                    to.AddAttribute(name, value);
            }
        }

        private static int GetRank(string name)
        {
            switch (name)
            {
                case "div": return 1;
                case "td":
                case "th": return 2;
                case "tr": return 3;
                case "thead":
                case "tbody":
                case "tfoot": return 4;
                case "table": return 5;
                case "head":
                case "body": return 6;
                default: return 0;
            }
        }

        private static HashSet<string> Set(string names) => new HashSet<string>(names.Split(' '), StringComparer.Ordinal);

        private static bool IsSpace(char c) => c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\f';

        private static bool IsLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

        private static bool IsNameCharacter(char c) => IsLetter(c) || (c >= '0' && c <= '9');
    }
}
