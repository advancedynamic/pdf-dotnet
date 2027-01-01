using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using FluentAssertions;
using PdfLib.Conversion;
using PdfLib.Exception;
using PdfLib.Font;
using PdfLib.Html;
using PdfLib.Page;
using Xunit;
using PdfDocument = UglyToad.PdfPig.PdfDocument;

namespace PdfLib.Tests.Html
{
    public class HtmlConverterTests
    {
        [Fact]
        public void TextCanBeReadAgain()
        {
            var pdf = new HtmlConverter().Convert(
                "<title>Invoice &amp; more</title><h1>Invoice</h1><p>caf\u00E9 \u20AC5</p><table border=1><tr><td>A</td><td>B</td></tr></table>");

            using (var document = PdfDocument.Open(pdf.Render()))
            {
                document.NumberOfPages.Should().Be(1);
                document.GetPage(1).GetWords().Select(word => word.Text).Should().Equal("Invoice", "caf\u00E9", "\u20AC5", "A", "B");
                document.Information.Title.Should().Be("Invoice & more");
            }
        }

        [Fact]
        public void EffectsAreDrawn()
        {
            var content = Draw("<div style='opacity:.5;transform:rotate(90deg);width:100pt;background:red;border-radius:5pt'>x</div>");

            content.Should().Contain(" gs").And.Contain(" cm").And.Contain(" c\n").And.Contain("1.0000 0.0000 0.0000 rg");
            content.Split('\n').Count(line => line == "q").Should().Be(content.Split('\n').Count(line => line == "Q"));
        }

        [Theory]
        [InlineData("https://example.com/a?b=1&amp;c=\u00E9 x", "https://example.com/a?b=1&c=%C3%A9%20x")]
        [InlineData("mailto:a@example.com", "mailto:a@example.com")]
        [InlineData("tel:+62123", "tel:+62123")]
        [InlineData("page.html", "http://example.com/dir/page.html")]
        [InlineData("#top", null)]
        [InlineData("javascript:alert(1)", null)]
        [InlineData("file:///etc/passwd", null)]
        [InlineData("http:", null)]
        [InlineData("", null)]
        public void Links(string href, string? expected)
        {
            var html = "<a href=\"" + href + "\">link</a>";
            string ReadLinks(HtmlConverter converter) => string.Join(" ", PdfDocument.Open(converter.Convert(html).Render()).GetPage(1)
                .ExperimentalAccess.GetAnnotations().Select(annotation => annotation.Action).OfType<UglyToad.PdfPig.Actions.UriAction>().Select(action => action.Uri));

            ReadLinks(new HtmlConverter().SetBaseUrl("http://example.com/dir")).Should().Be(expected ?? "");
            ReadLinks(new HtmlConverter().SetBaseUrl("http://example.com/dir").EnableLinks(false)).Should().BeEmpty();
        }

        [Fact]
        public void RegisteredFontIsUsed()
        {
            var converter = new HtmlConverter().RegisterFont("Mine", Type1Font.Create("Times-Roman"), bold: Type1Font.Create("Courier-Bold"));
            var fonts = converter.Layout("<p style='font-family:mine, Arial'>a <b>b</b></p>", null, Array.Empty<string>())
                .Pages[0].Elements.Select(element => element.Run!.Font.Name);

            fonts.Should().Equal("Times-Roman", "Courier-Bold");
        }

        [Fact]
        public void MissingCharactersAreReported()
        {
            var converter = new HtmlConverter();
            converter.Convert("<p>\u4E2D\u6587 ok</p>");
            converter.Warnings.Should().ContainSingle().Which.Should().Contain("\u4E2D \u6587");

            converter.Convert("<p>ok</p>");
            converter.Warnings.Should().BeEmpty();
        }

        [Fact]
        public void EncodingOfFiles()
        {
            string Read(HtmlConverter converter, byte[] html)
            {
                using (var document = PdfDocument.Open(converter.Convert(html).Render()))
                    return document.GetPage(1).Text;
            }

            Read(new HtmlConverter(), Encoding.UTF8.GetBytes("<p>\u00E9")).Should().Be("\u00E9");
            Read(new HtmlConverter(), Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("<p>\u00E9")).ToArray()).Should().Be("\u00E9");
            Read(new HtmlConverter(), Encoding.GetEncoding("iso-8859-1").GetBytes("<meta charset=iso-8859-1><p>\u00E9")).Should().Be("\u00E9");
            Read(new HtmlConverter().SetEncoding("iso-8859-1"), Encoding.GetEncoding("iso-8859-1").GetBytes("<p>\u00E9")).Should().Be("\u00E9");
            new Action(() => new HtmlConverter().SetEncoding("nope")).Should().Throw<ArgumentException>();
        }

        [Fact]
        public void DefaultStylesAreMergedAndTheDocumentWins()
        {
            var elements = new HtmlConverter().SetDefaultStyle("P", "color: red; font-size: 20pt")
                .Layout("<p>a</p><p style='color:blue'>b</p>", null, Array.Empty<string>()).Pages[0].Elements;

            elements[0].Run!.Color.ToRgbColor().Red.Should().Be(1);
            elements[1].Run!.Color.ToRgbColor().Blue.Should().Be(1);
            elements.Should().OnlyContain(element => element.Run!.FontSize == 20);
            // The margin below is still there.
            (elements[0].Y - elements[1].Y).Should().BeGreaterThan(30);
        }

        [Fact]
        public void PagesAreLimited()
        {
            var html = string.Concat(Enumerable.Repeat("<p style='page-break-after:always'>x</p>", 20));

            new Action(() => new HtmlConverter().SetMaxPages(10).Convert(html)).Should().Throw<ConversionException>();
            new HtmlConverter().Convert(html).Pages.Count.Should().BeGreaterOrEqualTo(20);
        }

        public static TheoryData<string> Expensive => new TheoryData<string>
        {
            string.Concat(Enumerable.Repeat("<div>", 300)) + "x",
            string.Concat(Enumerable.Repeat("<i>x</i>", 110_000)),
            new string('x', 10_000_001),
            string.Concat(Enumerable.Repeat("<table><tr><td>", 25)) + "x",
            "<table><tr>" + string.Concat(Enumerable.Repeat("<td>x</td>", 1001)) + "</tr></table>",
            "<div style='position:fixed'>" + string.Concat(Enumerable.Repeat("<i>x</i> y ", 3000)) + "</div>" +
                string.Concat(Enumerable.Repeat("<p style='page-break-after:always'>x</p>", 500)),
        };

        [Theory]
        [MemberData(nameof(Expensive))]
        public void ExpensiveDocumentsAreRefused(string html)
        {
            var watch = Stopwatch.StartNew();
            new Action(() => new HtmlConverter().Convert(html)).Should().Throw<ConversionException>();
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20));
        }

        public static TheoryData<string> Unusual => new TheoryData<string>
        {
            "",
            "<",
            "<p",
            "<p style='",
            "<!--",
            "<style>a{",
            "<style>" + new string('{', 100_000),
            "<style>" + string.Concat(Enumerable.Repeat("a b ", 50_000)) + "{color:red}</style><p>x",
            "<p style='font-size:1e308pt;line-height:1e308;margin:1e308pt;letter-spacing:1e308pt'>x y",
            "<p style='width:-1e308pt;transform:scale(1e308) rotate(1e308deg)'>x",
            "<table><tr><td colspan=99999999 rowspan=99999999 style='border:1px solid rgba(0,0,0,.5)'>x</table>",
            "<table style='border-collapse:collapse'>" + string.Concat(Enumerable.Repeat(
                "<tr><td colspan=1000 rowspan=1000 style='border:1px solid rgba(0,0,0,.5)'>x", 500)) + "</table>",
            "<ol start=999999999>" + string.Concat(Enumerable.Repeat("<li>x", 100)),
            "<p>" + new string('x', 200_000),
            "<p>\uD800 \uDC00 \0 \uFFFF x",
            "<img src='data:image/png;base64,' alt='x'><img src><img>",
            string.Concat(Enumerable.Repeat("<div style='display:inline-block'>", 120)) + "x",
            string.Concat(Enumerable.Repeat("</table></p></div>", 20_000)),
        };

        [Theory]
        [MemberData(nameof(Unusual))]
        public void UnusualDocumentsAreConvertedQuickly(string html)
        {
            var watch = Stopwatch.StartNew();
            var pdf = TestThread.Run(() => new HtmlConverter().Convert(html).Render());
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20));
            using (var document = PdfDocument.Open(pdf))
                document.NumberOfPages.Should().BePositive();
        }

        [Fact]
        public void InvalidArguments()
        {
            new Action(() => new HtmlConverter().Convert((string)null!)).Should().Throw<ArgumentNullException>();
            new Action(() => new HtmlConverter().ConvertFile("/missing/file.html")).Should().Throw<FileNotFoundException>();
            new Action(() => new HtmlConverter().SetMediaType("(x)")).Should().Throw<ArgumentException>();
            new Action(() => new HtmlConverter().SetBaseUrl("file:///x")).Should().Throw<ArgumentException>();
            new Action(() => new HtmlConverter().SetMargin(400).Convert("x")).Should().Throw<ArgumentException>();
            new Action(() => new HtmlConverter().SetDefaultFont("Arial", double.NaN)).Should().Throw<ArgumentOutOfRangeException>();
            new Action(() => new HtmlConverter().ConvertUrl("/etc/hosts")).Should().Throw<ConversionException>();
        }

        [Fact]
        public void OptionsOfTheShortForm()
        {
            var options = new HtmlToPdfOptions { PageSize = PageSize.A5(), Landscape = true, MarginLeft = 100, DefaultFontSize = 20, PdfVersion = "1.6" };
            var bytes = new HtmlToPdfConverter(options).Convert("<p>one</p>");

            Encoding.ASCII.GetString(bytes, 0, 8).Should().Be("%PDF-1.6");
            using (var document = PdfDocument.Open(bytes))
            {
                var page = document.GetPage(1);
                page.Width.Should().BeGreaterThan(page.Height);
                page.Letters[0].StartBaseLine.X.Should().BeApproximately(100, 0.1);
                page.Letters[0].PointSize.Should().BeApproximately(20, 0.1);
            }
            new Action(() => new HtmlToPdfConverter().Convert("")).Should().Throw<ArgumentException>();
        }

        private static string Draw(string html) => Encoding.ASCII.GetString(new HtmlConverter().Convert(html).Pages[0].Graphics.GetBytes());
    }
}
