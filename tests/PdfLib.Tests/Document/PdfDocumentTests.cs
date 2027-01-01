using System;
using System.IO;
using System.Text;
using FluentAssertions;
using PdfLib.Document;
using PdfLib.Page;
using Xunit;
using PdfPage = PdfLib.Page.Page;

namespace PdfLib.Tests.Document
{
    public class PdfDocumentTests
    {
        [Fact]
        public void Create_ShouldReturnNewDocument()
        {
            var doc = PdfDocument.Create();

            doc.Should().NotBeNull();
            doc.PageCount.Should().Be(0);
        }

        [Fact]
        public void SetTitle_ShouldUpdateMetadata()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Test Document");

            doc.Metadata.Title.Should().Be("Test Document");
        }

        [Fact]
        public void SetAuthor_ShouldUpdateMetadata()
        {
            var doc = PdfDocument.Create()
                .SetAuthor("John Doe");

            doc.Metadata.Author.Should().Be("John Doe");
        }

        [Fact]
        public void AddPage_ShouldIncrementPageCount()
        {
            var doc = PdfDocument.Create()
                .AddPage(PageSize.A4())
                .AddPage(PageSize.Letter());

            doc.PageCount.Should().Be(2);
        }

        [Fact]
        public void AddPage_WithoutSize_ShouldUseA4()
        {
            var doc = PdfDocument.Create()
                .AddPage();

            doc.PageCount.Should().Be(1);
            doc[0].Width.Should().BeApproximately(595, 1);
            doc[0].Height.Should().BeApproximately(842, 1);
        }

        [Fact]
        public void CurrentPage_ShouldReturnLastPage()
        {
            var doc = PdfDocument.Create()
                .AddPage(PageSize.A4())
                .AddPage(PageSize.Letter());

            doc.CurrentPage.Width.Should().BeApproximately(612, 1);
        }

        [Fact]
        public void CurrentPage_WithNoPages_ShouldThrow()
        {
            var doc = PdfDocument.Create();

            Action act = () => { var _ = doc.CurrentPage; };
            act.Should().Throw<InvalidOperationException>();
        }

        [Fact]
        public void GetPage_ShouldReturn1BasedPage()
        {
            var doc = PdfDocument.Create()
                .AddPage(PageSize.A4())
                .AddPage(PageSize.Letter());

            var page1 = doc.GetPage(1);
            var page2 = doc.GetPage(2);

            page1.Width.Should().BeApproximately(595, 1); // A4
            page2.Width.Should().BeApproximately(612, 1); // Letter
        }

        [Fact]
        public void SetVersion_ShouldUpdateVersion()
        {
            var doc = PdfDocument.Create()
                .SetVersion("1.7");

            doc.Version.Should().Be("1.7");
        }

        [Fact]
        public void SetVersion_WithInvalidVersion_ShouldThrow()
        {
            var doc = PdfDocument.Create();

            Action act = () => doc.SetVersion("3.0");
            act.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void Render_ShouldProduceValidPdf()
        {
            var doc = PdfDocument.Create()
                .SetTitle("Test")
                .AddPage(PageSize.A4());

            var bytes = doc.Render();

            var content = Encoding.GetEncoding("ISO-8859-1").GetString(bytes);
            content.Should().StartWith("%PDF-1.4");
            content.Should().Contain("%%EOF");
        }

        [Fact]
        public void Render_WithText_ShouldIncludeTextOperators()
        {
            var page = new PdfPage(PageSize.A4());
            page.AddText("Hello World", 100, 700);

            var doc = PdfDocument.Create()
                .AddPageObject(page);

            var parser = PdfLib.Parser.PdfParser.FromBytes(doc.Render());
            var stream = (PdfLib.Parser.Objects.PdfStream)parser.Resolve(parser.GetPage(0).Get("Contents"));
            var content = Encoding.GetEncoding("ISO-8859-1").GetString(parser.DecodeStream(stream));

            content.Should().Contain("BT");
            content.Should().Contain("ET");
            content.Should().Contain("Hello World");
        }

        [Fact]
        public void AddPageObject_ShouldAddExistingPage()
        {
            var page = new PdfPage(PageSize.Letter());
            page.SetRotation(90);

            var doc = PdfDocument.Create()
                .AddPageObject(page);

            doc.PageCount.Should().Be(1);
            doc[0].Rotation.Should().Be(90);
        }
    }

    public class MetadataTests
    {
        [Fact]
        public void New_ShouldHaveDefaultProducer()
        {
            var metadata = new Metadata();

            metadata.Producer.Should().Be("PdfLib for .NET");
        }

        [Fact]
        public void New_ShouldHaveCreationDate()
        {
            var metadata = new Metadata();

            metadata.CreationDate.Should().NotBeNull();
            metadata.CreationDate!.Value.Date.Should().Be(DateTime.Today);
        }

        [Fact]
        public void ToDictionary_ShouldIncludeSetValues()
        {
            var metadata = new Metadata
            {
                Title = "Test Title",
                Author = "Test Author"
            };

            var dict = metadata.ToDictionary();

            dict.ContainsKey("Title").Should().BeTrue();
            dict.ContainsKey("Author").Should().BeTrue();
        }

        [Fact]
        public void FormatPdfDate_ShouldFormatCorrectly()
        {
            var date = new DateTime(2024, 6, 15, 14, 30, 45);
            var formatted = Metadata.FormatPdfDate(date);

            formatted.Should().StartWith("D:20240615143045");
        }

        [Fact]
        public void ParsePdfDate_ShouldParseCorrectly()
        {
            var parsed = Metadata.ParsePdfDate("D:20240615143045+00'00'");

            parsed.Should().NotBeNull();
            parsed!.Value.Year.Should().Be(2024);
            parsed!.Value.Month.Should().Be(6);
            parsed!.Value.Day.Should().Be(15);
        }
    }
}
