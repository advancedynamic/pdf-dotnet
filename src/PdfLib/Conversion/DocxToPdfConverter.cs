using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using PdfLib.Document;
using PdfLib.Page;

namespace PdfLib.Conversion
{
    /// <summary>
    /// Converts DOCX (Word) documents to PDF.
    /// Parses Open XML format and renders to PDF.
    /// </summary>
    public sealed class DocxToPdfConverter
    {
        private readonly DocxToPdfOptions _options;
        private PdfDocument _document = null!;
        private Page.Page _currentPage = null!;
        private double _currentY;
        private double _pageWidth;
        private double _pageHeight;
        private double _marginLeft;
        private double _marginRight;
        private double _marginTop;
        private double _marginBottom;
        private readonly List<DocxElement> _elements = new List<DocxElement>();

        // Open XML namespaces
        private const string WordNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";

        /// <summary>
        /// Creates a new DOCX to PDF converter with default options.
        /// </summary>
        public DocxToPdfConverter() : this(new DocxToPdfOptions())
        {
        }

        /// <summary>
        /// Creates a new DOCX to PDF converter with specified options.
        /// </summary>
        public DocxToPdfConverter(DocxToPdfOptions options)
        {
            _options = options ?? new DocxToPdfOptions();
        }

        /// <summary>
        /// Convert DOCX bytes to PDF.
        /// </summary>
        public byte[] Convert(byte[] docxBytes)
        {
            if (docxBytes == null || docxBytes.Length == 0)
            {
                throw new ArgumentException("DOCX content cannot be empty", nameof(docxBytes));
            }

            InitializeDocument();

            using (var stream = new MemoryStream(docxBytes))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                ParseDocx(archive);
            }

            RenderElements();

            return _document.Render();
        }

        /// <summary>
        /// Convert DOCX file to PDF.
        /// </summary>
        public byte[] ConvertFile(string docxPath)
        {
            if (!File.Exists(docxPath))
            {
                throw new FileNotFoundException("DOCX file not found", docxPath);
            }

            var docxBytes = File.ReadAllBytes(docxPath);
            return Convert(docxBytes);
        }

        /// <summary>
        /// Convert DOCX bytes and save to file.
        /// </summary>
        public void ConvertToFile(byte[] docxBytes, string outputPath)
        {
            var pdfBytes = Convert(docxBytes);
            File.WriteAllBytes(outputPath, pdfBytes);
        }

        /// <summary>
        /// Convert DOCX file and save to PDF file.
        /// </summary>
        public void ConvertFileToFile(string docxPath, string outputPath)
        {
            var pdfBytes = ConvertFile(docxPath);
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

        private void ParseDocx(ZipArchive archive)
        {
            _elements.Clear();

            // Parse document.xml (main content)
            var documentEntry = archive.GetEntry("word/document.xml");
            if (documentEntry == null)
            {
                throw new InvalidOperationException("Invalid DOCX: word/document.xml not found");
            }

            // Try to get styles
            var styles = new Dictionary<string, DocxStyle>();
            var stylesEntry = archive.GetEntry("word/styles.xml");
            if (stylesEntry != null)
            {
                ParseStyles(stylesEntry, styles);
            }

            // Parse main document
            using (var stream = documentEntry.Open())
            {
                ParseDocumentXml(stream, styles);
            }

            // Extract document properties if available
            var corePropsEntry = archive.GetEntry("docProps/core.xml");
            if (corePropsEntry != null)
            {
                ParseCoreProperties(corePropsEntry);
            }
        }

        private void ParseStyles(ZipArchiveEntry entry, Dictionary<string, DocxStyle> styles)
        {
            using (var stream = entry.Open())
            {
                var doc = new XmlDocument();
                doc.Load(stream);

                var nsmgr = new XmlNamespaceManager(doc.NameTable);
                nsmgr.AddNamespace("w", WordNs);

                var styleNodes = doc.SelectNodes("//w:style", nsmgr);
                if (styleNodes != null)
                {
                    foreach (XmlNode node in styleNodes)
                    {
                        var styleId = node.Attributes?["w:styleId"]?.Value;
                        if (string.IsNullOrEmpty(styleId)) continue;

                        var style = new DocxStyle { StyleId = styleId };

                        // Parse run properties
                        var rPr = node.SelectSingleNode("w:rPr", nsmgr);
                        if (rPr != null)
                        {
                            ParseRunProperties(rPr, nsmgr, style);
                        }

                        // Parse paragraph properties
                        var pPr = node.SelectSingleNode("w:pPr", nsmgr);
                        if (pPr != null)
                        {
                            ParseParagraphProperties(pPr, nsmgr, style);
                        }

                        styles[styleId] = style;
                    }
                }
            }
        }

        private void ParseRunProperties(XmlNode rPr, XmlNamespaceManager nsmgr, DocxStyle style)
        {
            // Font size (half-points)
            var szNode = rPr.SelectSingleNode("w:sz", nsmgr);
            if (szNode?.Attributes?["w:val"] != null)
            {
                if (int.TryParse(szNode.Attributes["w:val"]!.Value, out int halfPoints))
                {
                    style.FontSize = halfPoints / 2.0;
                }
            }

            // Bold
            var bNode = rPr.SelectSingleNode("w:b", nsmgr);
            if (bNode != null)
            {
                style.Bold = true;
            }

            // Italic
            var iNode = rPr.SelectSingleNode("w:i", nsmgr);
            if (iNode != null)
            {
                style.Italic = true;
            }

            // Underline
            var uNode = rPr.SelectSingleNode("w:u", nsmgr);
            if (uNode != null)
            {
                style.Underline = true;
            }

            // Color
            var colorNode = rPr.SelectSingleNode("w:color", nsmgr);
            if (colorNode?.Attributes?["w:val"] != null)
            {
                style.Color = ParseColor(colorNode.Attributes["w:val"]!.Value);
            }
        }

        private void ParseParagraphProperties(XmlNode pPr, XmlNamespaceManager nsmgr, DocxStyle style)
        {
            // Alignment
            var jcNode = pPr.SelectSingleNode("w:jc", nsmgr);
            if (jcNode?.Attributes?["w:val"] != null)
            {
                style.Alignment = jcNode.Attributes["w:val"]!.Value;
            }

            // Outline level (for headings)
            var outlineLvlNode = pPr.SelectSingleNode("w:outlineLvl", nsmgr);
            if (outlineLvlNode?.Attributes?["w:val"] != null)
            {
                if (int.TryParse(outlineLvlNode.Attributes["w:val"]!.Value, out int level))
                {
                    style.OutlineLevel = level;
                }
            }
        }

        private void ParseDocumentXml(Stream stream, Dictionary<string, DocxStyle> styles)
        {
            var doc = new XmlDocument();
            doc.Load(stream);

            var nsmgr = new XmlNamespaceManager(doc.NameTable);
            nsmgr.AddNamespace("w", WordNs);
            nsmgr.AddNamespace("r", RelNs);
            nsmgr.AddNamespace("a", DrawingNs);

            // Find body
            var bodyNode = doc.SelectSingleNode("//w:body", nsmgr);
            if (bodyNode == null) return;

            foreach (XmlNode childNode in bodyNode.ChildNodes)
            {
                if (childNode.Name == "w:p")
                {
                    ParseParagraph(childNode, nsmgr, styles);
                }
                else if (childNode.Name == "w:tbl")
                {
                    ParseTable(childNode, nsmgr, styles);
                }
            }
        }

        private void ParseParagraph(XmlNode paraNode, XmlNamespaceManager nsmgr, Dictionary<string, DocxStyle> styles)
        {
            var element = new DocxElement { Type = DocxElementType.Paragraph };

            // Get paragraph properties
            var pPr = paraNode.SelectSingleNode("w:pPr", nsmgr);
            if (pPr != null)
            {
                // Check for style reference
                var pStyleNode = pPr.SelectSingleNode("w:pStyle", nsmgr);
                if (pStyleNode?.Attributes?["w:val"] != null)
                {
                    var styleId = pStyleNode.Attributes["w:val"]!.Value;
                    if (styles.TryGetValue(styleId, out var style))
                    {
                        ApplyStyle(element, style);
                    }

                    // Detect headings
                    if (styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) ||
                        styleId.StartsWith("Title", StringComparison.OrdinalIgnoreCase))
                    {
                        element.Type = DocxElementType.Heading;
                        if (int.TryParse(Regex.Match(styleId, @"\d+").Value, out int level))
                        {
                            element.HeadingLevel = level;
                        }
                        else
                        {
                            element.HeadingLevel = 1;
                        }
                    }
                }

                // Get alignment
                var jcNode = pPr.SelectSingleNode("w:jc", nsmgr);
                if (jcNode?.Attributes?["w:val"] != null)
                {
                    element.Alignment = jcNode.Attributes["w:val"]!.Value;
                }

                // Check for list
                var numPrNode = pPr.SelectSingleNode("w:numPr", nsmgr);
                if (numPrNode != null)
                {
                    element.Type = DocxElementType.ListItem;
                    var ilvlNode = numPrNode.SelectSingleNode("w:ilvl", nsmgr);
                    if (ilvlNode?.Attributes?["w:val"] != null)
                    {
                        if (int.TryParse(ilvlNode.Attributes["w:val"]!.Value, out int level))
                        {
                            element.ListLevel = level;
                        }
                    }
                }
            }

            // Extract text from runs
            var runs = paraNode.SelectNodes("w:r", nsmgr);
            if (runs != null)
            {
                var textBuilder = new StringBuilder();
                foreach (XmlNode runNode in runs)
                {
                    // Get run properties
                    var rPr = runNode.SelectSingleNode("w:rPr", nsmgr);
                    if (rPr != null)
                    {
                        // Font size
                        var szNode = rPr.SelectSingleNode("w:sz", nsmgr);
                        if (szNode?.Attributes?["w:val"] != null)
                        {
                            if (int.TryParse(szNode.Attributes["w:val"]!.Value, out int halfPoints))
                            {
                                element.FontSize = halfPoints / 2.0;
                            }
                        }

                        // Bold
                        if (rPr.SelectSingleNode("w:b", nsmgr) != null)
                        {
                            element.Bold = true;
                        }

                        // Italic
                        if (rPr.SelectSingleNode("w:i", nsmgr) != null)
                        {
                            element.Italic = true;
                        }

                        // Color
                        var colorNode = rPr.SelectSingleNode("w:color", nsmgr);
                        if (colorNode?.Attributes?["w:val"] != null)
                        {
                            element.Color = ParseColor(colorNode.Attributes["w:val"]!.Value);
                        }
                    }

                    // Get text content
                    var textNodes = runNode.SelectNodes("w:t", nsmgr);
                    if (textNodes != null)
                    {
                        foreach (XmlNode textNode in textNodes)
                        {
                            textBuilder.Append(textNode.InnerText);
                        }
                    }

                    // Handle tabs
                    if (runNode.SelectSingleNode("w:tab", nsmgr) != null)
                    {
                        textBuilder.Append("\t");
                    }

                    // Handle breaks
                    if (runNode.SelectSingleNode("w:br", nsmgr) != null)
                    {
                        textBuilder.Append("\n");
                    }
                }

                element.Text = textBuilder.ToString();
            }

            if (!string.IsNullOrWhiteSpace(element.Text))
            {
                _elements.Add(element);
            }
            else
            {
                // Empty paragraph = line break
                _elements.Add(new DocxElement { Type = DocxElementType.LineBreak });
            }
        }

        private void ParseTable(XmlNode tableNode, XmlNamespaceManager nsmgr, Dictionary<string, DocxStyle> styles)
        {
            var tableElement = new DocxElement { Type = DocxElementType.Table };
            tableElement.TableRows = new List<List<string>>();

            var rowNodes = tableNode.SelectNodes("w:tr", nsmgr);
            if (rowNodes != null)
            {
                foreach (XmlNode rowNode in rowNodes)
                {
                    var row = new List<string>();
                    var cellNodes = rowNode.SelectNodes("w:tc", nsmgr);
                    if (cellNodes != null)
                    {
                        foreach (XmlNode cellNode in cellNodes)
                        {
                            var cellText = new StringBuilder();
                            var paraNodes = cellNode.SelectNodes("w:p", nsmgr);
                            if (paraNodes != null)
                            {
                                foreach (XmlNode paraNode in paraNodes)
                                {
                                    var textNodes = paraNode.SelectNodes(".//w:t", nsmgr);
                                    if (textNodes != null)
                                    {
                                        foreach (XmlNode textNode in textNodes)
                                        {
                                            cellText.Append(textNode.InnerText);
                                        }
                                    }
                                }
                            }
                            row.Add(cellText.ToString());
                        }
                    }
                    tableElement.TableRows.Add(row);
                }
            }

            if (tableElement.TableRows.Count > 0)
            {
                _elements.Add(tableElement);
            }
        }

        private void ParseCoreProperties(ZipArchiveEntry entry)
        {
            try
            {
                using (var stream = entry.Open())
                {
                    var doc = new XmlDocument();
                    doc.Load(stream);

                    var nsmgr = new XmlNamespaceManager(doc.NameTable);
                    nsmgr.AddNamespace("dc", "http://purl.org/dc/elements/1.1/");
                    nsmgr.AddNamespace("cp", "http://schemas.openxmlformats.org/package/2006/metadata/core-properties");

                    var titleNode = doc.SelectSingleNode("//dc:title", nsmgr);
                    if (titleNode != null && !string.IsNullOrEmpty(titleNode.InnerText))
                    {
                        _document.SetTitle(titleNode.InnerText);
                    }

                    var authorNode = doc.SelectSingleNode("//dc:creator", nsmgr);
                    if (authorNode != null && !string.IsNullOrEmpty(authorNode.InnerText))
                    {
                        _document.SetAuthor(authorNode.InnerText);
                    }

                    var subjectNode = doc.SelectSingleNode("//dc:subject", nsmgr);
                    if (subjectNode != null && !string.IsNullOrEmpty(subjectNode.InnerText))
                    {
                        _document.SetSubject(subjectNode.InnerText);
                    }
                }
            }
            catch
            {
                // Ignore errors in metadata parsing
            }
        }

        private void ApplyStyle(DocxElement element, DocxStyle style)
        {
            if (style.FontSize > 0)
            {
                element.FontSize = style.FontSize;
            }
            element.Bold = style.Bold;
            element.Italic = style.Italic;
            element.Underline = style.Underline;
            if (style.Color != null)
            {
                element.Color = style.Color;
            }
            if (!string.IsNullOrEmpty(style.Alignment))
            {
                element.Alignment = style.Alignment;
            }
        }

        private (double r, double g, double b)? ParseColor(string colorValue)
        {
            if (string.IsNullOrEmpty(colorValue) || colorValue.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            try
            {
                if (colorValue.Length == 6)
                {
                    var r = int.Parse(colorValue.Substring(0, 2), NumberStyles.HexNumber) / 255.0;
                    var g = int.Parse(colorValue.Substring(2, 2), NumberStyles.HexNumber) / 255.0;
                    var b = int.Parse(colorValue.Substring(4, 2), NumberStyles.HexNumber) / 255.0;
                    return (r, g, b);
                }
            }
            catch
            {
                // Ignore parse errors
            }

            return null;
        }

        private void RenderElements()
        {
            var contentWidth = _pageWidth - _marginLeft - _marginRight;

            foreach (var element in _elements)
            {
                switch (element.Type)
                {
                    case DocxElementType.Heading:
                        RenderHeading(element, contentWidth);
                        break;
                    case DocxElementType.Paragraph:
                        RenderParagraph(element, contentWidth);
                        break;
                    case DocxElementType.ListItem:
                        RenderListItem(element, contentWidth);
                        break;
                    case DocxElementType.Table:
                        RenderTable(element, contentWidth);
                        break;
                    case DocxElementType.LineBreak:
                        RenderLineBreak();
                        break;
                }
            }
        }

        private void RenderHeading(DocxElement element, double contentWidth)
        {
            // Heading font sizes based on level
            var fontSize = element.HeadingLevel switch
            {
                1 => 24.0,
                2 => 20.0,
                3 => 16.0,
                4 => 14.0,
                5 => 12.0,
                _ => 11.0
            };

            if (element.FontSize > 0)
            {
                fontSize = element.FontSize;
            }

            var lineHeight = fontSize * 1.5;
            EnsureSpace(lineHeight + 10);

            // Add spacing before heading
            _currentY -= 10;

            var options = new TextOptions
            {
                FontName = "Helvetica-Bold",
                FontSize = fontSize
            };

            if (element.Color != null)
            {
                options.ColorR = element.Color.Value.r;
                options.ColorG = element.Color.Value.g;
                options.ColorB = element.Color.Value.b;
            }

            var x = CalculateX(element.Alignment, contentWidth, element.Text ?? "", fontSize);
            _currentPage.AddText(element.Text ?? "", x, _currentY, options);
            _currentY -= lineHeight;
        }

        private void RenderParagraph(DocxElement element, double contentWidth)
        {
            var fontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
            var lineHeight = fontSize * 1.4;
            var text = element.Text ?? "";

            // Word wrap
            var lines = WrapText(text, contentWidth, fontSize);

            foreach (var line in lines)
            {
                EnsureSpace(lineHeight);

                var fontName = "Helvetica";
                if (element.Bold && element.Italic)
                {
                    fontName = "Helvetica-BoldOblique";
                }
                else if (element.Bold)
                {
                    fontName = "Helvetica-Bold";
                }
                else if (element.Italic)
                {
                    fontName = "Helvetica-Oblique";
                }

                var options = new TextOptions
                {
                    FontName = fontName,
                    FontSize = fontSize
                };

                if (element.Color != null)
                {
                    options.ColorR = element.Color.Value.r;
                    options.ColorG = element.Color.Value.g;
                    options.ColorB = element.Color.Value.b;
                }

                var x = CalculateX(element.Alignment, contentWidth, line, fontSize);
                _currentPage.AddText(line, x, _currentY, options);
                _currentY -= lineHeight;
            }

            // Paragraph spacing
            _currentY -= 5;
        }

        private void RenderListItem(DocxElement element, double contentWidth)
        {
            var fontSize = element.FontSize > 0 ? element.FontSize : _options.DefaultFontSize;
            var lineHeight = fontSize * 1.4;
            var indent = 20 + (element.ListLevel * 15);

            EnsureSpace(lineHeight);

            // Bullet
            var bulletOptions = new TextOptions
            {
                FontName = "Helvetica",
                FontSize = fontSize
            };
            _currentPage.AddText("•", _marginLeft + indent - 10, _currentY, bulletOptions);

            // Text
            var text = element.Text ?? "";
            var lines = WrapText(text, contentWidth - indent, fontSize);

            foreach (var line in lines)
            {
                EnsureSpace(lineHeight);

                var options = new TextOptions
                {
                    FontName = "Helvetica",
                    FontSize = fontSize
                };

                if (element.Color != null)
                {
                    options.ColorR = element.Color.Value.r;
                    options.ColorG = element.Color.Value.g;
                    options.ColorB = element.Color.Value.b;
                }

                _currentPage.AddText(line, _marginLeft + indent, _currentY, options);
                _currentY -= lineHeight;
            }
        }

        private void RenderTable(DocxElement element, double contentWidth)
        {
            if (element.TableRows == null || element.TableRows.Count == 0) return;

            var fontSize = _options.DefaultFontSize;
            var lineHeight = fontSize * 1.5;
            var cellPadding = 5.0;

            // Calculate column widths
            var maxCols = element.TableRows.Max(r => r.Count);
            var colWidth = contentWidth / maxCols;

            // Render header row with bold
            var isFirstRow = true;
            foreach (var row in element.TableRows)
            {
                EnsureSpace(lineHeight + cellPadding * 2);

                var x = _marginLeft;
                for (int i = 0; i < row.Count; i++)
                {
                    var cellText = row[i];
                    var options = new TextOptions
                    {
                        FontName = isFirstRow ? "Helvetica-Bold" : "Helvetica",
                        FontSize = fontSize
                    };

                    // Truncate if too long
                    var maxChars = (int)(colWidth / (fontSize * 0.5));
                    if (cellText.Length > maxChars)
                    {
                        cellText = cellText.Substring(0, maxChars - 3) + "...";
                    }

                    _currentPage.AddText(cellText, x + cellPadding, _currentY, options);
                    x += colWidth;
                }

                _currentY -= lineHeight;

                // Draw line after header
                if (isFirstRow)
                {
                    DrawHorizontalLine(_marginLeft, _marginLeft + contentWidth, _currentY + 5);
                    _currentY -= 5;
                }

                isFirstRow = false;
            }

            _currentY -= 10;
        }

        private void RenderLineBreak()
        {
            _currentY -= _options.DefaultFontSize * 0.5;
        }

        private void DrawHorizontalLine(double x1, double x2, double y)
        {
            var content = $"q 0.5 w {x1:F2} {y:F2} m {x2:F2} {y:F2} l S Q";
            _currentPage.AddContent(content);
        }

        private double CalculateX(string? alignment, double contentWidth, string text, double fontSize)
        {
            var textWidth = text.Length * fontSize * 0.5;

            return alignment?.ToLowerInvariant() switch
            {
                "center" => _marginLeft + (contentWidth - textWidth) / 2,
                "right" => _marginLeft + contentWidth - textWidth,
                _ => _marginLeft
            };
        }

        private List<string> WrapText(string text, double maxWidth, double fontSize)
        {
            var lines = new List<string>();
            var charWidth = fontSize * 0.5;
            var maxChars = (int)(maxWidth / charWidth);

            if (maxChars <= 0) maxChars = 1;

            var paragraphs = text.Split('\n');
            foreach (var paragraph in paragraphs)
            {
                var words = paragraph.Split(' ');
                var currentLine = new StringBuilder();

                foreach (var word in words)
                {
                    if (currentLine.Length + word.Length + 1 <= maxChars)
                    {
                        if (currentLine.Length > 0)
                        {
                            currentLine.Append(' ');
                        }
                        currentLine.Append(word);
                    }
                    else
                    {
                        if (currentLine.Length > 0)
                        {
                            lines.Add(currentLine.ToString());
                            currentLine.Clear();
                        }

                        if (word.Length > maxChars)
                        {
                            // Break long word
                            var remaining = word;
                            while (remaining.Length > maxChars)
                            {
                                lines.Add(remaining.Substring(0, maxChars));
                                remaining = remaining.Substring(maxChars);
                            }
                            currentLine.Append(remaining);
                        }
                        else
                        {
                            currentLine.Append(word);
                        }
                    }
                }

                if (currentLine.Length > 0)
                {
                    lines.Add(currentLine.ToString());
                }
            }

            if (lines.Count == 0)
            {
                lines.Add("");
            }

            return lines;
        }

        private void EnsureSpace(double needed)
        {
            if (_currentY - needed < _marginBottom)
            {
                AddNewPage();
            }
        }
    }

    /// <summary>
    /// Options for DOCX to PDF conversion.
    /// </summary>
    public sealed class DocxToPdfOptions
    {
        /// <summary>
        /// Page size for the output PDF.
        /// </summary>
        public PageSize? PageSize { get; set; }

        /// <summary>
        /// Whether to use landscape orientation.
        /// </summary>
        public bool Landscape { get; set; }

        /// <summary>
        /// Left margin in points.
        /// </summary>
        public double MarginLeft { get; set; } = 72;

        /// <summary>
        /// Right margin in points.
        /// </summary>
        public double MarginRight { get; set; } = 72;

        /// <summary>
        /// Top margin in points.
        /// </summary>
        public double MarginTop { get; set; } = 72;

        /// <summary>
        /// Bottom margin in points.
        /// </summary>
        public double MarginBottom { get; set; } = 72;

        /// <summary>
        /// Default font size in points.
        /// </summary>
        public double DefaultFontSize { get; set; } = 11;

        /// <summary>
        /// PDF version to generate.
        /// </summary>
        public string PdfVersion { get; set; } = "1.4";
    }

    internal enum DocxElementType
    {
        Paragraph,
        Heading,
        ListItem,
        Table,
        LineBreak
    }

    internal sealed class DocxElement
    {
        public DocxElementType Type { get; set; }
        public string? Text { get; set; }
        public double FontSize { get; set; }
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Underline { get; set; }
        public (double r, double g, double b)? Color { get; set; }
        public string? Alignment { get; set; }
        public int HeadingLevel { get; set; } = 1;
        public int ListLevel { get; set; }
        public List<List<string>>? TableRows { get; set; }
    }

    internal sealed class DocxStyle
    {
        public string StyleId { get; set; } = "";
        public double FontSize { get; set; }
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Underline { get; set; }
        public (double r, double g, double b)? Color { get; set; }
        public string? Alignment { get; set; }
        public int OutlineLevel { get; set; } = -1;
    }
}
