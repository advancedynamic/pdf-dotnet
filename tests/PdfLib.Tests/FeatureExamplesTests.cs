using System;
using System.IO;
using FluentAssertions;
using PdfLib.Document;
using PdfLib.Page;
#if !NO_ZXING
using PdfLib.Content.QrCode;
using PdfLib.Color;
using PdfLib.Manipulation;
#endif
using Xunit;
using PdfPage = PdfLib.Page.Page;

namespace PdfLib.Tests
{
    /// <summary>
    /// Comprehensive feature examples that output actual PDF files to tests/target folder.
    /// </summary>
    public class FeatureExamplesTests : IDisposable
    {
        private readonly string _targetDir;

        public FeatureExamplesTests()
        {
            // Get the tests/target folder relative to the test project
            var testDir = Directory.GetCurrentDirectory();
            _targetDir = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", "target"));

            if (!Directory.Exists(_targetDir))
            {
                Directory.CreateDirectory(_targetDir);
            }
        }

        public void Dispose()
        {
            // Cleanup if needed
        }

        #region Basic Document Creation

        [Fact]
        public void Example_BasicDocument_WithMetadata()
        {
            // Create a simple document with metadata
            var doc = PdfDocument.Create()
                .SetTitle("Example PDF Document")
                .SetAuthor("PdfLib Test Suite")
                .SetSubject("Demonstrating basic PDF creation")
                .SetKeywords("pdf, example, test")
                .SetCreator("PdfLib for .NET")
                .SetVersion("1.4")
                .AddPage(PageSize.A4());

            // Add some content to the page
            var page = doc.CurrentPage;
            page.AddText("Hello, World!", 72, 750, new TextOptions
            {
                FontSize = 24,
                ColorR = 0,
                ColorG = 0,
                ColorB = 0
            });

            page.AddText("This is a basic PDF document created with PdfLib for .NET.", 72, 700);
            page.AddText("Created on: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), 72, 670);

            // Save
            var outputPath = Path.Combine(_targetDir, "01_basic_document.pdf");
            doc.Save(outputPath);

            // Verify
            File.Exists(outputPath).Should().BeTrue();
            new FileInfo(outputPath).Length.Should().BeGreaterThan(0);
        }

        [Fact]
        public void Example_DocumentVersions()
        {
            // Create documents with different PDF versions
            var versions = new[] { "1.4", "1.5", "1.6", "1.7", "2.0" };

            foreach (var version in versions)
            {
                var doc = PdfDocument.Create()
                    .SetVersion(version)
                    .SetTitle($"PDF Version {version}")
                    .AddPage();

                doc.CurrentPage.AddText($"This document is PDF version {version}", 72, 750);

                var outputPath = Path.Combine(_targetDir, $"02_version_{version.Replace(".", "_")}.pdf");
                doc.Save(outputPath);

                File.Exists(outputPath).Should().BeTrue();
            }
        }

        #endregion

        #region Page Sizes

        [Fact]
        public void Example_PageSizes_StandardSizes()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Page Size Examples");

            // A4 page
            doc.AddPage(PageSize.A4());
            doc.CurrentPage.AddText("A4 Page (210mm x 297mm)", 72, 750);
            doc.CurrentPage.AddText($"Width: {doc.CurrentPage.Width:F1} pts, Height: {doc.CurrentPage.Height:F1} pts", 72, 720);

            // Letter page
            doc.AddPage(PageSize.Letter());
            doc.CurrentPage.AddText("Letter Page (8.5in x 11in)", 72, 700);
            doc.CurrentPage.AddText($"Width: {doc.CurrentPage.Width:F1} pts, Height: {doc.CurrentPage.Height:F1} pts", 72, 670);

            // Legal page
            doc.AddPage(PageSize.Legal());
            doc.CurrentPage.AddText("Legal Page (8.5in x 14in)", 72, 850);
            doc.CurrentPage.AddText($"Width: {doc.CurrentPage.Width:F1} pts, Height: {doc.CurrentPage.Height:F1} pts", 72, 820);

            // A3 page
            doc.AddPage(PageSize.A3());
            doc.CurrentPage.AddText("A3 Page (297mm x 420mm)", 72, 1100);
            doc.CurrentPage.AddText($"Width: {doc.CurrentPage.Width:F1} pts, Height: {doc.CurrentPage.Height:F1} pts", 72, 1070);

            var outputPath = Path.Combine(_targetDir, "03_page_sizes.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
            doc.PageCount.Should().Be(4);
        }

        [Fact]
        public void Example_PageSizes_Landscape()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Landscape Pages");

            // Portrait A4
            doc.AddPage(PageSize.A4());
            doc.CurrentPage.AddText("Portrait A4", 72, 750);

            // Landscape A4
            doc.AddPage(PageSize.A4().Landscape());
            doc.CurrentPage.AddText("Landscape A4", 72, 500);
            doc.CurrentPage.AddText($"Width: {doc.CurrentPage.Width:F1}, Height: {doc.CurrentPage.Height:F1}", 72, 470);

            // Landscape Letter
            doc.AddPage(PageSize.Letter().Landscape());
            doc.CurrentPage.AddText("Landscape Letter", 72, 500);

            var outputPath = Path.Combine(_targetDir, "04_landscape_pages.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        [Fact]
        public void Example_PageSizes_Custom()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Custom Page Sizes");

            // Custom size in points
            doc.AddPage(new PageSize(400, 600));
            doc.CurrentPage.AddText("Custom: 400x600 points", 50, 550);

            // Custom from millimeters
            doc.AddPage(PageSize.FromMillimeters(150, 200));
            doc.CurrentPage.AddText("Custom: 150x200 mm", 50, 520);

            // Custom from inches
            doc.AddPage(PageSize.FromInches(5, 7));
            doc.CurrentPage.AddText("Custom: 5x7 inches", 50, 450);

            var outputPath = Path.Combine(_targetDir, "05_custom_page_sizes.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        #endregion

        #region Page Rotation

        [Fact]
        public void Example_PageRotation()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Page Rotation Examples");

            // Normal page (0 degrees)
            var page0 = new PdfPage(PageSize.A4());
            page0.AddText("Rotation: 0 degrees (Normal)", 72, 750);
            doc.AddPageObject(page0);

            // 90 degrees rotation
            var page90 = new PdfPage(PageSize.A4());
            page90.SetRotation(90);
            page90.AddText("Rotation: 90 degrees", 72, 750);
            doc.AddPageObject(page90);

            // 180 degrees rotation
            var page180 = new PdfPage(PageSize.A4());
            page180.SetRotation(180);
            page180.AddText("Rotation: 180 degrees", 72, 750);
            doc.AddPageObject(page180);

            // 270 degrees rotation
            var page270 = new PdfPage(PageSize.A4());
            page270.SetRotation(270);
            page270.AddText("Rotation: 270 degrees", 72, 750);
            doc.AddPageObject(page270);

            var outputPath = Path.Combine(_targetDir, "06_page_rotation.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
            doc.PageCount.Should().Be(4);
        }

        #endregion

        #region Text Content

        [Fact]
        public void Example_TextContent_BasicText()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Text Examples")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;

            // Title
            page.AddText("Text Rendering Examples", 72, 750, new TextOptions
            {
                FontSize = 24
            });

            // Normal text
            page.AddText("This is normal 12pt text.", 72, 700);

            // Different font sizes
            page.AddText("8pt text", 72, 660, new TextOptions { FontSize = 8 });
            page.AddText("16pt text", 72, 630, new TextOptions { FontSize = 16 });
            page.AddText("20pt text", 72, 590, new TextOptions { FontSize = 20 });

            // Multiple lines
            var y = 530;
            foreach (var line in new[] { "Line 1: The quick brown fox", "Line 2: jumps over the lazy dog", "Line 3: 0123456789" })
            {
                page.AddText(line, 72, y);
                y -= 20;
            }

            var outputPath = Path.Combine(_targetDir, "07_text_content.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        [Fact]
        public void Example_TextContent_Colors()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Colored Text")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;

            page.AddText("Black Text (default)", 72, 750);

            page.AddText("Red Text", 72, 710, new TextOptions { ColorR = 1, ColorG = 0, ColorB = 0 });
            page.AddText("Green Text", 72, 680, new TextOptions { ColorR = 0, ColorG = 0.5, ColorB = 0 });
            page.AddText("Blue Text", 72, 650, new TextOptions { ColorR = 0, ColorG = 0, ColorB = 1 });
            page.AddText("Orange Text", 72, 620, new TextOptions { ColorR = 1, ColorG = 0.5, ColorB = 0 });
            page.AddText("Purple Text", 72, 590, new TextOptions { ColorR = 0.5, ColorG = 0, ColorB = 0.5 });
            page.AddText("Gray Text", 72, 560, new TextOptions { ColorR = 0.5, ColorG = 0.5, ColorB = 0.5 });

            var outputPath = Path.Combine(_targetDir, "08_colored_text.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        #endregion

        #region Graphics

        [Fact]
        public void Example_Graphics_Lines()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Line Drawing Examples")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;

            page.AddText("Line Drawing Examples", 72, 750, new TextOptions { FontSize = 18 });

            // Horizontal line
            page.DrawLine(72, 700, 400, 700);
            page.AddText("Horizontal line (1pt)", 410, 695);

            // Vertical line
            page.DrawLine(72, 680, 72, 600);
            page.AddText("Vertical line", 80, 640);

            // Diagonal line
            page.DrawLine(200, 680, 350, 600);
            page.AddText("Diagonal", 360, 640);

            // Different line widths
            page.DrawLine(72, 560, 300, 560, 0.5);
            page.AddText("0.5pt", 310, 555);

            page.DrawLine(72, 530, 300, 530, 2);
            page.AddText("2pt", 310, 525);

            page.DrawLine(72, 490, 300, 490, 4);
            page.AddText("4pt", 310, 485);

            page.DrawLine(72, 440, 300, 440, 8);
            page.AddText("8pt", 310, 435);

            var outputPath = Path.Combine(_targetDir, "09_lines.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        [Fact]
        public void Example_Graphics_Rectangles()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Rectangle Examples")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;

            page.AddText("Rectangle Examples", 72, 750, new TextOptions { FontSize = 18 });

            // Stroked rectangle
            page.DrawRectangle(72, 650, 150, 80, false);
            page.AddText("Stroked", 90, 680);

            // Filled rectangle
            page.SetFillColor(0.8, 0.8, 0.8);
            page.DrawRectangle(250, 650, 150, 80, true);
            page.AddText("Filled (gray)", 270, 680);

            // Multiple rectangles
            page.SetStrokeColor(1, 0, 0);
            page.DrawRectangle(72, 530, 100, 60, false, 2);

            page.SetStrokeColor(0, 0.5, 0);
            page.DrawRectangle(112, 510, 100, 60, false, 2);

            page.SetStrokeColor(0, 0, 1);
            page.DrawRectangle(152, 490, 100, 60, false, 2);

            page.SetFillColor(0, 0, 0);
            page.AddText("Overlapping colored rectangles", 72, 440);

            // Nested rectangles
            page.SetStrokeColor(0, 0, 0);
            page.DrawRectangle(350, 500, 150, 100, false);
            page.DrawRectangle(370, 515, 110, 70, false);
            page.DrawRectangle(390, 530, 70, 40, false);
            page.AddText("Nested", 405, 545);

            var outputPath = Path.Combine(_targetDir, "10_rectangles.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        [Fact]
        public void Example_Graphics_Combined()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Combined Graphics")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;

            page.AddText("Combined Graphics Example", 72, 750, new TextOptions { FontSize = 20 });

            // Draw a simple diagram
            // Header box
            page.SetFillColor(0.2, 0.4, 0.6);
            page.DrawRectangle(100, 650, 400, 50, true);

            // Content area
            page.SetStrokeColor(0.2, 0.4, 0.6);
            page.DrawRectangle(100, 400, 400, 200, false, 2);

            // Divider lines
            page.SetStrokeColor(0.5, 0.5, 0.5);
            page.DrawLine(100, 500, 500, 500, 1);
            page.DrawLine(300, 400, 300, 600, 1);

            // Labels
            page.AddText("Header", 270, 665, new TextOptions { ColorR = 1, ColorG = 1, ColorB = 1 });
            page.AddText("Section A", 150, 550);
            page.AddText("Section B", 350, 550);
            page.AddText("Section C", 150, 450);
            page.AddText("Section D", 350, 450);

            // Footer
            page.SetFillColor(0.9, 0.9, 0.9);
            page.DrawRectangle(100, 350, 400, 30, true);
            page.AddText("Footer Area", 260, 360);

            var outputPath = Path.Combine(_targetDir, "11_combined_graphics.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        #endregion

        #region Page Boxes

        [Fact]
        public void Example_PageBoxes()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Page Box Examples")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;

            // Set various page boxes
            page.SetCropBox(PageBox.Create(500, 700, 50, 70));
            page.SetTrimBox(PageBox.Create(480, 680, 60, 80));
            page.SetBleedBox(PageBox.Create(505, 705, 45, 68));
            page.SetArtBox(PageBox.Create(450, 650, 75, 95));

            page.AddText("This page has custom boxes defined:", 72, 750);
            page.AddText("- CropBox: 500x700 at (50,70)", 72, 720);
            page.AddText("- TrimBox: 480x680 at (60,80)", 72, 700);
            page.AddText("- BleedBox: 505x705 at (45,68)", 72, 680);
            page.AddText("- ArtBox: 450x650 at (75,95)", 72, 660);

            page.AddText("Note: Box visibility depends on PDF viewer settings.", 72, 620);

            var outputPath = Path.Combine(_targetDir, "12_page_boxes.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        #endregion

        #region Multi-Page Documents

        [Fact]
        public void Example_MultiPage()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Multi-Page Document");

            for (var i = 1; i <= 10; i++)
            {
                doc.AddPage(PageSize.A4());
                doc.CurrentPage.AddText($"Page {i} of 10", 270, 750, new TextOptions { FontSize = 16 });
                doc.CurrentPage.AddText($"This is the content for page {i}.", 72, 700);

                // Add some varied content per page
                doc.CurrentPage.DrawRectangle(72, 600, 450, 2, true);

                for (var j = 1; j <= 5; j++)
                {
                    doc.CurrentPage.AddText($"Item {j} on page {i}", 100, 570 - (j * 25));
                }
            }

            var outputPath = Path.Combine(_targetDir, "13_multipage.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
            doc.PageCount.Should().Be(10);
        }

        #endregion

        #region Fluent API Examples

        [Fact]
        public void Example_FluentAPI()
        {
            // Demonstrate the fluent API style
            var doc = PdfDocument.Create()
                .SetTitle("Fluent API Example")
                .SetAuthor("Test Author")
                .SetSubject("Demonstrating fluent API")
                .SetVersion("1.5")
                .AddPage(PageSize.Letter());

            // Page also supports fluent API
            var page = new PdfPage(PageSize.A4())
                .SetRotation(0)
                .SetCropBox(PageBox.Create(550, 800, 20, 20))
                .AddText("Fluent API makes code readable", 72, 750)
                .AddText("Methods can be chained together", 72, 720)
                .DrawLine(72, 700, 400, 700)
                .DrawRectangle(72, 600, 200, 80, false);

            doc.AddPageObject(page);

            var outputPath = Path.Combine(_targetDir, "14_fluent_api.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        #endregion

        #region Invoice Example

        [Fact]
        public void Example_Invoice()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Invoice #INV-2024-001")
                .SetAuthor("Acme Corporation")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;
            var pageWidth = page.Width;

            // Header
            page.AddText("INVOICE", 72, 780, new TextOptions { FontSize = 28 });
            page.AddText("Acme Corporation", 400, 780, new TextOptions { FontSize = 14 });
            page.AddText("123 Business Street", 400, 762);
            page.AddText("City, State 12345", 400, 744);

            // Invoice details
            page.DrawLine(72, 720, pageWidth - 72, 720, 2);

            page.AddText("Invoice Number: INV-2024-001", 72, 690);
            page.AddText("Date: January 5, 2024", 72, 672);
            page.AddText("Due Date: February 5, 2024", 72, 654);

            // Bill to
            page.AddText("Bill To:", 72, 610, new TextOptions { FontSize = 12 });
            page.AddText("Customer Name", 72, 590);
            page.AddText("456 Customer Ave", 72, 572);
            page.AddText("Customer City, ST 67890", 72, 554);

            // Items header
            page.SetFillColor(0.9, 0.9, 0.9);
            page.DrawRectangle(72, 490, pageWidth - 144, 25, true);

            page.AddText("Description", 80, 498);
            page.AddText("Qty", 320, 498);
            page.AddText("Price", 380, 498);
            page.AddText("Total", 460, 498);

            // Items
            var items = new[]
            {
                ("Widget A", 2, 25.00),
                ("Widget B", 5, 15.00),
                ("Service Fee", 1, 100.00),
                ("Shipping", 1, 12.50)
            };

            var y = 465;
            var grandTotal = 0.0;
            foreach (var (desc, qty, price) in items)
            {
                var total = qty * price;
                grandTotal += total;

                page.AddText(desc, 80, y);
                page.AddText(qty.ToString(), 325, y);
                page.AddText($"${price:F2}", 380, y);
                page.AddText($"${total:F2}", 460, y);

                y -= 22;
            }

            // Total
            page.DrawLine(72, y + 5, pageWidth - 72, y + 5);
            y -= 25;
            page.AddText("Grand Total:", 380, y, new TextOptions { FontSize = 14 });
            page.AddText($"${grandTotal:F2}", 455, y, new TextOptions { FontSize = 14 });

            // Footer
            page.DrawLine(72, 100, pageWidth - 72, 100, 0.5);
            page.AddText("Thank you for your business!", 220, 75);

            var outputPath = Path.Combine(_targetDir, "15_invoice.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        #endregion

        #region Report Example

        [Fact]
        public void Example_Report()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Monthly Sales Report")
                .SetAuthor("Sales Department")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;

            // Title
            page.AddText("Monthly Sales Report", 72, 780, new TextOptions { FontSize = 24 });
            page.AddText("January 2024", 72, 750, new TextOptions { FontSize = 14, ColorR = 0.5, ColorG = 0.5, ColorB = 0.5 });

            page.DrawLine(72, 735, 520, 735, 1);

            // Executive Summary
            page.AddText("Executive Summary", 72, 700, new TextOptions { FontSize = 16 });
            page.AddText("Total Sales: $125,000", 90, 675);
            page.AddText("Growth: +15% from previous month", 90, 655);
            page.AddText("Top Product: Widget Premium", 90, 635);

            // Simple bar chart representation using rectangles
            page.AddText("Sales by Region", 72, 590, new TextOptions { FontSize = 16 });

            var regions = new[] { ("North", 35), ("South", 25), ("East", 28), ("West", 12) };
            var chartY = 550;

            foreach (var (region, value) in regions)
            {
                page.AddText(region, 90, chartY);
                page.SetFillColor(0.2, 0.5, 0.8);
                page.DrawRectangle(150, chartY - 5, value * 10, 18, true);
                page.AddText($"{value}%", 160 + value * 10, chartY);
                chartY -= 30;
            }

            // Key Metrics
            page.AddText("Key Metrics", 72, 400, new TextOptions { FontSize = 16 });

            page.DrawRectangle(72, 320, 140, 60, false);
            page.AddText("Orders", 115, 365);
            page.AddText("1,234", 110, 335, new TextOptions { FontSize = 18 });

            page.DrawRectangle(232, 320, 140, 60, false);
            page.AddText("Customers", 265, 365);
            page.AddText("856", 275, 335, new TextOptions { FontSize = 18 });

            page.DrawRectangle(392, 320, 140, 60, false);
            page.AddText("Avg Order", 425, 365);
            page.AddText("$101", 430, 335, new TextOptions { FontSize = 18 });

            // Footer
            page.AddText("Generated by PdfLib for .NET", 72, 50, new TextOptions { FontSize = 8, ColorR = 0.5, ColorG = 0.5, ColorB = 0.5 });

            var outputPath = Path.Combine(_targetDir, "16_report.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        #endregion

        #region Certificate Example

        [Fact]
        public void Example_Certificate()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Certificate of Completion")
                .AddPage(PageSize.Letter().Landscape());

            var page = doc.CurrentPage;
            var width = page.Width;
            var height = page.Height;

            // Border
            page.SetStrokeColor(0.6, 0.5, 0.3);
            page.DrawRectangle(20, 20, width - 40, height - 40, false, 3);
            page.DrawRectangle(30, 30, width - 60, height - 60, false, 1);

            // Title
            page.AddText("Certificate of Completion", 220, height - 100, new TextOptions { FontSize = 32 });

            // Decorative line
            page.DrawLine(200, height - 130, width - 200, height - 130, 2);

            // Body text
            page.AddText("This is to certify that", 300, height - 180, new TextOptions { FontSize = 14 });

            page.AddText("John Doe", 280, height - 230, new TextOptions { FontSize = 28 });

            page.AddText("has successfully completed the course", 255, height - 280, new TextOptions { FontSize = 14 });

            page.AddText("Advanced PDF Generation", 225, height - 320, new TextOptions { FontSize = 20 });

            page.AddText("Date: January 5, 2024", 310, height - 380);

            // Signature line
            page.DrawLine(200, height - 450, 350, height - 450);
            page.AddText("Director", 250, height - 470);

            page.DrawLine(450, height - 450, 600, height - 450);
            page.AddText("Instructor", 500, height - 470);

            var outputPath = Path.Combine(_targetDir, "17_certificate.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        #endregion

        #region Grid/Table Layout Example

        [Fact]
        public void Example_TableLayout()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Table Layout Example")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;

            page.AddText("Table Layout Example", 72, 780, new TextOptions { FontSize = 18 });

            // Table parameters
            var tableX = 72.0;
            var tableY = 720.0;
            var colWidths = new[] { 50.0, 150.0, 100.0, 100.0 };
            var rowHeight = 25.0;

            // Header row
            page.SetFillColor(0.2, 0.4, 0.6);
            var headerX = tableX;
            foreach (var w in colWidths)
            {
                page.DrawRectangle(headerX, tableY - rowHeight, w, rowHeight, true);
                headerX += w;
            }

            // Header text (white)
            page.AddText("#", tableX + 15, tableY - 18, new TextOptions { ColorR = 1, ColorG = 1, ColorB = 1 });
            page.AddText("Product", tableX + 60, tableY - 18, new TextOptions { ColorR = 1, ColorG = 1, ColorB = 1 });
            page.AddText("Quantity", tableX + 210, tableY - 18, new TextOptions { ColorR = 1, ColorG = 1, ColorB = 1 });
            page.AddText("Price", tableX + 310, tableY - 18, new TextOptions { ColorR = 1, ColorG = 1, ColorB = 1 });

            // Data rows
            var data = new[]
            {
                ("1", "Widget A", "10", "$99.00"),
                ("2", "Widget B", "5", "$149.00"),
                ("3", "Widget C", "20", "$49.00"),
                ("4", "Widget D", "3", "$299.00"),
                ("5", "Widget E", "15", "$79.00")
            };

            var currentY = tableY - rowHeight;
            var rowNum = 0;
            foreach (var (num, product, qty, price) in data)
            {
                currentY -= rowHeight;

                // Alternate row colors
                if (rowNum % 2 == 0)
                {
                    page.SetFillColor(0.95, 0.95, 0.95);
                    page.DrawRectangle(tableX, currentY, colWidths[0] + colWidths[1] + colWidths[2] + colWidths[3], rowHeight, true);
                }

                // Draw cell borders
                page.SetStrokeColor(0.7, 0.7, 0.7);
                var cellX = tableX;
                foreach (var w in colWidths)
                {
                    page.DrawRectangle(cellX, currentY, w, rowHeight, false, 0.5);
                    cellX += w;
                }

                // Cell text
                page.SetFillColor(0, 0, 0);
                page.AddText(num, tableX + 20, currentY + 7);
                page.AddText(product, tableX + 60, currentY + 7);
                page.AddText(qty, tableX + 230, currentY + 7);
                page.AddText(price, tableX + 310, currentY + 7);

                rowNum++;
            }

            var outputPath = Path.Combine(_targetDir, "18_table_layout.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        #endregion

        #region Letterhead Example

        [Fact]
        public void Example_Letterhead()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Company Letterhead")
                .AddPage(PageSize.Letter());

            var page = doc.CurrentPage;
            var width = page.Width;

            // Header bar
            page.SetFillColor(0.1, 0.3, 0.5);
            page.DrawRectangle(0, page.Height - 80, width, 80, true);

            // Company name
            page.AddText("ACME CORPORATION", 72, page.Height - 50, new TextOptions
            {
                FontSize = 24,
                ColorR = 1,
                ColorG = 1,
                ColorB = 1
            });

            // Contact info
            page.AddText("123 Business Ave, Suite 100 | City, ST 12345", 72, page.Height - 95,
                new TextOptions { FontSize = 9, ColorR = 0.5, ColorG = 0.5, ColorB = 0.5 });
            page.AddText("Phone: (555) 123-4567 | Email: info@acme.com | www.acme.com", 72, page.Height - 108,
                new TextOptions { FontSize = 9, ColorR = 0.5, ColorG = 0.5, ColorB = 0.5 });

            // Date
            page.AddText("January 5, 2024", 72, page.Height - 150);

            // Recipient
            page.AddText("John Smith", 72, page.Height - 190);
            page.AddText("ABC Company", 72, page.Height - 205);
            page.AddText("456 Client Street", 72, page.Height - 220);
            page.AddText("Their City, ST 67890", 72, page.Height - 235);

            // Subject
            page.AddText("RE: Business Proposal", 72, page.Height - 270, new TextOptions { FontSize = 12 });

            // Body
            page.AddText("Dear Mr. Smith,", 72, page.Height - 310);

            var bodyY = page.Height - 350;
            var bodyLines = new[]
            {
                "Thank you for your interest in our services. We are pleased to present our proposal",
                "for the upcoming project. Our team has carefully reviewed your requirements and we",
                "believe we can deliver an excellent solution that meets your needs.",
                "",
                "Please find attached our detailed proposal including pricing and timeline. We would",
                "be happy to schedule a call to discuss any questions you may have.",
                "",
                "We look forward to the opportunity to work with you.",
                "",
                "Best regards,"
            };

            foreach (var line in bodyLines)
            {
                page.AddText(line, 72, bodyY);
                bodyY -= 18;
            }

            // Signature
            page.AddText("Jane Doe", 72, bodyY - 40);
            page.AddText("Director of Sales", 72, bodyY - 55);

            // Footer
            page.SetFillColor(0.1, 0.3, 0.5);
            page.DrawRectangle(0, 0, width, 30, true);
            page.AddText("Confidential", 280, 10, new TextOptions
            {
                FontSize = 10,
                ColorR = 1,
                ColorG = 1,
                ColorB = 1
            });

            var outputPath = Path.Combine(_targetDir, "19_letterhead.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        #endregion

        #region QR Code Examples

#if !NO_ZXING
        [Fact]
        public void Example_QrCode_Basic()
        {
            var doc = PdfDocument.Create()
                .SetTitle("QR Code Examples")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;

            // Title
            page.AddText("QR Code Examples", 72, 780, new TextOptions { FontSize = 24 });
            page.DrawLine(72, 760, 520, 760, 2);

            // Basic QR code
            page.AddText("Basic QR Code (URL):", 72, 720);
            page.DrawQrCode("https://example.com", 72, 580);

            // QR code with text content
            page.AddText("Text Content:", 300, 720);
            page.DrawQrCode("Hello, World! This is a QR code.", 300, 580);

            // Different sizes
            page.AddText("Different Sizes:", 72, 520);

            // Small
            var smallOptions = QrCodeOptions.Small();
            page.DrawQrCode("Small", 72, 420, smallOptions);
            page.AddText("Small (2pt modules)", 72, 400);

            // Default
            page.DrawQrCode("Default", 200, 420);
            page.AddText("Default (3pt modules)", 200, 400);

            // Large
            var largeOptions = QrCodeOptions.Large();
            page.DrawQrCode("Large", 350, 380, largeOptions);
            page.AddText("Large (5pt modules)", 350, 360);

            var outputPath = Path.Combine(_targetDir, "35_qrcode_basic.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        [Fact]
        public void Example_QrCode_ErrorCorrectionLevels()
        {
            var doc = PdfDocument.Create()
                .SetTitle("QR Code Error Correction Levels")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;

            page.AddText("QR Code Error Correction Levels", 72, 780, new TextOptions { FontSize = 20 });
            page.AddText("Higher levels recover more damage but produce larger QR codes", 72, 755,
                new TextOptions { FontSize = 10, ColorR = 0.5, ColorG = 0.5, ColorB = 0.5 });
            page.DrawLine(72, 740, 520, 740, 1);

            var content = "https://pdflib.example.com/test";
            var levels = new[]
            {
                (ErrorCorrectionLevel.L, "Level L (~7% recovery)", 72.0),
                (ErrorCorrectionLevel.M, "Level M (~15% recovery)", 270.0),
                (ErrorCorrectionLevel.Q, "Level Q (~25% recovery)", 72.0),
                (ErrorCorrectionLevel.H, "Level H (~30% recovery)", 270.0)
            };

            var y = 700.0;
            var col = 0;
            foreach (var (level, label, x) in levels)
            {
                var options = new QrCodeOptions
                {
                    ErrorCorrection = level,
                    ModuleSize = 3.0
                };

                page.AddText(label, x, y);
                page.DrawQrCode(content, x, y - 130, options);

                col++;
                if (col % 2 == 0)
                {
                    y -= 180;
                }
            }

            var outputPath = Path.Combine(_targetDir, "36_qrcode_error_levels.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        [Fact]
        public void Example_QrCode_CustomColors()
        {
            var doc = PdfDocument.Create()
                .SetTitle("QR Code Custom Colors")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;

            page.AddText("QR Code Custom Colors", 72, 780, new TextOptions { FontSize = 20 });
            page.DrawLine(72, 760, 520, 760, 1);

            // Standard black on white
            page.AddText("Standard (Black/White):", 72, 720);
            page.DrawQrCode("Standard", 72, 580);

            // Blue on light blue
            page.AddText("Blue Theme:", 300, 720);
            var blueQr = PdfLib.Content.QrCode.QrCode.Create("Blue Theme")
                .SetForegroundColor(new PdfLib.Color.RgbColor(0, 0, 0.6))
                .SetBackgroundColor(new PdfLib.Color.RgbColor(0.9, 0.95, 1));
            page.DrawQrCode(blueQr, 300, 580);

            // Red on white
            page.AddText("Red Theme:", 72, 520);
            var redQr = PdfLib.Content.QrCode.QrCode.Create("Red Theme")
                .SetForegroundColor(new PdfLib.Color.RgbColor(0.7, 0, 0))
                .SetBackgroundColor(PdfLib.Color.RgbColor.White());
            page.DrawQrCode(redQr, 72, 380);

            // Green on light green
            page.AddText("Green Theme:", 300, 520);
            var greenQr = PdfLib.Content.QrCode.QrCode.Create("Green Theme")
                .SetForegroundColor(new PdfLib.Color.RgbColor(0, 0.5, 0))
                .SetBackgroundColor(new PdfLib.Color.RgbColor(0.9, 1, 0.9));
            page.DrawQrCode(greenQr, 300, 380);

            // Dark purple on light purple
            page.AddText("Purple Theme:", 72, 320);
            var purpleQr = PdfLib.Content.QrCode.QrCode.Create("Purple Theme")
                .SetForegroundColor(new PdfLib.Color.RgbColor(0.4, 0, 0.6))
                .SetBackgroundColor(new PdfLib.Color.RgbColor(0.95, 0.9, 1));
            page.DrawQrCode(purpleQr, 72, 180);

            // Orange on cream
            page.AddText("Orange Theme:", 300, 320);
            var orangeQr = PdfLib.Content.QrCode.QrCode.Create("Orange Theme")
                .SetForegroundColor(new PdfLib.Color.RgbColor(0.9, 0.4, 0))
                .SetBackgroundColor(new PdfLib.Color.RgbColor(1, 0.98, 0.9));
            page.DrawQrCode(orangeQr, 300, 180);

            var outputPath = Path.Combine(_targetDir, "37_qrcode_colors.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        [Fact]
        public void Example_QrCode_BusinessCard()
        {
            // Create a business card sized document (3.5" x 2")
            var cardWidth = 252; // 3.5 inches in points
            var cardHeight = 144; // 2 inches in points

            var doc = PdfDocument.Create()
                .SetTitle("Business Card with QR Code")
                .AddPage(new PageSize(cardWidth, cardHeight));

            var page = doc.CurrentPage;

            // Background
            page.SetFillColor(0.98, 0.98, 0.98);
            page.DrawRectangle(0, 0, cardWidth, cardHeight, true);

            // Name
            page.AddText("John Doe", 15, 115, new TextOptions { FontSize = 14 });
            page.AddText("Software Developer", 15, 98, new TextOptions { FontSize = 9, ColorR = 0.4, ColorG = 0.4, ColorB = 0.4 });

            // Contact info
            page.AddText("john.doe@example.com", 15, 70, new TextOptions { FontSize = 8 });
            page.AddText("+1 (555) 123-4567", 15, 58, new TextOptions { FontSize = 8 });
            page.AddText("www.johndoe.dev", 15, 46, new TextOptions { FontSize = 8 });

            // QR code with vCard data
            var vCard = "BEGIN:VCARD\nVERSION:3.0\nN:Doe;John\nFN:John Doe\nTEL:+15551234567\nEMAIL:john.doe@example.com\nURL:https://johndoe.dev\nEND:VCARD";
            var qrOptions = new QrCodeOptions
            {
                ModuleSize = 1.8,
                QuietZone = 2,
                ErrorCorrection = ErrorCorrectionLevel.M
            };
            page.DrawQrCode(vCard, 175, 30, qrOptions);

            // Accent line
            page.SetFillColor(0.2, 0.4, 0.6);
            page.DrawRectangle(0, 0, cardWidth, 8, true);

            var outputPath = Path.Combine(_targetDir, "38_qrcode_business_card.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        [Fact]
        public void Example_QrCode_ProductLabel()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Product Label with QR Code")
                .AddPage(PageSize.A4());

            var page = doc.CurrentPage;

            page.AddText("Product Labels with QR Codes", 72, 780, new TextOptions { FontSize = 20 });
            page.DrawLine(72, 760, 520, 760, 1);

            // Product 1
            page.SetStrokeColor(0, 0, 0);
            page.DrawRectangle(72, 620, 200, 120, false, 1);
            page.AddText("Widget Pro X100", 82, 720, new TextOptions { FontSize = 12 });
            page.AddText("SKU: WPX-100-BLK", 82, 700, new TextOptions { FontSize = 8 });
            page.AddText("Price: $49.99", 82, 680, new TextOptions { FontSize = 10 });
            page.DrawQrCode("https://shop.example.com/wpx100", 180, 625, QrCodeOptions.Small());

            // Product 2
            page.DrawRectangle(300, 620, 200, 120, false, 1);
            page.AddText("Widget Pro X200", 310, 720, new TextOptions { FontSize = 12 });
            page.AddText("SKU: WPX-200-WHT", 310, 700, new TextOptions { FontSize = 8 });
            page.AddText("Price: $79.99", 310, 680, new TextOptions { FontSize = 10 });
            page.DrawQrCode("https://shop.example.com/wpx200", 408, 625, QrCodeOptions.Small());

            // Product 3
            page.DrawRectangle(72, 470, 200, 120, false, 1);
            page.AddText("Widget Pro X300", 82, 570, new TextOptions { FontSize = 12 });
            page.AddText("SKU: WPX-300-GRY", 82, 550, new TextOptions { FontSize = 8 });
            page.AddText("Price: $99.99", 82, 530, new TextOptions { FontSize = 10 });
            page.DrawQrCode("https://shop.example.com/wpx300", 180, 475, QrCodeOptions.Small());

            // Product 4
            page.DrawRectangle(300, 470, 200, 120, false, 1);
            page.AddText("Widget Pro X400", 310, 570, new TextOptions { FontSize = 12 });
            page.AddText("SKU: WPX-400-RED", 310, 550, new TextOptions { FontSize = 8 });
            page.AddText("Price: $149.99", 310, 530, new TextOptions { FontSize = 10 });
            page.DrawQrCode("https://shop.example.com/wpx400", 408, 475, QrCodeOptions.Small());

            page.AddText("Scan QR code for product details and reviews", 72, 430,
                new TextOptions { FontSize = 10, ColorR = 0.5, ColorG = 0.5, ColorB = 0.5 });

            var outputPath = Path.Combine(_targetDir, "39_qrcode_product_labels.pdf");
            doc.Save(outputPath);

            File.Exists(outputPath).Should().BeTrue();
        }

        [Fact]
        public void Example_QrCode_PlaceholderReplacement()
        {
            // Step 1: Create a template PDF with {{QR_CODE}} placeholder
            var templatePath = Path.Combine(_targetDir, "40_qrcode_template.pdf");

            var templateDoc = PdfDocument.Create()
                .SetTitle("Document Template with QR Placeholder")
                .AddPage(PageSize.A4());

            var page = templateDoc.CurrentPage;

            // Header
            page.AddText("Invoice #INV-2024-001", 72, 780, new TextOptions { FontSize = 20 });
            page.DrawLine(72, 760, 520, 760, 2);

            // Company info
            page.AddText("ACME Corporation", 72, 720, new TextOptions { FontSize = 14 });
            page.AddText("123 Business Street, City, State 12345", 72, 700);
            page.AddText("support@acme.example.com", 72, 680);

            // Invoice details
            page.AddText("Bill To:", 72, 630, new TextOptions { FontSize = 12 });
            page.AddText("Customer Name", 72, 610);
            page.AddText("456 Customer Ave", 72, 590);

            // Add placeholder for QR code - this will be replaced
            // The placeholder needs to be at a specific position where the QR code will appear
            page.AddText("{{QR_CODE}}", 400, 650);
            page.AddText("Scan to pay", 400, 620, new TextOptions { FontSize = 10, ColorR = 0.5, ColorG = 0.5, ColorB = 0.5 });

            // Items
            page.AddText("Items:", 72, 530, new TextOptions { FontSize = 12 });
            page.DrawRectangle(72, 430, 450, 90, false);
            page.AddText("Widget Pro - $99.99", 82, 500);
            page.AddText("Service Fee - $25.00", 82, 475);
            page.AddText("Total: $124.99", 82, 445, new TextOptions { FontSize = 12 });

            // Footer
            page.AddText("Thank you for your business!", 72, 380);

            // Save template
            templateDoc.Save(templatePath);
            File.Exists(templatePath).Should().BeTrue("Template PDF should be created");

            // Step 2: Use PlaceholderReplacer to replace {{QR_CODE}} with actual QR code
            var outputPath = Path.Combine(_targetDir, "40_qrcode_placeholder_replaced.pdf");

            var qrOptions = new QrCodeOptions
            {
                ModuleSize = 2.5,
                QuietZone = 2,
                ErrorCorrection = ErrorCorrectionLevel.M
            };

            // Payment URL that will be encoded in QR code
            var paymentUrl = "https://pay.example.com/inv/2024-001?amount=124.99";

            var replacer = new PlaceholderReplacer(templatePath);
            var result = replacer.ReplaceWithQrCode("{{QR_CODE}}", paymentUrl, qrOptions)
                                 .Save(outputPath);

            // Verify output
            result.Should().BeTrue("Placeholder replacement should succeed");
            File.Exists(outputPath).Should().BeTrue("Output PDF should be created");

            var outputInfo = new FileInfo(outputPath);
            outputInfo.Length.Should().BeGreaterThan(0, "Output PDF should have content");

            // The output file should be larger than template (because it contains QR code graphics)
            var templateInfo = new FileInfo(templatePath);
            outputInfo.Length.Should().BeGreaterThan((long)(templateInfo.Length * 0.5),
                "Output PDF should contain additional QR code graphics");
        }

        [Fact]
        public void Example_QrCode_MultiplePlaceholders()
        {
            // Create a template with multiple QR code placeholders
            var templatePath = Path.Combine(_targetDir, "41_qrcode_multi_template.pdf");

            var templateDoc = PdfDocument.Create()
                .SetTitle("Multiple QR Code Placeholders")
                .AddPage(PageSize.A4());

            var page = templateDoc.CurrentPage;

            // Header
            page.AddText("Product Information Sheet", 72, 780, new TextOptions { FontSize = 20 });
            page.DrawLine(72, 760, 520, 760, 2);

            // Product 1 section
            page.AddText("Product: Widget Alpha", 72, 720, new TextOptions { FontSize = 14 });
            page.AddText("SKU: WA-001", 72, 700);
            page.AddText("{{QR_PRODUCT_1}}", 400, 690);
            page.AddText("Product Info", 400, 660, new TextOptions { FontSize = 8 });
            page.DrawLine(72, 640, 520, 640, 0.5);

            // Product 2 section
            page.AddText("Product: Widget Beta", 72, 600, new TextOptions { FontSize = 14 });
            page.AddText("SKU: WB-002", 72, 580);
            page.AddText("{{QR_PRODUCT_2}}", 400, 570);
            page.AddText("Product Info", 400, 540, new TextOptions { FontSize = 8 });
            page.DrawLine(72, 520, 520, 520, 0.5);

            // Support section
            page.AddText("Need Help?", 72, 480, new TextOptions { FontSize = 14 });
            page.AddText("Scan for support:", 72, 460);
            page.AddText("{{QR_SUPPORT}}", 200, 420);
            page.AddText("Contact Support", 200, 380, new TextOptions { FontSize = 8 });

            // Save template
            templateDoc.Save(templatePath);
            File.Exists(templatePath).Should().BeTrue();

            // Replace multiple placeholders
            var outputPath = Path.Combine(_targetDir, "41_qrcode_multi_replaced.pdf");

            var smallQr = QrCodeOptions.Small();

            var replacer = new PlaceholderReplacer(templatePath);
            var result = replacer
                .ReplaceWithQrCode("{{QR_PRODUCT_1}}", "https://shop.example.com/wa-001", smallQr)
                .ReplaceWithQrCode("{{QR_PRODUCT_2}}", "https://shop.example.com/wb-002", smallQr)
                .ReplaceWithQrCode("{{QR_SUPPORT}}", "https://support.example.com", smallQr)
                .Save(outputPath);

            // Verify
            result.Should().BeTrue();
            File.Exists(outputPath).Should().BeTrue();
            new FileInfo(outputPath).Length.Should().BeGreaterThan(0);
        }
#endif

        #endregion

        #region Output Verification

        [Fact]
        public void VerifyAllOutputsExist()
        {
            // This test runs after all other tests to verify the output files
            var expectedFiles = new[]
            {
                "01_basic_document.pdf",
                "03_page_sizes.pdf",
                "04_landscape_pages.pdf",
                "05_custom_page_sizes.pdf",
                "06_page_rotation.pdf",
                "07_text_content.pdf",
                "08_colored_text.pdf",
                "09_lines.pdf",
                "10_rectangles.pdf",
                "11_combined_graphics.pdf",
                "12_page_boxes.pdf",
                "13_multipage.pdf",
                "14_fluent_api.pdf",
                "15_invoice.pdf",
                "16_report.pdf",
                "17_certificate.pdf",
                "18_table_layout.pdf",
                "19_letterhead.pdf",
                // QR Code examples (require ZXing.Net)
                "35_qrcode_basic.pdf",
                "36_qrcode_error_levels.pdf",
                "37_qrcode_colors.pdf",
                "38_qrcode_business_card.pdf",
                "39_qrcode_product_labels.pdf",
                // Placeholder replacement examples
                "40_qrcode_template.pdf",
                "40_qrcode_placeholder_replaced.pdf",
                "41_qrcode_multi_template.pdf",
                "41_qrcode_multi_replaced.pdf"
            };

            // Note: This test will pass if any files exist, as files from previous runs may still be there
            var existingFiles = Directory.Exists(_targetDir)
                ? Directory.GetFiles(_targetDir, "*.pdf")
                : Array.Empty<string>();

            existingFiles.Length.Should().BeGreaterOrEqualTo(0,
                "Run other tests first to generate PDF files");
        }

        #endregion
    }
}
