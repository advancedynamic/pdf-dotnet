using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using PdfLib.Layout;

namespace PdfLib.Rdlc
{
    /// <summary>
    /// The simple HTML that a textbox with MarkupType HTML accepts. Unknown tags are ignored and their text kept.
    /// </summary>
    internal static class Html
    {
        public static List<PdfParagraph> Parse(string html, PdfTextStyle baseStyle, PdfAlign align,
            Func<string, PdfColor?> color, Func<PdfTextStyle, PdfTextStyle> intern)
        {
            var paragraphs = new List<PdfParagraph>();
            var current = new PdfParagraph { Align = align };
            var styles = new List<(string Tag, PdfTextStyle Style)> { ("", baseStyle) };
            var lists = new List<int>();
            var text = new StringBuilder();

            PdfTextStyle Style() => styles[styles.Count - 1].Style;

            void Flush()
            {
                if (text.Length == 0) return;
                current.Runs.Add(new PdfTextRun(WebUtility.HtmlDecode(text.ToString()), Style()));
                text.Clear();
            }

            void Break(bool keepEmpty)
            {
                Flush();
                if (current.Runs.Count > 0 || keepEmpty)
                {
                    if (current.Runs.Count == 0) current.Runs.Add(new PdfTextRun("", Style()));
                    paragraphs.Add(current);
                    current = new PdfParagraph { Align = align, LeftIndent = lists.Count * 18 };
                }
                else
                {
                    current.LeftIndent = lists.Count * 18;
                }
            }

            for (int i = 0; i < html.Length; i++)
            {
                char c = html[i];
                int end = c == '<' && i + 1 < html.Length && (char.IsLetter(html[i + 1]) || html[i + 1] == '/' || html[i + 1] == '!')
                    ? html.IndexOf('>', i)
                    : -1;
                if (end < 0)
                {
                    if (c == '\r' || c == '\n' || c == '\t')
                    {
                        if (text.Length > 0 && text[text.Length - 1] != ' ') text.Append(' ');
                    }
                    else
                    {
                        text.Append(c);
                    }

                    continue;
                }

                var tag = html.Substring(i + 1, end - i - 1).Trim();
                i = end;
                bool closing = tag.StartsWith("/", StringComparison.Ordinal);
                tag = tag.Trim('/').Trim();
                int space = tag.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
                var name = (space < 0 ? tag : tag.Substring(0, space)).ToLowerInvariant();
                var attributes = space < 0 ? "" : tag.Substring(space);

                if (name == "br")
                {
                    Break(true);
                }
                else if (name == "p" || name == "div" || name == "li" || name.Length == 2 && name[0] == 'h' && char.IsDigit(name[1]))
                {
                    Break(false);
                    if (name == "li" && !closing && lists.Count > 0)
                    {
                        int number = lists[lists.Count - 1];
                        text.Append(number < 0 ? "\u2022 " : number + ". ");
                        if (number >= 0) lists[lists.Count - 1] = number + 1;
                    }
                }
                else if (name == "ul" || name == "ol")
                {
                    if (closing && lists.Count > 0) lists.RemoveAt(lists.Count - 1);
                    else if (!closing) lists.Add(name == "ul" ? -1 : 1);
                    Break(false);
                }
                else if (name is "b" or "strong" or "i" or "em" or "u" or "font" or "span")
                {
                    Flush();
                    if (closing)
                    {
                        int at = styles.FindLastIndex(s => s.Tag == name);
                        if (at > 0) styles.RemoveAt(at);
                        continue;
                    }

                    var now = Style();
                    var next = new PdfTextStyle
                    {
                        Family = now.Family, Size = now.Size, Bold = now.Bold, Italic = now.Italic,
                        Underline = now.Underline, Color = now.Color
                    };
                    if (name is "b" or "strong") next.Bold = true;
                    if (name is "i" or "em") next.Italic = true;
                    if (name == "u") next.Underline = true;
                    if (color(Attribute(attributes, "color") ?? Css(attributes, "color") ?? "") is { } parsed) next.Color = parsed;
                    if (Css(attributes, "font-weight") == "bold") next.Bold = true;
                    styles.Add((name, intern(next)));
                }
            }

            Break(false);
            return paragraphs;
        }

        private static string? Attribute(string attributes, string name)
        {
            int at = attributes.IndexOf(" " + name + "=", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return null;
            var value = attributes.Substring(at + name.Length + 2);
            if (value.Length > 0 && (value[0] == '"' || value[0] == '\''))
            {
                int close = value.IndexOf(value[0], 1);
                return close < 0 ? null : value.Substring(1, close - 1);
            }

            int space = value.IndexOf(' ');
            return space < 0 ? value : value.Substring(0, space);
        }

        private static string? Css(string attributes, string property)
        {
            var style = Attribute(attributes, "style");
            if (style == null) return null;
            foreach (var part in style.Split(';'))
            {
                int colon = part.IndexOf(':');
                if (colon > 0 && part.Substring(0, colon).Trim().Equals(property, StringComparison.OrdinalIgnoreCase))
                    return part.Substring(colon + 1).Trim();
            }

            return null;
        }
    }
}
