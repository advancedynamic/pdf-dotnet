using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FluentAssertions;
using PdfLib.Conversion;
using PdfLib.Document;
using PdfLib.Exception;
using PdfLib.Extraction;
using PdfLib.Font;
using PdfLib.Page;
using Xunit;
using static PdfLib.Tests.Conversion.OfficeFile;

namespace PdfLib.Tests.Conversion
{
    public class DocxToPdfTests
    {
        [Fact]
        public void TextZeroIsKept() => Read(P("before") + P("0") + P("after")).Should().Equal("before|0|after");

        [Fact]
        public void PageBreaks()
        {
            const string inside = "<w:p><w:r><w:t>two</w:t></w:r><w:r><w:br w:type=\"page\"/></w:r><w:r><w:t>three</w:t></w:r></w:p>";
            const string before = "<w:p><w:pPr><w:pageBreakBefore/></w:pPr><w:r><w:t>two</w:t></w:r></w:p>";

            Read(P("one") + inside + P("four")).Should().Equal("one|two", "three|four");
            Read(P("one") + before).Should().Equal("one", "two");
        }

        [Fact]
        public void HyperlinksTabsAndLineBreaks()
        {
            var pdf = Convert(
                "<w:p><w:r><w:t xml:space=\"preserve\">See </w:t></w:r><w:hyperlink><w:r><w:t>LINK</w:t></w:r></w:hyperlink>" +
                "<w:r><w:t>a</w:t><w:tab/><w:t>b</w:t><w:br/><w:t>c</w:t></w:r></w:p>");

            DrawnText.ReadStrings(pdf).Should().Equal("See |LINK|a|b|c");
            DrawnText.Find(pdf, "b").X.Should().BeGreaterThan(DrawnText.Find(pdf, "a").X + 8);
            DrawnText.Find(pdf, "c").Y.Should().BeLessThan(DrawnText.Find(pdf, "b").Y);
            DrawnText.Find(pdf, "c").X.Should().Be(DrawnText.Find(pdf, "See").X);
        }

        [Fact]
        public void InsertedTextIsKeptAndDeletedTextIsNot() => Read(
            "<w:p><w:ins><w:r><w:t>new</w:t></w:r></w:ins><w:del><w:r><w:delText>old</w:delText></w:r></w:del></w:p>").Should().Equal("new");

        [Fact]
        public void SelectedPagesAreThoseOfTheResult()
        {
            var file = Docx(string.Concat(Enumerable.Range(1, 120).Select(i => P($"para {i}."))));
            var all = DrawnText.ReadStrings(new DocxToPdfConverter().ConvertToDocument(file));
            string[] Select(int page) =>
                DrawnText.ReadStrings(new DocxToPdfConverter(new DocxToPdfOptions { Pages = new[] { page } }).ConvertToDocument(file));

            string.Join("|", all).Split(new[] { "para" }, StringSplitOptions.None).Should().HaveCount(121);
            Select(2).Should().Equal(all[1]);
            ((Func<string[]>)(() => Select(99))).Should().Throw<ArgumentException>();
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-4")]
        [InlineData("x")]
        [InlineData("1e300")]
        [InlineData("999999999999")]
        public void UnusualFontSizes(string size) => string.Concat(
            Read($"<w:p><w:r><w:rPr><w:sz w:val=\"{size}\"/></w:rPr><w:t>hi</w:t></w:r></w:p>")).Replace("|", "").Should().Be("hi");

        [Fact]
        public void FormatsFromRunsAndStyles()
        {
            var pdf = Convert(
                "<w:p><w:pPr><w:pStyle w:val=\"Derived\"/></w:pPr><w:r><w:t>styled</w:t></w:r>" +
                "<w:r><w:rPr><w:b w:val=\"0\"/></w:rPr><w:t>normal</w:t></w:r></w:p>" +
                "<w:p><w:pPr><w:pStyle w:val=\"LoopA\"/></w:pPr><w:r><w:t>loop</w:t></w:r></w:p>",
                "<w:style w:type=\"paragraph\" w:styleId=\"Base\"><w:rPr><w:b/><w:color w:val=\"FF0000\"/></w:rPr></w:style>" +
                "<w:style w:type=\"paragraph\" w:styleId=\"Derived\"><w:basedOn w:val=\"Base\"/><w:rPr><w:sz w:val=\"40\"/></w:rPr></w:style>" +
                "<w:style w:type=\"paragraph\" w:styleId=\"LoopA\"><w:basedOn w:val=\"LoopB\"/></w:style>" +
                "<w:style w:type=\"paragraph\" w:styleId=\"LoopB\"><w:basedOn w:val=\"LoopA\"/><w:rPr><w:i/></w:rPr></w:style>");

            var styled = DrawnText.Find(pdf, "styled");
            (styled.Font, styled.Size).Should().Be(("Helvetica-Bold", 20));
            styled.Color.Should().StartWith("1.0000 0.0000 0.0");
            DrawnText.Find(pdf, "normal").Font.Should().Be("Helvetica");
            DrawnText.Find(pdf, "loop").Font.Should().Be("Helvetica-Oblique");
        }

        [Fact]
        public void RaisedText()
        {
            var pdf = Convert("<w:p><w:r><w:t>x</w:t></w:r><w:r><w:rPr><w:position w:val=\"8\"/></w:rPr><w:t>2</w:t></w:r></w:p>");

            (DrawnText.Find(pdf, "2").Y - DrawnText.Find(pdf, "x").Y).Should().BeApproximately(4, 0.01);
        }

        [Fact]
        public void NumberedList()
        {
            string Item(string text, int level = 0) =>
                $"<w:p><w:pPr><w:numPr><w:ilvl w:val=\"{level}\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr><w:r><w:t>{text}</w:t></w:r></w:p>";
            string Level(int number, string format) =>
                $"<w:lvl w:ilvl=\"{number}\"><w:start w:val=\"1\"/><w:numFmt w:val=\"{format}\"/><w:lvlText w:val=\"%{number + 1}.\"/></w:lvl>";
            var file = Docx(Item("one") + Item("sub", 1) + Item("two"), "",
                ("word/numbering.xml", Numbering(
                    $"<w:abstractNum w:abstractNumId=\"0\">{Level(0, "decimal")}{Level(1, "lowerLetter")}</w:abstractNum>" +
                    "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>")),
                ("word/_rels/document.xml.rels", Relationships("rId1|numbering|numbering.xml")));

            DrawnText.ReadStrings(new DocxToPdfConverter().ConvertToDocument(file)).Should().Equal("1.|one|a.|sub|2.|two");
        }

        [Fact]
        public void TableWithMergedCells()
        {
            string Cell(string text, string properties = "") => $"<w:tc><w:tcPr>{properties}</w:tcPr>{P(text)}</w:tc>";
            var pdf = Convert(
                $"<w:tbl><w:tr>{Cell("tall", "<w:vMerge w:val=\"restart\"/>")}{Cell("wide", "<w:gridSpan w:val=\"2\"/>")}</w:tr>" +
                $"<w:tr>{Cell("", "<w:vMerge/>")}{Cell("b")}{Cell("c")}</w:tr></w:tbl>");

            DrawnText.Find(pdf, "b").X.Should().Be(DrawnText.Find(pdf, "wide").X);
            DrawnText.Find(pdf, "c").Y.Should().Be(DrawnText.Find(pdf, "b").Y);
            DrawnText.Find(pdf, "c").X.Should().BeGreaterThan(DrawnText.Find(pdf, "b").X);
        }

        [Fact]
        public void PicturesComeFromTheRelationship()
        {
            string Drawing(string id) =>
                "<w:p><w:r><w:drawing><wp:inline xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\">" +
                "<wp:extent cx=\"1270000\" cy=\"635000\"/><a:graphic xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">" +
                $"<a:graphicData><a:blip r:embed=\"{id}\"/></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>";
            var converter = new DocxToPdfConverter();
            var pdf = converter.ConvertToDocument(Docx(Drawing("rId5") + Drawing("rId6"), "",
                ("word/media/x.png", Png), ("word/media/y.emf", "EMF"),
                ("word/_rels/document.xml.rels", Relationships("rId5|image|media/x.png", "rId6|image|media/y.emf"))));

            pdf.Pages[0].GetContent().Should().Contain("100.0000 0.0000 0.0000 50.0000 ");
            converter.Warnings.Should().ContainSingle().Which.Should().Contain("word/media/y.emf");
        }

        [Fact]
        public void RegisteredFontsAreUsed()
        {
            var file = Docx("<w:p><w:r><w:rPr><w:rFonts w:ascii=\"Corporate\"/></w:rPr><w:t>text</w:t></w:r></w:p>" + P("\u0141"));
            var converter = new DocxToPdfConverter();
            converter.RegisterFont("Corporate", Type1Font.Courier());

            DrawnText.Find(converter.ConvertToDocument(file), "text").Font.Should().Be("Courier");
            converter.Warnings.Should().ContainSingle();
        }

        private static string P(string text) => $"<w:p><w:r><w:t>{text}</w:t></w:r></w:p>";

        private static PdfDocument Convert(string body, string styles = "") => new DocxToPdfConverter().ConvertToDocument(Docx(body, styles));

        private static string[] Read(string body) => DrawnText.ReadStrings(Convert(body));
    }

    public class XlsxToPdfTests
    {
        [Fact]
        public void CellsWithoutReferences()
        {
            var pdf = Convert($"<row>{Cell("", "AA")}{Cell("", "BB")}</row><row>{Cell("", "CC")}</row>");

            DrawnText.Find(pdf, "BB").X.Should().BeGreaterThan(DrawnText.Find(pdf, "AA").X);
            DrawnText.Find(pdf, "CC").X.Should().Be(DrawnText.Find(pdf, "AA").X);
            DrawnText.Find(pdf, "CC").Y.Should().BeLessThan(DrawnText.Find(pdf, "AA").Y);
        }

        [Fact]
        public void LongCellsAreNotCut()
        {
            var text = "This cell has more than thirty characters " + string.Concat(Enumerable.Repeat("word ", 60)) + "END";
            var strings = DrawnText.ReadStrings(Convert($"<row r=\"1\">{Cell("A1", text)}{Cell("B1", "1234567890123456789012")}</row>"))[0];

            strings.Split(new[] { "word" }, StringSplitOptions.None).Should().HaveCount(61);
            strings.Should().Contain("END").And.Contain("1234567890123456789012");
        }

        [Fact]
        public void ManyColumnsContinueOnOtherPages()
        {
            var pdf = Convert($"<row>{string.Concat(Enumerable.Range(0, 40).Select(i => Cell("", $"value-{i}.")))}</row>");

            pdf.PageCount.Should().BeGreaterThan(1);
            string.Join("|", DrawnText.ReadStrings(pdf)).Split(new[] { "value-" }, StringSplitOptions.None).Should().HaveCount(41);
            DrawnText.Read(pdf).SelectMany(page => page).Should().OnlyContain(text => text.X < 792);
        }

        [Fact]
        public void SheetsComeFromTheRelationshipsInWorkbookOrder()
        {
            var file = Xlsx("",
                ("xl/workbook.xml", Workbook("<sheet name=\"Second\" sheetId=\"3\" r:id=\"rId3\"/><sheet name=\"First\" sheetId=\"1\" r:id=\"rId1\"/>")),
                ("xl/_rels/workbook.xml.rels", Relationships("rId1|worksheet|worksheets/sheet1.xml", "rId3|worksheet|/xl/worksheets/sheet3.xml")),
                ("xl/worksheets/sheet1.xml", Sheet($"<row>{Cell("A1", "ONE")}</row>")),
                ("xl/worksheets/sheet3.xml", Sheet($"<row>{Cell("A1", "THREE")}</row>")));
            string[] Read(params int[] sheets) =>
                DrawnText.ReadStrings(new XlsxToPdfConverter(new XlsxToPdfOptions { Sheets = sheets }).ConvertToDocument(file));

            Read(1, 2).Should().Equal("Second|THREE", "First|ONE");
            Read(2).Should().Equal("First|ONE");
            ((Func<string[]>)(() => Read(3))).Should().Throw<ArgumentException>();

            var together = new XlsxToPdfConverter(new XlsxToPdfOptions { SheetPerPage = false }).ConvertToDocument(file);
            DrawnText.ReadStrings(together).Should().Equal("Second|THREE|First|ONE");
        }

        [Fact]
        public void FarCellNeedsNoPagesForTheGap()
        {
            var pdf = Convert($"<row r=\"1\">{Cell("A1", "first")}</row><row r=\"1048576\">{Cell("XFD1048576", "last")}</row>");

            pdf.PageCount.Should().BeLessThanOrEqualTo(2);
            string.Join("|", DrawnText.ReadStrings(pdf)).Should().MatchRegex("first.*last");
        }

        [Theory]
        [InlineData("ZZZZZZZZZZZZZZZZZZZZ1")]
        [InlineData("XFE1")]
        [InlineData("A1048577")]
        [InlineData("A99999999999999999999")]
        public void InvalidReferencesAreRefused(string reference)
        {
            Action convert = () => Convert($"<row>{Cell(reference, "x")}</row>");

            convert.Should().Throw<ConversionException>();
        }

        [Fact]
        public void RichTextAndValueTypes()
        {
            var file = Xlsx(
                "<row><c t=\"inlineStr\"><is><r><t>RI</t></r><r><t>CH</t></r></is></c><c t=\"s\"><v>1</v></c>" +
                "<c t=\"b\"><v>1</v></c><c><v>0</v></c><c><f>A1</f><v>0.30000000000000004</v></c><c t=\"str\"><v>formula</v></c><c><f>B1</f></c></row>",
                ("xl/sharedStrings.xml", SharedStrings(
                    "<si><t>no</t></si><si><r><t>sha</t></r><r><t>red</t></r><rPh><t>hint</t></rPh></si>")));

            DrawnText.ReadStrings(new XlsxToPdfConverter().ConvertToDocument(file)).Should().Equal("Sheet|RICH|shared|TRUE|0|0.3|formula|=B1");
        }

        [Fact]
        public void DatesAndPercentages()
        {
            var file = Xlsx(
                "<row><c s=\"1\"><v>45292</v></c><c s=\"2\"><v>0.125</v></c><c s=\"3\"><v>45292.5</v></c><c s=\"0\"><v>45292</v></c>" +
                "<c s=\"4\"><v>1.005</v></c></row>",
                ("xl/styles.xml", XlsxStyles(
                    "<numFmts><numFmt numFmtId=\"164\" formatCode=\"dd/mm/yyyy hh:mm\"/></numFmts><cellXfs><xf numFmtId=\"0\"/>" +
                    "<xf numFmtId=\"14\"/><xf numFmtId=\"10\"/><xf numFmtId=\"164\"/><xf numFmtId=\"9\"/></cellXfs>")));

            DrawnText.ReadStrings(new XlsxToPdfConverter().ConvertToDocument(file))
                .Should().Equal("Sheet|2024-01-01|12.50%|2024-01-01 12:00|45292|101%");
        }

        [Fact]
        public void HeadersAndGridAreGray()
        {
            var pdf = new XlsxToPdfConverter(new XlsxToPdfOptions { ShowHeaders = true }).ConvertToDocument(Xlsx($"<row>{Cell("A1", "v")}</row>"));

            DrawnText.Find(pdf, "A").Color.Should().StartWith("0.5000 0.5000 0.5");
            DrawnText.Find(pdf, "v").Color.Should().StartWith("0.0000 0.0000 0.0");
            pdf.Pages[0].GetContent().Should().Contain("0.7800 0.7800 0.7800 RG");
        }

        private static string Cell(string reference, string text) =>
            $"<c{(reference.Length == 0 ? "" : $" r=\"{reference}\"")} t=\"inlineStr\"><is><t>{text}</t></is></c>";

        private static PdfDocument Convert(string rows) => new XlsxToPdfConverter().ConvertToDocument(Xlsx(rows));
    }

    /// <summary>Coordinates of texts are those of the slide: points from the lower left corner.</summary>
    public class PptxToPdfTests
    {
        private static readonly (string, object)[] LayoutParts =
        {
            ("ppt/slides/_rels/slide1.xml.rels", Relationships("rId1|slideLayout|../slideLayouts/slideLayout1.xml", "rId9|image|../media/i.png")),
            ("ppt/slideLayouts/_rels/slideLayout1.xml.rels", Relationships("rId1|slideMaster|../slideMasters/slideMaster1.xml")),
            ("ppt/slideMasters/_rels/slideMaster1.xml.rels", Relationships("rId1|theme|../theme/theme1.xml")),
            ("ppt/media/i.png", Png),
        };

        [Fact]
        public void SlidesComeFromTheRelationshipsInPresentationOrder()
        {
            var file = Pptx(new[] { Shape("first", 0, 0), Shape("second", 0, 0), Shape("0", 0, 0) });
            string[] Read(params int[] slides) =>
                DrawnText.ReadStrings(new PptxToPdfConverter(new PptxToPdfOptions { Slides = slides }).ConvertToDocument(file));

            DrawnText.ReadStrings(new PptxToPdfConverter().ConvertToDocument(file)).Should().Equal("first", "second", "0");
            Read(2).Should().Equal("second");
            ((Func<string[]>)(() => Read(4))).Should().Throw<ArgumentException>();
        }

        [Fact]
        public void PageAndScale()
        {
            // 960 x 540 points
            var file = Pptx(new[] { Shape("x", 0, 0) }, "<p:sldSz cx=\"12192000\" cy=\"6858000\"/>");

            var page = new PptxToPdfConverter().ConvertToDocument(file).Pages[0];
            (page.Size.Width, page.Size.Height).Should().Be((960, 540));
            page.GetContent().Should().Contain("1.0000 0.0000 0.0000 1.0000 0.0000 0.0000 cm\n0.0000 0.0000 960.0000 540.0000 re\nW\nn\n")
                .And.NotContain(" S\n");

            // Space for 720 x 540
            var options = new PptxToPdfOptions
            {
                UseSlideSize = false, PageSize = new PageSize(612, 792), MarginLeft = 36, MarginTop = 36, MarginRight = 36, MarginBottom = 36,
            };
            var document = new PptxToPdfConverter(options).ConvertToDocument(file);
            document.Pages[0].GetContent().Should().Contain("0.7500 0.0000 0.0000 0.7500 36.0000 103.5000 cm\n");
            DrawnText.ReadStrings(document).Should().Equal("x|1");
        }

        [Fact]
        public void PositionSizeAndColor()
        {
            var pdf = Convert(Shape("text", 100, 200, "<a:rPr sz=\"2400\" b=\"1\"><a:solidFill><a:srgbClr val=\"FF8000\"/></a:solidFill></a:rPr>"));
            var text = DrawnText.Find(pdf, "text");

            text.X.Should().BeApproximately(107.2, 0.01);
            text.Y.Should().BeApproximately(540 - 200 - 3.6 - 24, 6);
            (text.Font, text.Size).Should().Be(("Helvetica-Bold", 24));
            text.Color.Should().StartWith("1.0000 0.5020 0.0");
        }

        [Fact]
        public void InvalidValuesAreIgnored()
        {
            var pdf = Convert(Shape("text", 0, 0, "<a:rPr sz=\"-5\" baseline=\"x\"><a:solidFill><a:srgbClr val=\"zz(0)\"/></a:solidFill></a:rPr>"));

            DrawnText.Find(pdf, "text").Color.Should().StartWith("0.0000 0.0000 0.0");
        }

        [Fact]
        public void TextWrapsInsideItsShape()
        {
            var texts = DrawnText.Read(Convert(Shape(string.Join(" ", Enumerable.Repeat("word", 30)), 100, 100, "", 150)))[0];

            texts.Count.Should().BeGreaterThan(3);
            texts.Should().OnlyContain(text => Math.Abs(text.X - 107.2) < 0.01 && text.Text.Length < 30);
        }

        [Fact]
        public void PlaceholdersGetPositionAndFormatFromLayoutAndMaster()
        {
            var slide = Placeholder("Title text", "type=\"title\"") + Placeholder("Body text", "idx=\"1\"");
            var layout = Placeholder("CLICK", "type=\"title\"") + Placeholder("CLICK", "idx=\"1\"", Frame(50, 300, 600, 100));
            var master = Placeholder("CLICK", "type=\"title\"", Frame(50, 30, 600, 100)) + Placeholder("CLICK", "type=\"body\" idx=\"1\"") +
                Shape("LOGO", 600, 500);
            const string styles = "<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\"/><p:txStyles>" +
                "<p:titleStyle><a:lvl1pPr algn=\"ctr\"><a:defRPr sz=\"4000\"><a:solidFill><a:schemeClr val=\"accent1\"/></a:solidFill></a:defRPr></a:lvl1pPr></p:titleStyle>" +
                "<p:bodyStyle><a:lvl1pPr marL=\"254000\" indent=\"-254000\"><a:buChar char=\"x\"/><a:defRPr sz=\"2000\"/></a:lvl1pPr></p:bodyStyle></p:txStyles>";
            const string background = "<p:bg><p:bgPr><a:solidFill><a:schemeClr val=\"bg2\"/></a:solidFill></p:bgPr></p:bg>";
            var pdf = Convert(slide, LayoutParts.Concat(new (string, object)[]
            {
                ("ppt/slideLayouts/slideLayout1.xml", Slide(layout, "sldLayout")),
                ("ppt/slideMasters/slideMaster1.xml", Slide(master, "sldMaster", background, styles)),
                ("ppt/theme/theme1.xml", "<a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:themeElements><a:clrScheme>" +
                    "<a:lt2><a:srgbClr val=\"FFFF00\"/></a:lt2><a:accent1><a:srgbClr val=\"0000FF\"/></a:accent1></a:clrScheme></a:themeElements></a:theme>"),
            }).ToArray());

            DrawnText.ReadStrings(pdf).Should().Equal("LOGO|Title text|\u2022|Body text");
            var title = DrawnText.Find(pdf, "Title");
            title.Size.Should().Be(40);
            title.X.Should().BeGreaterThan(150);
            title.Y.Should().BeApproximately(470, 15);
            title.Color.Should().StartWith("0.0000 0.0000 1.0");
            var body = DrawnText.Find(pdf, "Body");
            body.Size.Should().Be(20);
            body.X.Should().BeApproximately(77.2, 0.01);
            body.Y.Should().BeApproximately(215, 15);
            pdf.Pages[0].GetContent().Should().Contain("1.0000 1.0000 0.0000 rg\n0.0000 0.0000 720.0000 540.0000 re");
        }

        [Fact]
        public void TextInClosedEllipse()
        {
            var pdf = Convert(Shape("round", 100, 0).Replace("</a:xfrm>",
                "</a:xfrm><a:prstGeom prst=\"ellipse\"/><a:ln><a:solidFill><a:srgbClr val=\"000000\"/></a:solidFill></a:ln>"));

            DrawnText.Find(pdf, "round").X.Should().BeApproximately(100 + 300 * 0.14645 + 7.2, 0.01);
            pdf.Pages[0].GetContent().Should().Contain(" c\nh\nS\n");
        }

        [Fact]
        public void GroupTransformation()
        {
            var group = "<p:grpSp><p:grpSpPr><a:xfrm><a:off x=\"1270000\" y=\"1270000\"/><a:ext cx=\"2540000\" cy=\"2540000\"/>" +
                $"<a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"1270000\" cy=\"1270000\"/></a:xfrm></p:grpSpPr>{Shape("inside", 50, 0)}</p:grpSp>";

            DrawnText.Find(Convert(group), "inside").X.Should().BeApproximately(207.2, 0.01);
        }

        [Fact]
        public void BreaksFieldsNumbersAndCapitals()
        {
            string Paragraph(string text) =>
                $"<a:p><a:pPr marL=\"254000\" indent=\"-254000\"><a:buAutoNum type=\"arabicPeriod\"/></a:pPr>{text}</a:p>";
            var shape = $"<p:sp><p:spPr>{Frame(0, 0, 500, 300)}</p:spPr><p:txBody><a:bodyPr/>" +
                Paragraph("<a:r><a:t>a</a:t></a:r><a:br/><a:r><a:rPr cap=\"all\"/><a:t>stra\u00DFe</a:t></a:r>") +
                Paragraph("<a:fld type=\"slidenum\"><a:t>99</a:t></a:fld>") + "</p:txBody></p:sp>";

            // Markers are drawn before the lines.
            DrawnText.ReadStrings(Convert(shape)).Should().Equal("1.|2.|a|STRASSE|1");
        }

        [Fact]
        public void TableCells()
        {
            string Cell(string text) => $"<a:tc><a:txBody><a:p><a:r><a:t>{text}</a:t></a:r></a:p></a:txBody></a:tc>";
            var pdf = Convert(
                "<p:graphicFrame><p:xfrm><a:off x=\"1270000\" y=\"0\"/><a:ext cx=\"2540000\" cy=\"1270000\"/></p:xfrm><a:graphic><a:graphicData><a:tbl>" +
                "<a:tblGrid><a:gridCol w=\"1270000\"/><a:gridCol w=\"1270000\"/></a:tblGrid>" +
                $"<a:tr h=\"635000\">{Cell("a")}{Cell("b")}</a:tr><a:tr h=\"635000\">{Cell("c")}{Cell("d")}</a:tr></a:tbl></a:graphicData></a:graphic></p:graphicFrame>");

            (DrawnText.Find(pdf, "b").X - DrawnText.Find(pdf, "a").X).Should().BeApproximately(100, 0.01);
            (DrawnText.Find(pdf, "b").Y - DrawnText.Find(pdf, "d").Y).Should().BeApproximately(50, 0.01);
        }

        [Fact]
        public void Pictures()
        {
            var picture = $"<p:pic><p:blipFill><a:blip r:embed=\"rId9\"/></p:blipFill><p:spPr>{Frame(10, 20, 100, 50)}</p:spPr></p:pic>";

            Convert(picture, LayoutParts).Pages[0].GetContent().Should().Contain("100.0000 0.0000 0.0000 50.0000 10.0000 470.0000 cm");
        }

        [Fact]
        public void BackgroundPictureIsBehindShapesOfTheMaster()
        {
            const string background = "<p:bg><p:bgPr><a:blipFill><a:blip r:embed=\"rId9\"/></a:blipFill></p:bgPr></p:bg>";
            var pdf = Convert("", LayoutParts.Concat(new (string, object)[]
            {
                ("ppt/slideMasters/slideMaster1.xml", Slide(Shape("LOGO", 0, 0), "sldMaster")),
                ("ppt/slideLayouts/slideLayout1.xml", Slide("", "sldLayout")),
                ("ppt/slides/slide1.xml", Slide(Shape("text", 0, 0), "sld", background)),
            }).ToArray());

            pdf.Pages[0].GetContent().Should().MatchRegex(@"(?s) Do\b.*LOGO.*text");
        }

        [Fact]
        public void ManyPlaceholdersAndShapes()
        {
            string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));
            var parts = LayoutParts.Concat(new (string, object)[]
            {
                ("ppt/slideMasters/slideMaster1.xml", Slide(Repeat("<p:sp/>", 50_000), "sldMaster")),
                ("ppt/slideLayouts/slideLayout1.xml", Slide(Repeat(Placeholder("x", "idx=\"2\""), 5000), "sldLayout")),
                ("ppt/slides/_rels/slide2.xml.rels", Relationships("rId1|slideLayout|../slideLayouts/slideLayout1.xml")),
            }).ToArray();

            var watch = Stopwatch.StartNew();
            Convert(Repeat(Placeholder("x", "idx=\"1\""), 5000), parts);
            watch.Elapsed.TotalSeconds.Should().BeLessThan(10);

            Action tooMany = () => new PptxToPdfConverter().ConvertToDocument(Pptx(new[] { "", "" }, "", parts));
            tooMany.Should().Throw<ConversionException>().WithMessage("*shapes*");
        }

        [Fact]
        public void SeveralSlidesOnAPage()
        {
            var file = Pptx(Enumerable.Range(1, 5).Select(number => Shape($"slide {number}", 0, 0)).ToArray());
            string[] Read(int count) => DrawnText.ReadStrings(
                new PptxToPdfConverter(new PptxToPdfOptions { SlidesPerPage = count, ShowSlideNumbers = false }).ConvertToDocument(file));

            Read(4).Should().Equal("slide 1|slide 2|slide 3|slide 4", "slide 5");
            ((Func<string[]>)(() => Read(3))).Should().Throw<ArgumentException>();
        }

        private static PdfDocument Convert(string shapes, params (string, object)[] parts) =>
            new PptxToPdfConverter().ConvertToDocument(Pptx(new[] { shapes }, "", parts));

        private static string Shape(string text, int x, int y, string format = "", int width = 300) =>
            $"<p:sp><p:spPr>{Frame(x, y, width, 50)}</p:spPr><p:txBody><a:bodyPr/><a:p><a:r>{format}<a:t>{text}</a:t></a:r></a:p></p:txBody></p:sp>";

        private static string Placeholder(string text, string attributes, string frame = "") =>
            $"<p:sp><p:nvSpPr><p:nvPr><p:ph {attributes}/></p:nvPr></p:nvSpPr><p:spPr>{frame}</p:spPr>" +
            $"<p:txBody><a:bodyPr/><a:p><a:r><a:t>{text}</a:t></a:r></a:p></p:txBody></p:sp>";

        private static string Frame(int x, int y, int width, int height) =>
            $"<a:xfrm><a:off x=\"{x * 12700}\" y=\"{y * 12700}\"/><a:ext cx=\"{width * 12700}\" cy=\"{height * 12700}\"/></a:xfrm>";
    }

    public class OfficeFontTests
    {
        private const string Text = "\u0141\u00F3d\u017A \u0416\u0443\u043A";

        public static IEnumerable<object[]> Files => new[]
        {
            new object[]
            {
                new DocxToPdfConverter(new DocxToPdfOptions { DefaultFontFamily = "Roboto" }),
                Docx($"<w:p><w:r><w:t>{Text}</w:t></w:r></w:p>"),
            },
            new object[]
            {
                new XlsxToPdfConverter(new XlsxToPdfOptions { DefaultFontFamily = "Roboto" }),
                Xlsx($"<row><c t=\"inlineStr\"><is><t>{Text}</t></is></c></row>"),
            },
            new object[]
            {
                new PptxToPdfConverter(new PptxToPdfOptions { UseSlideSize = false, DefaultFontFamily = "Roboto" }),
                Pptx(new[] { $"<p:sp><p:txBody><a:p><a:r><a:rPr><a:latin typeface=\"Roboto\"/></a:rPr><a:t>{Text}</a:t></a:r></a:p></p:txBody></p:sp>" }),
            },
        };

        [Theory]
        [MemberData(nameof(Files))]
        public void EmbeddedFontsHaveOtherCharacters(OfficeConverter converter, byte[] file)
        {
            converter.ConvertToDocument(file);
            converter.Warnings.Should().ContainSingle();

            converter.RegisterFont("Roboto", FontFactory.FromFile(Path.Combine(AppContext.BaseDirectory, "fonts", "Roboto-Regular.ttf")));
            TextExtractor.FromBytes(converter.Convert(file)).ExtractText(0).Should().Contain(Text);
            converter.Warnings.Should().BeEmpty();
        }
    }

    public class OfficeLimitsTests
    {
        private const string Paragraph = "<w:p><w:r><w:t>text</w:t></w:r></w:p>";

        public static IEnumerable<object[]> Doctypes => new[]
        {
            "<!DOCTYPE d [<!ENTITY e \"x\">]>",
            "<!DOCTYPE d [<!ENTITY a \"x\"><!ENTITY b \"&a;&a;\"><!ENTITY e \"&b;&b;\">]>",
            "<!DOCTYPE d [<!ENTITY % p \"<!ENTITY e 'x'>\"> %p;]>",
            "<?xml version=\"1.0\"?><!-- c --><!DOCTYPE d [<!ENTITY e SYSTEM \"file:///etc/hosts\">]>",
            "<!--" + new string('x', 20000) + "--><!DOCTYPE d [<!ENTITY e \"x\">]>",
            "<?xml version=\"1.0\" encoding=\"UTF-16\"?><!DOCTYPE d [<!ENTITY e \"x\">]>",
        }.Select(doctype => new object[] { doctype });

        [Theory]
        [MemberData(nameof(Doctypes))]
        public void DtdIsRefusedInEveryFormat(string doctype)
        {
            var xml = doctype + "<d><b>&e;</b></d>";
            object content = doctype.Contains("UTF-16") ? Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(xml)).ToArray() : xml;

            Refuses(new DocxToPdfConverter(), Write(("word/document.xml", content)), "*DTD*");
            Refuses(new PptxToPdfConverter(), Write(("ppt/presentation.xml", content)), "*DTD*");
            Refuses(new XlsxToPdfConverter(), Write(("xl/workbook.xml", content)), "*DTD*");
        }

        [Fact]
        public void DtdInSheetAndSharedStringsIsRefused()
        {
            const string doctype = "<!DOCTYPE d [<!ENTITY e \"x\">]>";
            const string cell = "<row><c t=\"s\"><v>0</v></c></row>";

            Refuses(new XlsxToPdfConverter(), Xlsx("", ("xl/worksheets/sheet1.xml", doctype + Sheet(cell))), "*DTD*");
            Refuses(new XlsxToPdfConverter(), Xlsx(cell, ("xl/sharedStrings.xml", doctype + SharedStrings("<si><t>&e;</t></si>"))), "*DTD*");
        }

        [Fact]
        public void LimitsAreChecked()
        {
            var file = Docx(string.Concat(Enumerable.Repeat("<w:p><w:r><w:br w:type=\"page\"/><w:t>text</w:t></w:r></w:p>", 20)));
            new DocxToPdfConverter().ConvertToDocument(file).PageCount.Should().BeGreaterThan(19);

            foreach (var limits in new[]
            {
                new OfficeLimits { MaxEntries = 1 }, new OfficeLimits { MaxEntryBytes = 500 }, new OfficeLimits { MaxTotalBytes = 500 },
                new OfficeLimits { MaxXmlNodes = 50 }, new OfficeLimits { MaxTextLength = 50 }, new OfficeLimits { MaxPages = 10 },
            })
            {
                Refuses(new DocxToPdfConverter(new DocxToPdfOptions { Limits = limits }), file);
            }

            var sheet = Xlsx("<row>" + string.Concat(Enumerable.Repeat("<c t=\"s\"><v>0</v></c>", 100)) + "</row>",
                ("xl/sharedStrings.xml", SharedStrings("<si><t>" + new string('x', 1000) + "</t></si>")));
            foreach (var limits in new[] { new OfficeLimits { MaxCells = 99 }, new OfficeLimits { MaxTextLength = 50_000 }, new OfficeLimits { MaxPages = 1 } })
                Refuses(new XlsxToPdfConverter(new XlsxToPdfOptions { Limits = limits }), sheet);

            var slides = Pptx(new[] { "<p:sp><p:txBody><a:p><a:r><a:t>first</a:t></a:r></a:p></p:txBody></p:sp>", "" });
            foreach (var limits in new[] { new OfficeLimits { MaxPages = 1 }, new OfficeLimits { MaxTextLength = 4 } })
                Refuses(new PptxToPdfConverter(new PptxToPdfOptions { Limits = limits }), slides);
        }

        [Fact]
        public void NumbersOfListsCountAsText()
        {
            var items = string.Concat(Enumerable.Repeat("<w:p><w:pPr><w:numPr><w:numId w:val=\"1\"/></w:numPr></w:pPr></w:p>", 1000));
            var pattern = string.Concat(Enumerable.Repeat("%1", 5000));
            var file = Docx(items, "",
                ("word/numbering.xml", Numbering(
                    $"<w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:lvlText w:val=\"{pattern}\"/></w:lvl></w:abstractNum>" +
                    "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>")),
                ("word/_rels/document.xml.rels", Relationships("rId1|numbering|numbering.xml")));

            Refuses(new DocxToPdfConverter(), file, "*too much text*");
        }

        [Fact]
        public void ZipBombIsRefusedWithoutReadingIt()
        {
            var file = Write(("word/document.xml", new string(' ', 60_000_000)));

            Refuses(new DocxToPdfConverter(), file, "*too large*");
        }

        [Fact]
        public void DeepNestingIsRefused()
        {
            // More than the XML reader allows, and less than that on a small stack.
            Refuses(new DocxToPdfConverter(), Docx(Nest(300)), "*nested*");

            System.Exception? error = null;
            var thread = new Thread(() => error = Record.Exception(() => new DocxToPdfConverter().ConvertToDocument(Docx(Nest(60)))), 200_000);
            thread.Start();
            thread.Join();
            if (error != null)
                error.Should().BeOfType<ConversionException>();

            static string Nest(int depth) => string.Concat(Enumerable.Repeat("<w:tbl><w:tr><w:tc>", depth / 3)) + Paragraph +
                string.Concat(Enumerable.Repeat("</w:tc></w:tr></w:tbl>", depth / 3));
        }

        [Fact]
        public void OtherFilesAreRefused()
        {
            foreach (var converter in new OfficeConverter[] { new DocxToPdfConverter(), new XlsxToPdfConverter(), new PptxToPdfConverter() })
            {
                Refuses(converter, Write(("other.xml", "<a/>")), "Invalid*");
                Refuses(converter, Encoding.ASCII.GetBytes("no archive"), "*not a valid*");
                ((Action)(() => converter.Convert(Array.Empty<byte>()))).Should().Throw<ArgumentException>();
                ((Action)(() => converter.ConvertFile("does-not-exist"))).Should().Throw<FileNotFoundException>();
            }
        }

        private static void Refuses(OfficeConverter converter, byte[] file, string message = "*") =>
            ((Action)(() => converter.ConvertToDocument(file))).Should().Throw<ConversionException>().WithMessage(message);
    }
}
