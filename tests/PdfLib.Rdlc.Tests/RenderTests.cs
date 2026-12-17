using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using PdfLib.Layout;
using UglyToad.PdfPig;
using Xunit;

namespace PdfLib.Rdlc.Tests
{
    public class RenderTests
    {
        [Theory]
        [InlineData("2008/01")]
        [InlineData("2010/01")]
        [InlineData("2016/01")]
        public void Table_ShowsRowsAndTotals(string schema)
        {
            var rdlc = Sample.Table(schema: schema);
            if (schema != "2008/01") rdlc = Sample.Sectioned(rdlc);

            var text = Sample.Text(Sample.Render(rdlc, Sample.Data(3)));

            text.Should().Contain("Baris 2").And.Contain("2.000").And.Contain("6.000").And.Contain("Halaman 1 dari 1");
        }

        [Fact]
        public void LongTable_RepeatsHeaderAndNumbersPages()
        {
            var pages = Sample.Pages(Sample.Render(Sample.Table(), Sample.Data(300)));

            pages.Count.Should().BeGreaterThan(3);
            for (int i = 0; i < pages.Count; i++)
                pages[i].Should().Contain("Uraian").And.Contain($"Halaman {i + 1} dari {pages.Count}");
            string.Join(" ", pages).Should().Contain("Baris 1 ").And.Contain("Baris 300");
        }

        [Fact]
        public void GroupHeader_RepeatsOnlyForItsOwnGroup()
        {
            var pages = Sample.Pages(Sample.Render(Sample.Grouped(), Sample.Data(200)));

            pages.Count.Should().BeGreaterThan(3);
            pages[1].Should().StartWith("Judul G1").And.NotContain("Judul G0");
            pages.Last().Should().StartWith("Judul G0").And.NotContain("Judul G1");
        }

        [Fact]
        public void Cell_WrapsTextAndGrowsWithoutOverlap()
        {
            var longText = string.Join(" ", Enumerable.Repeat("panjang", 60)) + ";baris baru";
            var pdf = Sample.Render(Sample.Table(), Sample.Data(2, _ => longText));

            using var document = PdfDocument.Open(pdf);
            var words = document.GetPage(1).GetWords().ToList();
            var wrapped = words.Where(w => w.Text == "panjang").ToList();
            wrapped.Select(w => System.Math.Round(w.BoundingBox.Bottom)).Distinct().Count().Should().BeGreaterThan(4);
            // Column two is 8 cm wide and starts 4 cm from the left edge.
            wrapped.Max(w => w.BoundingBox.Right).Should().BeLessThan(12 * 72 / 2.54);
        }

        [Fact]
        public void UnicodeCharacters_SurviveExtraction()
        {
            var text = Sample.Text(Sample.Render(Sample.Table(), Sample.Data(1, _ => "a ≤ b ≥ c – d … (x)")));

            text.Should().Contain("≤").And.Contain("≥").And.Contain("–").And.Contain("…");
        }

        [Fact]
        public void SecondFallback_SuppliesCharactersTheFirstLacks()
        {
            var pdf = Sample.Render(Sample.Table(), Sample.Data(1, _ => "catatan\u207E"));

            Sample.Text(pdf).Should().Contain("\u207E");
            Encoding.Latin1.GetString(pdf).Should().Contain("SourceCodePro");
        }

        [Fact]
        public void InvisibleCharacters_DoNotStopTheReport()
        {
            var text = Sample.Text(Sample.Render(Sample.Table(), Sample.Data(1, _ => "satu\u200B\uFEFF\u00ADdua\u2028tiga")));

            text.Should().Contain("satudua").And.Contain("tiga");
        }

        [Fact]
        public void SpansFiltersSortingVisibilityAndStyleExpressions()
        {
            var pdf = Sample.Render(Sample.Features(), Sample.Data(3));

            var text = Sample.Text(pdf);
            text.Should().Contain("Judul lebar sekali").And.Contain("atas").And.Contain("bawah").And.NotContain("rahasia");
            // Row 1 is filtered out and the rest are sorted from large to small.
            text.Should().NotContain("Baris 1");
            text.IndexOf("Baris 3").Should().BeLessThan(text.IndexOf("Baris 2"));
            Encoding.Latin1.GetString(pdf).Should().Contain("Roboto-Bold");
        }

        [Fact]
        public void HtmlMarkup_IsRenderedAsStyledText()
        {
            var pdf = Sample.Render(Sample.Markup("<p>Satu <b>tebal</b> &amp; <i>miring</i></p><ul><li>butir</li></ul>"), Sample.Data(1));

            var text = Sample.Text(pdf);
            text.Should().Contain("Satu tebal & miring").And.Contain("butir").And.NotContain("<b>");
            Encoding.Latin1.GetString(pdf).Should().Contain("Roboto-Bold").And.Contain("Roboto-Italic");
        }

        private static (string Text, RdlcRenderResult Result) Marked(string rdlc, System.Data.DataTable data)
        {
            var output = new MemoryStream();
            var result = Sample.Load(rdlc).Render(output, new Dictionary<string, object> { ["Rows"] = data },
                new Dictionary<string, object?> { ["Date"] = "2026-01-31" },
                new RdlcRenderOptions(Sample.Fonts) { DataErrors = RdlcDataErrorHandling.Mark });
            return (Sample.Text(output.ToArray()), result);
        }

        [Fact]
        public void MarkedDataErrors_PrintMarkerAndReportRowWithoutValues()
        {
            var rdlc = Sample.Table(nameExpression: "=CDate(Fields!Name.Value)");
            var data = Sample.Data(3, i => i == 2 ? "rahasia-negara" : "2026-02-0" + i);

            var (text, result) = Marked(rdlc, data);

            text.Should().Contain("#Error").And.Contain("6.000");
            var warning = result.Warnings.Should().ContainSingle().Subject;
            (warning.ReportName, warning.Element, warning.DataSet, warning.Row).Should().Be(("sample.rdlc", "Textbox c2", "Rows", 2));
            warning.ToString().Should().Contain("CDate").And.NotContain("rahasia");
        }

        [Fact]
        public void MarkedMissingGlyph_DrawsBoxAndWarnsOnce()
        {
            var (text, result) = Marked(Sample.Table(), Sample.Data(1, _ => "a\uE123b"));

            text.Should().Contain("Jumlah").And.NotContain("\uE123");
            result.Warnings.Should().ContainSingle().Which.Reason.Should().Contain("U+E123");
        }

        [Fact]
        public void MarkedFailingTotal_IsMarkedWithoutStoppingTheReport()
        {
            var rdlc = Sample.Table().Replace("=Sum(Fields!Amount.Value)", "=Sum(Fields!Name.Value)");

            var (text, result) = Marked(rdlc, Sample.Data(3));

            text.Should().Contain("#Error").And.Contain("Baris 3");
            result.WarningCount.Should().Be(1);
            result.Warnings.Single().Row.Should().BeNull();
        }

        [Fact]
        public void StructuralProblems_ThrowEvenWhenMarking()
        {
            var act = () => Marked(Sample.Table(nameExpression: "=Fields!Nope.Value"), Sample.Data(1));

            act.Should().Throw<RdlcException>().WithMessage("*Nope*");
        }

        [Fact]
        public void DataErrors_ThrowByDefault()
        {
            var act = () => Sample.Render(Sample.Table(nameExpression: "=CDate(Fields!Name.Value)"), Sample.Data(1));

            act.Should().Throw<RdlcException>().WithMessage("sample.rdlc: Textbox c2:*");
        }

        [Fact]
        public void MissingGlyph_Throws()
        {
            var act = () => Sample.Render(Sample.Table(), Sample.Data(1, _ => "\uE123"));

            act.Should().Throw<RdlcException>().WithMessage("*U+E123*");
        }

        [Fact]
        public void Matrix_BuildsColumnsFromData()
        {
            var text = Sample.Text(Sample.Render(Sample.Matrix(), Sample.Data(6)));

            text.Should().Contain("Kelompok").And.Contain("T2025").And.Contain("T2026").And.Contain("T2027");
            // Group G1 in 2026 holds row 1 only.
            text.Should().Contain("1000");
        }

        [Fact]
        public void RowNumberOfNothing_CountsAcrossTheWholeRegion()
        {
            var rdlc = Sample.Table(nameExpression: "=\"nomor-\" & RowNumber(Nothing)");

            Sample.Text(Sample.Render(rdlc, Sample.Data(3))).Should().Contain("nomor-1").And.Contain("nomor-3");
        }

        [Theory]
        [InlineData("=Format(Parameters!Date.Value, \"dd MMMM yyyy\")", "31 Januari 2026")]
        [InlineData("=Switch(1 = 2, \"x\", True, UCase(Left(\"abcdef\", 3)))", "ABC")]
        [InlineData("=IIf(String.IsNullOrEmpty(\"\") And Not False, FormatNumber(1234.5, 1), \"\")", "1.234,5")]
        [InlineData("=Lookup(\"Baris 2\", Fields!Name.Value, Fields!Amount.Value, \"Rows\")", "2000")]
        [InlineData("=Year(DateAdd(\"m\", 1, CDate(\"2026-12-15\")))", "2027")]
        [InlineData("=string.Format(\"{0:dd/MM/yyyy}\", Parameters!Date.Value)", "31/01/2026")]
        [InlineData("=Convert.ToString(2 + 3) & \"pt\"", "5pt")]
        public void Expressions_Evaluate(string expression, string expected)
        {
            Sample.Text(Sample.Render(Sample.Body(Sample.Textbox(expression)), Sample.Data(3))).Should().Contain(expected);
        }

        [Fact]
        public void DataIsPrintedLiterally()
        {
            var text = Sample.Text(Sample.Render(Sample.Table(), Sample.Data(1, _ => "=Sum(Fields!Amount.Value)")));

            text.Should().Contain("=Sum(Fields!Amount.Value)");
        }

        [Fact]
        public void ObjectsAndDictionaries_WorkAsDataSources()
        {
            var objects = new[] { new { Group = "a", Name = "dari objek", Year = 2026, Amount = 5m } };
            var maps = new[] { new Dictionary<string, object?> { ["Name"] = "dari kamus", ["Amount"] = 7 } };

            Sample.Text(Sample.Render(Sample.Table(), objects)).Should().Contain("dari objek");
            Sample.Text(Sample.Render(Sample.Table(), maps)).Should().Contain("dari kamus");
        }

        [Fact]
        public void Image_IsEmbeddedWithTransparency()
        {
            var pdf = Sample.Render(Sample.Image(), Sample.Data(1));

            Encoding.Latin1.GetString(pdf).Should().Contain("/SMask");
            using var document = PdfDocument.Open(pdf);
            var image = document.GetPage(1).GetImages().Single();
            image.Bounds.Width.Should().BeApproximately(image.Bounds.Height, 0.1, "FitProportional keeps the ratio");
        }

        [Fact]
        public void WideReport_SplitsOrShrinks()
        {
            var wide = Sample.Table(firstWidth: "12cm");

            Sample.Pages(Sample.Render(wide, Sample.Data(3))).Should().HaveCount(2);
            var shrunk = Sample.Pages(Sample.Render(wide, Sample.Data(3), configure: o => o.Overflow = RdlcOverflow.ShrinkToFit));
            shrunk.Should().HaveCount(1);
            shrunk[0].Should().Contain("Jumlah").And.Contain("Baris 3");
        }

        [Fact]
        public void CustomCode_UsesRegisteredFunction()
        {
            var rdlc = Sample.Body(Sample.Textbox("=Code.Twice(\"ha\")"));
            var functions = new RdlcFunctions().Add("Twice", args => "" + args[0] + args[0]);

            Sample.Text(Sample.Render(rdlc, Sample.Data(1), functions)).Should().Contain("haha");
            var act = () => Sample.Load(rdlc);
            act.Should().Throw<RdlcException>().WithMessage("sample.rdlc: Textbox text: *Code.Twice*");
        }

        [Theory]
        [InlineData("<Chart Name=\"c1\"/>", "*Chart c1*not supported*")]
        [InlineData("<Subreport Name=\"s1\"/>", "*Subreport s1*not supported*")]
        public void UnsupportedItems_AreNamed(string item, string message)
        {
            var act = () => Sample.Load(Sample.Body(item));

            act.Should().Throw<RdlcException>().WithMessage(message);
        }

        [Fact]
        public void UnsupportedFunction_IsReportedAtLoad()
        {
            var act = () => Sample.Load(Sample.Body(Sample.Textbox("=System.IO.File.ReadAllText(\"/etc/hosts\")")));

            act.Should().Throw<RdlcException>().WithMessage("*Textbox text*not supported*");
        }

        [Fact]
        public void DocumentTypeDefinitions_AreRejected()
        {
            var rdlc = Sample.Body("").Replace("<Report ",
                "<!DOCTYPE Report [<!ENTITY x SYSTEM \"file:///etc/hosts\">]><Report ");
            var act = () => Sample.Load(rdlc);

            act.Should().Throw<RdlcException>().WithMessage("*DTD*");
        }

        [Fact]
        public void OneReport_RendersInParallel()
        {
            var report = Sample.Load(Sample.Table());
            var data = Sample.Data(120);
            var expected = Sample.Text(Sample.Render(report, data));

            Parallel.For(0, 24, _ => Sample.Text(Sample.Render(report, data)).Should().Be(expected));
        }

        [Fact]
        public void Canvas_HandlesLargeAndCustomPageSizes()
        {
            var output = new MemoryStream();
            using (var document = new PdfDocumentStream(output, Sample.Fonts))
            {
                var page = document.NewPage(750 * 72 / 25.4, 1500 * 72 / 25.4);
                var style = new PdfTextStyle { Family = "Roboto", Bold = true };
                page.DrawText(PdfTextBlock.Create(Sample.Fonts, new[] { new PdfParagraph("besar", style) }, 200), 10, 10, 200);
            }

            using var pdf = PdfDocument.Open(output.ToArray());
            pdf.GetPage(1).Height.Should().BeApproximately(4251.97, 0.1);
            pdf.GetPage(1).Text.Should().Be("besar");
        }
    }
}
