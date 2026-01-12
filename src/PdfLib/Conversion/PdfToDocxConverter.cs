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
    /// Converts PDF documents to Microsoft Word DOCX format.
    /// Extracts text content and basic formatting from PDF and creates a valid DOCX file.
    /// </summary>
    public sealed class PdfToDocxConverter
    {
        private readonly PdfToDocxOptions _options;
        private readonly List<DocxParagraph> _paragraphs = new List<DocxParagraph>();
        private readonly List<DocxTable> _tables = new List<DocxTable>();

        /// <summary>
        /// Creates a new PDF to DOCX converter with default options.
        /// </summary>
        public PdfToDocxConverter() : this(new PdfToDocxOptions())
        {
        }

        /// <summary>
        /// Creates a new PDF to DOCX converter with specified options.
        /// </summary>
        public PdfToDocxConverter(PdfToDocxOptions options)
        {
            _options = options ?? new PdfToDocxOptions();
        }

        /// <summary>
        /// Convert PDF bytes to DOCX.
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

            // Generate DOCX
            return GenerateDocx();
        }

        /// <summary>
        /// Convert PDF file to DOCX bytes.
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
        /// Convert PDF bytes and save to DOCX file.
        /// </summary>
        public void ConvertToFile(byte[] pdfBytes, string outputPath)
        {
            var docxBytes = Convert(pdfBytes);
            File.WriteAllBytes(outputPath, docxBytes);
        }

        /// <summary>
        /// Convert PDF file to DOCX file.
        /// </summary>
        public void ConvertFileToFile(string pdfPath, string outputPath)
        {
            var docxBytes = ConvertFile(pdfPath);
            File.WriteAllBytes(outputPath, docxBytes);
        }

        private void ParsePdfContent(string pdfContent)
        {
            _paragraphs.Clear();
            _tables.Clear();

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
                        continue; // Skip if decompression fails
                    }
                }

                // Extract text operations
                ExtractTextFromStream(streamContent);
            }

            // If no text was extracted, try alternative parsing
            if (_paragraphs.Count == 0)
            {
                ExtractTextFallback(pdfContent);
            }
        }

        private bool IsCompressed(string content)
        {
            // Check for zlib header (common in FlateDecode)
            if (content.Length >= 2)
            {
                var b0 = (byte)content[0];
                var b1 = (byte)content[1];

                // zlib header check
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
                // Skip zlib header (2 bytes)
                input.ReadByte();
                input.ReadByte();

                using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
                {
                    deflate.CopyTo(output);
                }

                return Encoding.GetEncoding("ISO-8859-1").GetString(output.ToArray());
            }
        }

        private void ExtractTextFromStream(string streamContent)
        {
            var currentText = new StringBuilder();
            var currentFontSize = 12f;
            var isBold = false;
            var isItalic = false;

            // Extract text from Tj and TJ operators
            var tjMatches = Regex.Matches(streamContent, @"\(([^)]*)\)\s*Tj");
            foreach (Match match in tjMatches)
            {
                var text = DecodeString(match.Groups[1].Value);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    currentText.Append(text);
                }
            }

            // Extract text from TJ operator (array of strings)
            var tjArrayMatches = Regex.Matches(streamContent, @"\[((?:[^][]|\([^)]*\))*)\]\s*TJ", RegexOptions.Singleline);
            foreach (Match match in tjArrayMatches)
            {
                var arrayContent = match.Groups[1].Value;
                var stringMatches = Regex.Matches(arrayContent, @"\(([^)]*)\)");

                foreach (Match strMatch in stringMatches)
                {
                    var text = DecodeString(strMatch.Groups[1].Value);
                    currentText.Append(text);
                }
            }

            // Check for font size
            var tfMatch = Regex.Match(streamContent, @"/F\d+\s+([\d.]+)\s+Tf");
            if (tfMatch.Success)
            {
                float.TryParse(tfMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out currentFontSize);
            }

            // Check for bold/italic (common font naming conventions)
            var fontMatch = Regex.Match(streamContent, @"/([A-Za-z]+)(Bold|Italic|BoldItalic)?\s+[\d.]+\s+Tf", RegexOptions.IgnoreCase);
            if (fontMatch.Success)
            {
                var modifier = fontMatch.Groups[2].Value.ToLowerInvariant();
                isBold = modifier.Contains("bold");
                isItalic = modifier.Contains("italic");
            }

            if (currentText.Length > 0)
            {
                // Split into paragraphs based on line breaks
                var lines = currentText.ToString().Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);

                foreach (var line in lines)
                {
                    var trimmedLine = line.Trim();
                    if (!string.IsNullOrWhiteSpace(trimmedLine))
                    {
                        var paragraph = new DocxParagraph
                        {
                            Text = trimmedLine,
                            FontSize = currentFontSize,
                            Bold = isBold || currentFontSize >= 16,
                            Italic = isItalic
                        };

                        // Detect headings based on font size
                        if (currentFontSize >= 24)
                        {
                            paragraph.Style = "Heading1";
                        }
                        else if (currentFontSize >= 18)
                        {
                            paragraph.Style = "Heading2";
                        }
                        else if (currentFontSize >= 14 && paragraph.Bold)
                        {
                            paragraph.Style = "Heading3";
                        }

                        _paragraphs.Add(paragraph);
                    }
                }
            }
        }

        private void ExtractTextFallback(string pdfContent)
        {
            // Try to find any readable text patterns
            var textPatterns = new[]
            {
                @"\(([^)]+)\)\s*Tj",
                @"BT\s*(.*?)\s*ET",
                @"/T[a-z]+\s*\(([^)]+)\)"
            };

            var allText = new StringBuilder();

            foreach (var pattern in textPatterns)
            {
                var matches = Regex.Matches(pdfContent, pattern, RegexOptions.Singleline);
                foreach (Match match in matches)
                {
                    var text = match.Groups[1].Value;
                    text = DecodeString(text);
                    if (!string.IsNullOrWhiteSpace(text) && text.Any(char.IsLetter))
                    {
                        allText.AppendLine(text);
                    }
                }
            }

            if (allText.Length > 0)
            {
                var lines = allText.ToString().Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var line in lines)
                {
                    var trimmedLine = line.Trim();
                    if (!string.IsNullOrWhiteSpace(trimmedLine) && trimmedLine.Length > 1)
                    {
                        _paragraphs.Add(new DocxParagraph { Text = trimmedLine });
                    }
                }
            }

            // If still no text, add a placeholder
            if (_paragraphs.Count == 0)
            {
                _paragraphs.Add(new DocxParagraph
                {
                    Text = "[PDF content could not be extracted - the PDF may contain only images or use unsupported encoding]",
                    Italic = true
                });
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
                        case 'n': result.Append('\n'); i++; break;
                        case 'r': result.Append('\r'); i++; break;
                        case 't': result.Append('\t'); i++; break;
                        case 'b': result.Append('\b'); i++; break;
                        case 'f': result.Append('\f'); i++; break;
                        case '(': result.Append('('); i++; break;
                        case ')': result.Append(')'); i++; break;
                        case '\\': result.Append('\\'); i++; break;
                        default:
                            // Octal escape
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

        private byte[] GenerateDocx()
        {
            using (var memoryStream = new MemoryStream())
            {
                using (var archive = new ZipArchive(memoryStream, ZipArchiveMode.Create, true))
                {
                    // [Content_Types].xml
                    AddEntry(archive, "[Content_Types].xml", GenerateContentTypes());

                    // _rels/.rels
                    AddEntry(archive, "_rels/.rels", GenerateRels());

                    // word/_rels/document.xml.rels
                    AddEntry(archive, "word/_rels/document.xml.rels", GenerateDocumentRels());

                    // word/document.xml
                    AddEntry(archive, "word/document.xml", GenerateDocument());

                    // word/styles.xml
                    AddEntry(archive, "word/styles.xml", GenerateStyles());

                    // word/settings.xml
                    AddEntry(archive, "word/settings.xml", GenerateSettings());

                    // word/fontTable.xml
                    AddEntry(archive, "word/fontTable.xml", GenerateFontTable());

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

        private string GenerateContentTypes()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types"">
    <Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/>
    <Default Extension=""xml"" ContentType=""application/xml""/>
    <Override PartName=""/word/document.xml"" ContentType=""application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml""/>
    <Override PartName=""/word/styles.xml"" ContentType=""application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml""/>
    <Override PartName=""/word/settings.xml"" ContentType=""application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml""/>
    <Override PartName=""/word/fontTable.xml"" ContentType=""application/vnd.openxmlformats-officedocument.wordprocessingml.fontTable+xml""/>
    <Override PartName=""/docProps/core.xml"" ContentType=""application/vnd.openxmlformats-package.core-properties+xml""/>
    <Override PartName=""/docProps/app.xml"" ContentType=""application/vnd.openxmlformats-officedocument.extended-properties+xml""/>
</Types>";
        }

        private string GenerateRels()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
    <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"" Target=""word/document.xml""/>
    <Relationship Id=""rId2"" Type=""http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties"" Target=""docProps/core.xml""/>
    <Relationship Id=""rId3"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties"" Target=""docProps/app.xml""/>
</Relationships>";
        }

        private string GenerateDocumentRels()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
    <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"" Target=""styles.xml""/>
    <Relationship Id=""rId2"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings"" Target=""settings.xml""/>
    <Relationship Id=""rId3"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/fontTable"" Target=""fontTable.xml""/>
</Relationships>";
        }

        private string GenerateDocument()
        {
            var sb = new StringBuilder();
            sb.AppendLine(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
            sb.AppendLine(@"<w:document xmlns:w=""http://schemas.openxmlformats.org/wordprocessingml/2006/main""");
            sb.AppendLine(@"            xmlns:r=""http://schemas.openxmlformats.org/officeDocument/2006/relationships"">");
            sb.AppendLine(@"    <w:body>");

            foreach (var paragraph in _paragraphs)
            {
                sb.AppendLine(GenerateParagraphXml(paragraph));
            }

            // Add section properties
            sb.AppendLine(@"        <w:sectPr>");
            sb.AppendLine(@"            <w:pgSz w:w=""12240"" w:h=""15840""/>");
            sb.AppendLine(@"            <w:pgMar w:top=""1440"" w:right=""1440"" w:bottom=""1440"" w:left=""1440"" w:header=""720"" w:footer=""720"" w:gutter=""0""/>");
            sb.AppendLine(@"            <w:cols w:space=""720""/>");
            sb.AppendLine(@"        </w:sectPr>");
            sb.AppendLine(@"    </w:body>");
            sb.AppendLine(@"</w:document>");

            return sb.ToString();
        }

        private string GenerateParagraphXml(DocxParagraph paragraph)
        {
            var sb = new StringBuilder();
            sb.AppendLine(@"        <w:p>");

            // Paragraph properties
            sb.AppendLine(@"            <w:pPr>");

            if (!string.IsNullOrEmpty(paragraph.Style))
            {
                sb.AppendLine($@"                <w:pStyle w:val=""{paragraph.Style}""/>");
            }

            if (paragraph.Alignment != "left")
            {
                var jcValue = paragraph.Alignment == "center" ? "center" :
                              paragraph.Alignment == "right" ? "right" : "both";
                sb.AppendLine($@"                <w:jc w:val=""{jcValue}""/>");
            }

            sb.AppendLine(@"            </w:pPr>");

            // Run (text content)
            sb.AppendLine(@"            <w:r>");

            // Run properties
            if (paragraph.Bold || paragraph.Italic || paragraph.Underline || paragraph.FontSize != 12)
            {
                sb.AppendLine(@"                <w:rPr>");

                if (paragraph.Bold)
                {
                    sb.AppendLine(@"                    <w:b/>");
                }
                if (paragraph.Italic)
                {
                    sb.AppendLine(@"                    <w:i/>");
                }
                if (paragraph.Underline)
                {
                    sb.AppendLine(@"                    <w:u w:val=""single""/>");
                }
                if (paragraph.FontSize != 12)
                {
                    var sz = (int)(paragraph.FontSize * 2); // Word uses half-points
                    sb.AppendLine($@"                    <w:sz w:val=""{sz}""/>");
                    sb.AppendLine($@"                    <w:szCs w:val=""{sz}""/>");
                }

                sb.AppendLine(@"                </w:rPr>");
            }

            // Text content (XML escaped)
            var escapedText = EscapeXml(paragraph.Text);
            sb.AppendLine($@"                <w:t xml:space=""preserve"">{escapedText}</w:t>");

            sb.AppendLine(@"            </w:r>");
            sb.AppendLine(@"        </w:p>");

            return sb.ToString();
        }

        private string GenerateStyles()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<w:styles xmlns:w=""http://schemas.openxmlformats.org/wordprocessingml/2006/main"">
    <w:docDefaults>
        <w:rPrDefault>
            <w:rPr>
                <w:rFonts w:ascii=""Calibri"" w:eastAsia=""Calibri"" w:hAnsi=""Calibri"" w:cs=""Times New Roman""/>
                <w:sz w:val=""24""/>
                <w:szCs w:val=""24""/>
                <w:lang w:val=""en-US"" w:eastAsia=""en-US"" w:bidi=""ar-SA""/>
            </w:rPr>
        </w:rPrDefault>
        <w:pPrDefault/>
    </w:docDefaults>
    <w:style w:type=""paragraph"" w:default=""1"" w:styleId=""Normal"">
        <w:name w:val=""Normal""/>
        <w:qFormat/>
    </w:style>
    <w:style w:type=""paragraph"" w:styleId=""Heading1"">
        <w:name w:val=""heading 1""/>
        <w:basedOn w:val=""Normal""/>
        <w:next w:val=""Normal""/>
        <w:qFormat/>
        <w:pPr>
            <w:keepNext/>
            <w:spacing w:before=""480"" w:after=""120""/>
            <w:outlineLvl w:val=""0""/>
        </w:pPr>
        <w:rPr>
            <w:b/>
            <w:sz w:val=""48""/>
            <w:szCs w:val=""48""/>
        </w:rPr>
    </w:style>
    <w:style w:type=""paragraph"" w:styleId=""Heading2"">
        <w:name w:val=""heading 2""/>
        <w:basedOn w:val=""Normal""/>
        <w:next w:val=""Normal""/>
        <w:qFormat/>
        <w:pPr>
            <w:keepNext/>
            <w:spacing w:before=""360"" w:after=""80""/>
            <w:outlineLvl w:val=""1""/>
        </w:pPr>
        <w:rPr>
            <w:b/>
            <w:sz w:val=""36""/>
            <w:szCs w:val=""36""/>
        </w:rPr>
    </w:style>
    <w:style w:type=""paragraph"" w:styleId=""Heading3"">
        <w:name w:val=""heading 3""/>
        <w:basedOn w:val=""Normal""/>
        <w:next w:val=""Normal""/>
        <w:qFormat/>
        <w:pPr>
            <w:keepNext/>
            <w:spacing w:before=""280"" w:after=""80""/>
            <w:outlineLvl w:val=""2""/>
        </w:pPr>
        <w:rPr>
            <w:b/>
            <w:sz w:val=""28""/>
            <w:szCs w:val=""28""/>
        </w:rPr>
    </w:style>
</w:styles>";
        }

        private string GenerateSettings()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<w:settings xmlns:w=""http://schemas.openxmlformats.org/wordprocessingml/2006/main"">
    <w:zoom w:percent=""100""/>
    <w:defaultTabStop w:val=""720""/>
    <w:characterSpacingControl w:val=""doNotCompress""/>
    <w:compat>
        <w:compatSetting w:name=""compatibilityMode"" w:uri=""http://schemas.microsoft.com/office/word"" w:val=""15""/>
    </w:compat>
</w:settings>";
        }

        private string GenerateFontTable()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<w:fonts xmlns:w=""http://schemas.openxmlformats.org/wordprocessingml/2006/main"">
    <w:font w:name=""Calibri"">
        <w:panose1 w:val=""020F0502020204030204""/>
        <w:charset w:val=""00""/>
        <w:family w:val=""swiss""/>
        <w:pitch w:val=""variable""/>
    </w:font>
    <w:font w:name=""Times New Roman"">
        <w:panose1 w:val=""02020603050405020304""/>
        <w:charset w:val=""00""/>
        <w:family w:val=""roman""/>
        <w:pitch w:val=""variable""/>
    </w:font>
    <w:font w:name=""Courier New"">
        <w:panose1 w:val=""02070309020205020404""/>
        <w:charset w:val=""00""/>
        <w:family w:val=""modern""/>
        <w:pitch w:val=""fixed""/>
    </w:font>
</w:fonts>";
        }

        private string GenerateCoreProperties()
        {
            var now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            var title = EscapeXml(_options.Title ?? "Converted Document");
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
    /// Options for PDF to DOCX conversion.
    /// </summary>
    public sealed class PdfToDocxOptions
    {
        /// <summary>Document title.</summary>
        public string Title { get; set; }

        /// <summary>Document author.</summary>
        public string Author { get; set; }

        /// <summary>Preserve original font sizes.</summary>
        public bool PreserveFontSizes { get; set; } = true;

        /// <summary>Detect and preserve headings.</summary>
        public bool DetectHeadings { get; set; } = true;

        /// <summary>Detect and preserve tables.</summary>
        public bool DetectTables { get; set; } = true;
    }

    internal class DocxParagraph
    {
        public string Text { get; set; } = "";
        public string Style { get; set; } = "";
        public float FontSize { get; set; } = 12;
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Underline { get; set; }
        public string Alignment { get; set; } = "left";
    }

    internal class DocxTable
    {
        public List<DocxTableRow> Rows { get; } = new List<DocxTableRow>();
    }

    internal class DocxTableRow
    {
        public List<DocxTableCell> Cells { get; } = new List<DocxTableCell>();
    }

    internal class DocxTableCell
    {
        public string Text { get; set; } = "";
    }

    #endregion
}
