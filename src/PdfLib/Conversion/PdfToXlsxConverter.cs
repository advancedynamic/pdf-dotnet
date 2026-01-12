using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfLib.Conversion
{
    /// <summary>
    /// Converts PDF documents to Microsoft Excel XLSX format.
    /// Attempts to detect and extract tabular data from PDF content.
    /// </summary>
    public sealed class PdfToXlsxConverter
    {
        private readonly PdfToXlsxOptions _options;
        private readonly List<ExcelSheet> _sheets = new List<ExcelSheet>();
        private readonly List<string> _sharedStrings = new List<string>();
        private readonly Dictionary<string, int> _sharedStringIndex = new Dictionary<string, int>();

        /// <summary>
        /// Creates a new PDF to XLSX converter with default options.
        /// </summary>
        public PdfToXlsxConverter() : this(new PdfToXlsxOptions())
        {
        }

        /// <summary>
        /// Creates a new PDF to XLSX converter with specified options.
        /// </summary>
        public PdfToXlsxConverter(PdfToXlsxOptions options)
        {
            _options = options ?? new PdfToXlsxOptions();
        }

        /// <summary>
        /// Convert PDF bytes to XLSX.
        /// </summary>
        public byte[] Convert(byte[] pdfBytes)
        {
            if (pdfBytes == null || pdfBytes.Length == 0)
            {
                throw new ArgumentException("PDF content cannot be empty", nameof(pdfBytes));
            }

            // Parse PDF content
            var pdfContent = Encoding.GetEncoding("ISO-8859-1").GetString(pdfBytes);
            ParsePdfContent(pdfContent);

            // Generate XLSX
            return GenerateXlsx();
        }

        /// <summary>
        /// Convert PDF file to XLSX bytes.
        /// </summary>
        public byte[] ConvertFile(string pdfPath)
        {
            if (!File.Exists(pdfPath))
            {
                throw new FileNotFoundException("PDF file not found", pdfPath);
            }

            var pdfBytes = File.ReadAllBytes(pdfPath);
            return Convert(pdfBytes);
        }

        /// <summary>
        /// Convert PDF bytes and save to XLSX file.
        /// </summary>
        public void ConvertToFile(byte[] pdfBytes, string outputPath)
        {
            var xlsxBytes = Convert(pdfBytes);
            File.WriteAllBytes(outputPath, xlsxBytes);
        }

        /// <summary>
        /// Convert PDF file to XLSX file.
        /// </summary>
        public void ConvertFileToFile(string pdfPath, string outputPath)
        {
            var xlsxBytes = ConvertFile(pdfPath);
            File.WriteAllBytes(outputPath, xlsxBytes);
        }

        private void ParsePdfContent(string pdfContent)
        {
            _sheets.Clear();
            _sharedStrings.Clear();
            _sharedStringIndex.Clear();

            var sheet = new ExcelSheet { Name = "Sheet1" };
            var allTextItems = new List<TextItem>();

            // Extract text from content streams
            var streamMatches = Regex.Matches(pdfContent, @"stream\s*(.*?)\s*endstream", RegexOptions.Singleline);

            foreach (Match streamMatch in streamMatches)
            {
                var streamContent = streamMatch.Groups[1].Value;

                // Try to decompress if it's FlateDecode
                if (IsCompressed(streamContent))
                {
                    try
                    {
                        streamContent = DecompressStream(streamContent);
                    }
                    catch
                    {
                        continue;
                    }
                }

                // Extract text items with positions
                ExtractTextItems(streamContent, allTextItems);
            }

            // If no text was extracted, try alternative parsing
            if (allTextItems.Count == 0)
            {
                ExtractTextFallback(pdfContent, allTextItems);
            }

            // Organize text items into rows and columns
            OrganizeIntoGrid(allTextItems, sheet);

            _sheets.Add(sheet);
        }

        private bool IsCompressed(string content)
        {
            if (content.Length >= 2)
            {
                var b0 = (byte)content[0];
                var b1 = (byte)content[1];

                if ((b0 == 0x78 && (b1 == 0x01 || b1 == 0x9C || b1 == 0xDA)) ||
                    (b0 == 0x08))
                {
                    return true;
                }
            }
            return false;
        }

        private string DecompressStream(string content)
        {
            var bytes = Encoding.GetEncoding("ISO-8859-1").GetBytes(content);

            using (var input = new MemoryStream(bytes))
            using (var output = new MemoryStream())
            {
                input.ReadByte();
                input.ReadByte();

                using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
                {
                    deflate.CopyTo(output);
                }

                return Encoding.GetEncoding("ISO-8859-1").GetString(output.ToArray());
            }
        }

        private void ExtractTextItems(string streamContent, List<TextItem> items)
        {
            float currentX = 0, currentY = 0;
            float textMatrixX = 0, textMatrixY = 0;

            // Parse text positioning and content
            var btBlocks = Regex.Matches(streamContent, @"BT\s*(.*?)\s*ET", RegexOptions.Singleline);

            foreach (Match btBlock in btBlocks)
            {
                var blockContent = btBlock.Groups[1].Value;

                // Parse Tm (text matrix)
                var tmMatches = Regex.Matches(blockContent, @"([\d.-]+)\s+([\d.-]+)\s+([\d.-]+)\s+([\d.-]+)\s+([\d.-]+)\s+([\d.-]+)\s+Tm");
                foreach (Match tm in tmMatches)
                {
                    if (float.TryParse(tm.Groups[5].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                        float.TryParse(tm.Groups[6].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                    {
                        textMatrixX = x;
                        textMatrixY = y;
                    }
                }

                // Parse Td (text displacement)
                var tdMatches = Regex.Matches(blockContent, @"([\d.-]+)\s+([\d.-]+)\s+Td");
                foreach (Match td in tdMatches)
                {
                    if (float.TryParse(td.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var dx) &&
                        float.TryParse(td.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var dy))
                    {
                        textMatrixX += dx;
                        textMatrixY += dy;
                    }
                }

                // Extract text from Tj
                var tjMatches = Regex.Matches(blockContent, @"\(([^)]*)\)\s*Tj");
                foreach (Match match in tjMatches)
                {
                    var text = DecodeString(match.Groups[1].Value);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        items.Add(new TextItem
                        {
                            Text = text.Trim(),
                            X = textMatrixX,
                            Y = textMatrixY
                        });
                    }
                }

                // Extract text from TJ
                var tjArrayMatches = Regex.Matches(blockContent, @"\[((?:[^][]|\([^)]*\))*)\]\s*TJ", RegexOptions.Singleline);
                foreach (Match match in tjArrayMatches)
                {
                    var arrayContent = match.Groups[1].Value;
                    var stringMatches = Regex.Matches(arrayContent, @"\(([^)]*)\)");

                    var combinedText = new StringBuilder();
                    foreach (Match strMatch in stringMatches)
                    {
                        combinedText.Append(DecodeString(strMatch.Groups[1].Value));
                    }

                    if (combinedText.Length > 0)
                    {
                        items.Add(new TextItem
                        {
                            Text = combinedText.ToString().Trim(),
                            X = textMatrixX,
                            Y = textMatrixY
                        });
                    }
                }
            }
        }

        private void ExtractTextFallback(string pdfContent, List<TextItem> items)
        {
            var textPatterns = new[]
            {
                @"\(([^)]+)\)\s*Tj",
                @"/T[a-z]+\s*\(([^)]+)\)"
            };

            float y = 1000;

            foreach (var pattern in textPatterns)
            {
                var matches = Regex.Matches(pdfContent, pattern, RegexOptions.Singleline);
                foreach (Match match in matches)
                {
                    var text = DecodeString(match.Groups[1].Value);
                    if (!string.IsNullOrWhiteSpace(text) && text.Any(char.IsLetterOrDigit))
                    {
                        items.Add(new TextItem
                        {
                            Text = text.Trim(),
                            X = 0,
                            Y = y
                        });
                        y -= 15;
                    }
                }
            }
        }

        private string DecodeString(string pdfString)
        {
            if (string.IsNullOrEmpty(pdfString)) return "";

            var result = new StringBuilder();

            for (int i = 0; i < pdfString.Length; i++)
            {
                if (pdfString[i] == '\\' && i + 1 < pdfString.Length)
                {
                    var nextChar = pdfString[i + 1];
                    switch (nextChar)
                    {
                        case 'n': result.Append(' '); i++; break;
                        case 'r': result.Append(' '); i++; break;
                        case 't': result.Append('\t'); i++; break;
                        case '(': result.Append('('); i++; break;
                        case ')': result.Append(')'); i++; break;
                        case '\\': result.Append('\\'); i++; break;
                        default:
                            if (char.IsDigit(nextChar))
                            {
                                var octal = "";
                                while (i + 1 < pdfString.Length && octal.Length < 3 && char.IsDigit(pdfString[i + 1]))
                                {
                                    i++;
                                    octal += pdfString[i];
                                }
                                if (octal.Length > 0)
                                {
                                    var charCode = System.Convert.ToInt32(octal, 8);
                                    result.Append((char)charCode);
                                }
                            }
                            else
                            {
                                result.Append(nextChar);
                                i++;
                            }
                            break;
                    }
                }
                else
                {
                    result.Append(pdfString[i]);
                }
            }

            return result.ToString();
        }

        private void OrganizeIntoGrid(List<TextItem> items, ExcelSheet sheet)
        {
            if (items.Count == 0)
            {
                // Add placeholder if no content
                var row = new ExcelRow();
                row.Cells.Add(new ExcelCell { Value = "[No tabular data found in PDF]" });
                sheet.Rows.Add(row);
                return;
            }

            // Sort by Y (descending - PDF Y is bottom-up) then X
            var sortedItems = items.OrderByDescending(i => i.Y).ThenBy(i => i.X).ToList();

            // Determine row boundaries based on Y positions
            var yPositions = sortedItems.Select(i => i.Y).Distinct().OrderByDescending(y => y).ToList();
            var rowThreshold = _options.RowThreshold;

            // Group Y positions into rows
            var rowGroups = new List<List<float>>();
            var currentGroup = new List<float>();

            foreach (var y in yPositions)
            {
                if (currentGroup.Count == 0 || Math.Abs(y - currentGroup.Last()) <= rowThreshold)
                {
                    currentGroup.Add(y);
                }
                else
                {
                    rowGroups.Add(currentGroup);
                    currentGroup = new List<float> { y };
                }
            }

            if (currentGroup.Count > 0)
            {
                rowGroups.Add(currentGroup);
            }

            // Determine column boundaries based on X positions
            var xPositions = sortedItems.Select(i => i.X).Distinct().OrderBy(x => x).ToList();
            var colThreshold = _options.ColumnThreshold;

            var columnBoundaries = new List<float> { float.MinValue };
            foreach (var x in xPositions)
            {
                if (columnBoundaries.Count == 1 || x - columnBoundaries.Last() > colThreshold)
                {
                    columnBoundaries.Add(x);
                }
            }

            // Create rows
            foreach (var rowGroup in rowGroups)
            {
                var row = new ExcelRow();

                // Get items in this row
                var rowItems = sortedItems.Where(i => rowGroup.Any(y => Math.Abs(i.Y - y) <= rowThreshold)).ToList();

                // Organize into columns
                var cells = new Dictionary<int, string>();

                foreach (var item in rowItems)
                {
                    // Find column index
                    var colIndex = 0;
                    for (int i = columnBoundaries.Count - 1; i >= 0; i--)
                    {
                        if (item.X >= columnBoundaries[i])
                        {
                            colIndex = i;
                            break;
                        }
                    }

                    if (cells.ContainsKey(colIndex))
                    {
                        cells[colIndex] += " " + item.Text;
                    }
                    else
                    {
                        cells[colIndex] = item.Text;
                    }
                }

                // Add cells to row
                var maxCol = cells.Count > 0 ? cells.Keys.Max() : 0;
                for (int i = 0; i <= maxCol; i++)
                {
                    row.Cells.Add(new ExcelCell
                    {
                        Value = cells.ContainsKey(i) ? cells[i] : ""
                    });
                }

                if (row.Cells.Any(c => !string.IsNullOrWhiteSpace(c.Value)))
                {
                    sheet.Rows.Add(row);
                }
            }

            // If no rows were created, add all items as single column
            if (sheet.Rows.Count == 0)
            {
                foreach (var item in sortedItems)
                {
                    var row = new ExcelRow();
                    row.Cells.Add(new ExcelCell { Value = item.Text });
                    sheet.Rows.Add(row);
                }
            }
        }

        private byte[] GenerateXlsx()
        {
            using (var memoryStream = new MemoryStream())
            {
                using (var archive = new ZipArchive(memoryStream, ZipArchiveMode.Create, true))
                {
                    // [Content_Types].xml
                    AddEntry(archive, "[Content_Types].xml", GenerateContentTypes());

                    // _rels/.rels
                    AddEntry(archive, "_rels/.rels", GenerateRels());

                    // xl/_rels/workbook.xml.rels
                    AddEntry(archive, "xl/_rels/workbook.xml.rels", GenerateWorkbookRels());

                    // xl/workbook.xml
                    AddEntry(archive, "xl/workbook.xml", GenerateWorkbook());

                    // xl/styles.xml
                    AddEntry(archive, "xl/styles.xml", GenerateStyles());

                    // xl/sharedStrings.xml
                    AddEntry(archive, "xl/sharedStrings.xml", GenerateSharedStrings());

                    // xl/worksheets/sheet1.xml
                    for (int i = 0; i < _sheets.Count; i++)
                    {
                        AddEntry(archive, $"xl/worksheets/sheet{i + 1}.xml", GenerateSheet(_sheets[i]));
                    }

                    // docProps/core.xml
                    AddEntry(archive, "docProps/core.xml", GenerateCoreProperties());

                    // docProps/app.xml
                    AddEntry(archive, "docProps/app.xml", GenerateAppProperties());
                }

                return memoryStream.ToArray();
            }
        }

        private void AddEntry(ZipArchive archive, string path, string content)
        {
            var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
            using (var writer = new StreamWriter(entry.Open(), Encoding.UTF8))
            {
                writer.Write(content);
            }
        }

        private int GetSharedStringIndex(string text)
        {
            if (_sharedStringIndex.TryGetValue(text, out var index))
            {
                return index;
            }

            index = _sharedStrings.Count;
            _sharedStrings.Add(text);
            _sharedStringIndex[text] = index;
            return index;
        }

        private string GenerateContentTypes()
        {
            var sb = new StringBuilder();
            sb.AppendLine(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
            sb.AppendLine(@"<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types"">");
            sb.AppendLine(@"    <Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/>");
            sb.AppendLine(@"    <Default Extension=""xml"" ContentType=""application/xml""/>");
            sb.AppendLine(@"    <Override PartName=""/xl/workbook.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml""/>");
            sb.AppendLine(@"    <Override PartName=""/xl/styles.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml""/>");
            sb.AppendLine(@"    <Override PartName=""/xl/sharedStrings.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml""/>");

            for (int i = 0; i < _sheets.Count; i++)
            {
                sb.AppendLine($@"    <Override PartName=""/xl/worksheets/sheet{i + 1}.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml""/>");
            }

            sb.AppendLine(@"    <Override PartName=""/docProps/core.xml"" ContentType=""application/vnd.openxmlformats-package.core-properties+xml""/>");
            sb.AppendLine(@"    <Override PartName=""/docProps/app.xml"" ContentType=""application/vnd.openxmlformats-officedocument.extended-properties+xml""/>");
            sb.AppendLine(@"</Types>");

            return sb.ToString();
        }

        private string GenerateRels()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
    <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"" Target=""xl/workbook.xml""/>
    <Relationship Id=""rId2"" Type=""http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties"" Target=""docProps/core.xml""/>
    <Relationship Id=""rId3"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties"" Target=""docProps/app.xml""/>
</Relationships>";
        }

        private string GenerateWorkbookRels()
        {
            var sb = new StringBuilder();
            sb.AppendLine(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
            sb.AppendLine(@"<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">");

            for (int i = 0; i < _sheets.Count; i++)
            {
                sb.AppendLine($@"    <Relationship Id=""rId{i + 1}"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"" Target=""worksheets/sheet{i + 1}.xml""/>");
            }

            sb.AppendLine($@"    <Relationship Id=""rId{_sheets.Count + 1}"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"" Target=""styles.xml""/>");
            sb.AppendLine($@"    <Relationship Id=""rId{_sheets.Count + 2}"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings"" Target=""sharedStrings.xml""/>");
            sb.AppendLine(@"</Relationships>");

            return sb.ToString();
        }

        private string GenerateWorkbook()
        {
            var sb = new StringBuilder();
            sb.AppendLine(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
            sb.AppendLine(@"<workbook xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main""");
            sb.AppendLine(@"          xmlns:r=""http://schemas.openxmlformats.org/officeDocument/2006/relationships"">");
            sb.AppendLine(@"    <sheets>");

            for (int i = 0; i < _sheets.Count; i++)
            {
                var sheetName = EscapeXml(_sheets[i].Name);
                sb.AppendLine($@"        <sheet name=""{sheetName}"" sheetId=""{i + 1}"" r:id=""rId{i + 1}""/>");
            }

            sb.AppendLine(@"    </sheets>");
            sb.AppendLine(@"</workbook>");

            return sb.ToString();
        }

        private string GenerateStyles()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<styleSheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">
    <fonts count=""2"">
        <font>
            <sz val=""11""/>
            <color theme=""1""/>
            <name val=""Calibri""/>
            <family val=""2""/>
            <scheme val=""minor""/>
        </font>
        <font>
            <b/>
            <sz val=""11""/>
            <color theme=""1""/>
            <name val=""Calibri""/>
            <family val=""2""/>
            <scheme val=""minor""/>
        </font>
    </fonts>
    <fills count=""2"">
        <fill>
            <patternFill patternType=""none""/>
        </fill>
        <fill>
            <patternFill patternType=""gray125""/>
        </fill>
    </fills>
    <borders count=""1"">
        <border>
            <left/>
            <right/>
            <top/>
            <bottom/>
            <diagonal/>
        </border>
    </borders>
    <cellStyleXfs count=""1"">
        <xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0""/>
    </cellStyleXfs>
    <cellXfs count=""2"">
        <xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0"" xfId=""0""/>
        <xf numFmtId=""0"" fontId=""1"" fillId=""0"" borderId=""0"" xfId=""0"" applyFont=""1""/>
    </cellXfs>
</styleSheet>";
        }

        private string GenerateSharedStrings()
        {
            // First, collect all strings from sheets
            foreach (var sheet in _sheets)
            {
                foreach (var row in sheet.Rows)
                {
                    foreach (var cell in row.Cells)
                    {
                        if (!string.IsNullOrEmpty(cell.Value) && !IsNumeric(cell.Value))
                        {
                            GetSharedStringIndex(cell.Value);
                        }
                    }
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
            sb.AppendLine($@"<sst xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"" count=""{_sharedStrings.Count}"" uniqueCount=""{_sharedStrings.Count}"">");

            foreach (var str in _sharedStrings)
            {
                sb.AppendLine($@"    <si><t>{EscapeXml(str)}</t></si>");
            }

            sb.AppendLine(@"</sst>");

            return sb.ToString();
        }

        private string GenerateSheet(ExcelSheet sheet)
        {
            var sb = new StringBuilder();
            sb.AppendLine(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
            sb.AppendLine(@"<worksheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">");

            // Calculate dimensions
            var maxRow = sheet.Rows.Count;
            var maxCol = sheet.Rows.Count > 0 ? sheet.Rows.Max(r => r.Cells.Count) : 1;
            var dimension = $"A1:{GetColumnName(maxCol)}{maxRow}";

            sb.AppendLine($@"    <dimension ref=""{dimension}""/>");
            sb.AppendLine(@"    <sheetViews>");
            sb.AppendLine(@"        <sheetView tabSelected=""1"" workbookViewId=""0""/>");
            sb.AppendLine(@"    </sheetViews>");
            sb.AppendLine(@"    <sheetFormatPr defaultRowHeight=""15""/>");
            sb.AppendLine(@"    <sheetData>");

            for (int rowIndex = 0; rowIndex < sheet.Rows.Count; rowIndex++)
            {
                var row = sheet.Rows[rowIndex];
                var rowNum = rowIndex + 1;

                sb.AppendLine($@"        <row r=""{rowNum}"" spans=""1:{row.Cells.Count}"">");

                for (int colIndex = 0; colIndex < row.Cells.Count; colIndex++)
                {
                    var cell = row.Cells[colIndex];
                    var cellRef = $"{GetColumnName(colIndex + 1)}{rowNum}";

                    if (!string.IsNullOrEmpty(cell.Value))
                    {
                        if (IsNumeric(cell.Value))
                        {
                            // Numeric value
                            sb.AppendLine($@"            <c r=""{cellRef}""><v>{cell.Value}</v></c>");
                        }
                        else
                        {
                            // String value (shared string reference)
                            var stringIndex = GetSharedStringIndex(cell.Value);
                            sb.AppendLine($@"            <c r=""{cellRef}"" t=""s""><v>{stringIndex}</v></c>");
                        }
                    }
                    else
                    {
                        sb.AppendLine($@"            <c r=""{cellRef}""/>");
                    }
                }

                sb.AppendLine(@"        </row>");
            }

            sb.AppendLine(@"    </sheetData>");
            sb.AppendLine(@"    <pageMargins left=""0.7"" right=""0.7"" top=""0.75"" bottom=""0.75"" header=""0.3"" footer=""0.3""/>");
            sb.AppendLine(@"</worksheet>");

            return sb.ToString();
        }

        private string GenerateCoreProperties()
        {
            var now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            var title = EscapeXml(_options.Title ?? "Converted Spreadsheet");
            var author = EscapeXml(_options.Author ?? "PdfLib");

            return $@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<cp:coreProperties xmlns:cp=""http://schemas.openxmlformats.org/package/2006/metadata/core-properties""
                   xmlns:dc=""http://purl.org/dc/elements/1.1/""
                   xmlns:dcterms=""http://purl.org/dc/terms/""
                   xmlns:xsi=""http://www.w3.org/2001/XMLSchema-instance"">
    <dc:title>{title}</dc:title>
    <dc:creator>{author}</dc:creator>
    <cp:lastModifiedBy>{author}</cp:lastModifiedBy>
    <dcterms:created xsi:type=""dcterms:W3CDTF"">{now}</dcterms:created>
    <dcterms:modified xsi:type=""dcterms:W3CDTF"">{now}</dcterms:modified>
</cp:coreProperties>";
        }

        private string GenerateAppProperties()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Properties xmlns=""http://schemas.openxmlformats.org/officeDocument/2006/extended-properties"">
    <Application>PdfLib</Application>
    <AppVersion>1.0</AppVersion>
    <Company>PdfLib</Company>
</Properties>";
        }

        private string GetColumnName(int columnNumber)
        {
            var columnName = "";
            while (columnNumber > 0)
            {
                var modulo = (columnNumber - 1) % 26;
                columnName = (char)('A' + modulo) + columnName;
                columnNumber = (columnNumber - modulo) / 26;
            }
            return columnName;
        }

        private bool IsNumeric(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            return double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out _);
        }

        private string EscapeXml(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";

            return text
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;")
                .Replace("\"", "&quot;")
                .Replace("'", "&apos;");
        }
    }

    #region Supporting Types

    /// <summary>
    /// Options for PDF to XLSX conversion.
    /// </summary>
    public sealed class PdfToXlsxOptions
    {
        /// <summary>Document title.</summary>
        public string Title { get; set; }

        /// <summary>Document author.</summary>
        public string Author { get; set; }

        /// <summary>Y position threshold for row detection (default: 5).</summary>
        public float RowThreshold { get; set; } = 5;

        /// <summary>X position threshold for column detection (default: 50).</summary>
        public float ColumnThreshold { get; set; } = 50;

        /// <summary>Default sheet name.</summary>
        public string SheetName { get; set; } = "Sheet1";
    }

    internal class TextItem
    {
        public string Text { get; set; } = "";
        public float X { get; set; }
        public float Y { get; set; }
    }

    internal class ExcelSheet
    {
        public string Name { get; set; } = "Sheet1";
        public List<ExcelRow> Rows { get; } = new List<ExcelRow>();
    }

    internal class ExcelRow
    {
        public List<ExcelCell> Cells { get; } = new List<ExcelCell>();
    }

    internal class ExcelCell
    {
        public string Value { get; set; } = "";
    }

    #endregion
}
