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
    /// Converts PPTX (PowerPoint) documents to PDF.
    /// Parses Open XML format and renders slides to PDF.
    /// </summary>
    public sealed class PptxToPdfConverter
    {
        private readonly PptxToPdfOptions _options;
        private PdfDocument _document = null!;
        private Page.Page _currentPage = null!;
        private double _pageWidth;
        private double _pageHeight;
        private readonly List<PptxSlide> _slides = new List<PptxSlide>();

        // Open XML namespaces
        private const string PresentationNs = "http://schemas.openxmlformats.org/presentationml/2006/main";
        private const string DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        // EMU to points conversion (914400 EMUs per inch, 72 points per inch)
        private const double EmuToPoints = 72.0 / 914400.0;

        /// <summary>
        /// Creates a new PPTX to PDF converter with default options.
        /// </summary>
        public PptxToPdfConverter() : this(new PptxToPdfOptions())
        {
        }

        /// <summary>
        /// Creates a new PPTX to PDF converter with specified options.
        /// </summary>
        public PptxToPdfConverter(PptxToPdfOptions options)
        {
            _options = options ?? new PptxToPdfOptions();
        }

        /// <summary>
        /// Convert PPTX bytes to PDF.
        /// </summary>
        public byte[] Convert(byte[] pptxBytes)
        {
            if (pptxBytes == null || pptxBytes.Length == 0)
            {
                throw new ArgumentException("PPTX content cannot be empty", nameof(pptxBytes));
            }

            using (var stream = new MemoryStream(pptxBytes))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                ParsePptx(archive);
            }

            InitializeDocument();
            RenderSlides();

            return _document.Render();
        }

        /// <summary>
        /// Convert PPTX file to PDF.
        /// </summary>
        public byte[] ConvertFile(string pptxPath)
        {
            if (!File.Exists(pptxPath))
            {
                throw new FileNotFoundException("PPTX file not found", pptxPath);
            }

            var pptxBytes = File.ReadAllBytes(pptxPath);
            return Convert(pptxBytes);
        }

        /// <summary>
        /// Convert PPTX bytes and save to file.
        /// </summary>
        public void ConvertToFile(byte[] pptxBytes, string outputPath)
        {
            var pdfBytes = Convert(pptxBytes);
            File.WriteAllBytes(outputPath, pdfBytes);
        }

        /// <summary>
        /// Convert PPTX file and save to PDF file.
        /// </summary>
        public void ConvertFileToFile(string pptxPath, string outputPath)
        {
            var pdfBytes = ConvertFile(pptxPath);
            File.WriteAllBytes(outputPath, pdfBytes);
        }

        private void ParsePptx(ZipArchive archive)
        {
            _slides.Clear();

            // Get slide size from presentation.xml
            var presentationEntry = archive.GetEntry("ppt/presentation.xml");
            if (presentationEntry == null)
            {
                throw new InvalidOperationException("Invalid PPTX: ppt/presentation.xml not found");
            }

            double slideWidth = 720; // Default 10 inches
            double slideHeight = 540; // Default 7.5 inches

            using (var stream = presentationEntry.Open())
            {
                var doc = new XmlDocument();
                doc.Load(stream);

                var nsmgr = new XmlNamespaceManager(doc.NameTable);
                nsmgr.AddNamespace("p", PresentationNs);
                nsmgr.AddNamespace("a", DrawingNs);

                var sldSzNode = doc.SelectSingleNode("//p:sldSz", nsmgr);
                if (sldSzNode != null)
                {
                    var cxAttr = sldSzNode.Attributes?["cx"]?.Value;
                    var cyAttr = sldSzNode.Attributes?["cy"]?.Value;

                    if (cxAttr != null && long.TryParse(cxAttr, out long cx))
                    {
                        slideWidth = cx * EmuToPoints;
                    }
                    if (cyAttr != null && long.TryParse(cyAttr, out long cy))
                    {
                        slideHeight = cy * EmuToPoints;
                    }
                }

                // Get slide order from sldIdLst
                var slideIdNodes = doc.SelectNodes("//p:sldIdLst/p:sldId", nsmgr);
                if (slideIdNodes != null)
                {
                    foreach (XmlNode node in slideIdNodes)
                    {
                        var rIdAttr = node.Attributes?["r:id"]?.Value;
                        if (rIdAttr != null)
                        {
                            // We'll use the order from the presentation
                        }
                    }
                }
            }

            _pageWidth = slideWidth;
            _pageHeight = slideHeight;

            // Find all slide files
            var slideEntries = archive.Entries
                .Where(e => Regex.IsMatch(e.FullName, @"ppt/slides/slide\d+\.xml"))
                .OrderBy(e =>
                {
                    var match = Regex.Match(e.FullName, @"slide(\d+)\.xml");
                    return match.Success ? int.Parse(match.Groups[1].Value) : 0;
                })
                .ToList();

            foreach (var slideEntry in slideEntries)
            {
                var slide = ParseSlide(slideEntry);
                _slides.Add(slide);
            }

            // Extract document properties
            var corePropsEntry = archive.GetEntry("docProps/core.xml");
            if (corePropsEntry != null)
            {
                ParseCoreProperties(corePropsEntry);
            }
        }

        private PptxSlide ParseSlide(ZipArchiveEntry entry)
        {
            var slide = new PptxSlide();

            using (var stream = entry.Open())
            {
                var doc = new XmlDocument();
                doc.Load(stream);

                var nsmgr = new XmlNamespaceManager(doc.NameTable);
                nsmgr.AddNamespace("p", PresentationNs);
                nsmgr.AddNamespace("a", DrawingNs);
                nsmgr.AddNamespace("r", RelNs);

                // Parse shapes in the slide tree
                var spTreeNode = doc.SelectSingleNode("//p:spTree", nsmgr);
                if (spTreeNode != null)
                {
                    ParseShapeTree(spTreeNode, nsmgr, slide);
                }
            }

            return slide;
        }

        private void ParseShapeTree(XmlNode spTreeNode, XmlNamespaceManager nsmgr, PptxSlide slide)
        {
            // Parse shapes (sp)
            var shapeNodes = spTreeNode.SelectNodes("p:sp", nsmgr);
            if (shapeNodes != null)
            {
                foreach (XmlNode shapeNode in shapeNodes)
                {
                    var element = ParseShape(shapeNode, nsmgr);
                    if (element != null)
                    {
                        slide.Elements.Add(element);
                    }
                }
            }

            // Parse pictures (pic) - just extract alt text or note there's an image
            var picNodes = spTreeNode.SelectNodes("p:pic", nsmgr);
            if (picNodes != null)
            {
                foreach (XmlNode picNode in picNodes)
                {
                    var element = ParsePicture(picNode, nsmgr);
                    if (element != null)
                    {
                        slide.Elements.Add(element);
                    }
                }
            }

            // Parse grouped shapes
            var grpSpNodes = spTreeNode.SelectNodes("p:grpSp", nsmgr);
            if (grpSpNodes != null)
            {
                foreach (XmlNode grpSpNode in grpSpNodes)
                {
                    ParseShapeTree(grpSpNode, nsmgr, slide);
                }
            }
        }

        private PptxElement? ParseShape(XmlNode shapeNode, XmlNamespaceManager nsmgr)
        {
            var element = new PptxElement { Type = PptxElementType.TextBox };

            // Get position and size
            var xfrmNode = shapeNode.SelectSingleNode(".//p:xfrm | .//a:xfrm", nsmgr);
            if (xfrmNode != null)
            {
                ParseTransform(xfrmNode, nsmgr, element);
            }

            // Get placeholder type (for title, subtitle, etc.)
            var phNode = shapeNode.SelectSingleNode(".//p:ph", nsmgr);
            if (phNode != null)
            {
                var typeAttr = phNode.Attributes?["type"]?.Value;
                element.PlaceholderType = typeAttr;

                if (typeAttr == "title" || typeAttr == "ctrTitle")
                {
                    element.Type = PptxElementType.Title;
                }
                else if (typeAttr == "subTitle")
                {
                    element.Type = PptxElementType.Subtitle;
                }
                else if (typeAttr == "body")
                {
                    element.Type = PptxElementType.Body;
                }
            }

            // Parse text content
            var txBodyNode = shapeNode.SelectSingleNode("p:txBody", nsmgr);
            if (txBodyNode != null)
            {
                ParseTextBody(txBodyNode, nsmgr, element);
            }

            if (element.TextRuns.Count > 0)
            {
                return element;
            }

            return null;
        }

        private PptxElement? ParsePicture(XmlNode picNode, XmlNamespaceManager nsmgr)
        {
            var element = new PptxElement { Type = PptxElementType.Image };

            // Get position and size
            var xfrmNode = picNode.SelectSingleNode(".//p:xfrm | .//a:xfrm", nsmgr);
            if (xfrmNode != null)
            {
                ParseTransform(xfrmNode, nsmgr, element);
            }

            // We'll just add a placeholder for images
            var textRun = new PptxTextRun { Text = "[Image]", FontSize = 10 };
            element.TextRuns.Add(textRun);

            return element;
        }

        private void ParseTransform(XmlNode xfrmNode, XmlNamespaceManager nsmgr, PptxElement element)
        {
            var offNode = xfrmNode.SelectSingleNode("a:off", nsmgr);
            if (offNode != null)
            {
                var xAttr = offNode.Attributes?["x"]?.Value;
                var yAttr = offNode.Attributes?["y"]?.Value;

                if (xAttr != null && long.TryParse(xAttr, out long x))
                {
                    element.X = x * EmuToPoints;
                }
                if (yAttr != null && long.TryParse(yAttr, out long y))
                {
                    element.Y = y * EmuToPoints;
                }
            }

            var extNode = xfrmNode.SelectSingleNode("a:ext", nsmgr);
            if (extNode != null)
            {
                var cxAttr = extNode.Attributes?["cx"]?.Value;
                var cyAttr = extNode.Attributes?["cy"]?.Value;

                if (cxAttr != null && long.TryParse(cxAttr, out long cx))
                {
                    element.Width = cx * EmuToPoints;
                }
                if (cyAttr != null && long.TryParse(cyAttr, out long cy))
                {
                    element.Height = cy * EmuToPoints;
                }
            }
        }

        private void ParseTextBody(XmlNode txBodyNode, XmlNamespaceManager nsmgr, PptxElement element)
        {
            var paragraphNodes = txBodyNode.SelectNodes("a:p", nsmgr);
            if (paragraphNodes == null) return;

            foreach (XmlNode pNode in paragraphNodes)
            {
                // Get paragraph properties
                var pPrNode = pNode.SelectSingleNode("a:pPr", nsmgr);
                string? alignment = null;
                int bulletLevel = -1;

                if (pPrNode != null)
                {
                    var algnAttr = pPrNode.Attributes?["algn"]?.Value;
                    alignment = algnAttr;

                    var lvlAttr = pPrNode.Attributes?["lvl"]?.Value;
                    if (lvlAttr != null && int.TryParse(lvlAttr, out int lvl))
                    {
                        bulletLevel = lvl;
                    }

                    // Check for bullets
                    var buCharNode = pPrNode.SelectSingleNode("a:buChar", nsmgr);
                    var buAutoNumNode = pPrNode.SelectSingleNode("a:buAutoNum", nsmgr);
                    if (buCharNode != null || buAutoNumNode != null)
                    {
                        if (bulletLevel < 0) bulletLevel = 0;
                    }
                }

                // Parse runs
                var runNodes = pNode.SelectNodes("a:r", nsmgr);
                if (runNodes != null && runNodes.Count > 0)
                {
                    var paragraphText = new StringBuilder();
                    double fontSize = 18;
                    bool bold = false;
                    bool italic = false;
                    (double r, double g, double b)? color = null;

                    foreach (XmlNode rNode in runNodes)
                    {
                        // Run properties
                        var rPrNode = rNode.SelectSingleNode("a:rPr", nsmgr);
                        if (rPrNode != null)
                        {
                            var szAttr = rPrNode.Attributes?["sz"]?.Value;
                            if (szAttr != null && int.TryParse(szAttr, out int sz))
                            {
                                fontSize = sz / 100.0; // Convert from hundredths of a point
                            }

                            var bAttr = rPrNode.Attributes?["b"]?.Value;
                            bold = bAttr == "1";

                            var iAttr = rPrNode.Attributes?["i"]?.Value;
                            italic = iAttr == "1";

                            // Solid fill color
                            var srgbClrNode = rPrNode.SelectSingleNode(".//a:srgbClr", nsmgr);
                            if (srgbClrNode != null)
                            {
                                var valAttr = srgbClrNode.Attributes?["val"]?.Value;
                                if (valAttr != null)
                                {
                                    color = ParseColor(valAttr);
                                }
                            }
                        }

                        // Text content
                        var tNode = rNode.SelectSingleNode("a:t", nsmgr);
                        if (tNode != null)
                        {
                            paragraphText.Append(tNode.InnerText);
                        }
                    }

                    if (paragraphText.Length > 0)
                    {
                        var textRun = new PptxTextRun
                        {
                            Text = paragraphText.ToString(),
                            FontSize = fontSize,
                            Bold = bold,
                            Italic = italic,
                            Color = color,
                            Alignment = alignment,
                            BulletLevel = bulletLevel
                        };
                        element.TextRuns.Add(textRun);
                    }
                }
                else
                {
                    // Empty paragraph (line break)
                    element.TextRuns.Add(new PptxTextRun { Text = "", FontSize = 12 });
                }
            }
        }

        private (double r, double g, double b)? ParseColor(string colorValue)
        {
            if (string.IsNullOrEmpty(colorValue)) return null;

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

        private void ParseCoreProperties(ZipArchiveEntry entry)
        {
            // Will be called after _document is initialized
        }

        private void InitializeDocument()
        {
            _document = PdfDocument.Create()
                .SetVersion(_options.PdfVersion);

            // Use slide dimensions if not overridden
            if (_options.UseSlideSize)
            {
                // Create custom page size from slide dimensions
            }
        }

        private void RenderSlides()
        {
            var slideNum = 0;
            foreach (var slide in _slides)
            {
                slideNum++;
                AddSlidePage();
                RenderSlide(slide, slideNum);
            }
        }

        private void AddSlidePage()
        {
            PageSize pageSize;

            if (_options.UseSlideSize && _pageWidth > 0 && _pageHeight > 0)
            {
                pageSize = PageSize.FromPoints(_pageWidth, _pageHeight);
            }
            else
            {
                pageSize = _options.PageSize ?? PageSize.A4();
                if (_options.Landscape)
                {
                    pageSize = pageSize.Landscape();
                }
            }

            _document.AddPage(pageSize);
            _currentPage = _document.CurrentPage;
        }

        private void RenderSlide(PptxSlide slide, int slideNum)
        {
            var pageSize = _options.PageSize ?? PageSize.A4();
            if (_options.Landscape)
            {
                pageSize = pageSize.Landscape();
            }

            double pdfWidth, pdfHeight;
            if (_options.UseSlideSize && _pageWidth > 0 && _pageHeight > 0)
            {
                pdfWidth = _pageWidth;
                pdfHeight = _pageHeight;
            }
            else
            {
                pdfWidth = pageSize.Width;
                pdfHeight = pageSize.Height;
            }

            // Calculate scale factors
            var scaleX = pdfWidth / (_pageWidth > 0 ? _pageWidth : pdfWidth);
            var scaleY = pdfHeight / (_pageHeight > 0 ? _pageHeight : pdfHeight);
            var scale = Math.Min(scaleX, scaleY);

            // Sort elements by Y position (top to bottom)
            var sortedElements = slide.Elements.OrderBy(e => e.Y).ToList();

            foreach (var element in sortedElements)
            {
                RenderElement(element, pdfWidth, pdfHeight, scale);
            }

            // Add slide number if enabled
            if (_options.ShowSlideNumbers)
            {
                var numOptions = new TextOptions
                {
                    FontName = "Helvetica",
                    FontSize = 10
                };
                _currentPage.AddText($"Slide {slideNum}", pdfWidth - 60, 20, numOptions);
            }
        }

        private void RenderElement(PptxElement element, double pdfWidth, double pdfHeight, double scale)
        {
            // Convert position (PPTX Y is from top, PDF Y is from bottom)
            var x = element.X * scale + _options.MarginLeft;
            var y = pdfHeight - (element.Y * scale) - _options.MarginTop;

            foreach (var run in element.TextRuns)
            {
                if (string.IsNullOrEmpty(run.Text))
                {
                    y -= run.FontSize * scale * 1.2;
                    continue;
                }

                var fontSize = run.FontSize * scale;
                if (fontSize < 6) fontSize = 6;
                if (fontSize > 72) fontSize = 72;

                // Adjust font size based on element type
                if (element.Type == PptxElementType.Title)
                {
                    fontSize = Math.Max(fontSize, 24);
                }
                else if (element.Type == PptxElementType.Subtitle)
                {
                    fontSize = Math.Max(fontSize, 18);
                }

                var fontName = "Helvetica";
                if (run.Bold && run.Italic)
                {
                    fontName = "Helvetica-BoldOblique";
                }
                else if (run.Bold)
                {
                    fontName = "Helvetica-Bold";
                }
                else if (run.Italic)
                {
                    fontName = "Helvetica-Oblique";
                }

                var options = new TextOptions
                {
                    FontName = fontName,
                    FontSize = fontSize
                };

                if (run.Color != null)
                {
                    options.ColorR = run.Color.Value.r;
                    options.ColorG = run.Color.Value.g;
                    options.ColorB = run.Color.Value.b;
                }

                // Calculate X based on alignment
                var textX = x;
                if (run.Alignment == "ctr" && element.Width > 0)
                {
                    var textWidth = run.Text.Length * fontSize * 0.5;
                    textX = x + (element.Width * scale - textWidth) / 2;
                }
                else if (run.Alignment == "r" && element.Width > 0)
                {
                    var textWidth = run.Text.Length * fontSize * 0.5;
                    textX = x + element.Width * scale - textWidth;
                }

                // Add bullet if needed
                if (run.BulletLevel >= 0)
                {
                    var indent = 20 + run.BulletLevel * 15;
                    var bulletOptions = new TextOptions
                    {
                        FontName = "Helvetica",
                        FontSize = fontSize
                    };
                    _currentPage.AddText("•", textX + indent - 10, y, bulletOptions);
                    textX += indent;
                }

                // Word wrap long text
                var maxWidth = element.Width > 0 ? element.Width * scale : pdfWidth - x - _options.MarginRight;
                var lines = WrapText(run.Text, maxWidth, fontSize);

                foreach (var line in lines)
                {
                    if (y > 0 && y < pdfHeight)
                    {
                        _currentPage.AddText(line, textX, y, options);
                    }
                    y -= fontSize * 1.3;
                }
            }
        }

        private List<string> WrapText(string text, double maxWidth, double fontSize)
        {
            var lines = new List<string>();
            var charWidth = fontSize * 0.5;
            var maxChars = (int)(maxWidth / charWidth);

            if (maxChars <= 0) maxChars = 1;

            var words = text.Split(' ');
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
                    currentLine.Append(word);
                }
            }

            if (currentLine.Length > 0)
            {
                lines.Add(currentLine.ToString());
            }

            if (lines.Count == 0)
            {
                lines.Add("");
            }

            return lines;
        }
    }

    /// <summary>
    /// Options for PPTX to PDF conversion.
    /// </summary>
    public sealed class PptxToPdfOptions
    {
        /// <summary>
        /// Page size for the output PDF. If UseSlideSize is true, this is ignored.
        /// </summary>
        public PageSize? PageSize { get; set; }

        /// <summary>
        /// Whether to use landscape orientation.
        /// </summary>
        public bool Landscape { get; set; } = true;

        /// <summary>
        /// Whether to use the original slide dimensions for PDF page size.
        /// </summary>
        public bool UseSlideSize { get; set; } = true;

        /// <summary>
        /// Left margin in points.
        /// </summary>
        public double MarginLeft { get; set; } = 20;

        /// <summary>
        /// Right margin in points.
        /// </summary>
        public double MarginRight { get; set; } = 20;

        /// <summary>
        /// Top margin in points.
        /// </summary>
        public double MarginTop { get; set; } = 20;

        /// <summary>
        /// Bottom margin in points.
        /// </summary>
        public double MarginBottom { get; set; } = 20;

        /// <summary>
        /// Whether to show slide numbers on each page.
        /// </summary>
        public bool ShowSlideNumbers { get; set; } = true;

        /// <summary>
        /// PDF version to generate.
        /// </summary>
        public string PdfVersion { get; set; } = "1.4";
    }

    internal sealed class PptxSlide
    {
        public List<PptxElement> Elements { get; } = new List<PptxElement>();
    }

    internal enum PptxElementType
    {
        TextBox,
        Title,
        Subtitle,
        Body,
        Image
    }

    internal sealed class PptxElement
    {
        public PptxElementType Type { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public string? PlaceholderType { get; set; }
        public List<PptxTextRun> TextRuns { get; } = new List<PptxTextRun>();
    }

    internal sealed class PptxTextRun
    {
        public string Text { get; set; } = "";
        public double FontSize { get; set; } = 18;
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public (double r, double g, double b)? Color { get; set; }
        public string? Alignment { get; set; }
        public int BulletLevel { get; set; } = -1;
    }
}
