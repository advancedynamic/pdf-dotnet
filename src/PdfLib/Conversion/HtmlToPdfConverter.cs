using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using PdfLib.Document;
using PdfLib.Page;

namespace PdfLib.Conversion
{
    /// <summary>
    /// Converts HTML content to PDF documents.
    /// Supports basic HTML elements and inline CSS styling.
    /// </summary>
    public sealed class HtmlToPdfConverter
    {
        private readonly HtmlToPdfOptions _options;
        private double _currentY;
        private double _pageWidth;
        private double _pageHeight;
        private double _marginLeft;
        private double _marginRight;
        private double _marginTop;
        private double _marginBottom;
        private PdfDocument _document;
        private Page.Page _currentPage;
        private readonly List<HtmlElement> _elements = new List<HtmlElement>();

        /// <summary>
        /// Creates a new HTML to PDF converter with default options.
        /// </summary>
        public HtmlToPdfConverter() : this(new HtmlToPdfOptions())
        {
        }

        /// <summary>
        /// Creates a new HTML to PDF converter with specified options.
        /// </summary>
        public HtmlToPdfConverter(HtmlToPdfOptions options)
        {
            _options = options ?? new HtmlToPdfOptions();
        }

        /// <summary>
        /// Convert HTML string to PDF.
        /// </summary>
        public byte[] Convert(string html)
        {
            if (string.IsNullOrEmpty(html))
            {
                throw new ArgumentException("HTML content cannot be empty", nameof(html));
            }

            InitializeDocument();
            ParseHtml(html);
            RenderElements();

            return _document.Render();
        }

        /// <summary>
        /// Convert HTML file to PDF.
        /// </summary>
        public byte[] ConvertFile(string htmlPath)
        {
            if (!File.Exists(htmlPath))
            {
                throw new FileNotFoundException("HTML file not found", htmlPath);
            }

            var html = File.ReadAllText(htmlPath, Encoding.UTF8);
            return Convert(html);
        }

        /// <summary>
        /// Convert HTML string and save to file.
        /// </summary>
        public void ConvertToFile(string html, string outputPath)
        {
            var pdfBytes = Convert(html);
            File.WriteAllBytes(outputPath, pdfBytes);
        }

        /// <summary>
        /// Convert HTML file and save to PDF file.
        /// </summary>
        public void ConvertFileToFile(string htmlPath, string outputPath)
        {
            var pdfBytes = ConvertFile(htmlPath);
            File.WriteAllBytes(outputPath, pdfBytes);
        }

        private void InitializeDocument()
        {
            _document = PdfDocument.Create()
                .SetVersion(_options.PdfVersion);

            var pageSize = _options.PageSize ?? PageSize.A4();
            if (_options.Landscape)
            {
                pageSize = pageSize.Landscape();
            }

            _pageWidth = pageSize.Width;
            _pageHeight = pageSize.Height;
            _marginLeft = _options.MarginLeft;
            _marginRight = _options.MarginRight;
            _marginTop = _options.MarginTop;
            _marginBottom = _options.MarginBottom;

            AddNewPage();
        }

        private void AddNewPage()
        {
            var pageSize = _options.PageSize ?? PageSize.A4();
            if (_options.Landscape)
            {
                pageSize = pageSize.Landscape();
            }

            _document.AddPage(pageSize);
            _currentPage = _document.CurrentPage;
            _currentY = _pageHeight - _marginTop;
        }

        private void ParseHtml(string html)
        {
            _elements.Clear();

            // Extract title
            var titleMatch = Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (titleMatch.Success)
            {
                _document.SetTitle(DecodeHtml(titleMatch.Groups[1].Value.Trim()));
            }

            // Extract body content (or use full HTML if no body tag)
            var bodyMatch = Regex.Match(html, @"<body[^>]*>(.*?)</body>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            var content = bodyMatch.Success ? bodyMatch.Groups[1].Value : html;

            // Parse CSS styles
            var styles = ParseStyles(html);

            // Parse elements
            ParseContent(content, styles);
        }

        private Dictionary<string, Dictionary<string, string>> ParseStyles(string html)
        {
            var styles = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

            // Parse <style> blocks
            var styleMatches = Regex.Matches(html, @"<style[^>]*>(.*?)</style>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            foreach (Match match in styleMatches)
            {
                var cssContent = match.Groups[1].Value;
                ParseCssRules(cssContent, styles);
            }

            return styles;
        }

        private void ParseCssRules(string css, Dictionary<string, Dictionary<string, string>> styles)
        {
            // Remove comments
            css = Regex.Replace(css, @"/\*.*?\*/", "", RegexOptions.Singleline);

            // Parse rules
            var ruleMatches = Regex.Matches(css, @"([^{]+)\{([^}]+)\}");
            foreach (Match match in ruleMatches)
            {
                var selector = match.Groups[1].Value.Trim().ToLowerInvariant();
                var properties = match.Groups[2].Value;

                if (!styles.ContainsKey(selector))
                {
                    styles[selector] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }

                var propMatches = Regex.Matches(properties, @"([^:]+):([^;]+);?");
                foreach (Match propMatch in propMatches)
                {
                    var propName = propMatch.Groups[1].Value.Trim().ToLowerInvariant();
                    var propValue = propMatch.Groups[2].Value.Trim();
                    styles[selector][propName] = propValue;
                }
            }
        }

        private void ParseContent(string content, Dictionary<string, Dictionary<string, string>> styles)
        {
            // Remove scripts
            content = Regex.Replace(content, @"<script[^>]*>.*?</script>", "", RegexOptions.IgnoreCase | RegexOptions.Singleline);

            // Remove comments
            content = Regex.Replace(content, @"<!--.*?-->", "", RegexOptions.Singleline);

            // Parse block elements
            var position = 0;
            while (position < content.Length)
            {
                // Skip whitespace
                while (position < content.Length && char.IsWhiteSpace(content[position]))
                {
                    position++;
                }

                if (position >= content.Length) break;

                // Check for HTML tag
                if (content[position] == '<')
                {
                    var tagEnd = content.IndexOf('>', position);
                    if (tagEnd == -1) break;

                    var tagContent = content.Substring(position + 1, tagEnd - position - 1);
                    var isClosing = tagContent.StartsWith("/");
                    var isSelfClosing = tagContent.EndsWith("/") || IsSelfClosingTag(tagContent);

                    if (isClosing)
                    {
                        position = tagEnd + 1;
                        continue;
                    }

                    var tagName = GetTagName(tagContent).ToLowerInvariant();
                    var attributes = ParseAttributes(tagContent);

                    if (isSelfClosing)
                    {
                        HandleSelfClosingTag(tagName, attributes, styles);
                        position = tagEnd + 1;
                    }
                    else
                    {
                        // Find closing tag
                        var closeTag = $"</{tagName}>";
                        var closePos = FindClosingTag(content, tagEnd + 1, tagName);

                        if (closePos == -1)
                        {
                            position = tagEnd + 1;
                            continue;
                        }

                        var innerContent = content.Substring(tagEnd + 1, closePos - tagEnd - 1);
                        HandleElement(tagName, attributes, innerContent, styles);
                        position = closePos + closeTag.Length;
                    }
                }
                else
                {
                    // Text content
                    var nextTag = content.IndexOf('<', position);
                    var text = nextTag == -1
                        ? content.Substring(position)
                        : content.Substring(position, nextTag - position);

                    text = DecodeHtml(text).Trim();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        _elements.Add(new HtmlElement
                        {
                            Type = ElementType.Paragraph,
                            Content = text,
                            FontSize = _options.DefaultFontSize
                        });
                    }

                    position = nextTag == -1 ? content.Length : nextTag;
                }
            }
        }

        private int FindClosingTag(string content, int startPos, string tagName)
        {
            var depth = 1;
            var pos = startPos;
            var openPattern = $"<{tagName}";
            var closePattern = $"</{tagName}>";

            while (pos < content.Length && depth > 0)
            {
                var nextOpen = content.IndexOf(openPattern, pos, StringComparison.OrdinalIgnoreCase);
                var nextClose = content.IndexOf(closePattern, pos, StringComparison.OrdinalIgnoreCase);

                if (nextClose == -1) return -1;

                if (nextOpen != -1 && nextOpen < nextClose)
                {
                    // Check if it's a real open tag (not self-closing)
                    var tagEnd = content.IndexOf('>', nextOpen);
                    if (tagEnd != -1 && !content.Substring(nextOpen, tagEnd - nextOpen + 1).TrimEnd('>').EndsWith("/"))
                    {
                        depth++;
                    }
                    pos = nextOpen + 1;
                }
                else
                {
                    depth--;
                    if (depth == 0) return nextClose;
                    pos = nextClose + 1;
                }
            }

            return -1;
        }

        private void HandleElement(string tagName, Dictionary<string, string> attributes, string content, Dictionary<string, Dictionary<string, string>> styles)
        {
            var element = new HtmlElement
            {
                Attributes = attributes
            };

            // Apply CSS class styles
            if (attributes.TryGetValue("class", out var className))
            {
                if (styles.TryGetValue("." + className, out var classStyles))
                {
                    ApplyStyles(element, classStyles);
                }
            }

            // Apply tag-based styles
            if (styles.TryGetValue(tagName, out var tagStyles))
            {
                ApplyStyles(element, tagStyles);
            }

            // Apply inline styles
            if (attributes.TryGetValue("style", out var inlineStyle))
            {
                var inlineStyles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var propMatches = Regex.Matches(inlineStyle, @"([^:]+):([^;]+);?");
                foreach (Match match in propMatches)
                {
                    inlineStyles[match.Groups[1].Value.Trim()] = match.Groups[2].Value.Trim();
                }
                ApplyStyles(element, inlineStyles);
            }

            switch (tagName)
            {
                case "h1":
                    element.Type = ElementType.Heading1;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : 24;
                    element.Bold = true;
                    break;

                case "h2":
                    element.Type = ElementType.Heading2;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : 20;
                    element.Bold = true;
                    break;

                case "h3":
                    element.Type = ElementType.Heading3;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : 16;
                    element.Bold = true;
                    break;

                case "h4":
                case "h5":
                case "h6":
                    element.Type = ElementType.Heading4;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : 14;
                    element.Bold = true;
                    break;

                case "p":
                    element.Type = ElementType.Paragraph;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
                    break;

                case "div":
                    element.Type = ElementType.Div;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
                    break;

                case "span":
                    element.Type = ElementType.Span;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
                    break;

                case "strong":
                case "b":
                    element.Type = ElementType.Span;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
                    element.Bold = true;
                    break;

                case "em":
                case "i":
                    element.Type = ElementType.Span;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
                    element.Italic = true;
                    break;

                case "u":
                    element.Type = ElementType.Span;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
                    element.Underline = true;
                    break;

                case "ul":
                    ParseList(content, false, styles);
                    return;

                case "ol":
                    ParseList(content, true, styles);
                    return;

                case "table":
                    ParseTable(content, element, styles);
                    return;

                case "blockquote":
                    element.Type = ElementType.Blockquote;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
                    element.Italic = true;
                    element.IndentLevel = 1;
                    break;

                case "pre":
                case "code":
                    element.Type = ElementType.Code;
                    element.Content = DecodeHtml(StripTags(content));
                    element.FontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize - 1;
                    element.FontName = "Courier";
                    break;

                case "a":
                    element.Type = ElementType.Link;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
                    element.ColorR = 0;
                    element.ColorG = 0;
                    element.ColorB = 0.8;
                    element.Underline = true;
                    if (attributes.TryGetValue("href", out var href))
                    {
                        element.Url = href;
                    }
                    break;

                case "hr":
                    element.Type = ElementType.HorizontalRule;
                    break;

                default:
                    // Treat unknown elements as paragraphs
                    element.Type = ElementType.Paragraph;
                    element.Content = StripTags(content);
                    element.FontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
                    break;
            }

            if (!string.IsNullOrWhiteSpace(element.Content) || element.Type == ElementType.HorizontalRule)
            {
                _elements.Add(element);
            }
        }

        private void HandleSelfClosingTag(string tagName, Dictionary<string, string> attributes, Dictionary<string, Dictionary<string, string>> styles)
        {
            switch (tagName)
            {
                case "br":
                    _elements.Add(new HtmlElement
                    {
                        Type = ElementType.LineBreak
                    });
                    break;

                case "hr":
                    _elements.Add(new HtmlElement
                    {
                        Type = ElementType.HorizontalRule
                    });
                    break;

                case "img":
                    // Image support could be added here
                    break;
            }
        }

        private void ParseList(string content, bool ordered, Dictionary<string, Dictionary<string, string>> styles)
        {
            var itemMatches = Regex.Matches(content, @"<li[^>]*>(.*?)</li>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            var index = 1;

            foreach (Match match in itemMatches)
            {
                var itemContent = StripTags(match.Groups[1].Value);
                var bullet = ordered ? $"{index}. " : "* ";

                _elements.Add(new HtmlElement
                {
                    Type = ElementType.ListItem,
                    Content = bullet + itemContent,
                    FontSize = _options.DefaultFontSize,
                    IndentLevel = 1
                });

                index++;
            }
        }

        private void ParseTable(string content, HtmlElement tableElement, Dictionary<string, Dictionary<string, string>> styles)
        {
            var table = new HtmlTable();

            // Parse header rows
            var theadMatch = Regex.Match(content, @"<thead[^>]*>(.*?)</thead>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (theadMatch.Success)
            {
                ParseTableRows(theadMatch.Groups[1].Value, table, true);
            }

            // Parse body rows
            var tbodyMatch = Regex.Match(content, @"<tbody[^>]*>(.*?)</tbody>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            var bodyContent = tbodyMatch.Success ? tbodyMatch.Groups[1].Value : content;

            // Also check for rows outside thead/tbody
            ParseTableRows(bodyContent, table, false);

            if (table.Rows.Count > 0)
            {
                _elements.Add(new HtmlElement
                {
                    Type = ElementType.Table,
                    Table = table,
                    FontSize = _options.DefaultFontSize
                });
            }
        }

        private void ParseTableRows(string content, HtmlTable table, bool isHeader)
        {
            var rowMatches = Regex.Matches(content, @"<tr[^>]*>(.*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline);

            foreach (Match rowMatch in rowMatches)
            {
                var row = new HtmlTableRow { IsHeader = isHeader };
                var cellPattern = isHeader ? @"<t[hd][^>]*>(.*?)</t[hd]>" : @"<td[^>]*>(.*?)</td>";
                var cellMatches = Regex.Matches(rowMatch.Groups[1].Value, cellPattern, RegexOptions.IgnoreCase | RegexOptions.Singleline);

                // Also try th for header detection
                if (cellMatches.Count == 0)
                {
                    cellMatches = Regex.Matches(rowMatch.Groups[1].Value, @"<th[^>]*>(.*?)</th>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                    if (cellMatches.Count > 0)
                    {
                        row.IsHeader = true;
                    }
                }

                foreach (Match cellMatch in cellMatches)
                {
                    row.Cells.Add(new HtmlTableCell
                    {
                        Content = StripTags(cellMatch.Groups[1].Value)
                    });
                }

                if (row.Cells.Count > 0)
                {
                    table.Rows.Add(row);
                }
            }
        }

        private void ApplyStyles(HtmlElement element, Dictionary<string, string> styles)
        {
            foreach (var style in styles)
            {
                switch (style.Key.ToLowerInvariant())
                {
                    case "font-size":
                        element.FontSize = ParseFontSize(style.Value);
                        break;
                    case "color":
                        var color = ParseColor(style.Value);
                        element.ColorR = color[0];
                        element.ColorG = color[1];
                        element.ColorB = color[2];
                        break;
                    case "background-color":
                        var bgColor = ParseColor(style.Value);
                        element.BgColorR = bgColor[0];
                        element.BgColorG = bgColor[1];
                        element.BgColorB = bgColor[2];
                        break;
                    case "font-weight":
                        element.Bold = style.Value.ToLowerInvariant() == "bold" ||
                                       (int.TryParse(style.Value, out var weight) && weight >= 700);
                        break;
                    case "font-style":
                        element.Italic = style.Value.ToLowerInvariant() == "italic";
                        break;
                    case "text-decoration":
                        element.Underline = style.Value.ToLowerInvariant().Contains("underline");
                        break;
                    case "text-align":
                        element.TextAlign = style.Value.ToLowerInvariant();
                        break;
                    case "margin-left":
                    case "padding-left":
                        element.MarginLeft = ParseSize(style.Value);
                        break;
                    case "margin-top":
                    case "padding-top":
                        element.MarginTop = ParseSize(style.Value);
                        break;
                }
            }
        }

        private double ParseFontSize(string value)
        {
            value = value.Trim().ToLowerInvariant();

            // Named sizes
            switch (value)
            {
                case "xx-small": return 8;
                case "x-small": return 9;
                case "small": return 10;
                case "medium": return 12;
                case "large": return 14;
                case "x-large": return 18;
                case "xx-large": return 24;
            }

            // Parse numeric values
            if (value.EndsWith("px"))
            {
                if (double.TryParse(value.Replace("px", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var px))
                {
                    return px * 0.75; // Convert px to pt (approximate)
                }
            }
            else if (value.EndsWith("pt"))
            {
                if (double.TryParse(value.Replace("pt", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var pt))
                {
                    return pt;
                }
            }
            else if (value.EndsWith("em"))
            {
                if (double.TryParse(value.Replace("em", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var em))
                {
                    return em * _options.DefaultFontSize;
                }
            }
            else if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
            {
                return num;
            }

            return _options.DefaultFontSize;
        }

        private double ParseSize(string value)
        {
            value = value.Trim().ToLowerInvariant();

            if (value.EndsWith("px"))
            {
                if (double.TryParse(value.Replace("px", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var px))
                {
                    return px * 0.75;
                }
            }
            else if (value.EndsWith("pt"))
            {
                if (double.TryParse(value.Replace("pt", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var pt))
                {
                    return pt;
                }
            }
            else if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
            {
                return num;
            }

            return 0;
        }

        private double[] ParseColor(string value)
        {
            value = value.Trim().ToLowerInvariant();

            // Named colors
            switch (value)
            {
                case "black": return new[] { 0.0, 0.0, 0.0 };
                case "white": return new[] { 1.0, 1.0, 1.0 };
                case "red": return new[] { 1.0, 0.0, 0.0 };
                case "green": return new[] { 0.0, 0.5, 0.0 };
                case "blue": return new[] { 0.0, 0.0, 1.0 };
                case "yellow": return new[] { 1.0, 1.0, 0.0 };
                case "cyan": return new[] { 0.0, 1.0, 1.0 };
                case "magenta": return new[] { 1.0, 0.0, 1.0 };
                case "gray":
                case "grey": return new[] { 0.5, 0.5, 0.5 };
                case "lightgray":
                case "lightgrey": return new[] { 0.83, 0.83, 0.83 };
                case "darkgray":
                case "darkgrey": return new[] { 0.66, 0.66, 0.66 };
                case "orange": return new[] { 1.0, 0.65, 0.0 };
                case "purple": return new[] { 0.5, 0.0, 0.5 };
                case "brown": return new[] { 0.65, 0.16, 0.16 };
                case "navy": return new[] { 0.0, 0.0, 0.5 };
            }

            // Hex colors
            if (value.StartsWith("#"))
            {
                var hex = value.Substring(1);
                if (hex.Length == 3)
                {
                    hex = $"{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}";
                }

                if (hex.Length == 6)
                {
                    var r = System.Convert.ToInt32(hex.Substring(0, 2), 16) / 255.0;
                    var g = System.Convert.ToInt32(hex.Substring(2, 2), 16) / 255.0;
                    var b = System.Convert.ToInt32(hex.Substring(4, 2), 16) / 255.0;
                    return new[] { r, g, b };
                }
            }

            // RGB/RGBA
            var rgbMatch = Regex.Match(value, @"rgba?\s*\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)");
            if (rgbMatch.Success)
            {
                var r = int.Parse(rgbMatch.Groups[1].Value) / 255.0;
                var g = int.Parse(rgbMatch.Groups[2].Value) / 255.0;
                var b = int.Parse(rgbMatch.Groups[3].Value) / 255.0;
                return new[] { r, g, b };
            }

            return new[] { 0.0, 0.0, 0.0 }; // Default to black
        }

        private void RenderElements()
        {
            foreach (var element in _elements)
            {
                RenderElement(element);
            }
        }

        private void RenderElement(HtmlElement element)
        {
            var contentWidth = _pageWidth - _marginLeft - _marginRight;

            switch (element.Type)
            {
                case ElementType.Heading1:
                case ElementType.Heading2:
                case ElementType.Heading3:
                case ElementType.Heading4:
                    RenderHeading(element, contentWidth);
                    break;

                case ElementType.Paragraph:
                case ElementType.Div:
                case ElementType.Span:
                case ElementType.Link:
                case ElementType.ListItem:
                case ElementType.Blockquote:
                    RenderParagraph(element, contentWidth);
                    break;

                case ElementType.Code:
                    RenderCode(element, contentWidth);
                    break;

                case ElementType.LineBreak:
                    _currentY -= _options.DefaultFontSize;
                    CheckPageBreak();
                    break;

                case ElementType.HorizontalRule:
                    RenderHorizontalRule(contentWidth);
                    break;

                case ElementType.Table:
                    RenderTable(element, contentWidth);
                    break;
            }
        }

        private void RenderHeading(HtmlElement element, double contentWidth)
        {
            var fontSize = element.FontSize;
            var lineHeight = fontSize * 1.3;
            var spaceBefore = fontSize * 0.5;
            var spaceAfter = fontSize * 0.3;

            _currentY -= spaceBefore;
            CheckPageBreak();

            var x = _marginLeft + (element.IndentLevel * 20) + element.MarginLeft;
            var lines = WrapText(element.Content, contentWidth - (element.IndentLevel * 20) - element.MarginLeft, fontSize);

            foreach (var line in lines)
            {
                CheckPageBreak();
                _currentPage.AddText(line, x, _currentY, new TextOptions
                {
                    FontSize = fontSize,
                    ColorR = element.ColorR,
                    ColorG = element.ColorG,
                    ColorB = element.ColorB
                });
                _currentY -= lineHeight;
            }

            _currentY -= spaceAfter;
        }

        private void RenderParagraph(HtmlElement element, double contentWidth)
        {
            var fontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
            var lineHeight = fontSize * _options.LineHeight;
            var spaceAfter = fontSize * 0.5;

            _currentY -= element.MarginTop;

            var x = _marginLeft + (element.IndentLevel * 20) + element.MarginLeft;
            var availableWidth = contentWidth - (element.IndentLevel * 20) - element.MarginLeft;
            var lines = WrapText(element.Content, availableWidth, fontSize);

            foreach (var line in lines)
            {
                CheckPageBreak();

                var lineX = x;
                if (element.TextAlign == "center")
                {
                    var lineWidth = EstimateTextWidth(line, fontSize);
                    lineX = _marginLeft + (contentWidth - lineWidth) / 2;
                }
                else if (element.TextAlign == "right")
                {
                    var lineWidth = EstimateTextWidth(line, fontSize);
                    lineX = _pageWidth - _marginRight - lineWidth;
                }

                _currentPage.AddText(line, lineX, _currentY, new TextOptions
                {
                    FontSize = fontSize,
                    ColorR = element.ColorR,
                    ColorG = element.ColorG,
                    ColorB = element.ColorB
                });
                _currentY -= lineHeight;
            }

            _currentY -= spaceAfter;
        }

        private void RenderCode(HtmlElement element, double contentWidth)
        {
            var fontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize - 1;
            var lineHeight = fontSize * 1.2;
            var padding = 5.0;

            var lines = element.Content.Split('\n');

            foreach (var line in lines)
            {
                CheckPageBreak();
                _currentPage.AddText(line, _marginLeft + padding, _currentY, new TextOptions
                {
                    FontSize = fontSize,
                    FontName = "Courier",
                    ColorR = element.ColorR,
                    ColorG = element.ColorG,
                    ColorB = element.ColorB
                });
                _currentY -= lineHeight;
            }

            _currentY -= padding + fontSize * 0.5;
        }

        private void RenderHorizontalRule(double contentWidth)
        {
            var spaceAround = 10.0;
            _currentY -= spaceAround;
            CheckPageBreak();

            // Draw a line using raw PDF operators
            var lineY = _currentY.ToString("F2", CultureInfo.InvariantCulture);
            var x1 = _marginLeft.ToString("F2", CultureInfo.InvariantCulture);
            var x2 = (_marginLeft + contentWidth).ToString("F2", CultureInfo.InvariantCulture);
            _currentPage.AddContent($"q 0.7 0.7 0.7 RG 1 w {x1} {lineY} m {x2} {lineY} l S Q");

            _currentY -= spaceAround;
        }

        private void RenderTable(HtmlElement element, double contentWidth)
        {
            var table = element.Table;
            if (table == null || table.Rows.Count == 0) return;

            var fontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
            var cellPadding = 5.0;
            var rowHeight = fontSize + cellPadding * 2;

            // Calculate column count and widths
            var colCount = table.Rows.Max(r => r.Cells.Count);
            var colWidth = contentWidth / colCount;

            _currentY -= fontSize * 0.5;

            foreach (var row in table.Rows)
            {
                CheckPageBreak();

                var x = _marginLeft;

                // Draw cells
                foreach (var cell in row.Cells)
                {
                    // Draw cell content
                    var textY = _currentY - cellPadding - fontSize * 0.8;
                    _currentPage.AddText(cell.Content, x + cellPadding, textY, new TextOptions
                    {
                        FontSize = fontSize,
                        ColorR = 0,
                        ColorG = 0,
                        ColorB = 0
                    });

                    x += colWidth;
                }

                _currentY -= rowHeight;
            }

            _currentY -= fontSize * 0.5;
        }

        private List<string> WrapText(string text, double maxWidth, double fontSize)
        {
            var lines = new List<string>();
            if (string.IsNullOrEmpty(text)) return lines;

            // Normalize whitespace
            text = Regex.Replace(text, @"\s+", " ").Trim();

            var words = text.Split(' ');
            var currentLine = new StringBuilder();
            var charWidth = fontSize * 0.5; // Approximate character width

            foreach (var word in words)
            {
                var testLine = currentLine.Length > 0
                    ? currentLine + " " + word
                    : word;
                var testWidth = testLine.Length * charWidth;

                if (testWidth > maxWidth && currentLine.Length > 0)
                {
                    lines.Add(currentLine.ToString());
                    currentLine = new StringBuilder(word);
                }
                else
                {
                    if (currentLine.Length > 0)
                    {
                        currentLine.Append(" ");
                    }
                    currentLine.Append(word);
                }
            }

            if (currentLine.Length > 0)
            {
                lines.Add(currentLine.ToString());
            }

            return lines;
        }

        private double EstimateTextWidth(string text, double fontSize)
        {
            return text.Length * fontSize * 0.5;
        }

        private void CheckPageBreak()
        {
            if (_currentY < _marginBottom + 50)
            {
                AddNewPage();
            }
        }

        private string GetTagName(string tagContent)
        {
            var spacePos = tagContent.IndexOf(' ');
            var name = spacePos > 0 ? tagContent.Substring(0, spacePos) : tagContent;
            return name.TrimStart('/').TrimEnd('/');
        }

        private Dictionary<string, string> ParseAttributes(string tagContent)
        {
            var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var matches = Regex.Matches(tagContent, @"(\w+)\s*=\s*[""']([^""']*)[""']");

            foreach (Match match in matches)
            {
                attrs[match.Groups[1].Value] = match.Groups[2].Value;
            }

            return attrs;
        }

        private bool IsSelfClosingTag(string tagContent)
        {
            var tagName = GetTagName(tagContent).ToLowerInvariant();
            var selfClosing = new[] { "br", "hr", "img", "input", "meta", "link", "area", "base", "col", "embed", "param", "source", "track", "wbr" };
            return selfClosing.Contains(tagName) || tagContent.TrimEnd().EndsWith("/");
        }

        private string StripTags(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";

            // Replace common entities first
            html = DecodeHtml(html);

            // Remove all HTML tags
            html = Regex.Replace(html, @"<[^>]+>", " ");

            // Normalize whitespace
            html = Regex.Replace(html, @"\s+", " ");

            return html.Trim();
        }

        private string DecodeHtml(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";

            html = html.Replace("&nbsp;", " ");
            html = html.Replace("&amp;", "&");
            html = html.Replace("&lt;", "<");
            html = html.Replace("&gt;", ">");
            html = html.Replace("&quot;", "\"");
            html = html.Replace("&apos;", "'");
            html = html.Replace("&#39;", "'");
            html = html.Replace("&mdash;", "-");
            html = html.Replace("&ndash;", "-");
            html = html.Replace("&copy;", "(c)");
            html = html.Replace("&reg;", "(R)");
            html = html.Replace("&trade;", "(TM)");

            // Numeric entities
            html = Regex.Replace(html, @"&#(\d+);", m =>
            {
                var code = int.Parse(m.Groups[1].Value);
                return ((char)code).ToString();
            });

            html = Regex.Replace(html, @"&#x([0-9a-fA-F]+);", m =>
            {
                var code = System.Convert.ToInt32(m.Groups[1].Value, 16);
                return ((char)code).ToString();
            });

            return html;
        }
    }

    #region Supporting Types

    /// <summary>
    /// Options for HTML to PDF conversion.
    /// </summary>
    public sealed class HtmlToPdfOptions
    {
        /// <summary>Page size (default: A4).</summary>
        public PageSize PageSize { get; set; }

        /// <summary>Use landscape orientation.</summary>
        public bool Landscape { get; set; }

        /// <summary>Left margin in points (default: 72 = 1 inch).</summary>
        public double MarginLeft { get; set; } = 72;

        /// <summary>Right margin in points (default: 72 = 1 inch).</summary>
        public double MarginRight { get; set; } = 72;

        /// <summary>Top margin in points (default: 72 = 1 inch).</summary>
        public double MarginTop { get; set; } = 72;

        /// <summary>Bottom margin in points (default: 72 = 1 inch).</summary>
        public double MarginBottom { get; set; } = 72;

        /// <summary>Default font size in points (default: 12).</summary>
        public double DefaultFontSize { get; set; } = 12;

        /// <summary>Line height multiplier (default: 1.5).</summary>
        public double LineHeight { get; set; } = 1.5;

        /// <summary>PDF version (default: 1.7).</summary>
        public string PdfVersion { get; set; } = "1.7";
    }

    internal enum ElementType
    {
        Paragraph,
        Heading1,
        Heading2,
        Heading3,
        Heading4,
        Div,
        Span,
        Link,
        ListItem,
        Blockquote,
        Code,
        LineBreak,
        HorizontalRule,
        Table,
        Image
    }

    internal class HtmlElement
    {
        public ElementType Type { get; set; }
        public string Content { get; set; } = "";
        public double FontSize { get; set; }
        public string FontName { get; set; } = "Helvetica";
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Underline { get; set; }
        public double ColorR { get; set; }
        public double ColorG { get; set; }
        public double ColorB { get; set; }
        public double BgColorR { get; set; } = 1;
        public double BgColorG { get; set; } = 1;
        public double BgColorB { get; set; } = 1;
        public string TextAlign { get; set; } = "left";
        public int IndentLevel { get; set; }
        public double MarginLeft { get; set; }
        public double MarginTop { get; set; }
        public string Url { get; set; }
        public Dictionary<string, string> Attributes { get; set; } = new Dictionary<string, string>();
        public HtmlTable Table { get; set; }
    }

    internal class HtmlTable
    {
        public List<HtmlTableRow> Rows { get; } = new List<HtmlTableRow>();
    }

    internal class HtmlTableRow
    {
        public bool IsHeader { get; set; }
        public List<HtmlTableCell> Cells { get; } = new List<HtmlTableCell>();
    }

    internal class HtmlTableCell
    {
        public string Content { get; set; } = "";
        public int ColSpan { get; set; } = 1;
        public int RowSpan { get; set; } = 1;
    }

    #endregion
}
