using System;
using System.IO;
using System.Text;
using FluentAssertions;
using PdfLib.Conversion;
using PdfLib.Document;
using PdfLib.Page;
using Xunit;

namespace PdfLib.Tests
{
    /// <summary>
    /// Tests for conversion features: HTML to PDF, PDF to DOCX, PDF to XLSX.
    /// </summary>
    public class ConversionTests : IDisposable
    {
        private readonly string _targetDir;
        private readonly string _tempDir;

        public ConversionTests()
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

        private byte[] CreateTestPdf(string title, int pageCount = 1)
        {
            var doc = PdfDocument.Create()
                .SetTitle(title)
                .SetVersion("1.4");

            for (int i = 1; i <= pageCount; i++)
            {
                doc.AddPage(PageSize.A4());
                doc.CurrentPage.AddText($"{title} - Page {i}", 72, 750);
                doc.CurrentPage.AddText($"This is test content for page {i}.", 72, 700);
                doc.CurrentPage.AddText($"More content here on line 3.", 72, 680);
            }

            return doc.Render();
        }

        private void SaveFile(string filename, byte[] content)
        {
            File.WriteAllBytes(Path.Combine(_targetDir, filename), content);
        }

        #endregion

        #region HTML to PDF Tests

        [Fact]
        public void HtmlToPdf_BasicConversion()
        {
            var html = @"
<!DOCTYPE html>
<html>
<head>
    <title>Test Document</title>
</head>
<body>
    <h1>Hello World</h1>
    <p>This is a test paragraph with some content.</p>
</body>
</html>";

            var converter = new HtmlToPdfConverter();
            var pdfBytes = converter.Convert(html);

            pdfBytes.Should().NotBeNull();
            pdfBytes.Length.Should().BeGreaterThan(0);

            // Verify PDF header
            var header = Encoding.ASCII.GetString(pdfBytes, 0, 5);
            header.Should().Be("%PDF-");

            SaveFile("40_html_to_pdf_basic.pdf", pdfBytes);
        }

        [Fact]
        public void HtmlToPdf_WithHeadings()
        {
            var html = @"
<!DOCTYPE html>
<html>
<body>
    <h1>Main Title</h1>
    <h2>Subtitle</h2>
    <h3>Section Header</h3>
    <p>Regular paragraph text.</p>
    <h4>Subsection</h4>
    <p>More content here.</p>
</body>
</html>";

            var converter = new HtmlToPdfConverter();
            var pdfBytes = converter.Convert(html);

            pdfBytes.Should().NotBeNull();
            SaveFile("41_html_to_pdf_headings.pdf", pdfBytes);
        }

        [Fact]
        public void HtmlToPdf_WithLists()
        {
            var html = @"
<!DOCTYPE html>
<html>
<body>
    <h2>Unordered List</h2>
    <ul>
        <li>First item</li>
        <li>Second item</li>
        <li>Third item</li>
    </ul>

    <h2>Ordered List</h2>
    <ol>
        <li>Step one</li>
        <li>Step two</li>
        <li>Step three</li>
    </ol>
</body>
</html>";

            var converter = new HtmlToPdfConverter();
            var pdfBytes = converter.Convert(html);

            pdfBytes.Should().NotBeNull();
            SaveFile("42_html_to_pdf_lists.pdf", pdfBytes);
        }

        [Fact]
        public void HtmlToPdf_WithTable()
        {
            var html = @"
<!DOCTYPE html>
<html>
<body>
    <h2>Data Table</h2>
    <table border=""1"">
        <thead>
            <tr>
                <th>Name</th>
                <th>Age</th>
                <th>City</th>
            </tr>
        </thead>
        <tbody>
            <tr>
                <td>John Doe</td>
                <td>30</td>
                <td>New York</td>
            </tr>
            <tr>
                <td>Jane Smith</td>
                <td>25</td>
                <td>Los Angeles</td>
            </tr>
            <tr>
                <td>Bob Johnson</td>
                <td>35</td>
                <td>Chicago</td>
            </tr>
        </tbody>
    </table>
</body>
</html>";

            var converter = new HtmlToPdfConverter();
            var pdfBytes = converter.Convert(html);

            pdfBytes.Should().NotBeNull();
            SaveFile("43_html_to_pdf_table.pdf", pdfBytes);
        }

        [Fact]
        public void HtmlToPdf_WithStyling()
        {
            var html = @"
<!DOCTYPE html>
<html>
<head>
    <style>
        h1 { color: #333366; font-size: 24pt; }
        p { color: #666666; }
        .highlight { color: red; font-weight: bold; }
        .centered { text-align: center; }
    </style>
</head>
<body>
    <h1 class=""centered"">Styled Document</h1>
    <p>This is a normal paragraph.</p>
    <p class=""highlight"">This is highlighted text!</p>
    <p style=""color: blue; font-size: 14pt;"">Inline styled text.</p>
</body>
</html>";

            var converter = new HtmlToPdfConverter();
            var pdfBytes = converter.Convert(html);

            pdfBytes.Should().NotBeNull();
            SaveFile("44_html_to_pdf_styled.pdf", pdfBytes);
        }

        [Fact]
        public void HtmlToPdf_WithOptions()
        {
            var html = @"
<!DOCTYPE html>
<html>
<body>
    <h1>Landscape Document</h1>
    <p>This document uses landscape orientation with custom margins.</p>
</body>
</html>";

            var options = new HtmlToPdfOptions
            {
                PageSize = PageSize.A4(),
                Landscape = true,
                MarginLeft = 50,
                MarginRight = 50,
                MarginTop = 50,
                MarginBottom = 50,
                DefaultFontSize = 14
            };

            var converter = new HtmlToPdfConverter(options);
            var pdfBytes = converter.Convert(html);

            pdfBytes.Should().NotBeNull();
            SaveFile("45_html_to_pdf_landscape.pdf", pdfBytes);
        }

        [Fact]
        public void HtmlToPdf_CompleteDocument()
        {
            var html = @"
<!DOCTYPE html>
<html>
<head>
    <title>Company Report 2024</title>
    <style>
        body { font-family: Arial, sans-serif; }
        h1 { color: #2c3e50; border-bottom: 2px solid #3498db; padding-bottom: 10px; }
        h2 { color: #34495e; }
        .summary { background-color: #f9f9f9; padding: 15px; margin: 10px 0; }
        table { border-collapse: collapse; width: 100%; margin: 20px 0; }
        th, td { border: 1px solid #ddd; padding: 8px; text-align: left; }
        th { background-color: #3498db; color: white; }
        tr:nth-child(even) { background-color: #f2f2f2; }
    </style>
</head>
<body>
    <h1>Annual Report 2024</h1>

    <div class=""summary"">
        <h2>Executive Summary</h2>
        <p>This report provides a comprehensive overview of our company's performance during the fiscal year 2024.</p>
    </div>

    <h2>Key Metrics</h2>
    <table>
        <thead>
            <tr>
                <th>Metric</th>
                <th>Q1</th>
                <th>Q2</th>
                <th>Q3</th>
                <th>Q4</th>
            </tr>
        </thead>
        <tbody>
            <tr>
                <td>Revenue ($M)</td>
                <td>12.5</td>
                <td>14.2</td>
                <td>15.8</td>
                <td>18.3</td>
            </tr>
            <tr>
                <td>Users (K)</td>
                <td>150</td>
                <td>180</td>
                <td>220</td>
                <td>275</td>
            </tr>
            <tr>
                <td>Growth (%)</td>
                <td>12</td>
                <td>15</td>
                <td>18</td>
                <td>22</td>
            </tr>
        </tbody>
    </table>

    <h2>Highlights</h2>
    <ul>
        <li>Launched 3 new products</li>
        <li>Expanded to 5 new markets</li>
        <li>Increased customer satisfaction by 25%</li>
        <li>Reduced operational costs by 15%</li>
    </ul>

    <h2>Conclusion</h2>
    <p>The company has demonstrated strong growth across all key metrics. We are well-positioned for continued success in the coming year.</p>

    <hr/>
    <p><em>Report generated by PdfLib</em></p>
</body>
</html>";

            var converter = new HtmlToPdfConverter();
            var pdfBytes = converter.Convert(html);

            pdfBytes.Should().NotBeNull();
            SaveFile("46_html_to_pdf_report.pdf", pdfBytes);
        }

        #endregion

        #region PDF to DOCX Tests

        [Fact]
        public void PdfToDocx_BasicConversion()
        {
            var pdf = CreateTestPdf("Basic Document", 1);

            var converter = new PdfToDocxConverter();
            var docxBytes = converter.Convert(pdf);

            docxBytes.Should().NotBeNull();
            docxBytes.Length.Should().BeGreaterThan(0);

            // Verify DOCX header (ZIP format)
            docxBytes[0].Should().Be(0x50); // 'P'
            docxBytes[1].Should().Be(0x4B); // 'K'

            SaveFile("47_pdf_to_docx_basic.docx", docxBytes);
        }

        [Fact]
        public void PdfToDocx_MultiPage()
        {
            var pdf = CreateTestPdf("Multi-Page Document", 3);

            var converter = new PdfToDocxConverter();
            var docxBytes = converter.Convert(pdf);

            docxBytes.Should().NotBeNull();
            SaveFile("48_pdf_to_docx_multipage.docx", docxBytes);
        }

        [Fact]
        public void PdfToDocx_WithOptions()
        {
            var pdf = CreateTestPdf("Titled Document", 1);

            var options = new PdfToDocxOptions
            {
                Title = "Converted Document",
                Author = "PdfLib Test",
                FontName = "Times New Roman",
                PreserveLayout = true
            };

            var converter = new PdfToDocxConverter(options);
            var docxBytes = converter.Convert(pdf);

            docxBytes.Should().NotBeNull();
            SaveFile("49_pdf_to_docx_options.docx", docxBytes);
        }

        [Fact]
        public void PdfToDocx_ConvertToFile()
        {
            var pdf = CreateTestPdf("File Conversion Test", 2);
            var pdfPath = Path.Combine(_tempDir, "source.pdf");
            var docxPath = Path.Combine(_targetDir, "50_pdf_to_docx_file.docx");

            File.WriteAllBytes(pdfPath, pdf);

            var converter = new PdfToDocxConverter();
            converter.ConvertFileToFile(pdfPath, docxPath);

            File.Exists(docxPath).Should().BeTrue();
            new FileInfo(docxPath).Length.Should().BeGreaterThan(0);
        }

        #endregion

        #region PDF to XLSX Tests

        [Fact]
        public void PdfToXlsx_BasicConversion()
        {
            var pdf = CreateTestPdf("Basic Spreadsheet", 1);

            var converter = new PdfToXlsxConverter();
            var xlsxBytes = converter.Convert(pdf);

            xlsxBytes.Should().NotBeNull();
            xlsxBytes.Length.Should().BeGreaterThan(0);

            // Verify XLSX header (ZIP format)
            xlsxBytes[0].Should().Be(0x50); // 'P'
            xlsxBytes[1].Should().Be(0x4B); // 'K'

            SaveFile("51_pdf_to_xlsx_basic.xlsx", xlsxBytes);
        }

        [Fact]
        public void PdfToXlsx_TableData()
        {
            // Create a PDF with table-like data
            var doc = PdfDocument.Create()
                .SetTitle("Table Data")
                .SetVersion("1.4");

            doc.AddPage(PageSize.A4());

            // Header row
            doc.CurrentPage.AddText("Name", 72, 750);
            doc.CurrentPage.AddText("Age", 200, 750);
            doc.CurrentPage.AddText("City", 300, 750);

            // Data rows
            doc.CurrentPage.AddText("John", 72, 720);
            doc.CurrentPage.AddText("30", 200, 720);
            doc.CurrentPage.AddText("New York", 300, 720);

            doc.CurrentPage.AddText("Jane", 72, 690);
            doc.CurrentPage.AddText("25", 200, 690);
            doc.CurrentPage.AddText("Los Angeles", 300, 690);

            doc.CurrentPage.AddText("Bob", 72, 660);
            doc.CurrentPage.AddText("35", 200, 660);
            doc.CurrentPage.AddText("Chicago", 300, 660);

            var pdf = doc.Render();

            var converter = new PdfToXlsxConverter();
            var xlsxBytes = converter.Convert(pdf);

            xlsxBytes.Should().NotBeNull();
            SaveFile("52_pdf_to_xlsx_table.xlsx", xlsxBytes);
        }

        [Fact]
        public void PdfToXlsx_WithOptions()
        {
            var pdf = CreateTestPdf("Spreadsheet Options", 1);

            var options = new PdfToXlsxOptions
            {
                Title = "Converted Spreadsheet",
                Author = "PdfLib Test",
                SheetName = "Data",
                RowTolerance = 10,
                ColumnTolerance = 100
            };

            var converter = new PdfToXlsxConverter(options);
            var xlsxBytes = converter.Convert(pdf);

            xlsxBytes.Should().NotBeNull();
            SaveFile("53_pdf_to_xlsx_options.xlsx", xlsxBytes);
        }

        [Fact]
        public void PdfToXlsx_ConvertToFile()
        {
            var pdf = CreateTestPdf("File Conversion Test", 1);
            var pdfPath = Path.Combine(_tempDir, "source_xlsx.pdf");
            var xlsxPath = Path.Combine(_targetDir, "54_pdf_to_xlsx_file.xlsx");

            File.WriteAllBytes(pdfPath, pdf);

            var converter = new PdfToXlsxConverter();
            converter.ConvertFileToFile(pdfPath, xlsxPath);

            File.Exists(xlsxPath).Should().BeTrue();
            new FileInfo(xlsxPath).Length.Should().BeGreaterThan(0);
        }

        #endregion

        #region Round-Trip Tests

        [Fact]
        public void RoundTrip_HtmlToPdfToDocx()
        {
            var html = @"
<!DOCTYPE html>
<html>
<body>
    <h1>Round-Trip Test</h1>
    <p>This content was converted from HTML to PDF, then to DOCX.</p>
    <ul>
        <li>Item one</li>
        <li>Item two</li>
        <li>Item three</li>
    </ul>
</body>
</html>";

            // HTML to PDF
            var htmlToPdf = new HtmlToPdfConverter();
            var pdfBytes = htmlToPdf.Convert(html);
            pdfBytes.Should().NotBeNull();

            // PDF to DOCX
            var pdfToDocx = new PdfToDocxConverter();
            var docxBytes = pdfToDocx.Convert(pdfBytes);
            docxBytes.Should().NotBeNull();

            SaveFile("55_roundtrip_html_pdf_docx.docx", docxBytes);
        }

        [Fact]
        public void RoundTrip_HtmlToPdfToXlsx()
        {
            var html = @"
<!DOCTYPE html>
<html>
<body>
    <h2>Data Table</h2>
    <table>
        <tr><th>Product</th><th>Price</th><th>Quantity</th></tr>
        <tr><td>Widget A</td><td>10.99</td><td>100</td></tr>
        <tr><td>Widget B</td><td>24.99</td><td>50</td></tr>
        <tr><td>Widget C</td><td>5.99</td><td>200</td></tr>
    </table>
</body>
</html>";

            // HTML to PDF
            var htmlToPdf = new HtmlToPdfConverter();
            var pdfBytes = htmlToPdf.Convert(html);
            pdfBytes.Should().NotBeNull();

            // PDF to XLSX
            var pdfToXlsx = new PdfToXlsxConverter();
            var xlsxBytes = pdfToXlsx.Convert(pdfBytes);
            xlsxBytes.Should().NotBeNull();

            SaveFile("56_roundtrip_html_pdf_xlsx.xlsx", xlsxBytes);
        }

        #endregion
    }
}
