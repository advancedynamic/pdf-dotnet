using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using FluentAssertions;
using PdfLib.Document;
using PdfLib.Exception;
using PdfLib.Extraction;
using PdfLib.Page;
using PdfLib.Security;
using Xunit;

namespace PdfLib.Tests.Extraction
{
    public class TextExtractorTests
    {
        private const string Form = "/Type /XObject /Subtype /Form /BBox [0 0 99 99]";

        [Fact]
        public void ExtractsTextWrittenByTheLibrary()
        {
            var document = PdfDocument.Create().AddPage(PageSize.A4());
            document.CurrentPage.AddText("Price (USD) \\ total", 50, 700, new TextOptions { FontSize = 14 });
            document.CurrentPage.AddText("Second line", 50, 680);
            document.AddPage(PageSize.A4());
            document.CurrentPage.AddText("Page two", 50, 680);

            var extractor = TextExtractor.FromBytes(document.Render());

            extractor.GetPageCount().Should().Be(2);
            extractor.ExtractText(0).Should().Be("Price (USD) \\ total\nSecond line");
            extractor.ExtractText(1).Should().Be("Page two");
            var text = extractor.ExtractPositionedText(0)[0];
            text.X.Should().BeApproximately(50, 0.01);
            text.Y.Should().BeApproximately(700, 0.01);
            text.FontSize.Should().BeApproximately(14, 0.01);
            text.FontName.Should().Be("Helvetica");
            // "Price (USD) \ total" in Helvetica is 8057 units wide.
            text.Width.Should().BeApproximately(8057 * 0.014, 0.05);

            extractor.Invoking(e => e.ExtractText(2)).Should().Throw<ArgumentOutOfRangeException>();
            extractor.Invoking(e => e.ExtractBlocks(-1)).Should().Throw<ArgumentOutOfRangeException>();
        }

        [Theory]
        [InlineData("BT /F1 12 Tf 72 700 Td (A1) Tj 100 0 Td (B1) Tj ET BT /F1 12 Tf 72 680 Td (A2) Tj ET", "A1 B1\nA2")]
        [InlineData("/F1 12 Tf BT 72 100 Td (FIRST) Tj ET BT 72 80 Td (SECOND) Tj ET", "FIRST\nSECOND")]
        [InlineData("BT /F1 12 Tf 72 700 Td <486578 61> Tj ET", "Hexa")]
        [InlineData("BT /F1 12 Tf 72 700 Td [(Hel) 20 (lo) -300 (Wor) -20 (ld)] TJ ET", "Hello World")]
        [InlineData("BT /F1 12 Tf 14 TL 72 700 Td (a) Tj T* (b) Tj (c) ' 1 2 (d) \" 0 -20 TD (e) Tj T* (f) Tj ET", "a\nb\nc\nd\ne\nf")]
        [InlineData("BT /F1 12 Tf 2 Tc 72 700 Td (spaced) Tj ET", "spaced")]
        [InlineData("q /F1 12 Tf q /F1 1 Tf Q BT 72 700 Td (word) Tj ( two) Tj ET Q", "word two")]
        [InlineData("BT 3 Tr /F1 12 Tf 72 700 Td (scan) Tj ET", "scan")]
        [InlineData("BT /F1 12 Tf 72 700 Td (Bold) Tj 0.3 0 Td (Bold) Tj ET", "Bold")]
        [InlineData("BT /F1 12 Tf 72 700 Td (x) Tj /F1 7 Tf 5 Ts (2) Tj /F1 12 Tf 0 Ts ( + y) Tj ET", "x2 + y")]
        [InlineData("BT /F1 12 Tf 72 600 Td (low) Tj 0 100 Td (high) Tj ET", "high\nlow")]
        [InlineData("BT /F1 12 Tf 72 700 Td (ACME Corporation) Tj ET BT /F1 12 Tf 72 700 Td (123 Business Street) Tj ET",
            "ACME Corporation 123 Business Street")]
        [InlineData("BI /W 2 /H 2 /BPC 8 /CS /G ID (\\() EI BT /F1 12 Tf 72 700 Td (after) Tj ET", "after")]
        [InlineData("BT /F1 12 Tf 72 700 Td (a) Tj /Span << /ActualText <FEFF00660066> >> BDC (x) Tj EMC (b) Tj ET", "affb")]
        [InlineData("BT /F1 12 Tf 72 700 Td /Span << /ActualText (\\200 x) >> BDC (x) Tj EMC ET", "\u2022 x")]
        [InlineData("/G1 gs BT 72 700 Td (gs) Tj ET", "gs")]
        [InlineData("Q Q BT /F1 12 Tf 72 700 Td (ok) Tj ET EMC", "ok")]
        [InlineData("BT /F1 12 Tf 1e9999 99999999999999999999999999999999 Td (x) Tj ET BT /F1 12 Tf 9 9 Td (ok) Tj ET", "ok")]
        public void InterpretsOperators(string content, string expected)
        {
            Open(content).ExtractText(0).Should().Be(expected);
        }

        [Fact]
        public void AppliesAllTransformations()
        {
            var text = Open("q 2 0 0 2 10 20 cm BT /F1 1 Tf 50 Tz 6 0 0 6 20 30 Tm (ab) Tj ET Q").ExtractPositionedText(0)[0];

            text.X.Should().BeApproximately(50, 0.001);
            text.Y.Should().BeApproximately(80, 0.001);
            text.FontSize.Should().BeApproximately(12, 0.001);
            // Both letters are 556 units wide, at half the horizontal scale.
            text.Width.Should().BeApproximately(2 * 0.556 * 12 / 2, 0.01);
        }

        [Fact]
        public void ReadsRotatedTextAndPages()
        {
            const string content = "BT /F1 12 Tf 0 1 -1 0 100 50 Tm (one two) Tj ET BT /F1 12 Tf 0 1 -1 0 115 50 Tm (three) Tj ET";
            var upright = Open(content).ExtractLines(0);

            upright.Select(line => line.GetText()).Should().Equal("one two", "three");
            upright[0].Angle.Should().Be(90);
            upright[0].X.Should().BeApproximately(100, 0.001);

            // The same text on a page that is turned clockwise reads horizontally.
            var turned = Open(content, page: "/Rotate 90").ExtractLines(0);
            turned.Select(line => line.GetText()).Should().Equal("one two", "three");
            turned[0].Angle.Should().Be(0);
            turned[0].X.Should().BeApproximately(50, 0.001);
            turned[0].Y.Should().BeApproximately(500, 0.001);
        }

        [Fact]
        public void FontStylesSplitALine()
        {
            var runs = Open(
                "BT /F1 12 Tf 72 700 Td (plain ) Tj /F2 12 Tf (styled) Tj ET",
                "/F2 << /Type /Font /Subtype /Type1 /BaseFont /ABCDEF+Times-BoldItalic >>").ExtractPositionedText(0);

            runs.Select(run => run.Text).Should().Equal("plain", "styled");
            runs.Select(run => run.IsBold).Should().Equal(false, true);
            runs.Select(run => run.IsItalic).Should().Equal(false, true);
            runs.Select(run => run.HasSpaceBefore).Should().Equal(false, true);
            runs[1].FontName.Should().Be("Times-BoldItalic");
        }

        [Theory]
        [InlineData("/Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding", "43 61 66 E9 80 93", "Café\u20AC\u201C")]
        [InlineData("/Subtype /Type1 /BaseFont /Helvetica /Encoding /MacRomanEncoding", "43 61 66 8E DB D2", "Café¤\u201C")]
        [InlineData("/Subtype /Type1 /BaseFont /Helvetica", "27 60 AE AF C1", "\u2019\u2018fifl`")]
        [InlineData("/Subtype /Type1 /BaseFont /Helvetica /Encoding << /BaseEncoding /WinAnsiEncoding /Differences " +
            "[1 /Euro /f_f_i /uni0416 /u1F600 65 /Agrave /a.sc] >>", "01 02 03 04 41 42 43", "\u20ACffi\u0416\U0001F600ÀaC")]
        [InlineData("/Subtype /Type1 /BaseFont /Helvetica /Encoding << /Differences [65 /g123] >>", "41 42", "\uFFFDB")]
        [InlineData("/Subtype /Type1 /BaseFont /Symbol", "61 62 A5", "\u03B1\u03B2\u221E")]
        [InlineData("/Subtype /Type1 /BaseFont /ZapfDingbats", "34", "\u2714")]
        [InlineData("/Subtype /Type3 /FontBBox [0 0 1 1] /FontMatrix [1 0 0 1 0 0] /FirstChar 97 /LastChar 97 /Widths [1] " +
            "/CharProcs << >> /Encoding << /Differences [97 /B] >>", "61 61", "BB")]
        public void DecodesSimpleFonts(string font, string codes, string expected)
        {
            Open($"BT /F2 12 Tf 72 700 Td <{codes}> Tj ET", $"/F2 << /Type /Font {font} >>").ExtractText(0).Should().Be(expected);
        }

        [Fact]
        public void ToUnicodeComesBeforeTheEncoding()
        {
            const string font = "/F2 << /Type /Font /Subtype /TrueType /BaseFont /X /Encoding /WinAnsiEncoding /ToUnicode 10 0 R >>";
            const string content = "BT /F2 12 Tf 72 700 Td (ABC) Tj ET";
            var map = Stream("1 begincodespacerange <00> <FF> endcodespacerange 2 beginbfchar <41> <0416> <42> <FB01> endbfchar");

            Open(content, font, objects: (10, map)).ExtractText(0).Should().Be("\u0416fiC");
            // A damaged map is not used.
            Open(content, font, objects: (10, Stream("not compressed", "/Filter /Unknown"))).ExtractText(0).Should().Be("ABC");
        }

        [Fact]
        public void ReadsCompositeFonts()
        {
            var text = Open(
                "BT /F2 10 Tf 72 700 Td <00010002000500090003> Tj ET",
                "/F2 << /Type /Font /Subtype /Type0 /BaseFont /ABCDEF+Noto /Encoding /Identity-H /DescendantFonts [<< /Type /Font " +
                "/Subtype /CIDFontType2 /BaseFont /Noto /DW 500 /W [1 [250 750] 5 6 1000] >>] /ToUnicode 10 0 R >>",
                objects: (10, Stream("1 begincodespacerange <0000> <FFFF> endcodespacerange 1 beginbfrange <0001> <0006> <3042> endbfrange")))
                .ExtractPositionedText(0)[0];

            // Code 9 has no text, but its width counts.
            text.Text.Should().Be("\u3042\u3043\u3046\uFFFD\u3044");
            text.Width.Should().BeApproximately(2.5 + 7.5 + 10 + 5 + 5, 0.001);
            text.FontName.Should().Be("Noto");
        }

        [Fact]
        public void ReadsVerticalWriting()
        {
            Open("BT /F2 10 Tf 200 700 Td <304230443046> Tj -20 0 Td <30483 04A> Tj ET", CompositeFont("/UniJIS-UTF16-V"))
                .ExtractText(0).Should().Be("\u3042\u3044\u3046\n\u3048\u304A");
        }

        [Fact]
        public void CharactersWithoutATableAreReported()
        {
            const string content = "BT /F2 10 Tf 72 700 Td <0342> Tj ET";
            const string japan = "/CIDSystemInfo << /Registry (Adobe) /Ordering (Japan1) /Supplement 2 >>";
            var map = Stream("1 begincodespacerange <0000> <FFFF> endcodespacerange 1 beginbfchar <0342> <3042> endbfchar");

            Open(content, CompositeFont("/Identity-H /ToUnicode 10 0 R", japan), objects: (10, map)).ExtractText(0).Should().Be("\u3042");
            // Nothing is known about these codes, so that they are marked as unknown.
            Open(content, CompositeFont("/Identity-H")).ExtractText(0).Should().Be("\uFFFD");

            Open(content, CompositeFont("/Identity-H", japan)).Invoking(e => e.ExtractText(0))
                .Should().Throw<ParserException>().WithMessage("*Adobe-Japan1*");
            Open(content, CompositeFont("/GBK-EUC-H")).Invoking(e => e.ExtractText(0))
                .Should().Throw<ParserException>().WithMessage("*GBK-EUC-H*");
        }

        [Fact]
        public void ReadsForms()
        {
            var extractor = Open(
                "BT /F1 12 Tf 72 700 Td (page) Tj /X1 Do ( goes on) Tj ET",
                resources: "/XObject << /X1 20 0 R /X2 21 0 R >>",
                objects: new[]
                {
                    // Without resources the form uses those of the page.
                    (20, Stream("BT /F1 10 Tf 0 0 Td (outer) Tj ET /X2 Do", Form + " /Matrix [2 0 0 2 72 600]")),
                    (21, Stream("BT /F9 10 Tf 0 -20 Td (A) Tj ET",
                        Form + " /Resources << /Font << /F9 << /Type /Font /Subtype /Type1 /BaseFont /Symbol >> >> >>"))
                });

            extractor.ExtractText(0).Should().Be("page goes on\nouter\n\u0391");
            var runs = extractor.ExtractPositionedText(0);
            runs[1].FontSize.Should().BeApproximately(20, 0.001);
            runs[2].Y.Should().BeApproximately(560, 0.001);
        }

        [Fact]
        public void FormsThatDrawThemselvesOrMultiplyAreStopped()
        {
            Open("/X1 Do", resources: "/XObject << /X1 20 0 R /X2 21 0 R >>", objects: new[]
            {
                (20, Stream("BT /F1 9 Tf 9 90 Td (a) Tj ET /X2 Do", Form)),
                (21, Stream("BT /F1 9 Tf 9 50 Td (b) Tj ET /X1 Do /X2 Do", Form))
            }).ExtractText(0).Should().Be("a\nb");

            var names = string.Concat(Enumerable.Range(0, 15).Select(i => $"/X{i} {20 + i} 0 R "));
            var forms = Enumerable.Range(0, 15).Select(i => (20 + i, Stream(Repeat($"/X{i + 1} Do ", 200), Form))).ToArray();
            Open("/X0 Do", resources: $"/XObject << {names} >>", objects: forms).Invoking(e => e.ExtractText(0))
                .Should().Throw<ParserException>();
        }

        [Fact]
        public void ReadsInheritedResourcesAndContentArrays()
        {
            TextExtractor.FromBytes(Build(
                (1, "<< /Type /Catalog /Pages 2 0 R >>"),
                (2, "<< /Type /Pages /Kids [3 0 R] /Count 1 /MediaBox [0 0 600 800] /Resources 6 0 R >>"),
                (3, "<< /Type /Page /Parent 2 0 R /Contents [4 0 R 5 0 R] >>"),
                (4, Stream("BT /F1 12 Tf 72 700")),
                (5, Stream("Td (split) Tj ET")),
                (6, "<< /Font 7 0 R >>"),
                (7, "<< /F1 8 0 R >>"),
                (8, "<< /Type /Font /Subtype /Type1 /BaseFont /Symbol >>")))
                .ExtractText(0).Should().Be("\u03C3\u03C0\u03BB\u03B9\u03C4");
        }

        [Fact]
        public void ArticleColumnsAreReadOneAfterTheOther()
        {
            const string title = "A title that reaches over both of the columns on this page";
            var content = new StringBuilder($"BT /F1 16 Tf 50 750 Td ({title}) Tj ET ");
            for (var i = 0; i < 8; i++)
            {
                content.Append($"BT /F1 11 Tf 50 {700 - 14 * i} Td (Line {i} of the left column of the article) Tj ET ");
                content.Append($"BT /F1 11 Tf 320 {700 - 14 * i} Td (Line {i} of the right column of the article) Tj ET ");
            }
            var expected = new[] { "left", "right" }
                .SelectMany(side => Enumerable.Range(0, 8).Select(i => $"Line {i} of the {side} column of the article"));
            var extractor = Open(content.ToString());

            extractor.ExtractText(0).Should().Be(title + "\n" + string.Join("\n", expected));
            extractor.ExtractLines(0).Select(line => line.BlockNumber).Distinct().Should().Equal(0, 1, 2);
        }

        [Fact]
        public void FindsTables()
        {
            // Left, right and center aligned columns. "Qty" does not overlap "2".
            var rows = new[]
            {
                new[] { (50, "Item"), (200, "Qty"), (300, "Price"), (400, "Note") },
                new[] { (50, "Widget with a long name"), (222, "2"), (305, "10.50") },
                new[] { (50, "Gadget"), (208, "100"), (290, "1,250.00"), (405, "ok") },
                new[] { (50, "Total of all items above"), (284, "12,500.00") }
            };
            var content = new StringBuilder("BT /F1 11 Tf 50 750 Td (A paragraph before the table that is quite long and has no gaps) Tj ET ");
            for (var i = 0; i < rows.Length; i++)
            {
                foreach (var (x, text) in rows[i])
                    content.Append($"BT /F1 11 Tf {x} {700 - 20 * i} Td ({text}) Tj ET ");
            }
            content.Append("BT /F1 11 Tf 50 600 Td (After) Tj ET");

            var blocks = Open(content.ToString()).ExtractBlocks(0);

            blocks.Should().HaveCount(3);
            blocks[0].Should().BeOfType<TextLine>();
            var table = blocks[1].Should().BeOfType<TextTable>().Subject;
            table.GetText().Should().Be(
                "Item\tQty\tPrice\tNote\nWidget with a long name\t2\t10.50\t\nGadget\t100\t1,250.00\tok\n" +
                "Total of all items above\t\t12,500.00\t");
            table.GetCellText(2, 3).Should().Be("ok");
            table.GetCell(1, 3).Should().BeEmpty();
            table.Invoking(t => t.GetCell(4, 0)).Should().Throw<ArgumentOutOfRangeException>();
            table.Invoking(t => t.GetCell(0, 4)).Should().Throw<ArgumentOutOfRangeException>();
            blocks[2].GetText().Should().Be("After");
        }

        [Fact]
        public void TablesWithDifferentColumnsAreSeparated()
        {
            var content = new StringBuilder();
            var y = 700;
            foreach (var columns in new[] { new[] { 50, 200 }, new[] { 50, 200 }, new[] { 50, 90, 200, 240 }, new[] { 50, 90, 200, 240 } })
            {
                foreach (var x in columns)
                    content.Append($"BT /F1 11 Tf {x} {y} Td (Cell {(columns.Length == 2 ? "wide" : "x")}) Tj ET ");
                y -= 15;
            }

            Open(content.ToString()).ExtractBlocks(0).Cast<TextTable>().Select(table => table.ColumnCount).Should().Equal(2, 4);
        }

        [Fact]
        public void VeryLongTablesAreDivided()
        {
            // Comparing every row with all rows before it would take minutes.
            Open("BT /F1 12 Tf 50 700 Td " + Repeat("(a) Tj 200 0 Td (b) Tj -200 -15 Td ", 2500) + "ET")
                .ExtractBlocks(0).Cast<TextTable>().Select(table => table.RowCount).Should().Equal(2000, 500);
        }

        [Fact]
        public void OversizedPagesAreRefused()
        {
            Open("BT /F1 12 Tf (" + Repeat("a", 1_000_001) + ") Tj ET").Invoking(e => e.ExtractText(0))
                .Should().Throw<ParserException>().WithMessage("*too large*");
            Open("BT /F1 12 Tf (" + Repeat("a ", 100_002) + ") Tj ET").Invoking(e => e.ExtractText(0))
                .Should().Throw<ParserException>().WithMessage("*too many words*");

            // Each of these characters stands for 20,000 others.
            var map = Stream("1 begincodespacerange <00> <FF> endcodespacerange 1 beginbfchar <61> <" + Repeat("0041", 20_000) + "> endbfchar");
            Open("BT /F2 12 Tf (" + Repeat("a", 100_000) + ") Tj ET",
                    "/F2 << /Type /Font /Subtype /Type1 /BaseFont /X /ToUnicode 10 0 R >>", objects: (10, map))
                .Invoking(e => e.ExtractText(0)).Should().Throw<ParserException>().WithMessage("*too large*");
        }

        [Fact]
        public void EncryptedDocumentsNeedTheirPassword()
        {
            var document = PdfDocument.Create().AddPage(PageSize.A4());
            document.CurrentPage.AddText("Secret text", 50, 700);
            var pdf = new Encryptor().LoadContent(document.Render()).SetPasswords("open", "owner").Encrypt();

            TextExtractor.FromBytes(pdf, "open").ExtractText(0).Should().Be("Secret text");
            FluentActions.Invoking(() => TextExtractor.FromBytes(pdf)).Should().Throw<PdfException>();
        }

        [Fact]
        public void EmptyPagesHaveNoText()
        {
            var extractor = Open("");

            extractor.ExtractText(0).Should().BeEmpty();
            extractor.ExtractPositionedText(0).Should().BeEmpty();
            extractor.ExtractBlocks(0).Should().BeEmpty();
        }

        private static string Repeat(string text, int count) => new StringBuilder().Insert(0, text, count).ToString();

        private static string CompositeFont(string encoding, string descendant = "") =>
            $"/F2 << /Type /Font /Subtype /Type0 /BaseFont /K /Encoding {encoding} /DescendantFonts [<< /Type /Font " +
            $"/Subtype /CIDFontType0 /BaseFont /K {descendant} >>] >>";

        private static string Stream(string data, string entries = "") =>
            $"<< /Length {data.Length} {entries} >>\nstream\n{data}\nendstream";

        private static TextExtractor Open(
            string content, string fonts = "", string page = "", string resources = "", params (int, string)[] objects)
        {
            return TextExtractor.FromBytes(Build(new[]
            {
                (1, "<< /Type /Catalog /Pages 2 0 R >>"),
                (2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
                (3, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] {page} /Contents 4 0 R /Resources << /Font << " +
                    $"/F1 5 0 R {fonts} >> /ExtGState << /G1 << /Font [5 0 R 12] >> >> {resources} >> >>"),
                (4, Stream(content)),
                (5, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>")
            }.Concat(objects).ToArray()));
        }

        private static byte[] Build(params (int Number, string Value)[] objects)
        {
            var pdf = new StringBuilder("%PDF-1.7\n");
            var entries = new StringBuilder("xref\n0 1\n0000000000 65535 f \n");
            foreach (var (number, value) in objects)
            {
                entries.Append(CultureInfo.InvariantCulture, $"{number} 1\n{pdf.Length:D10} 00000 n \n");
                pdf.Append(CultureInfo.InvariantCulture, $"{number} 0 obj\n{value}\nendobj\n");
            }

            var start = pdf.Length;
            pdf.Append(entries).Append(CultureInfo.InvariantCulture,
                $"trailer\n<< /Size {objects.Max(item => item.Number) + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
            return pdf.ToString().Select(c => (byte)c).ToArray();
        }
    }
}
