using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using FluentAssertions;
using PdfLib.Conversion;
using PdfLib.Page;
using Xunit;

namespace PdfLib.Tests
{
    /// <summary>
    /// Tests for Office to PDF conversion features: DOCX to PDF, PPTX to PDF, XLSX to PDF.
    /// </summary>
    public class OfficeToPdfTests : IDisposable
    {
        private readonly string _targetDir;
        private readonly string _tempDir;

        public OfficeToPdfTests()
        {
            var testDir = Directory.GetCurrentDirectory();
            _targetDir = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", "target"));
            _tempDir = Path.Combine(_targetDir, "temp");

            if (!Directory.Exists(_targetDir))
                Directory.CreateDirectory(_targetDir);
            if (!Directory.Exists(_tempDir))
                Directory.CreateDirectory(_tempDir);
        }

        public void Dispose()
        {
            // Cleanup temp files if needed
        }

        #region Helper Methods

        private void SaveFile(string filename, byte[] content)
        {
            File.WriteAllBytes(Path.Combine(_targetDir, filename), content);
        }

        /// <summary>
        /// Creates a minimal valid DOCX file with specified content.
        /// </summary>
        private byte[] CreateTestDocx(string title, string[] paragraphs, bool withHeadings = false, bool withTable = false, bool withList = false)
        {
            using (var ms = new MemoryStream())
            {
                using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    // [Content_Types].xml
                    AddEntry(archive, "[Content_Types].xml", @"<?xml version=""1.0"" encoding=""UTF-8""?>
<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types"">
  <Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/>
  <Default Extension=""xml"" ContentType=""application/xml""/>
  <Override PartName=""/word/document.xml"" ContentType=""application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml""/>
  <Override PartName=""/docProps/core.xml"" ContentType=""application/vnd.openxmlformats-package.core-properties+xml""/>
</Types>");

                    // _rels/.rels
                    AddEntry(archive, "_rels/.rels", @"<?xml version=""1.0"" encoding=""UTF-8""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"" Target=""word/document.xml""/>
  <Relationship Id=""rId2"" Type=""http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties"" Target=""docProps/core.xml""/>
</Relationships>");

                    // docProps/core.xml
                    AddEntry(archive, "docProps/core.xml", $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<cp:coreProperties xmlns:cp=""http://schemas.openxmlformats.org/package/2006/metadata/core-properties"" xmlns:dc=""http://purl.org/dc/elements/1.1/"">
  <dc:title>{title}</dc:title>
  <dc:creator>PdfLib Test</dc:creator>
</cp:coreProperties>");

                    // word/_rels/document.xml.rels
                    AddEntry(archive, "word/_rels/document.xml.rels", @"<?xml version=""1.0"" encoding=""UTF-8""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
</Relationships>");

                    // word/document.xml
                    var bodyContent = new StringBuilder();

                    if (withHeadings)
                    {
                        bodyContent.Append(@"<w:p><w:pPr><w:pStyle w:val=""Heading1""/></w:pPr><w:r><w:t>Main Heading</w:t></w:r></w:p>");
                        bodyContent.Append(@"<w:p><w:pPr><w:pStyle w:val=""Heading2""/></w:pPr><w:r><w:t>Sub Heading</w:t></w:r></w:p>");
                    }

                    foreach (var para in paragraphs)
                    {
                        bodyContent.Append($@"<w:p><w:r><w:t>{EscapeXml(para)}</w:t></w:r></w:p>");
                    }

                    if (withList)
                    {
                        bodyContent.Append(@"<w:p><w:pPr><w:numPr><w:ilvl w:val=""0""/><w:numId w:val=""1""/></w:numPr></w:pPr><w:r><w:t>First item</w:t></w:r></w:p>");
                        bodyContent.Append(@"<w:p><w:pPr><w:numPr><w:ilvl w:val=""0""/><w:numId w:val=""1""/></w:numPr></w:pPr><w:r><w:t>Second item</w:t></w:r></w:p>");
                        bodyContent.Append(@"<w:p><w:pPr><w:numPr><w:ilvl w:val=""0""/><w:numId w:val=""1""/></w:numPr></w:pPr><w:r><w:t>Third item</w:t></w:r></w:p>");
                    }

                    if (withTable)
                    {
                        bodyContent.Append(@"<w:tbl>
                            <w:tr><w:tc><w:p><w:r><w:t>Header 1</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Header 2</w:t></w:r></w:p></w:tc></w:tr>
                            <w:tr><w:tc><w:p><w:r><w:t>Cell 1</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Cell 2</w:t></w:r></w:p></w:tc></w:tr>
                        </w:tbl>");
                    }

                    var documentXml = $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<w:document xmlns:w=""http://schemas.openxmlformats.org/wordprocessingml/2006/main"">
  <w:body>
    {bodyContent}
  </w:body>
</w:document>";

                    AddEntry(archive, "word/document.xml", documentXml);
                }

                return ms.ToArray();
            }
        }

        /// <summary>
        /// Creates a minimal valid XLSX file with specified data.
        /// </summary>
        private byte[] CreateTestXlsx(string sheetName, string[,] data)
        {
            using (var ms = new MemoryStream())
            {
                using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    // [Content_Types].xml
                    AddEntry(archive, "[Content_Types].xml", @"<?xml version=""1.0"" encoding=""UTF-8""?>
<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types"">
  <Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/>
  <Default Extension=""xml"" ContentType=""application/xml""/>
  <Override PartName=""/xl/workbook.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml""/>
  <Override PartName=""/xl/worksheets/sheet1.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml""/>
  <Override PartName=""/xl/sharedStrings.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml""/>
  <Override PartName=""/docProps/core.xml"" ContentType=""application/vnd.openxmlformats-package.core-properties+xml""/>
</Types>");

                    // _rels/.rels
                    AddEntry(archive, "_rels/.rels", @"<?xml version=""1.0"" encoding=""UTF-8""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"" Target=""xl/workbook.xml""/>
  <Relationship Id=""rId2"" Type=""http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties"" Target=""docProps/core.xml""/>
</Relationships>");

                    // docProps/core.xml
                    AddEntry(archive, "docProps/core.xml", $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<cp:coreProperties xmlns:cp=""http://schemas.openxmlformats.org/package/2006/metadata/core-properties"" xmlns:dc=""http://purl.org/dc/elements/1.1/"">
  <dc:title>{sheetName} Workbook</dc:title>
  <dc:creator>PdfLib Test</dc:creator>
</cp:coreProperties>");

                    // xl/_rels/workbook.xml.rels
                    AddEntry(archive, "xl/_rels/workbook.xml.rels", @"<?xml version=""1.0"" encoding=""UTF-8""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"" Target=""worksheets/sheet1.xml""/>
  <Relationship Id=""rId2"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings"" Target=""sharedStrings.xml""/>
</Relationships>");

                    // xl/workbook.xml
                    AddEntry(archive, "xl/workbook.xml", $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<workbook xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"" xmlns:r=""http://schemas.openxmlformats.org/officeDocument/2006/relationships"">
  <sheets>
    <sheet name=""{EscapeXml(sheetName)}"" sheetId=""1"" r:id=""rId1""/>
  </sheets>
</workbook>");

                    // Build shared strings and sheet data
                    var sharedStrings = new System.Collections.Generic.List<string>();
                    var sheetData = new StringBuilder();
                    var rows = data.GetLength(0);
                    var cols = data.GetLength(1);

                    for (int r = 0; r < rows; r++)
                    {
                        sheetData.Append($@"<row r=""{r + 1}"">");
                        for (int c = 0; c < cols; c++)
                        {
                            var cellRef = GetCellRef(c, r + 1);
                            var value = data[r, c];

                            // Check if numeric
                            if (double.TryParse(value, out _))
                            {
                                sheetData.Append($@"<c r=""{cellRef}""><v>{value}</v></c>");
                            }
                            else
                            {
                                var ssIndex = sharedStrings.IndexOf(value);
                                if (ssIndex < 0)
                                {
                                    ssIndex = sharedStrings.Count;
                                    sharedStrings.Add(value);
                                }
                                sheetData.Append($@"<c r=""{cellRef}"" t=""s""><v>{ssIndex}</v></c>");
                            }
                        }
                        sheetData.Append("</row>");
                    }

                    // xl/worksheets/sheet1.xml
                    AddEntry(archive, "xl/worksheets/sheet1.xml", $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<worksheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">
  <sheetData>
    {sheetData}
  </sheetData>
</worksheet>");

                    // xl/sharedStrings.xml
                    var ssContent = new StringBuilder();
                    foreach (var ss in sharedStrings)
                    {
                        ssContent.Append($@"<si><t>{EscapeXml(ss)}</t></si>");
                    }
                    AddEntry(archive, "xl/sharedStrings.xml", $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<sst xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"" count=""{sharedStrings.Count}"" uniqueCount=""{sharedStrings.Count}"">
  {ssContent}
</sst>");
                }

                return ms.ToArray();
            }
        }

        /// <summary>
        /// Creates a minimal valid PPTX file with specified slides.
        /// </summary>
        private byte[] CreateTestPptx(string title, (string title, string[] bullets)[] slides)
        {
            using (var ms = new MemoryStream())
            {
                using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    // [Content_Types].xml
                    var overrides = new StringBuilder();
                    for (int i = 0; i < slides.Length; i++)
                    {
                        overrides.Append($@"<Override PartName=""/ppt/slides/slide{i + 1}.xml"" ContentType=""application/vnd.openxmlformats-officedocument.presentationml.slide+xml""/>");
                    }

                    AddEntry(archive, "[Content_Types].xml", $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types"">
  <Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/>
  <Default Extension=""xml"" ContentType=""application/xml""/>
  <Override PartName=""/ppt/presentation.xml"" ContentType=""application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml""/>
  {overrides}
  <Override PartName=""/docProps/core.xml"" ContentType=""application/vnd.openxmlformats-package.core-properties+xml""/>
</Types>");

                    // _rels/.rels
                    AddEntry(archive, "_rels/.rels", @"<?xml version=""1.0"" encoding=""UTF-8""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"" Target=""ppt/presentation.xml""/>
  <Relationship Id=""rId2"" Type=""http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties"" Target=""docProps/core.xml""/>
</Relationships>");

                    // docProps/core.xml
                    AddEntry(archive, "docProps/core.xml", $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<cp:coreProperties xmlns:cp=""http://schemas.openxmlformats.org/package/2006/metadata/core-properties"" xmlns:dc=""http://purl.org/dc/elements/1.1/"">
  <dc:title>{EscapeXml(title)}</dc:title>
  <dc:creator>PdfLib Test</dc:creator>
</cp:coreProperties>");

                    // ppt/_rels/presentation.xml.rels
                    var slideRels = new StringBuilder();
                    for (int i = 0; i < slides.Length; i++)
                    {
                        slideRels.Append($@"<Relationship Id=""rId{i + 1}"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide"" Target=""slides/slide{i + 1}.xml""/>");
                    }
                    AddEntry(archive, "ppt/_rels/presentation.xml.rels", $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  {slideRels}
</Relationships>");

                    // ppt/presentation.xml
                    var sldIdLst = new StringBuilder();
                    for (int i = 0; i < slides.Length; i++)
                    {
                        sldIdLst.Append($@"<p:sldId id=""{256 + i}"" r:id=""rId{i + 1}""/>");
                    }
                    AddEntry(archive, "ppt/presentation.xml", $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<p:presentation xmlns:p=""http://schemas.openxmlformats.org/presentationml/2006/main"" xmlns:r=""http://schemas.openxmlformats.org/officeDocument/2006/relationships"" xmlns:a=""http://schemas.openxmlformats.org/drawingml/2006/main"">
  <p:sldSz cx=""9144000"" cy=""6858000""/>
  <p:sldIdLst>
    {sldIdLst}
  </p:sldIdLst>
</p:presentation>");

                    // Create each slide
                    for (int i = 0; i < slides.Length; i++)
                    {
                        var slide = slides[i];
                        var bulletContent = new StringBuilder();

                        foreach (var bullet in slide.bullets)
                        {
                            bulletContent.Append($@"<a:p><a:pPr lvl=""0""><a:buChar char=""•""/></a:pPr><a:r><a:rPr lang=""en-US"" sz=""1800""/><a:t>{EscapeXml(bullet)}</a:t></a:r></a:p>");
                        }

                        // ppt/slides/_rels/slideN.xml.rels
                        AddEntry(archive, $"ppt/slides/_rels/slide{i + 1}.xml.rels", @"<?xml version=""1.0"" encoding=""UTF-8""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
</Relationships>");

                        // ppt/slides/slideN.xml
                        AddEntry(archive, $"ppt/slides/slide{i + 1}.xml", $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<p:sld xmlns:p=""http://schemas.openxmlformats.org/presentationml/2006/main"" xmlns:a=""http://schemas.openxmlformats.org/drawingml/2006/main"" xmlns:r=""http://schemas.openxmlformats.org/officeDocument/2006/relationships"">
  <p:cSld>
    <p:spTree>
      <p:nvGrpSpPr>
        <p:cNvPr id=""1"" name=""""/>
        <p:cNvGrpSpPr/>
        <p:nvPr/>
      </p:nvGrpSpPr>
      <p:grpSpPr/>
      <p:sp>
        <p:nvSpPr>
          <p:cNvPr id=""2"" name=""Title""/>
          <p:cNvSpPr/>
          <p:nvPr><p:ph type=""title""/></p:nvPr>
        </p:nvSpPr>
        <p:spPr>
          <a:xfrm><a:off x=""457200"" y=""274638""/><a:ext cx=""8229600"" cy=""1143000""/></a:xfrm>
        </p:spPr>
        <p:txBody>
          <a:bodyPr/>
          <a:lstStyle/>
          <a:p><a:r><a:rPr lang=""en-US"" sz=""4400"" b=""1""/><a:t>{EscapeXml(slide.title)}</a:t></a:r></a:p>
        </p:txBody>
      </p:sp>
      <p:sp>
        <p:nvSpPr>
          <p:cNvPr id=""3"" name=""Content""/>
          <p:cNvSpPr/>
          <p:nvPr><p:ph type=""body"" idx=""1""/></p:nvPr>
        </p:nvSpPr>
        <p:spPr>
          <a:xfrm><a:off x=""457200"" y=""1600200""/><a:ext cx=""8229600"" cy=""4525963""/></a:xfrm>
        </p:spPr>
        <p:txBody>
          <a:bodyPr/>
          <a:lstStyle/>
          {bulletContent}
        </p:txBody>
      </p:sp>
    </p:spTree>
  </p:cSld>
</p:sld>");
                    }
                }

                return ms.ToArray();
            }
        }

        private void AddEntry(ZipArchive archive, string path, string content)
        {
            var entry = archive.CreateEntry(path);
            using (var stream = entry.Open())
            using (var writer = new StreamWriter(stream, Encoding.UTF8))
            {
                writer.Write(content);
            }
        }

        private string GetCellRef(int col, int row)
        {
            var colStr = "";
            var c = col;
            while (c >= 0)
            {
                colStr = (char)('A' + (c % 26)) + colStr;
                c = c / 26 - 1;
            }
            return colStr + row;
        }

        private string EscapeXml(string text)
        {
            return text
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;")
                .Replace("\"", "&quot;")
                .Replace("'", "&apos;");
        }

        #endregion

        #region DOCX to PDF Tests

        [Fact]
        public void DocxToPdf_BasicConversion()
        {
            var docx = CreateTestDocx("Basic Document", new[]
            {
                "This is the first paragraph of the document.",
                "This is the second paragraph with more content.",
                "And this is the third paragraph."
            });

            var converter = new DocxToPdfConverter();
            var pdfBytes = converter.Convert(docx);

            pdfBytes.Should().NotBeNull();
            pdfBytes.Length.Should().BeGreaterThan(0);

            // Verify PDF header
            var header = Encoding.ASCII.GetString(pdfBytes, 0, 5);
            header.Should().Be("%PDF-");

            SaveFile("60_docx_to_pdf_basic.pdf", pdfBytes);
        }

        [Fact]
        public void DocxToPdf_WithHeadings()
        {
            var docx = CreateTestDocx("Document with Headings", new[]
            {
                "This paragraph follows the headings.",
                "More content in the document."
            }, withHeadings: true);

            var converter = new DocxToPdfConverter();
            var pdfBytes = converter.Convert(docx);

            pdfBytes.Should().NotBeNull();
            SaveFile("61_docx_to_pdf_headings.pdf", pdfBytes);
        }

        [Fact]
        public void DocxToPdf_WithList()
        {
            var docx = CreateTestDocx("Document with List", new[]
            {
                "The following is a bulleted list:"
            }, withList: true);

            var converter = new DocxToPdfConverter();
            var pdfBytes = converter.Convert(docx);

            pdfBytes.Should().NotBeNull();
            SaveFile("62_docx_to_pdf_list.pdf", pdfBytes);
        }

        [Fact]
        public void DocxToPdf_WithTable()
        {
            var docx = CreateTestDocx("Document with Table", new[]
            {
                "The following is a data table:"
            }, withTable: true);

            var converter = new DocxToPdfConverter();
            var pdfBytes = converter.Convert(docx);

            pdfBytes.Should().NotBeNull();
            SaveFile("63_docx_to_pdf_table.pdf", pdfBytes);
        }

        [Fact]
        public void DocxToPdf_WithOptions()
        {
            var docx = CreateTestDocx("Landscape Document", new[]
            {
                "This document uses landscape orientation.",
                "It also has custom margins."
            });

            var options = new DocxToPdfOptions
            {
                PageSize = PageSize.A4(),
                Landscape = true,
                MarginLeft = 50,
                MarginRight = 50,
                MarginTop = 50,
                MarginBottom = 50
            };

            var converter = new DocxToPdfConverter(options);
            var pdfBytes = converter.Convert(docx);

            pdfBytes.Should().NotBeNull();
            SaveFile("64_docx_to_pdf_landscape.pdf", pdfBytes);
        }

        [Fact]
        public void DocxToPdf_CompleteDocument()
        {
            var docx = CreateTestDocx("Complete Report", new[]
            {
                "Executive Summary",
                "This report provides a comprehensive overview of our quarterly performance.",
                "Key findings indicate strong growth across all metrics.",
                "",
                "Methodology",
                "Data was collected from multiple sources including sales reports, customer surveys, and market analysis.",
                "",
                "Conclusions",
                "The company is well-positioned for continued success."
            }, withHeadings: true, withTable: true, withList: true);

            var converter = new DocxToPdfConverter();
            var pdfBytes = converter.Convert(docx);

            pdfBytes.Should().NotBeNull();
            SaveFile("65_docx_to_pdf_complete.pdf", pdfBytes);
        }

        [Fact]
        public void DocxToPdf_ConvertToFile()
        {
            var docx = CreateTestDocx("File Conversion Test", new[]
            {
                "This tests file-to-file conversion."
            });
            var docxPath = Path.Combine(_tempDir, "test_input.docx");
            var pdfPath = Path.Combine(_targetDir, "66_docx_to_pdf_file.pdf");

            File.WriteAllBytes(docxPath, docx);

            var converter = new DocxToPdfConverter();
            converter.ConvertFileToFile(docxPath, pdfPath);

            File.Exists(pdfPath).Should().BeTrue();
            new FileInfo(pdfPath).Length.Should().BeGreaterThan(0);
        }

        #endregion

        #region XLSX to PDF Tests

        [Fact]
        public void XlsxToPdf_BasicConversion()
        {
            var data = new string[,]
            {
                { "Name", "Age", "City" },
                { "John Doe", "30", "New York" },
                { "Jane Smith", "25", "Los Angeles" },
                { "Bob Johnson", "35", "Chicago" }
            };

            var xlsx = CreateTestXlsx("People", data);

            var converter = new XlsxToPdfConverter();
            var pdfBytes = converter.Convert(xlsx);

            pdfBytes.Should().NotBeNull();
            pdfBytes.Length.Should().BeGreaterThan(0);

            // Verify PDF header
            var header = Encoding.ASCII.GetString(pdfBytes, 0, 5);
            header.Should().Be("%PDF-");

            SaveFile("67_xlsx_to_pdf_basic.pdf", pdfBytes);
        }

        [Fact]
        public void XlsxToPdf_FinancialData()
        {
            var data = new string[,]
            {
                { "Quarter", "Revenue", "Expenses", "Profit" },
                { "Q1 2024", "125000", "80000", "45000" },
                { "Q2 2024", "142000", "85000", "57000" },
                { "Q3 2024", "158000", "90000", "68000" },
                { "Q4 2024", "183000", "95000", "88000" }
            };

            var xlsx = CreateTestXlsx("Financial Report", data);

            var converter = new XlsxToPdfConverter();
            var pdfBytes = converter.Convert(xlsx);

            pdfBytes.Should().NotBeNull();
            SaveFile("68_xlsx_to_pdf_financial.pdf", pdfBytes);
        }

        [Fact]
        public void XlsxToPdf_LargeTable()
        {
            var rows = 20;
            var cols = 6;
            var data = new string[rows, cols];

            // Header row
            data[0, 0] = "ID";
            data[0, 1] = "Product";
            data[0, 2] = "Category";
            data[0, 3] = "Price";
            data[0, 4] = "Quantity";
            data[0, 5] = "Total";

            // Data rows
            for (int r = 1; r < rows; r++)
            {
                data[r, 0] = r.ToString();
                data[r, 1] = $"Product {r}";
                data[r, 2] = $"Category {(r % 5) + 1}";
                data[r, 3] = (r * 10.99).ToString("F2");
                data[r, 4] = (r * 5).ToString();
                data[r, 5] = (r * 10.99 * r * 5).ToString("F2");
            }

            var xlsx = CreateTestXlsx("Inventory", data);

            var converter = new XlsxToPdfConverter();
            var pdfBytes = converter.Convert(xlsx);

            pdfBytes.Should().NotBeNull();
            SaveFile("69_xlsx_to_pdf_large.pdf", pdfBytes);
        }

        [Fact]
        public void XlsxToPdf_WithOptions()
        {
            var data = new string[,]
            {
                { "Month", "Sales" },
                { "January", "5000" },
                { "February", "6200" },
                { "March", "7100" }
            };

            var xlsx = CreateTestXlsx("Sales", data);

            var options = new XlsxToPdfOptions
            {
                PageSize = PageSize.A4(),
                Landscape = false,
                DrawGridLines = true,
                DefaultFontSize = 11
            };

            var converter = new XlsxToPdfConverter(options);
            var pdfBytes = converter.Convert(xlsx);

            pdfBytes.Should().NotBeNull();
            SaveFile("70_xlsx_to_pdf_portrait.pdf", pdfBytes);
        }

        [Fact]
        public void XlsxToPdf_ConvertToFile()
        {
            var data = new string[,]
            {
                { "A", "B", "C" },
                { "1", "2", "3" }
            };

            var xlsx = CreateTestXlsx("Test", data);
            var xlsxPath = Path.Combine(_tempDir, "test_input.xlsx");
            var pdfPath = Path.Combine(_targetDir, "71_xlsx_to_pdf_file.pdf");

            File.WriteAllBytes(xlsxPath, xlsx);

            var converter = new XlsxToPdfConverter();
            converter.ConvertFileToFile(xlsxPath, pdfPath);

            File.Exists(pdfPath).Should().BeTrue();
            new FileInfo(pdfPath).Length.Should().BeGreaterThan(0);
        }

        #endregion

        #region PPTX to PDF Tests

        [Fact]
        public void PptxToPdf_BasicConversion()
        {
            var slides = new (string title, string[] bullets)[]
            {
                ("Welcome Presentation", new[] { "First point", "Second point", "Third point" })
            };

            var pptx = CreateTestPptx("Basic Presentation", slides);

            var converter = new PptxToPdfConverter();
            var pdfBytes = converter.Convert(pptx);

            pdfBytes.Should().NotBeNull();
            pdfBytes.Length.Should().BeGreaterThan(0);

            // Verify PDF header
            var header = Encoding.ASCII.GetString(pdfBytes, 0, 5);
            header.Should().Be("%PDF-");

            SaveFile("72_pptx_to_pdf_basic.pdf", pdfBytes);
        }

        [Fact]
        public void PptxToPdf_MultiSlide()
        {
            var slides = new (string title, string[] bullets)[]
            {
                ("Introduction", new[] { "Welcome to the presentation", "Today's agenda", "Key objectives" }),
                ("Main Content", new[] { "First topic discussion", "Second topic overview", "Third topic details" }),
                ("Analysis", new[] { "Data analysis results", "Key findings", "Recommendations" }),
                ("Conclusion", new[] { "Summary of points", "Next steps", "Questions?" })
            };

            var pptx = CreateTestPptx("Multi-Slide Presentation", slides);

            var converter = new PptxToPdfConverter();
            var pdfBytes = converter.Convert(pptx);

            pdfBytes.Should().NotBeNull();
            SaveFile("73_pptx_to_pdf_multislide.pdf", pdfBytes);
        }

        [Fact]
        public void PptxToPdf_BusinessPresentation()
        {
            var slides = new (string title, string[] bullets)[]
            {
                ("Q4 2024 Business Review", new[] { "Revenue growth: 22%", "Customer acquisition: 500 new clients", "Market expansion: 3 new regions" }),
                ("Financial Highlights", new[] { "Total revenue: $18.3M", "Operating margin: 25%", "Cash flow positive" }),
                ("Strategic Initiatives", new[] { "Product innovation roadmap", "Digital transformation", "Customer experience enhancement" }),
                ("2025 Outlook", new[] { "Projected growth: 30%", "New product launches planned", "International expansion" })
            };

            var pptx = CreateTestPptx("Business Review 2024", slides);

            var converter = new PptxToPdfConverter();
            var pdfBytes = converter.Convert(pptx);

            pdfBytes.Should().NotBeNull();
            SaveFile("74_pptx_to_pdf_business.pdf", pdfBytes);
        }

        [Fact]
        public void PptxToPdf_WithOptions()
        {
            var slides = new (string title, string[] bullets)[]
            {
                ("Custom Options Test", new[] { "Testing custom page size", "Testing margins", "Testing slide numbers" })
            };

            var pptx = CreateTestPptx("Options Test", slides);

            var options = new PptxToPdfOptions
            {
                UseSlideSize = false,
                PageSize = PageSize.A4(),
                Landscape = true,
                ShowSlideNumbers = true,
                MarginLeft = 40,
                MarginRight = 40,
                MarginTop = 40,
                MarginBottom = 40
            };

            var converter = new PptxToPdfConverter(options);
            var pdfBytes = converter.Convert(pptx);

            pdfBytes.Should().NotBeNull();
            SaveFile("75_pptx_to_pdf_options.pdf", pdfBytes);
        }

        [Fact]
        public void PptxToPdf_TechnicalPresentation()
        {
            var slides = new (string title, string[] bullets)[]
            {
                ("System Architecture", new[] { "Microservices design", "Cloud-native deployment", "Event-driven messaging" }),
                ("Technology Stack", new[] { ".NET Core backend", "React frontend", "PostgreSQL database", "Redis caching" }),
                ("Performance Metrics", new[] { "Response time: < 100ms", "Throughput: 10K req/sec", "Availability: 99.99%" }),
                ("Security Features", new[] { "OAuth 2.0 authentication", "AES-256 encryption", "RBAC authorization" })
            };

            var pptx = CreateTestPptx("Technical Architecture", slides);

            var converter = new PptxToPdfConverter();
            var pdfBytes = converter.Convert(pptx);

            pdfBytes.Should().NotBeNull();
            SaveFile("76_pptx_to_pdf_technical.pdf", pdfBytes);
        }

        [Fact]
        public void PptxToPdf_ConvertToFile()
        {
            var slides = new (string title, string[] bullets)[]
            {
                ("File Test", new[] { "Testing file conversion" })
            };

            var pptx = CreateTestPptx("File Test", slides);
            var pptxPath = Path.Combine(_tempDir, "test_input.pptx");
            var pdfPath = Path.Combine(_targetDir, "77_pptx_to_pdf_file.pdf");

            File.WriteAllBytes(pptxPath, pptx);

            var converter = new PptxToPdfConverter();
            converter.ConvertFileToFile(pptxPath, pdfPath);

            File.Exists(pdfPath).Should().BeTrue();
            new FileInfo(pdfPath).Length.Should().BeGreaterThan(0);
        }

        #endregion

        #region Round-Trip and Combined Tests

        [Fact]
        public void AllConverters_ProducesValidPdf()
        {
            // Test all converters produce valid PDF files
            var docx = CreateTestDocx("Test", new[] { "Content" });
            var xlsx = CreateTestXlsx("Test", new string[,] { { "A", "B" }, { "1", "2" } });
            var pptx = CreateTestPptx("Test", new (string, string[])[] { ("Slide", new[] { "Point" }) });

            var docxConverter = new DocxToPdfConverter();
            var xlsxConverter = new XlsxToPdfConverter();
            var pptxConverter = new PptxToPdfConverter();

            var docxPdf = docxConverter.Convert(docx);
            var xlsxPdf = xlsxConverter.Convert(xlsx);
            var pptxPdf = pptxConverter.Convert(pptx);

            // All should start with PDF header
            Encoding.ASCII.GetString(docxPdf, 0, 5).Should().Be("%PDF-");
            Encoding.ASCII.GetString(xlsxPdf, 0, 5).Should().Be("%PDF-");
            Encoding.ASCII.GetString(pptxPdf, 0, 5).Should().Be("%PDF-");
        }

        [Fact]
        public void RoundTrip_DocxToPdfToDocx()
        {
            var docx = CreateTestDocx("Round Trip Test", new[]
            {
                "This content will be converted to PDF and back to DOCX.",
                "Testing round-trip conversion capabilities."
            });

            // DOCX to PDF
            var docxToPdf = new DocxToPdfConverter();
            var pdfBytes = docxToPdf.Convert(docx);
            pdfBytes.Should().NotBeNull();

            // PDF to DOCX
            var pdfToDocx = new PdfToDocxConverter();
            var docxBytes = pdfToDocx.Convert(pdfBytes);
            docxBytes.Should().NotBeNull();

            // Verify DOCX format
            docxBytes[0].Should().Be(0x50); // 'P'
            docxBytes[1].Should().Be(0x4B); // 'K'

            SaveFile("78_roundtrip_docx_pdf_docx.docx", docxBytes);
        }

        [Fact]
        public void RoundTrip_XlsxToPdfToXlsx()
        {
            var data = new string[,]
            {
                { "Product", "Price" },
                { "Widget A", "10.99" },
                { "Widget B", "24.99" }
            };

            var xlsx = CreateTestXlsx("Round Trip", data);

            // XLSX to PDF
            var xlsxToPdf = new XlsxToPdfConverter();
            var pdfBytes = xlsxToPdf.Convert(xlsx);
            pdfBytes.Should().NotBeNull();

            // PDF to XLSX
            var pdfToXlsx = new PdfToXlsxConverter();
            var xlsxBytes = pdfToXlsx.Convert(pdfBytes);
            xlsxBytes.Should().NotBeNull();

            // Verify XLSX format
            xlsxBytes[0].Should().Be(0x50); // 'P'
            xlsxBytes[1].Should().Be(0x4B); // 'K'

            SaveFile("79_roundtrip_xlsx_pdf_xlsx.xlsx", xlsxBytes);
        }

        #endregion
    }
}
