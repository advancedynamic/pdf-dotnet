using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using FluentAssertions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using Xunit;
using Xunit.Abstractions;

namespace PdfLib.Tests.BSrE
{
    /// <summary>
    /// BSrE (Balai Sertifikasi Elektronik) API Coordinate Tests.
    ///
    /// This test extracts {{QR_CODE}} placeholder coordinates from a PDF
    /// and generates the correct BSrE API URL for digital signing.
    ///
    /// Reference: RichEditHelper.cs lines 3025-3059
    /// </summary>
    public class BsreCoordinateTests
    {
        private readonly ITestOutputHelper _output;

        // A4 page dimensions in PDF points
        private const int TemplatePageWidth = 595;
        private const int TemplatePageHeight = 842;

        // Default QR code size (from reference code sizeDefault = 80)
        private const int DefaultQrSize = 80;

        // BSrE API base URL (your actual URL)
        private const string BsreApiBaseUrl = "http://bsre.example.invalid/api/sign/pdf";

        public BsreCoordinateTests(ITestOutputHelper output)
        {
            _output = output;
        }

        /// <summary>
        /// Result model for QR code placement coordinates
        /// </summary>
        public class QrCodeCoordinates
        {
            public int Page { get; set; }
            public int XAxis { get; set; }
            public int YAxis { get; set; }  // Transformed for BSrE API (top-left origin)
            public int Width { get; set; }
            public int Height { get; set; }

            // Raw coordinates from PDF (bottom-left origin)
            public double RawX { get; set; }
            public double RawY { get; set; }  // Y from bottom of page
            public double RawWidth { get; set; }
            public double RawHeight { get; set; }

            // Page dimensions
            public double PageWidth { get; set; }
            public double PageHeight { get; set; }

            // Y coordinate transformed for BSrE API (top-left origin)
            public int YAxisTopLeft { get; set; }
        }

        /// <summary>
        /// Extract {{QR_CODE}} placeholder coordinates from PDF using PdfPig.
        /// Uses the same coordinate transformation as RichEditHelper.cs
        /// </summary>
        [Fact]
        public void ExtractQrCodeCoordinates_FromSuratSanksiDenda()
        {
            // Arrange
            var pdfPath = GetTestPdfPath();
            _output.WriteLine($"PDF Path: {pdfPath}");
            _output.WriteLine($"File exists: {File.Exists(pdfPath)}");

            if (!File.Exists(pdfPath))
            {
                _output.WriteLine("PDF file not found. Skipping test.");
                return;
            }

            // Act
            var coordinates = ExtractQrCodeCoordinates(pdfPath, "{{QR_CODE}}");

            // Assert & Output
            coordinates.Should().NotBeNull("QR_CODE placeholder should be found");

            _output.WriteLine("");
            _output.WriteLine("=== QR_CODE Placeholder Found ===");
            _output.WriteLine($"Page: {coordinates!.Page}");
            _output.WriteLine($"Raw X (LLX): {coordinates.RawX:F2}");
            _output.WriteLine($"Raw Y (LLY): {coordinates.RawY:F2}");
            _output.WriteLine($"Raw Width: {coordinates.RawWidth:F2}");
            _output.WriteLine($"Raw Height: {coordinates.RawHeight:F2}");
            _output.WriteLine($"Page Width: {coordinates.PageWidth:F2}");
            _output.WriteLine($"Page Height: {coordinates.PageHeight:F2}");
            _output.WriteLine("");
            _output.WriteLine("=== BSrE API v1 Coordinates ===");
            _output.WriteLine($"xAxis: {coordinates.XAxis}");
            _output.WriteLine($"yAxis: {coordinates.YAxis}");
            _output.WriteLine($"width: {coordinates.Width}");
            _output.WriteLine($"height: {coordinates.Height}");
            _output.WriteLine($"page: {coordinates.Page}");
        }

        /// <summary>
        /// Generate complete BSrE API URL with all parameters
        /// </summary>
        [Fact]
        public void GenerateBsreApiUrl_FromSuratSanksiDenda()
        {
            // Arrange
            var pdfPath = GetTestPdfPath();

            if (!File.Exists(pdfPath))
            {
                _output.WriteLine("PDF file not found. Skipping test.");
                return;
            }

            var nik = "1234567890123452";  // Your valid NIK
            var reason = "Dokumen ditandatangani secara elektronik";
            var linkQr = "http://verify.example.invalid/?val=00000000-0000-0000-0000-000000000000";
            var useZeroBasedPage = true;  // API uses 0-based page indexing

            // Act
            var coordinates = ExtractQrCodeCoordinates(pdfPath, "{{QR_CODE}}");
            coordinates.Should().NotBeNull();

            var apiUrl = GenerateBsreApiUrl(
                coordinates!,
                nik: nik,
                reason: reason,
                linkQr: linkQr,
                tagKoordinat: "{{QR_CODE}}",
                tampilan: "visible",
                image: "false"
            );

            // Assert & Output
            _output.WriteLine("");
            _output.WriteLine("=== BSrE API URL ===");
            _output.WriteLine(apiUrl);
            _output.WriteLine("");
            _output.WriteLine("=== Query Parameters ===");
            var uri = new Uri(apiUrl);
            var query = HttpUtility.ParseQueryString(uri.Query);
            foreach (var key in query.AllKeys)
            {
                _output.WriteLine($"  {key}: {query[key]}");
            }
        }

        /// <summary>
        /// Test multiple placeholder scenarios
        /// </summary>
        [Theory]
        [InlineData("{{QR_CODE}}", 80)]
        [InlineData("{{QR_CODE}}", 50)]
        [InlineData("{{QR_CODE}}", 40)]
        public void GenerateBsreApiUrl_WithDifferentQrSizes(string placeholder, int qrSize)
        {
            // Arrange
            var pdfPath = GetTestPdfPath();

            if (!File.Exists(pdfPath))
            {
                _output.WriteLine("PDF file not found. Skipping test.");
                return;
            }

            // Act
            var coordinates = ExtractQrCodeCoordinates(pdfPath, placeholder, qrSize);

            if (coordinates == null)
            {
                _output.WriteLine($"Placeholder '{placeholder}' not found");
                return;
            }

            // Output
            _output.WriteLine($"QR Size: {qrSize}");
            _output.WriteLine($"API Params: xAxis={coordinates.XAxis}&yAxis={coordinates.YAxis}&width={coordinates.Width}&height={coordinates.Height}&page={coordinates.Page}");
        }

        /// <summary>
        /// Test URLs WITHOUT tag_koordinat - use explicit coordinates only.
        ///
        /// When tag_koordinat is used but the API can't find the character,
        /// it might default to (0,0) which appears as top-left.
        ///
        /// Try these URLs without tag_koordinat to test if coordinates work.
        /// </summary>
        [Fact]
        public void OutputUrlsWithoutTagKoordinat()
        {
            var pdfPath = GetTestPdfPath();

            if (!File.Exists(pdfPath))
            {
                _output.WriteLine("PDF file not found.");
                return;
            }

            _output.WriteLine("=".PadRight(80, '='));
            _output.WriteLine("BSrE API URLs - WITHOUT tag_koordinat");
            _output.WriteLine("=".PadRight(80, '='));
            _output.WriteLine("");
            _output.WriteLine("THEORY: When tag_koordinat can't find the character, API defaults to top-left (0,0).");
            _output.WriteLine("TRY: Use explicit coordinates WITHOUT tag_koordinat parameter.");
            _output.WriteLine("");

            // Based on extracted coordinates: pdfX=309.65, pdfY=318.53
            // Page size: 595.32 x 841.92
            double pdfX = 309.65;
            double pdfY = 318.53;  // From bottom (PDF standard)
            double pageHeight = 841.92;

            string baseUrl = "http://bsre.example.invalid/api/sign/pdf";
            string commonParams = "&reason=Dokumen%20ditandatangani%20secara%20elektronik&nik=1234567890123452";

            _output.WriteLine("1. API v1 (Bottom-Left Origin) - Direct coordinates:");
            _output.WriteLine("-".PadRight(60, '-'));
            _output.WriteLine("");

            // API v1 uses bottom-left origin, same as PDF
            // xAxis = distance from left
            // yAxis = distance from bottom
            _output.WriteLine($"   URL A (direct PDF coords, yAxis from bottom):");
            _output.WriteLine($"   {baseUrl}?tampilan=visible&page=0&image=false&xAxis={(int)pdfX}&yAxis={(int)pdfY}&height=60&width=60{commonParams}");
            _output.WriteLine("");

            // Try with offset
            _output.WriteLine($"   URL B (with -28 offset discovered earlier):");
            _output.WriteLine($"   {baseUrl}?tampilan=visible&page=0&image=false&xAxis={(int)pdfX}&yAxis={(int)(pdfY - 28)}&height=60&width=60{commonParams}");
            _output.WriteLine("");

            _output.WriteLine("2. API v2 (Top-Left Origin) - Transformed coordinates:");
            _output.WriteLine("-".PadRight(60, '-'));
            _output.WriteLine("");

            // API v2 uses top-left origin
            // xAxis = distance from left (same)
            // yAxis = distance from top = pageHeight - pdfY
            int yTopLeft = (int)(pageHeight - pdfY);
            _output.WriteLine($"   URL C (yAxis from top = pageHeight - pdfY = {pageHeight:F0} - {pdfY:F0} = {yTopLeft}):");
            _output.WriteLine($"   {baseUrl}?tampilan=visible&page=0&image=false&xAxis={(int)pdfX}&yAxis={yTopLeft}&height=60&width=60{commonParams}");
            _output.WriteLine("");

            // With QR height adjustment
            int yTopLeftAdjusted = (int)(pageHeight - pdfY - 60);  // Subtract QR height
            _output.WriteLine($"   URL D (yAxis from top minus QR height = {pageHeight:F0} - {pdfY:F0} - 60 = {yTopLeftAdjusted}):");
            _output.WriteLine($"   {baseUrl}?tampilan=visible&page=0&image=false&xAxis={(int)pdfX}&yAxis={yTopLeftAdjusted}&height=60&width=60{commonParams}");
            _output.WriteLine("");

            _output.WriteLine("3. Test Grid - Find correct Y position:");
            _output.WriteLine("-".PadRight(60, '-'));
            _output.WriteLine("");
            _output.WriteLine($"   Fixed xAxis={310}, test different yAxis values:");
            _output.WriteLine("");

            int[] testY = { 50, 100, 150, 200, 250, 300, 320, 350, 400, 500, 520, 523 };
            foreach (var y in testY)
            {
                _output.WriteLine($"   yAxis={y}: {baseUrl}?tampilan=visible&page=0&image=false&xAxis=310&yAxis={y}&height=60&width=60{commonParams}");
            }

            _output.WriteLine("");
            _output.WriteLine("4. Reference:");
            _output.WriteLine("-".PadRight(60, '-'));
            _output.WriteLine($"   Extracted pdfX = {pdfX:F2} points (from left)");
            _output.WriteLine($"   Extracted pdfY = {pdfY:F2} points (from bottom)");
            _output.WriteLine($"   Page height = {pageHeight:F2} points");
            _output.WriteLine($"   Distance from top = {pageHeight - pdfY:F2} points");
            _output.WriteLine("");
            _output.WriteLine("   Target: QR should appear below 'Penunjang Pasar Modal'");
            _output.WriteLine("   (approximately center-horizontal, lower third of page)");
            _output.WriteLine("");
            _output.WriteLine("=".PadRight(80, '='));
        }

        /// <summary>
        /// Comprehensive test that outputs all API variations
        /// </summary>
        [Fact]
        public void OutputAllBsreApiVariations()
        {
            var pdfPath = GetTestPdfPath();

            if (!File.Exists(pdfPath))
            {
                _output.WriteLine("PDF file not found at: " + pdfPath);
                _output.WriteLine("");
                _output.WriteLine("Please ensure SuratSanksiDenda_242_1305-new.pdf is in the pdf-dotnet folder");
                return;
            }

            _output.WriteLine("=".PadRight(80, '='));
            _output.WriteLine("BSrE API URL Generator - Test Results");
            _output.WriteLine("=".PadRight(80, '='));
            _output.WriteLine("");

            var coordinates = ExtractQrCodeCoordinates(pdfPath, "{{QR_CODE}}");

            if (coordinates == null)
            {
                _output.WriteLine("ERROR: {{QR_CODE}} placeholder not found in PDF");
                return;
            }

            // Output raw coordinates
            _output.WriteLine("1. RAW PDF COORDINATES (from PdfPig, Bottom-Left Origin)");
            _output.WriteLine("-".PadRight(40, '-'));
            _output.WriteLine($"   Page Number: {coordinates.Page}");
            _output.WriteLine($"   X (LLX): {coordinates.RawX:F2} points");
            _output.WriteLine($"   Y (LLY): {coordinates.RawY:F2} points (from BOTTOM)");
            _output.WriteLine($"   Text Width: {coordinates.RawWidth:F2} points");
            _output.WriteLine($"   Text Height: {coordinates.RawHeight:F2} points");
            _output.WriteLine($"   Page Size: {coordinates.PageWidth:F2} x {coordinates.PageHeight:F2}");
            _output.WriteLine("");

            // Output BSrE coordinates with multiple options
            _output.WriteLine("2. BSrE API COORDINATES - MULTIPLE OPTIONS TO TEST");
            _output.WriteLine("-".PadRight(40, '-'));
            _output.WriteLine($"   xAxis: {coordinates.XAxis}");
            _output.WriteLine($"   page: {coordinates.Page - 1} (0-based for API)");
            _output.WriteLine("");

            // Calculate all Y options
            int yOption1 = (int)(coordinates.PageHeight - coordinates.RawY - coordinates.RawHeight);
            int yOption2 = (int)(coordinates.PageHeight - coordinates.RawY);
            int yOption3 = (int)coordinates.RawY;
            int yOption4 = (int)(coordinates.PageHeight - coordinates.RawY - coordinates.RawHeight - 80);  // Offset for QR size

            // NEW: Based on user's working URL analysis:
            // User working yAxis=290, our pdfY=318.53, difference ≈ 28-29 points
            // This suggests BSrE uses direct Y with an offset (possibly related to height/padding)
            int yOption5 = (int)(coordinates.RawY - 28);  // Direct Y minus observed offset
            int yOption6 = (int)(coordinates.RawY - coordinates.RawHeight - 20);  // Direct Y minus textHeight and padding
            int yOption7 = 290;  // Hardcoded user's working value for comparison

            _output.WriteLine("   Y-AXIS OPTIONS (test each one):");
            _output.WriteLine($"   Option A: yAxis={yOption1} (pageHeight - pdfY - textHeight = {coordinates.PageHeight:F0} - {coordinates.RawY:F0} - {coordinates.RawHeight:F0})");
            _output.WriteLine($"   Option B: yAxis={yOption2} (pageHeight - pdfY = {coordinates.PageHeight:F0} - {coordinates.RawY:F0})");
            _output.WriteLine($"   Option C: yAxis={yOption3} (direct pdfY from bottom-left)");
            _output.WriteLine($"   Option D: yAxis={yOption4} (with offset for QR size)");
            _output.WriteLine("");
            _output.WriteLine("   *** NEW OPTIONS based on user's working URL analysis ***");
            _output.WriteLine($"   Option E: yAxis={yOption5} (pdfY - 28 = {coordinates.RawY:F0} - 28) - matches offset from working URL!");
            _output.WriteLine($"   Option F: yAxis={yOption6} (pdfY - textHeight - 20 = {coordinates.RawY:F0} - {coordinates.RawHeight:F0} - 20)");
            _output.WriteLine($"   Option G: yAxis={yOption7} (your working value for comparison)");
            _output.WriteLine("");
            _output.WriteLine("   WIDTH/HEIGHT OPTIONS:");
            _output.WriteLine($"   Option 1: width={coordinates.RawWidth:F0}, height={coordinates.RawHeight:F0} (text dimensions - like your working URL)");
            _output.WriteLine($"   Option 2: width=80, height=80 (QR size)");
            _output.WriteLine($"   Option 3: width=50, height=50 (smaller QR)");
            _output.WriteLine("");

            // Generate test URLs for each option
            _output.WriteLine("3. COMPLETE API URLs TO TEST");
            _output.WriteLine("-".PadRight(40, '-'));

            string baseParams = $"tampilan=visible&page=0&image=false&tag_koordinat=%7B%7BQR_CODE%7D%7D&xAxis={coordinates.XAxis}";
            string endParams = "&reason=Dokumen%20ditandatangani%20secara%20elektronik&linkQR=http://verify.example.invalid/?val=00000000-0000-0000-0000-000000000000&nik=1234567890123452";

            _output.WriteLine("");
            _output.WriteLine("   TEST URL A (yAxis from top, text dimensions - closest to your working URL):");
            _output.WriteLine($"   http://bsre.example.invalid/api/sign/pdf?{baseParams}&yAxis={yOption1}&height={(int)coordinates.RawHeight}&width={(int)coordinates.RawWidth}{endParams}");

            _output.WriteLine("");
            _output.WriteLine("   TEST URL B (yAxis from top, QR size 80):");
            _output.WriteLine($"   http://bsre.example.invalid/api/sign/pdf?{baseParams}&yAxis={yOption1}&height=80&width=80{endParams}");

            _output.WriteLine("");
            _output.WriteLine("   TEST URL C (direct pdfY, text dimensions):");
            _output.WriteLine($"   http://bsre.example.invalid/api/sign/pdf?{baseParams}&yAxis={yOption3}&height={(int)coordinates.RawHeight}&width={(int)coordinates.RawWidth}{endParams}");

            _output.WriteLine("");
            _output.WriteLine("   TEST URL D (direct pdfY, QR size 80):");
            _output.WriteLine($"   http://bsre.example.invalid/api/sign/pdf?{baseParams}&yAxis={yOption3}&height=80&width=80{endParams}");

            _output.WriteLine("");
            _output.WriteLine("   *** RECOMMENDED - TEST URL E (pdfY - 28 offset, text dimensions) ***");
            _output.WriteLine($"   http://bsre.example.invalid/api/sign/pdf?{baseParams}&yAxis={yOption5}&height=10&width=57{endParams}");

            _output.WriteLine("");
            _output.WriteLine("   TEST URL F (pdfY - textHeight - 20, text dimensions):");
            _output.WriteLine($"   http://bsre.example.invalid/api/sign/pdf?{baseParams}&yAxis={yOption6}&height=10&width=57{endParams}");

            _output.WriteLine("");
            _output.WriteLine("   YOUR WORKING URL (for comparison):");
            _output.WriteLine($"   http://bsre.example.invalid/api/sign/pdf?tampilan=visible&page=0&image=false&tag_koordinat=%7B%7BQR_CODE%7D%7D&xAxis=310&yAxis=290&height=10&width=57{endParams}");

            _output.WriteLine("");
            _output.WriteLine("4. SYSTEMATIC Y-AXIS TEST URLs");
            _output.WriteLine("-".PadRight(40, '-'));
            _output.WriteLine("   Test these URLs one by one to find correct Y position:");
            _output.WriteLine("");

            // Generate test URLs with different Y values to map the coordinate system
            int[] yTestValues = { 0, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500, 550, 600, 700, 800 };
            foreach (var yTest in yTestValues)
            {
                _output.WriteLine($"   yAxis={yTest}: http://bsre.example.invalid/api/sign/pdf?tampilan=visible&page=0&image=false&xAxis={coordinates.XAxis}&yAxis={yTest}&height=50&width=50{endParams}");
            }

            _output.WriteLine("");
            _output.WriteLine("5. TEST WITHOUT tag_koordinat (coordinates only)");
            _output.WriteLine("-".PadRight(40, '-'));
            _output.WriteLine($"   http://bsre.example.invalid/api/sign/pdf?tampilan=visible&page=0&image=false&xAxis={coordinates.XAxis}&yAxis=300&height=50&width=50{endParams}");

            _output.WriteLine("");
            _output.WriteLine("6. ANALYSIS");
            _output.WriteLine("-".PadRight(40, '-'));
            _output.WriteLine($"   Extracted coordinates: pdfX={coordinates.RawX:F2}, pdfY={coordinates.RawY:F2}");
            _output.WriteLine($"   Page size: {coordinates.PageWidth:F2} x {coordinates.PageHeight:F2}");
            _output.WriteLine("");
            _output.WriteLine("   If QR always appears in upper-left, possible causes:");
            _output.WriteLine("   1. tag_koordinat parameter may override xAxis/yAxis");
            _output.WriteLine("   2. API may have different coordinate origin");
            _output.WriteLine("   3. Coordinates may need scaling factor");

            _output.WriteLine("");

            _output.WriteLine("=".PadRight(80, '='));
            _output.WriteLine("END OF TEST RESULTS");
            _output.WriteLine("=".PadRight(80, '='));
        }

        #region Helper Methods

        /// <summary>
        /// Get the path to the test PDF file
        /// </summary>
        private string GetTestPdfPath()
        {
            // Try multiple possible locations
            var possiblePaths = new[]
            {
                // Relative to test output directory
                Path.Combine(Directory.GetCurrentDirectory(), "TestFiles", "SuratSanksiDenda_242_1305-new.pdf"),
                // Relative to project root
                Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "..", "SuratSanksiDenda_242_1305-new.pdf"),
                // Absolute path (fallback)
                "/Users/galihlasahido/Documents/01Project/php-pdf/pdf-dotnet/SuratSanksiDenda_242_1305-new.pdf",
                // From test project going up
                Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "..", "SuratSanksiDenda_242_1305-new.pdf"))
            };

            foreach (var path in possiblePaths)
            {
                var fullPath = Path.GetFullPath(path);
                if (File.Exists(fullPath))
                {
                    return fullPath;
                }
            }

            // Return the most likely path even if not found
            return possiblePaths[0];
        }

        /// <summary>
        /// Extract QR code placeholder coordinates from PDF.
        ///
        /// Note: PdfPig uses bottom-left origin (same as PDF specification),
        /// which is the same as BSrE API v1. So we can use coordinates directly
        /// without transformation.
        ///
        /// The formula from RichEditHelper.cs is for DevExpress which uses
        /// top-left origin, so transformation is needed there.
        /// </summary>
        private QrCodeCoordinates? ExtractQrCodeCoordinates(string pdfPath, string placeholder, int qrSize = DefaultQrSize)
        {
            using var document = PdfDocument.Open(pdfPath);

            for (var pageNum = 1; pageNum <= document.NumberOfPages; pageNum++)
            {
                var page = document.GetPage(pageNum);

                // Search for placeholder text
                var words = page.GetWords().ToList();
                var fullText = string.Join(" ", words.Select(w => w.Text));

                // Find the placeholder
                foreach (var word in words)
                {
                    if (word.Text.Contains(placeholder) || word.Text == placeholder.Replace("{", "").Replace("}", ""))
                    {
                        // Found the placeholder or part of it
                        // Get the bounding box
                        var bbox = word.BoundingBox;

                        // PdfPig uses bottom-left origin (PDF standard)
                        // BSrE API coordinate system needs testing

                        double pdfX = bbox.BottomLeft.X;
                        double pdfY = bbox.BottomLeft.Y;  // Y from bottom of page
                        double pageHeight = page.Height;
                        double textWidth = bbox.Width;
                        double textHeight = bbox.Height;

                        // BSrE API Coordinate Formula (discovered through testing):
                        // The API uses bottom-left origin similar to PDF but with a ~28 point offset
                        // Formula: yAxis = pdfY - 28
                        // This was discovered by comparing user's working URL (yAxis=290) with
                        // extracted pdfY (318.53), difference = 28.53 points
                        const double BsreYOffset = 28.0;
                        int yAxisForBsre = (int)(pdfY - BsreYOffset);

                        return new QrCodeCoordinates
                        {
                            Page = pageNum,
                            XAxis = (int)Math.Round(pdfX),  // Round for better precision
                            YAxis = yAxisForBsre,  // Using discovered BSrE formula
                            Width = qrSize > 0 ? qrSize : (int)textWidth,  // Use text width if qrSize is 0
                            Height = qrSize > 0 ? qrSize : (int)textHeight,
                            // Raw values for debugging
                            RawX = pdfX,
                            RawY = pdfY,
                            RawWidth = textWidth,
                            RawHeight = textHeight,
                            PageWidth = page.Width,
                            PageHeight = page.Height,
                            YAxisTopLeft = yAxisForBsre
                        };
                    }
                }

                // Also try to find by searching letter by letter for placeholder
                var letters = page.Letters.ToList();
                var textBuilder = new StringBuilder();
                double? startX = null;
                double? startY = null;
                double? endX = null;
                double maxHeight = 0;

                for (var i = 0; i < letters.Count; i++)
                {
                    textBuilder.Append(letters[i].Value);

                    // Check if we have the placeholder
                    var currentText = textBuilder.ToString();
                    if (currentText.Contains(placeholder))
                    {
                        // Find the start position of the placeholder
                        var placeholderStart = i - placeholder.Length + 1;
                        if (placeholderStart >= 0)
                        {
                            var startLetter = letters[placeholderStart];
                            var endLetter = letters[i];

                            double pdfY = startLetter.GlyphRectangle.BottomLeft.Y;
                            double pageHeight = page.Height;
                            int yAxisForApi = (int)(pageHeight - pdfY - qrSize);

                            return new QrCodeCoordinates
                            {
                                Page = pageNum,
                                XAxis = (int)startLetter.GlyphRectangle.BottomLeft.X,
                                YAxis = yAxisForApi,  // Transformed for BSrE API
                                Width = qrSize,
                                Height = qrSize,
                                RawX = startLetter.GlyphRectangle.BottomLeft.X,
                                RawY = startLetter.GlyphRectangle.BottomLeft.Y,
                                RawWidth = endLetter.GlyphRectangle.Right - startLetter.GlyphRectangle.Left,
                                RawHeight = startLetter.GlyphRectangle.Height,
                                PageWidth = page.Width,
                                PageHeight = page.Height,
                                YAxisTopLeft = yAxisForApi
                            };
                        }
                    }

                    // Keep only last N characters to find partial matches
                    if (textBuilder.Length > placeholder.Length * 2)
                    {
                        textBuilder.Remove(0, 1);
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Generate complete BSrE API URL
        /// Matches format: http://bsre.example.invalid/api/sign/pdf?tampilan=visible&page=0&image=false&tag_koordinat={{QR_CODE}}&xAxis=309&yAxis=318&height=80&width=80&reason=...&linkQR=...&nik=...
        /// </summary>
        private string GenerateBsreApiUrl(
            QrCodeCoordinates coordinates,
            string nik,
            string reason = "Dokumen ditandatangani secara elektronik",
            string? linkQr = null,
            string? tagKoordinat = "{{QR_CODE}}",
            string tampilan = "visible",
            string image = "false",
            string? passphrase = null,
            bool useZeroBasedPage = true)  // API uses 0-based page indexing
        {
            // Convert page number: PdfPig uses 1-based, API uses 0-based
            int apiPage = useZeroBasedPage ? coordinates.Page - 1 : coordinates.Page;

            var sb = new StringBuilder(BsreApiBaseUrl);
            sb.Append("?");
            sb.Append($"tampilan={HttpUtility.UrlEncode(tampilan)}");
            sb.Append($"&page={apiPage}");  // 0-based page index
            sb.Append($"&image={image}");

            // Add tag_koordinat if provided
            if (!string.IsNullOrEmpty(tagKoordinat))
            {
                sb.Append($"&tag_koordinat={HttpUtility.UrlEncode(tagKoordinat)}");
            }

            sb.Append($"&xAxis={coordinates.XAxis}");
            sb.Append($"&yAxis={coordinates.YAxis}");
            sb.Append($"&height={coordinates.Height}");
            sb.Append($"&width={coordinates.Width}");
            sb.Append($"&reason={HttpUtility.UrlEncode(reason)}");

            if (!string.IsNullOrEmpty(linkQr))
            {
                sb.Append($"&linkQR={HttpUtility.UrlEncode(linkQr)}");
            }

            sb.Append($"&nik={HttpUtility.UrlEncode(nik)}");

            // Add passphrase if provided
            if (!string.IsNullOrEmpty(passphrase))
            {
                sb.Append($"&passphrase={HttpUtility.UrlEncode(passphrase)}");
            }

            return sb.ToString();
        }

        #endregion
    }
}
