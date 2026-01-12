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
    /// Converts XLSX (Excel) documents to PDF.
    /// Parses Open XML format and renders spreadsheet to PDF.
    /// </summary>
    public sealed class XlsxToPdfConverter
    {
        private readonly XlsxToPdfOptions _options;
        private PdfDocument _document = null!;
        private Page.Page _currentPage = null!;
        private double _currentY;
        private double _pageWidth;
        private double _pageHeight;
        private double _marginLeft;
        private double _marginRight;
        private double _marginTop;
        private double _marginBottom;
        private readonly List<XlsxSheet> _sheets = new List<XlsxSheet>();
        private readonly List<string> _sharedStrings = new List<string>();

        // Open XML namespaces
        private const string SpreadsheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        /// <summary>
        /// Creates a new XLSX to PDF converter with default options.
        /// </summary>
        public XlsxToPdfConverter() : this(new XlsxToPdfOptions())
        {
        }

        /// <summary>
        /// Creates a new XLSX to PDF converter with specified options.
        /// </summary>
        public XlsxToPdfConverter(XlsxToPdfOptions options)
        {
            _options = options ?? new XlsxToPdfOptions();
        }

        /// <summary>
        /// Convert XLSX bytes to PDF.
        /// </summary>
        public byte[] Convert(byte[] xlsxBytes)
        {
            if (xlsxBytes == null || xlsxBytes.Length == 0)
            {
                throw new ArgumentException("XLSX content cannot be empty", nameof(xlsxBytes));
            }

            InitializeDocument();

            using (var stream = new MemoryStream(xlsxBytes))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                ParseXlsx(archive);
            }

            RenderSheets();

            return _document.Render();
        }

        /// <summary>
        /// Convert XLSX file to PDF.
        /// </summary>
        public byte[] ConvertFile(string xlsxPath)
        {
            if (!File.Exists(xlsxPath))
            {
                throw new FileNotFoundException("XLSX file not found", xlsxPath);
            }

            var xlsxBytes = File.ReadAllBytes(xlsxPath);
            return Convert(xlsxBytes);
        }

        /// <summary>
        /// Convert XLSX bytes and save to file.
        /// </summary>
        public void ConvertToFile(byte[] xlsxBytes, string outputPath)
        {
            var pdfBytes = Convert(xlsxBytes);
            File.WriteAllBytes(outputPath, pdfBytes);
        }

        /// <summary>
        /// Convert XLSX file and save to PDF file.
        /// </summary>
        public void ConvertFileToFile(string xlsxPath, string outputPath)
        {
            var pdfBytes = ConvertFile(xlsxPath);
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

        private void ParseXlsx(ZipArchive archive)
        {
            _sheets.Clear();
            _sharedStrings.Clear();

            // Parse shared strings
            var sharedStringsEntry = archive.GetEntry("xl/sharedStrings.xml");
            if (sharedStringsEntry != null)
            {
                ParseSharedStrings(sharedStringsEntry);
            }

            // Parse workbook to get sheet info
            var workbookEntry = archive.GetEntry("xl/workbook.xml");
            if (workbookEntry == null)
            {
                throw new InvalidOperationException("Invalid XLSX: xl/workbook.xml not found");
            }

            var sheetNames = new List<string>();
            using (var stream = workbookEntry.Open())
            {
                var doc = new XmlDocument();
                doc.Load(stream);

                var nsmgr = new XmlNamespaceManager(doc.NameTable);
                nsmgr.AddNamespace("x", SpreadsheetNs);

                var sheetNodes = doc.SelectNodes("//x:sheet", nsmgr);
                if (sheetNodes != null)
                {
                    foreach (XmlNode node in sheetNodes)
                    {
                        var name = node.Attributes?["name"]?.Value ?? "Sheet";
                        sheetNames.Add(name);
                    }
                }
            }

            // Parse each sheet
            for (int i = 0; i < sheetNames.Count; i++)
            {
                var sheetEntry = archive.GetEntry($"xl/worksheets/sheet{i + 1}.xml");
                if (sheetEntry != null)
                {
                    var sheet = ParseSheet(sheetEntry, sheetNames[i]);
                    _sheets.Add(sheet);
                }
            }

            // Extract document properties
            var corePropsEntry = archive.GetEntry("docProps/core.xml");
            if (corePropsEntry != null)
            {
                ParseCoreProperties(corePropsEntry);
            }
        }

        private void ParseSharedStrings(ZipArchiveEntry entry)
        {
            using (var stream = entry.Open())
            {
                var doc = new XmlDocument();
                doc.Load(stream);

                var nsmgr = new XmlNamespaceManager(doc.NameTable);
                nsmgr.AddNamespace("x", SpreadsheetNs);

                var siNodes = doc.SelectNodes("//x:si", nsmgr);
                if (siNodes != null)
                {
                    foreach (XmlNode siNode in siNodes)
                    {
                        var textBuilder = new StringBuilder();
                        var tNodes = siNode.SelectNodes(".//x:t", nsmgr);
                        if (tNodes != null)
                        {
                            foreach (XmlNode tNode in tNodes)
                            {
                                textBuilder.Append(tNode.InnerText);
                            }
                        }
                        _sharedStrings.Add(textBuilder.ToString());
                    }
                }
            }
        }

        private XlsxSheet ParseSheet(ZipArchiveEntry entry, string sheetName)
        {
            var sheet = new XlsxSheet { Name = sheetName };

            using (var stream = entry.Open())
            {
                var doc = new XmlDocument();
                doc.Load(stream);

                var nsmgr = new XmlNamespaceManager(doc.NameTable);
                nsmgr.AddNamespace("x", SpreadsheetNs);

                // Parse column widths
                var colNodes = doc.SelectNodes("//x:col", nsmgr);
                if (colNodes != null)
                {
                    foreach (XmlNode colNode in colNodes)
                    {
                        var minAttr = colNode.Attributes?["min"]?.Value;
                        var maxAttr = colNode.Attributes?["max"]?.Value;
                        var widthAttr = colNode.Attributes?["width"]?.Value;

                        if (minAttr != null && maxAttr != null && widthAttr != null)
                        {
                            if (int.TryParse(minAttr, out int min) &&
                                int.TryParse(maxAttr, out int max) &&
                                double.TryParse(widthAttr, NumberStyles.Any, CultureInfo.InvariantCulture, out double width))
                            {
                                for (int col = min; col <= max; col++)
                                {
                                    sheet.ColumnWidths[col] = width;
                                }
                            }
                        }
                    }
                }

                // Parse rows
                var rowNodes = doc.SelectNodes("//x:row", nsmgr);
                if (rowNodes != null)
                {
                    foreach (XmlNode rowNode in rowNodes)
                    {
                        var rowNumAttr = rowNode.Attributes?["r"]?.Value;
                        if (!int.TryParse(rowNumAttr, out int rowNum)) continue;

                        var row = new XlsxRow { RowNumber = rowNum };

                        // Row height
                        var htAttr = rowNode.Attributes?["ht"]?.Value;
                        if (htAttr != null && double.TryParse(htAttr, NumberStyles.Any, CultureInfo.InvariantCulture, out double ht))
                        {
                            row.Height = ht;
                        }

                        // Parse cells
                        var cellNodes = rowNode.SelectNodes("x:c", nsmgr);
                        if (cellNodes != null)
                        {
                            foreach (XmlNode cellNode in cellNodes)
                            {
                                var cell = ParseCell(cellNode, nsmgr);
                                if (cell != null)
                                {
                                    row.Cells.Add(cell);
                                }
                            }
                        }

                        if (row.Cells.Count > 0)
                        {
                            sheet.Rows.Add(row);
                        }
                    }
                }

                // Parse merge cells
                var mergeCellNodes = doc.SelectNodes("//x:mergeCell", nsmgr);
                if (mergeCellNodes != null)
                {
                    foreach (XmlNode mcNode in mergeCellNodes)
                    {
                        var refAttr = mcNode.Attributes?["ref"]?.Value;
                        if (!string.IsNullOrEmpty(refAttr))
                        {
                            sheet.MergeCells.Add(refAttr);
                        }
                    }
                }
            }

            return sheet;
        }

        private XlsxCell? ParseCell(XmlNode cellNode, XmlNamespaceManager nsmgr)
        {
            var refAttr = cellNode.Attributes?["r"]?.Value;
            if (string.IsNullOrEmpty(refAttr)) return null;

            var cell = new XlsxCell
            {
                Reference = refAttr,
                Column = ParseColumnFromReference(refAttr),
                Row = ParseRowFromReference(refAttr)
            };

            // Cell type
            var typeAttr = cellNode.Attributes?["t"]?.Value;

            // Get value
            var vNode = cellNode.SelectSingleNode("x:v", nsmgr);
            if (vNode != null)
            {
                var rawValue = vNode.InnerText;

                if (typeAttr == "s")
                {
                    // Shared string reference
                    if (int.TryParse(rawValue, out int ssIndex) && ssIndex < _sharedStrings.Count)
                    {
                        cell.Value = _sharedStrings[ssIndex];
                    }
                }
                else if (typeAttr == "b")
                {
                    // Boolean
                    cell.Value = rawValue == "1" ? "TRUE" : "FALSE";
                }
                else
                {
                    // Number or other
                    cell.Value = rawValue;
                }
            }

            // Inline string
            var isNode = cellNode.SelectSingleNode("x:is/x:t", nsmgr);
            if (isNode != null)
            {
                cell.Value = isNode.InnerText;
            }

            // Formula
            var fNode = cellNode.SelectSingleNode("x:f", nsmgr);
            if (fNode != null)
            {
                cell.Formula = fNode.InnerText;
            }

            // Style (for header detection)
            var styleAttr = cellNode.Attributes?["s"]?.Value;
            if (styleAttr != null && int.TryParse(styleAttr, out int styleIndex))
            {
                cell.StyleIndex = styleIndex;
            }

            return cell;
        }

        private int ParseColumnFromReference(string reference)
        {
            var col = 0;
            foreach (var c in reference)
            {
                if (char.IsLetter(c))
                {
                    col = col * 26 + (char.ToUpper(c) - 'A' + 1);
                }
                else
                {
                    break;
                }
            }
            return col;
        }

        private int ParseRowFromReference(string reference)
        {
            var match = Regex.Match(reference, @"\d+");
            if (match.Success && int.TryParse(match.Value, out int row))
            {
                return row;
            }
            return 1;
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
                }
            }
            catch
            {
                // Ignore errors in metadata parsing
            }
        }

        private void RenderSheets()
        {
            var contentWidth = _pageWidth - _marginLeft - _marginRight;
            var fontSize = _options.DefaultFontSize;
            var lineHeight = fontSize * 1.5;
            var cellPadding = 3.0;

            foreach (var sheet in _sheets)
            {
                AddNewPage();

                // Sheet title
                var titleOptions = new TextOptions
                {
                    FontName = "Helvetica-Bold",
                    FontSize = 14
                };
                _currentPage.AddText($"Sheet: {sheet.Name}", _marginLeft, _currentY, titleOptions);
                _currentY -= 25;

                if (sheet.Rows.Count == 0) continue;

                // Calculate column widths for rendering
                var maxCol = sheet.Rows.SelectMany(r => r.Cells).Max(c => c.Column);
                var colWidths = CalculateColumnWidths(sheet, maxCol, contentWidth);

                // Render rows
                var isFirstRow = true;
                foreach (var row in sheet.Rows)
                {
                    EnsureSpace(lineHeight + cellPadding * 2);

                    var x = _marginLeft;
                    var rowY = _currentY;

                    // Determine if this is a header row (first row or has bold styling)
                    var isHeader = isFirstRow || (row.Cells.Any(c => c.StyleIndex > 0));

                    foreach (var cell in row.Cells)
                    {
                        var colIndex = cell.Column;
                        if (colIndex <= 0 || colIndex > colWidths.Length) continue;

                        // Calculate x position
                        x = _marginLeft;
                        for (int i = 1; i < colIndex; i++)
                        {
                            x += colWidths[i - 1];
                        }

                        var colWidth = colWidths[colIndex - 1];
                        var cellValue = cell.Value ?? "";

                        // Truncate if too long
                        var maxChars = (int)(colWidth / (fontSize * 0.5));
                        if (cellValue.Length > maxChars && maxChars > 3)
                        {
                            cellValue = cellValue.Substring(0, maxChars - 3) + "...";
                        }

                        var options = new TextOptions
                        {
                            FontName = isHeader ? "Helvetica-Bold" : "Helvetica",
                            FontSize = fontSize
                        };

                        _currentPage.AddText(cellValue, x + cellPadding, rowY, options);
                    }

                    _currentY -= lineHeight;

                    // Draw line after header
                    if (isFirstRow && _options.DrawGridLines)
                    {
                        DrawHorizontalLine(_marginLeft, _marginLeft + contentWidth, _currentY + 5);
                        _currentY -= 3;
                    }

                    isFirstRow = false;
                }

                // Draw grid lines if enabled
                if (_options.DrawGridLines && sheet.Rows.Count > 1)
                {
                    DrawHorizontalLine(_marginLeft, _marginLeft + contentWidth, _currentY + 5);
                }
            }
        }

        private double[] CalculateColumnWidths(XlsxSheet sheet, int maxCol, double contentWidth)
        {
            var colWidths = new double[maxCol];
            var defaultWidth = contentWidth / maxCol;

            for (int i = 0; i < maxCol; i++)
            {
                var col = i + 1;
                if (sheet.ColumnWidths.TryGetValue(col, out var width))
                {
                    // Excel width is in characters, convert to points (rough estimate)
                    colWidths[i] = Math.Min(width * 7, contentWidth / 2);
                }
                else
                {
                    colWidths[i] = defaultWidth;
                }
            }

            // Normalize to fit content width
            var totalWidth = colWidths.Sum();
            if (totalWidth > 0)
            {
                var scale = contentWidth / totalWidth;
                for (int i = 0; i < colWidths.Length; i++)
                {
                    colWidths[i] *= scale;
                }
            }

            return colWidths;
        }

        private void DrawHorizontalLine(double x1, double x2, double y)
        {
            var content = $"q 0.5 w {x1:F2} {y:F2} m {x2:F2} {y:F2} l S Q";
            _currentPage.AddContent(content);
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
    /// Options for XLSX to PDF conversion.
    /// </summary>
    public sealed class XlsxToPdfOptions
    {
        /// <summary>
        /// Page size for the output PDF.
        /// </summary>
        public PageSize? PageSize { get; set; }

        /// <summary>
        /// Whether to use landscape orientation (recommended for spreadsheets).
        /// </summary>
        public bool Landscape { get; set; } = true;

        /// <summary>
        /// Left margin in points.
        /// </summary>
        public double MarginLeft { get; set; } = 50;

        /// <summary>
        /// Right margin in points.
        /// </summary>
        public double MarginRight { get; set; } = 50;

        /// <summary>
        /// Top margin in points.
        /// </summary>
        public double MarginTop { get; set; } = 50;

        /// <summary>
        /// Bottom margin in points.
        /// </summary>
        public double MarginBottom { get; set; } = 50;

        /// <summary>
        /// Default font size in points.
        /// </summary>
        public double DefaultFontSize { get; set; } = 9;

        /// <summary>
        /// PDF version to generate.
        /// </summary>
        public string PdfVersion { get; set; } = "1.4";

        /// <summary>
        /// Whether to draw grid lines in the table.
        /// </summary>
        public bool DrawGridLines { get; set; } = true;
    }

    internal sealed class XlsxSheet
    {
        public string Name { get; set; } = "";
        public List<XlsxRow> Rows { get; } = new List<XlsxRow>();
        public Dictionary<int, double> ColumnWidths { get; } = new Dictionary<int, double>();
        public List<string> MergeCells { get; } = new List<string>();
    }

    internal sealed class XlsxRow
    {
        public int RowNumber { get; set; }
        public double Height { get; set; } = 15;
        public List<XlsxCell> Cells { get; } = new List<XlsxCell>();
    }

    internal sealed class XlsxCell
    {
        public string Reference { get; set; } = "";
        public int Column { get; set; }
        public int Row { get; set; }
        public string? Value { get; set; }
        public string? Formula { get; set; }
        public int StyleIndex { get; set; }
    }
}
