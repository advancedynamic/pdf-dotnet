using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using PdfLib.Conversion;
using PdfLib.Document;
using PdfLib.Exception;
using PdfLib.Page;
using PdfLib.Security;
using Xunit;

namespace PdfLib.Tests.Conversion
{
    public class PdfToOfficeTests
    {
        private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private static readonly XNamespace X = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void AllPagesAreConverted(int count)
        {
            var document = PdfDocument.Create();
            for (var i = 1; i <= count; i++)
            {
                document.AddPage(PageSize.A4());
                document.CurrentPage.AddText($"Page{i} text", 50, 700);
            }
            var pdf = document.Render();

            var docx = ReadDocument(new PdfToDocxConverter().Convert(pdf));
            GetParagraphs(docx).Where(text => text != "").Should().Equal(Enumerable.Range(1, count).Select(i => $"Page{i} text"));
            docx.Descendants(W + "br").Should().HaveCount(count - 1);
            ReadSheet(new PdfToXlsxConverter().Convert(pdf)).Count(row => ((string)row[0]).EndsWith(" text")).Should().Be(count);

            var sheets = new PdfToXlsxConverter(new PdfToXlsxOptions { SheetPerPage = true }).Convert(pdf);
            Read(sheets, "xl/workbook.xml").Descendants(X + "sheet").Select(sheet => (string)sheet.Attribute("name")!)
                .Should().Equal(Enumerable.Range(1, count).Select(i => $"Page {i}"));
        }

        [Fact]
        public void SelectedPagesStartAtOne()
        {
            var document = PdfDocument.Create();
            foreach (var text in new[] { "alpha", "beta", "gamma" })
            {
                document.AddPage(PageSize.A4());
                document.CurrentPage.AddText(text, 50, 700);
            }
            var pdf = document.Render();

            // The order of the selection is kept. Pages that do not exist are left out.
            GetParagraphs(ReadDocument(new PdfToDocxConverter(new PdfToDocxOptions { Pages = new[] { 3, 1, 99, 0 } }).Convert(pdf)))
                .Should().Equal("gamma", "", "alpha");
            ReadSheet(new PdfToXlsxConverter(new PdfToXlsxOptions { Pages = new[] { 2 } }).Convert(pdf))
                .Should().BeEquivalentTo(new[] { new object[] { "beta" } });
            Read(new PdfToXlsxConverter(new PdfToXlsxOptions { Pages = new[] { 2, 2 }, SheetPerPage = true }).Convert(pdf), "xl/workbook.xml")
                .Descendants(X + "sheet").Should().ContainSingle();
        }

        [Fact]
        public void SheetsHaveColumnsAndTypes()
        {
            var xlsx = new PdfToXlsxConverter().Convert(Pdf(
                (50, 740, "This title is much longer than any of the cells in the table that follows it"),
                (50, 700, "Product"), (230, 700, "Code"), (350, 700, "Price"),
                (50, 680, "Widget with a longer name"), (230, 680, "00123"), (356, 680, "10.50"),
                (50, 660, "Gadget"), (230, 660, "3173051234567890"), (363, 660, "7")));

            ReadSheet(xlsx).Skip(1).Should().BeEquivalentTo(new[]
            {
                new object[] { "Product", "Code", "Price" },
                new object[] { "Widget with a longer name", "00123", 10.5 },
                new object[] { "Gadget", "3173051234567890", 7.0 }
            }, options => options.WithStrictOrdering());

            var sheet = Read(xlsx, "xl/worksheets/sheet1.xml");
            // 10.50 is shown with two decimals.
            GetCell(sheet, "C3").Attribute("s")!.Value.Should().Be("2");
            // The title has a row of its own and does not widen the first column.
            sheet.Descendants(X + "col").Select(column => (string)column.Attribute("width")!).Should().Equal("27", "18", "9");
        }

        [Fact]
        public void OptionsChangeRowsAndColumns()
        {
            var pdf = Pdf((50, 700, "a"), (70, 696, "b"), (50, 600, "c"), (70, 600, "d"));
            string Convert(PdfToXlsxOptions options) =>
                string.Join("|", ReadSheet(new PdfToXlsxConverter(options).Convert(pdf)).Select(row => string.Join(",", row)));

            Convert(new PdfToXlsxOptions()).Should().Be("a|b|c,d");
            Convert(new PdfToXlsxOptions { RowTolerance = 5 }).Should().Be("a,b|c,d");
            Convert(new PdfToXlsxOptions { ColumnTolerance = 20 }).Should().Be("a|b|c d");
            Convert(new PdfToXlsxOptions { DetectTables = false }).Should().Be("a|b|c d");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TextNeverBecomesAFormula(bool detectTables)
        {
            var texts = new[]
            {
                "=1+1", "=cmd|calc!A0", "=HYPERLINK(\"http://example.com\")", "+1+1", "-1+1", "@SUM(A1)", "=", "1e5", "+628123", "-0", "1.10.2"
            };
            var xlsx = new PdfToXlsxConverter(new PdfToXlsxOptions { DetectTables = detectTables })
                .Convert(Pdf(texts.Select((text, i) => (50, 700 - 20 * i, text)).ToArray()));

            ReadSheet(xlsx).Select(row => row.Single()).Should().Equal(texts);
            var sheet = Read(xlsx, "xl/worksheets/sheet1.xml");
            sheet.Descendants(X + "f").Should().BeEmpty();
            // This format has the quote prefix, which keeps the cell text when it is edited.
            GetCell(sheet, "A1").Attribute("s")!.Value.Should().Be("3");
            Read(xlsx, "xl/styles.xml").Descendants(X + "cellXfs").Elements().ElementAt(3).Attribute("quotePrefix")!.Value.Should().Be("1");
        }

        [Fact]
        public void WrappedLinesAreJoinedAndStylesAreKept()
        {
            const string helvetica = "/Type /Font /Subtype /Type1 /BaseFont /Helvetica";
            var pdf = RawPdf(
                "BT /F1 11 Tf 13 TL 50 700 Td (This is a paragraph of running text that was wrapped at the) Tj " +
                "T* (right margin of the page by its author, so that its lines) Tj T* (belong together.) Tj ET " +
                "BT /F1 11 Tf 50 640 Td (Plain ) Tj /F2 11 Tf (bold) Tj ET " +
                "BT /F1 11 Tf 13 TL 50 600 Td (XYZ Company) Tj T* (456 Avenue) Tj ET",
                $"/F1 << {helvetica} >> /F2 << {helvetica}-Bold >>");
            var docx = ReadDocument(new PdfToDocxConverter().Convert(pdf));

            GetParagraphs(docx).Should().Equal(
                "This is a paragraph of running text that was wrapped at the right margin of the page by its author, " +
                "so that its lines belong together.",
                "Plain bold", "XYZ Company", "456 Avenue");
            docx.Descendants(W + "b").Single().Ancestors(W + "r").Single().Value.Should().Be(" bold");
            docx.Descendants(W + "sz").Select(size => size.Attribute(W + "val")!.Value).Distinct().Should().Equal("22");

            GetParagraphs(ReadDocument(new PdfToDocxConverter(new PdfToDocxOptions { PreserveLayout = true }).Convert(pdf)))
                .Should().HaveCount(6);
        }

        [Fact]
        public void LayoutKeepsIndentationAndGaps()
        {
            var options = new PdfToDocxOptions { PreserveLayout = true, DetectTables = false };
            var paragraphs = ReadDocument(new PdfToDocxConverter(options).Convert(Pdf((50, 700, "left"), (80, 680, "a"), (200, 680, "b"))))
                .Descendants(W + "p").ToList();

            paragraphs[1].Descendants(W + "ind").Single().Attribute(W + "left")!.Value.Should().Be("600");
            paragraphs[1].Descendants(W + "tabs").Single().Elements().Single().Attribute(W + "pos")!.Value.Should().Be("3000");
            paragraphs[1].Descendants().Where(e => e.Name == W + "t" || (e.Name == W + "tab" && e.Parent!.Name == W + "r"))
                .Select(e => e.Name.LocalName + e.Value).Should().Equal("ta", "tab", "tb");
        }

        [Fact]
        public void ColumnsStayApart()
        {
            var texts = new List<(int, int, string)> { (50, 720, "A heading that is wider than the columns of the article below it") };
            foreach (var (x, side) in new[] { (50, "left"), (320, "right") })
            {
                for (var i = 0; i < 6; i++)
                    texts.Add((x, 706 - 14 * i, $"the words of line {i} of the {side}{(i < 5 ? " half" : "")}"));
            }

            var paragraphs = GetParagraphs(ReadDocument(new PdfToDocxConverter().Convert(Pdf(texts.ToArray()))));

            paragraphs.Should().HaveCount(3);
            paragraphs[0].Should().Be("A heading that is wider than the columns of the article below it");
            paragraphs[1].Should().StartWith("the words of line 0 of the left half the words of line 1");
            paragraphs[2].Should().EndWith("line 5 of the right");
        }

        [Fact]
        public void ShortLinesAndListsAreNotJoined()
        {
            var address = new[]
            {
                "Industrial Supplies Company", "Attention: Purchasing", "1234 Long Boulevard, Suite 5", "Springfield", "United States of America"
            };
            GetParagraphs(ReadDocument(new PdfToDocxConverter().Convert(Pdf(address.Select((text, i) => (50, 700 - 14 * i, text)).ToArray()))))
                .Should().Equal(address);

            var list = new[] { "1. The first item has a text that is as wide as the list", "2. The second item has a text with the same width too" };
            GetParagraphs(ReadDocument(new PdfToDocxConverter().Convert(Pdf(list.Select((text, i) => (50, 700 - 14 * i, text)).ToArray()))))
                .Should().Equal(list);
        }

        [Fact]
        public void TablesAreWritten()
        {
            var pdf = Pdf((50, 700, "Product"), (200, 700, "Price"), (50, 680, "Widget & Co"), (205, 680, "<10>"));
            var docx = ReadDocument(new PdfToDocxConverter().Convert(pdf));

            docx.Descendants(W + "tbl").Should().ContainSingle();
            docx.Descendants(W + "tr").Should().HaveCount(2);
            docx.Descendants(W + "tc").Should().HaveCount(4);
            // A paragraph follows, since two tables would become one otherwise.
            GetParagraphs(docx).Should().Equal("Product", "Price", "Widget & Co", "<10>", "");

            ReadDocument(new PdfToDocxConverter(new PdfToDocxOptions { DetectTables = false }).Convert(pdf))
                .Descendants(W + "tbl").Should().BeEmpty();
        }

        [Fact]
        public void PropertiesAndUnusualTextAreValidXml()
        {
            const string font = "/F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding << /Differences " +
                "[65 /uniFFFE /uniFFFF /u1F600] >> >>";
            var pdf = RawPdf("BT /F1 12 Tf 50 700 Td (ABC_x0041_) Tj ET", font);

            var docx = new PdfToDocxConverter(new PdfToDocxOptions { Title = "A & \"B\"\u0001", Author = "<Me>", FontName = "A\"<&" }).Convert(pdf);
            GetParagraphs(ReadDocument(docx)).Should().Equal("\uFFFD\uFFFD\U0001F600_x0041_");
            Read(docx, "word/styles.xml").Descendants(W + "rFonts").Single().Attribute(W + "ascii")!.Value.Should().Be("A\"<&");
            Read(docx, "docProps/core.xml").Root!.Elements().Take(2).Select(e => e.Value).Should().Equal("A & \"B\"", "<Me>");

            var xlsx = new PdfToXlsxConverter(new PdfToXlsxOptions { SheetName = "A & B" }).Convert(pdf);
            // "_x0041_" would be read as an "A".
            ReadSheet(xlsx)[0].Should().Equal("\uFFFD\uFFFD\U0001F600_x005F_x0041_");
        }

        [Theory]
        [InlineData("a/b")]
        [InlineData("")]
        [InlineData("'a")]
        [InlineData("This name has more than 31 characters")]
        public void InvalidSheetNamesAreRefused(string name)
        {
            new PdfToXlsxConverter(new PdfToXlsxOptions { SheetName = name }).Invoking(converter => converter.Convert(Pdf((50, 700, "a"))))
                .Should().Throw<ArgumentException>();
        }

        [Fact]
        public void CellsHaveALimit()
        {
            var pdf = RawPdf(
                "BT /F1 1 Tf 50 700 Td (" + new string('x', 32768) + ") Tj ET", "/F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");

            new PdfToXlsxConverter().Invoking(converter => converter.Convert(pdf)).Should().Throw<ConversionException>();
            GetParagraphs(ReadDocument(new PdfToDocxConverter().Convert(pdf)))[0].Should().HaveLength(32768);
        }

        [Fact]
        public void DamagedAndEncryptedDocuments()
        {
            var broken = Encoding.ASCII.GetBytes("%PDF-1.4 broken");
            new PdfToDocxConverter().Invoking(converter => converter.Convert(broken)).Should().Throw<PdfException>();
            new PdfToXlsxConverter().Invoking(converter => converter.Convert(broken)).Should().Throw<PdfException>();
            new PdfToDocxConverter().Invoking(converter => converter.ConvertFile("/missing/file.pdf")).Should().Throw<FileNotFoundException>();

            var pdf = new Encryptor().LoadContent(Pdf((50, 700, "Secret"))).SetPasswords("open", "owner").Encrypt();
            new PdfToDocxConverter().Invoking(converter => converter.Convert(pdf)).Should().Throw<PdfException>();
            GetParagraphs(ReadDocument(new PdfToDocxConverter(new PdfToDocxOptions { Password = "open" }).Convert(pdf))).Should().Equal("Secret");
            ReadSheet(new PdfToXlsxConverter(new PdfToXlsxOptions { Password = "open" }).Convert(pdf))[0].Should().Equal("Secret");
        }

        private static byte[] Pdf(params (int X, int Y, string Text)[] texts)
        {
            var content = string.Concat(texts.Select(text =>
                $"BT /F1 12 Tf {text.X} {text.Y} Td <{string.Concat(text.Text.Select(c => ((int)c).ToString("X2", CultureInfo.InvariantCulture)))}> Tj ET\n"));
            return RawPdf(content, "/F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        }

        /// <summary>Builds a file without cross-reference data, which the parser repairs.</summary>
        private static byte[] RawPdf(string content, string fonts) => Encoding.ASCII.GetBytes(
            "%PDF-1.7\n1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n" +
            $"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 4 0 R /Resources << /Font << {fonts} >> >> >>\nendobj\n" +
            $"4 0 obj\n<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\ntrailer\n<< /Root 1 0 R >>\n");

        private static XDocument Read(byte[] file, string name)
        {
            using var archive = new ZipArchive(new MemoryStream(file));
            // Every file has to be valid XML and has to have a type.
            var types = XDocument.Load(archive.GetEntry("[Content_Types].xml")!.Open()).Root!.Elements()
                .Select(type => (string?)type.Attribute("PartName")).ToList();
            foreach (var entry in archive.Entries)
            {
                XDocument.Load(entry.Open());
                if (entry.Name != "[Content_Types].xml" && !entry.Name.EndsWith(".rels"))
                    types.Should().Contain("/" + entry.FullName);
            }

            return XDocument.Load(archive.GetEntry(name)!.Open());
        }

        private static XDocument ReadDocument(byte[] docx) => Read(docx, "word/document.xml");

        private static List<string> GetParagraphs(XDocument document) =>
            document.Descendants(W + "p").Select(p => string.Concat(p.Descendants(W + "t").Select(t => t.Value))).ToList();

        private static XElement GetCell(XDocument sheet, string address) =>
            sheet.Descendants(X + "c").Single(cell => (string)cell.Attribute("r")! == address);

        /// <summary>Reads the cells of the first sheet, with numbers as double.</summary>
        private static List<object[]> ReadSheet(byte[] xlsx)
        {
            var strings = Read(xlsx, "xl/sharedStrings.xml").Descendants(X + "si").Select(item => item.Value).ToList();
            return Read(xlsx, "xl/worksheets/sheet1.xml").Descendants(X + "row").Select(row => row.Elements(X + "c")
                .Select(cell => (string?)cell.Attribute("t") == "s"
                    ? strings[int.Parse(cell.Value, CultureInfo.InvariantCulture)]
                    : (object)double.Parse(cell.Value, CultureInfo.InvariantCulture)).ToArray()).ToList();
        }
    }
}
