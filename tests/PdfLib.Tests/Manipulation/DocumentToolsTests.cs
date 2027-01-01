using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using FluentAssertions;
using PdfLib.Content.QrCode;
using PdfLib.Exception;
using PdfLib.Manipulation;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Security;
using Xunit;

namespace PdfLib.Tests.Manipulation
{
    /// <summary>Tools that change pages must keep the rest of a document.</summary>
    public class DocumentToolsTests
    {
        private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

        public static IEnumerable<object[]> Tools() => new[]
        {
            new object[] { "rotate", (Func<byte[], byte[]>)(pdf => new Rotator().LoadContent(pdf).RotatePage(1, 90).Apply().GetBytes()) },
            new object[] { "crop", (Func<byte[], byte[]>)(pdf => new Cropper().LoadContent(pdf).AddMargin(5).Apply().GetBytes()) },
            new object[] { "stamp", (Func<byte[], byte[]>)(pdf => new Stamper().LoadContent(pdf).AddPageNumbers().Apply().GetBytes()) },
            new object[] { "replace", (Func<byte[], byte[]>)(pdf =>
                new PlaceholderReplacer().LoadContent(pdf).ReplaceWithQrCode("{{QR}}", "x").Apply().GetBytes()) },
            new object[] { "optimize", (Func<byte[], byte[]>)(pdf =>
                new Optimizer().LoadContent(pdf).SetLevel(Optimizer.LevelMaximum).Optimize()) },
        };

        [Theory]
        [MemberData(nameof(Tools))]
        public void Everything_IsKept(string name, Func<byte[], byte[]> tool)
        {
            var parser = PdfParser.FromBytes(tool(Build(Objects())));

            parser.WasRepaired.Should().BeFalse(name);
            parser.GetPageCount().Should().Be(2);
            parser.GetMetadata()!.Title.Should().Be("Report");
            var catalog = parser.GetCatalog();
            catalog.GetName("PageMode").Should().Be("UseOutlines");
            var outline = Dictionary(parser, Dictionary(parser, catalog.Get("Outlines")).Get("First"));
            outline.GetString("Title").Should().Be("Chapter");
            outline.GetArray("Dest")![0].Should().Be(parser.GetPageReference(1));
            var field = Dictionary(parser, Dictionary(parser, parser.GetAcroForm()!.GetArray("Fields")![0]).GetArray("Kids")![0]);
            field.GetString("V").Should().Be("Alice");
            field.Get("P").Should().Be(parser.GetPageReference(0));
            Dictionary(parser, catalog.Get("StructTreeRoot")).GetName("Type").Should().Be("StructTreeRoot");
            parser.GetPage(0).GetInt("StructParents").Should().Be(0);
            parser.Resolve(parser.GetPage(0).GetArray("Annots")![0]).Should().BeSameAs(field);
        }

        [Theory]
        [MemberData(nameof(Tools))]
        public void SignedDocument_LosesItsSignatures(string name, Func<byte[], byte[]> tool)
        {
            using var key = RSA.Create(2048);
            using var certificate = new CertificateRequest("CN=Test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            var signed = new PdfSigner(certificate, "Signature").Sign(Build(Objects()));

            if (name == "optimize")
            {
                Action optimize = () => tool(signed);
                optimize.Should().Throw<SecurityException>();
                return;
            }

            var result = tool(signed);
            Latin1.GetString(result).Should().Contain("(Signature)").And.NotContain("/ByteRange").And.NotContain("/SigFlags");
            new SignatureValidator(result).ValidateAll().Should().BeEmpty();
        }

        [Fact]
        public void InheritedAttributes_AreUsed()
        {
            var pdf = Build(Objects());
            var cropper = new Cropper().LoadContent(pdf);
            cropper.GetMediaBox(1).Should().Equal(10, 20, 210, 320);
            new Rotator().LoadContent(pdf).GetPageRotation(2).Should().Be(270);

            cropper.CropTo(100, 100, 1, Cropper.PositionTopLeft).CropTo(1000, 50, 2);
            cropper.GetAllBoxes(1)["CropBox"].Should().Equal(10, 220, 110, 320);
            cropper.GetAllBoxes(2)["CropBox"].Should().Equal(new double[] { 10, 145, 210, 195 }, "a page ends at its MediaBox");
            Action empty = () => cropper.AddMargin(150);
            empty.Should().Throw<ArgumentException>();
        }

        [Theory]
        [InlineData("all", "1,2")]
        [InlineData("2-", "2")]
        [InlineData("odd", "1")]
        [InlineData("last", "2")]
        [InlineData("1, 2,9", "1,2")]
        [InlineData("2-1", null)]
        [InlineData("x", null)]
        public void PageRanges_AreUnderstood(string range, string? expected)
        {
            var rotator = new Rotator().LoadContent(Build(Objects()));
            Action rotate = () => rotator.RotatePages(90, range);
            if (expected == null)
            {
                rotate.Should().Throw<ArgumentException>();
                return;
            }

            rotate();
            string.Join(",", rotator.GetAllRotations().Keys.OrderBy(page => page)).Should().Be(expected);
        }

        [Fact]
        public void Stamp_DoesNotDisturbThePage()
        {
            var pdf = Build(Objects());
            var parser = PdfParser.FromBytes(new Stamper().LoadContent(pdf)
                .AddTextStamp("Preis (\u20AC)", new StampOptions { Pages = "first", Opacity = 0.5 })
                .AddWatermark("DRAFT", 0, 0.25).Apply().GetBytes());

            var content = Content(parser, 0);
            // The page leaves one saved state open and a changed matrix behind.
            var order = new[] { "/PdfLibG2 gs", "<4452414654> Tj\nET\nQ\nq\n", "{{QR}}", "ET\nQ\nQ\nq\n/PdfLibG1 gs", "<50726569732028802" + "9> Tj" }
                .Select(part => content.IndexOf(part, StringComparison.Ordinal)).ToArray();
            order.Should().BeInAscendingOrder().And.NotContain(-1);
            Content(parser, 1).Should().NotContain("50726569");

            var resources = Dictionary(parser, parser.GetPage(0).Get("Resources"));
            var fonts = Dictionary(parser, resources.Get("Font"));
            fonts.Keys.Should().BeEquivalentTo("F1", "PdfLibF1", "PdfLibF2");
            Dictionary(parser, fonts.Get("PdfLibF1")).GetName("BaseFont").Should().Be("Courier", "the page uses this name itself");
            var states = Dictionary(parser, resources.Get("ExtGState"));
            Dictionary(parser, states.Get("PdfLibG2")).GetNumber("ca").Should().Be(0.25);

            Action unknown = () => new Stamper().LoadContent(pdf).AddTextStamp("\u6F22");
            unknown.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void Placeholder_IsReplacedWhereItIsDrawn()
        {
            var pdf = Build(Objects());
            var result = new PlaceholderReplacer().LoadContent(pdf)
                .ReplaceWithQrCode("{{QR}}", "one", new QrCodeOptions { ModuleSize = 1, QuietZone = 0 }).Apply();

            var content = Content(PdfParser.FromBytes(result.GetBytes()), 0);

            content.Should().NotContain("{{QR}}").And.Contain("() Tj");
            // 2 * (30 + width of "AB" in Courier at 10 points) + 5, and 2 * 40 + 6
            var numbers = content.Substring(content.LastIndexOf("Q\n", content.IndexOf(" re", StringComparison.Ordinal), StringComparison.Ordinal))
                .Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var at = Array.IndexOf(numbers, "re");
            double.Parse(numbers[at - 4], CultureInfo.InvariantCulture).Should().BeApproximately(89, 0.01);
            Content(PdfParser.FromBytes(result.GetBytes()), 1).Should().Be("(Two) Tj");
        }

        [Fact]
        public void Optimizer_MergesOnlyEqualObjects()
        {
            var objects = Objects();
            objects[20] = objects[8];
            objects[7] = objects[7].Replace("8 0 R", "8 0 R /F3 20 0 R");
            objects[21] = "<</Unused (" + new string('x', 5000) + ")>>";
            objects[22] = "<</Unused true>>";
            var optimizer = new Optimizer().LoadContent(Build(objects)).SetLevel(Optimizer.LevelMaximum);

            var result = optimizer.Optimize();

            var statistics = optimizer.GetStatistics();
            statistics.DuplicatesRemoved.Should().Be(1);
            statistics.ObjectsRemoved.Should().BeGreaterThan(0);
            statistics.OptimizedSize.Should().Be(result.Length).And.BeLessThan(statistics.OriginalSize);
            var parser = PdfParser.FromBytes(result);
            var fonts = Dictionary(parser, Dictionary(parser, parser.GetPage(0).Get("Resources")).Get("Font"));
            fonts.Get("F1").Should().Be(fonts.Get("F3"));
            new Optimizer().LoadContent(result).Optimize().Should().Equal(result, "it cannot be made smaller");
        }

        private static SortedDictionary<int, string> Objects()
        {
            const string content = "q 2 0 0 2 5 6 cm BT /PdfLibF1 10 Tf 30 40 Td (AB) Tj ({{QR}}) Tj ET";
            return new SortedDictionary<int, string>
            {
                [1] = "<</Type /Catalog /Pages 2 0 R /Outlines 9 0 R /PageMode /UseOutlines /AcroForm <</Fields [11 0 R]>> /StructTreeRoot 13 0 R>>",
                [2] = "<</Type /Pages /Kids [3 0 R 5 0 R] /Count 2 /MediaBox [10 320 210 20] /Rotate -90 /Resources <</Font 7 0 R>>>>",
                [3] = "<</Type /Page /Parent 2 0 R /Contents 4 0 R /Rotate 0 /Annots [12 0 R] /StructParents 0>>",
                [4] = "<</Length " + content.Length + ">>\nstream\n" + content + "\nendstream",
                [5] = "<</Type /Page /Parent 2 0 R /Contents [6 0 R]>>",
                [6] = "<</Length 8>>\nstream\n(Two) Tj\nendstream",
                [7] = "<</F1 8 0 R /PdfLibF1 14 0 R>>",
                [8] = "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>",
                [9] = "<</Type /Outlines /First 10 0 R /Last 10 0 R /Count 1>>",
                [10] = "<</Title (Chapter) /Parent 9 0 R /Dest [5 0 R /Fit]>>",
                [11] = "<</T (person) /Kids [12 0 R]>>",
                [12] = "<</Type /Annot /Subtype /Widget /FT /Tx /T (name) /V (Alice) /Parent 11 0 R /P 3 0 R /Rect [0 0 9 9]>>",
                [13] = "<</Type /StructTreeRoot /K []>>",
                [14] = "<</Type /Font /Subtype /Type1 /BaseFont /Courier>>",
                [15] = "<</Title (Report)>>",
            };
        }

        private static byte[] Build(SortedDictionary<int, string> objects)
        {
            var pdf = new StringBuilder("%PDF-1.7\n");
            var size = objects.Keys.Last() + 1;
            var entries = Enumerable.Repeat("0000000000 65535 f \n", size).ToArray();
            foreach (var item in objects)
            {
                entries[item.Key] = pdf.Length.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n";
                pdf.Append(item.Key).Append(" 0 obj\n").Append(item.Value).Append("\nendobj\n");
            }

            var xref = pdf.Length;
            pdf.Append("xref\n0 ").Append(size).Append('\n').Append(string.Concat(entries)).Append("trailer\n<</Size ").Append(size)
                .Append(" /Root 1 0 R /Info 15 0 R>>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
            return Latin1.GetBytes(pdf.ToString());
        }

        private static PdfDictionary Dictionary(PdfParser parser, PdfObject? value) => (PdfDictionary)parser.Resolve(value);

        private static string Content(PdfParser parser, int page)
        {
            var contents = parser.Resolve(parser.GetPage(page).Get("Contents"));
            var streams = contents is PdfArray array ? array.ToList() : new List<PdfObject> { contents };
            return string.Concat(streams.Select(item => Latin1.GetString(parser.DecodeStream((PdfStream)parser.Resolve(item)))));
        }
    }
}
