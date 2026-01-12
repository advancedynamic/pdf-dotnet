#if !NO_ZXING
using System;
using FluentAssertions;
using PdfLib.Color;
using PdfLib.Content;
using PdfLib.Content.QrCode;
using PdfLib.Document;
using PdfLib.Exception;
using PdfLib.Page;
using Xunit;
using PdfPage = PdfLib.Page.Page;

namespace PdfLib.Tests.Content.QrCode
{
    public class ErrorCorrectionLevelTests
    {
        [Fact]
        public void AllLevels_ShouldHaveCorrectValues()
        {
            ((int)ErrorCorrectionLevel.L).Should().Be(0);
            ((int)ErrorCorrectionLevel.M).Should().Be(1);
            ((int)ErrorCorrectionLevel.Q).Should().Be(2);
            ((int)ErrorCorrectionLevel.H).Should().Be(3);
        }
    }

    public class QrCodeOptionsTests
    {
        [Fact]
        public void Default_ShouldHaveExpectedValues()
        {
            var options = QrCodeOptions.Default();

            options.ErrorCorrection.Should().Be(ErrorCorrectionLevel.M);
            options.ModuleSize.Should().Be(3.0);
            options.QuietZone.Should().Be(4);
            options.CharacterSet.Should().Be("UTF-8");
            options.ForegroundColor.Should().NotBeNull();
            options.BackgroundColor.Should().NotBeNull();
        }

        [Fact]
        public void Small_ShouldHaveSmallerSize()
        {
            var options = QrCodeOptions.Small();

            options.ModuleSize.Should().Be(2.0);
            options.QuietZone.Should().Be(2);
        }

        [Fact]
        public void Large_ShouldHaveLargerSize()
        {
            var options = QrCodeOptions.Large();

            options.ModuleSize.Should().Be(5.0);
            options.QuietZone.Should().Be(4);
        }

        [Fact]
        public void HighErrorCorrection_ShouldUseLevelH()
        {
            var options = QrCodeOptions.HighErrorCorrection();

            options.ErrorCorrection.Should().Be(ErrorCorrectionLevel.H);
        }
    }

    public class QrCodeTests
    {
        [Fact]
        public void Create_WithValidContent_ShouldReturnQrCode()
        {
            var qr = PdfLib.Content.QrCode.QrCode.Create("https://example.com");

            qr.Should().NotBeNull();
            qr.ModuleCount.Should().BeGreaterThan(0);
            qr.Width.Should().BeGreaterThan(0);
            qr.Height.Should().BeGreaterThan(0);
        }

        [Fact]
        public void Create_WithEmptyContent_ShouldThrow()
        {
            Action act = () => PdfLib.Content.QrCode.QrCode.Create("");

            act.Should().Throw<ArgumentNullException>();
        }

        [Fact]
        public void Create_WithNullContent_ShouldThrow()
        {
            Action act = () => PdfLib.Content.QrCode.QrCode.Create(null!);

            act.Should().Throw<ArgumentNullException>();
        }

        [Fact]
        public void Create_WithNegativeModuleSize_ShouldThrow()
        {
            var options = new QrCodeOptions { ModuleSize = -1 };

            Action act = () => PdfLib.Content.QrCode.QrCode.Create("test", options);

            act.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void Create_WithNegativeQuietZone_ShouldThrow()
        {
            var options = new QrCodeOptions { QuietZone = -1 };

            Action act = () => PdfLib.Content.QrCode.QrCode.Create("test", options);

            act.Should().Throw<ArgumentException>();
        }

        [Theory]
        [InlineData(ErrorCorrectionLevel.L)]
        [InlineData(ErrorCorrectionLevel.M)]
        [InlineData(ErrorCorrectionLevel.Q)]
        [InlineData(ErrorCorrectionLevel.H)]
        public void Create_WithAllErrorCorrectionLevels_ShouldSucceed(ErrorCorrectionLevel level)
        {
            var options = new QrCodeOptions { ErrorCorrection = level };

            var qr = PdfLib.Content.QrCode.QrCode.Create("Test content", options);

            qr.Should().NotBeNull();
            qr.Options.ErrorCorrection.Should().Be(level);
        }

        [Fact]
        public void Width_ShouldMatchExpectedCalculation()
        {
            var options = new QrCodeOptions
            {
                ModuleSize = 5.0,
                QuietZone = 4
            };
            var qr = PdfLib.Content.QrCode.QrCode.Create("Test", options);

            var expectedWidth = (qr.ModuleCount + 2 * options.QuietZone) * options.ModuleSize;
            qr.Width.Should().BeApproximately(expectedWidth, 0.01);
        }

        [Fact]
        public void Height_ShouldEqualWidth()
        {
            var qr = PdfLib.Content.QrCode.QrCode.Create("Test");

            qr.Height.Should().Be(qr.Width);
        }

        [Fact]
        public void Render_ShouldProduceValidPdfOperators()
        {
            var qr = PdfLib.Content.QrCode.QrCode.Create("Test");
            var stream = new ContentStream();

            qr.Render(stream, 100, 700);

            var content = stream.GetString();
            content.Should().Contain("re");  // Rectangle operators
            content.Should().Contain("f");   // Fill operator
            content.Should().Contain("q");   // Save state
            content.Should().Contain("Q");   // Restore state
        }

        [Fact]
        public void SetModuleSize_ShouldUpdateWidth()
        {
            var qr = PdfLib.Content.QrCode.QrCode.Create("Test");
            var originalWidth = qr.Width;

            qr.SetModuleSize(10.0);

            qr.Width.Should().BeGreaterThan(originalWidth);
        }

        [Fact]
        public void SetQuietZone_ShouldUpdateWidth()
        {
            var qr = PdfLib.Content.QrCode.QrCode.Create("Test", new QrCodeOptions { QuietZone = 4 });
            var width4 = qr.Width;

            qr.SetQuietZone(8);

            qr.Width.Should().BeGreaterThan(width4);
        }

        [Fact]
        public void SetForegroundColor_ShouldReturnSameInstance()
        {
            var qr = PdfLib.Content.QrCode.QrCode.Create("Test");

            var result = qr.SetForegroundColor(RgbColor.PureBlue());

            result.Should().BeSameAs(qr);
        }

        [Fact]
        public void SetBackgroundColor_ShouldReturnSameInstance()
        {
            var qr = PdfLib.Content.QrCode.QrCode.Create("Test");

            var result = qr.SetBackgroundColor(RgbColor.Yellow());

            result.Should().BeSameAs(qr);
        }

        [Fact]
        public void GetMatrix_ShouldReturnCopy()
        {
            var qr = PdfLib.Content.QrCode.QrCode.Create("Test");

            var matrix1 = qr.GetMatrix();
            var matrix2 = qr.GetMatrix();

            matrix1.Should().NotBeSameAs(matrix2);
            matrix1.GetLength(0).Should().Be(matrix2.GetLength(0));
        }

        [Fact]
        public void GetMatrix_ShouldContainDarkModules()
        {
            var qr = PdfLib.Content.QrCode.QrCode.Create("Test");
            var matrix = qr.GetMatrix();

            // QR codes should have some dark modules
            var hasDarkModules = false;
            for (int x = 0; x < matrix.GetLength(0); x++)
            {
                for (int y = 0; y < matrix.GetLength(1); y++)
                {
                    if (matrix[x, y])
                    {
                        hasDarkModules = true;
                        break;
                    }
                }
                if (hasDarkModules) break;
            }

            hasDarkModules.Should().BeTrue();
        }

        [Fact]
        public void FluentInterface_ShouldChain()
        {
            var qr = PdfLib.Content.QrCode.QrCode.Create("Test")
                .SetModuleSize(4.0)
                .SetQuietZone(2)
                .SetForegroundColor(RgbColor.Black())
                .SetBackgroundColor(RgbColor.White());

            qr.Should().NotBeNull();
            qr.Options.ModuleSize.Should().Be(4.0);
            qr.Options.QuietZone.Should().Be(2);
        }
    }

    public class QrCodeIntegrationTests
    {
        [Fact]
        public void DrawQrCode_OnPage_ShouldAddContent()
        {
            var page = new PdfPage(PageSize.A4());

            page.DrawQrCode("https://example.com", 100, 700);

            var content = page.GetContentStream();
            content.Should().Contain("re"); // Rectangle operators from QR
            content.Should().Contain("f");  // Fill operator
        }

        [Fact]
        public void DrawQrCode_WithOptions_ShouldAddContent()
        {
            var page = new PdfPage(PageSize.A4());
            var options = new QrCodeOptions
            {
                ErrorCorrection = ErrorCorrectionLevel.H,
                ModuleSize = 5.0
            };

            page.DrawQrCode("Hello World", 100, 700, options);

            var content = page.GetContentStream();
            content.Should().NotBeEmpty();
        }

        [Fact]
        public void DrawQrCode_WithQrCodeObject_ShouldAddContent()
        {
            var page = new PdfPage(PageSize.A4());
            var qr = PdfLib.Content.QrCode.QrCode.Create("Test data")
                .SetModuleSize(4.0);

            page.DrawQrCode(qr, 100, 700);

            var content = page.GetContentStream();
            content.Should().Contain("re");
        }

        [Fact]
        public void DrawQrCode_ShouldReturnPageForChaining()
        {
            var page = new PdfPage(PageSize.A4());

            var result = page.DrawQrCode("Test", 100, 700);

            result.Should().BeSameAs(page);
        }

        [Fact]
        public void MultipleQrCodes_OnSamePage_ShouldWork()
        {
            var page = new PdfPage(PageSize.A4());

            page.DrawQrCode("QR 1", 50, 700)
                .DrawQrCode("QR 2", 200, 700)
                .DrawQrCode("QR 3", 350, 700);

            var content = page.GetContentStream();
            // Should contain multiple sets of QR code operations
            var reCount = System.Text.RegularExpressions.Regex.Matches(content, @"\bre\b").Count;
            reCount.Should().BeGreaterThan(10); // Each QR has multiple rectangles
        }

        [Fact]
        public void CreatePdfWithQrCode_ShouldProduceValidPdf()
        {
            var doc = PdfDocument.Create()
                .SetTitle("QR Code Test")
                .AddPage(PageSize.A4());

            doc.CurrentPage.DrawQrCode("https://example.com", 100, 700);

            var bytes = doc.Render();

            bytes.Should().NotBeEmpty();
            var pdfHeader = System.Text.Encoding.ASCII.GetString(bytes, 0, 8);
            pdfHeader.Should().StartWith("%PDF-");
        }
    }
}
#endif
