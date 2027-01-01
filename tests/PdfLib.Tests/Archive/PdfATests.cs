using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using PdfLib.Archive;
using PdfLib.Content.Image;
using PdfLib.Content.Text;
using PdfLib.Conversion;
using PdfLib.Document;
using PdfLib.Font;
using PdfLib.Html;
using PdfLib.Manipulation;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Security;
using PdfLib.Tests.Conversion;
using PdfLib.Writer;
using Xunit;

namespace PdfLib.Tests.Archive
{
    public class PdfATests
    {
        private const string Claim = "pdfaid:part";

        internal static TrueTypeFont Roboto() =>
            FontFactory.FromFile(Path.Combine(AppContext.BaseDirectory, "fonts", "Roboto-Regular.ttf"));

        private static PdfDocument CreateDocument(PdfAConformance? conformance = PdfAConformance.PdfA2b)
        {
            var document = PdfDocument.Create().SetTitle("Test").SetPdfA(conformance).AddPage();
            document.GetPage(1).AddText("Halo", 50, 700, new TextStyle(Roboto(), 12));
            return document;
        }

        private static PdfDocument CreateRichDocument(PdfAConformance? conformance)
        {
            var document = CreateDocument(conformance).SetTitle("\u0416 <b> & \"q\"").SetAuthor("Siti").AddPage();
            var page = document.GetPage(1);
            // The accents of some letters come later in the font than the letters.
            page.AddText("\u00ABA\u00A0B\u00BB \u00BD \u00C0 \u0496", 50, 650, new TextStyle(Roboto(), 20), 15);
            page.AddLink(50, 600, 100, 20, "https://example.com/?a=b");
            page.Graphics.SaveState().SetOpacity(0.5);
            page.DrawRectangle(50, 500, 50, 50, true);
            page.Graphics.RestoreState();
            page.DrawImage(Image.FromRawData(new byte[] { 1, 2, 3 }, 1, 1), 50, 400, 20);
            page.DrawQrCode("halo", 200, 400);
            return document;
        }

        /// <summary>Creates a document with the same image twice, so that it can be optimized.</summary>
        private static byte[] CreateLargeDocument()
        {
            var document = CreateDocument();
            var pixels = new byte[30000];
            new Random(1).NextBytes(pixels);
            document.GetPage(1).DrawImage(Image.FromRawData(pixels, 100, 100), 0, 0)
                .DrawImage(Image.FromRawData((byte[])pixels.Clone(), 100, 100), 200, 0);
            return document.Render();
        }

        private static X509Certificate2 CreateCertificate()
        {
            var request = new CertificateRequest("CN=Test", RSA.Create(2048), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        }

        private static byte[]? GetMetadata(byte[] pdf)
        {
            var parser = PdfParser.FromBytes(pdf);
            return parser.Resolve(parser.GetCatalog().Get("Metadata")) is PdfStream stream ? parser.DecodeStream(stream) : null;
        }

        [Fact]
        public void VeraPdf_AcceptsTheOutput()
        {
            var plain = CreateDocument().Render();
            var attached = CreateRichDocument(PdfAConformance.PdfA3b)
                .AttachFile(Attachment.FromBytes("faktur-\u00E9.xml", new byte[] { 60, 97, 47, 62 }, "text/xml",
                    AttachmentRelationship.Alternative, "\u0416", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(-3.5))))
                .AttachFile(Attachment.FromBytes("123", new byte[0], "application/octet-stream")).Render();
            var html = new HtmlConverter().RegisterFont("Roboto", Roboto())
                .Convert("<body style='font-family:Roboto'><h1>A</h1><ol><li>B</ol><table border=1><tr><td>C</table>");
            using var certificate = CreateCertificate();
            var large = CreateLargeDocument();
            var optimized = new Optimizer().LoadContent(large).SetLevel(Optimizer.LevelMaximum).Optimize();
            optimized.Length.Should().BeLessThan(large.Length);
            var office = OfficeFontTests.Files.Select(item =>
            {
                var converter = (OfficeConverter)item[0];
                converter.RegisterFont("Roboto", Roboto());
                return converter.ConvertToDocument((byte[])item[1]).SetPdfA(PdfAConformance.PdfA2b).Render();
            }).ToList();
            var verdicts = Validate(new Dictionary<string, (string, byte[])>
            {
                ["docx"] = ("2b", office[0]),
                ["xlsx"] = ("2b", office[1]),
                ["pptx"] = ("2b", office[2]),
                ["plain"] = ("2b", plain),
                ["rich"] = ("2b", CreateRichDocument(PdfAConformance.PdfA2b).Render()),
                ["html"] = ("2b", html.SetPdfA(PdfAConformance.PdfA2b).Render()),
                ["attachments"] = ("3b", attached),
                ["optimized"] = ("2b", optimized),
                ["invisible signature"] = ("2b", new PdfSigner(certificate).SetFieldPosition(0, 0, 0, 0).Sign(plain)),
                ["visible signature"] = ("2b", new PdfSigner(certificate).SetFont(Roboto()).SetReason("\u0416 \u4E2D").Sign(plain)),
                ["control"] = ("2b", CreateRichDocument(null).Render()),
            });

            foreach (var verdict in verdicts)
                verdict.Value.Should().Be(verdict.Key != "control", verdict.Key);
        }

        /// <summary>Gets the verdict of veraPDF by name. There are none where it is not installed.</summary>
        private static Dictionary<string, bool> Validate(Dictionary<string, (string Flavour, byte[] Content)> files)
        {
            var verdicts = new Dictionary<string, bool>();
            var program = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Select(folder => Path.Combine(folder, "verapdf")).FirstOrDefault(File.Exists);
            if (program == null)
                return verdicts;

            foreach (var group in files.GroupBy(file => file.Value.Flavour))
            {
                var paths = group.ToDictionary(file => file.Key, file => Path.GetTempFileName());
                try
                {
                    foreach (var path in paths)
                        File.WriteAllBytes(path.Value, files[path.Key].Content);
                    using var process = Process.Start(new ProcessStartInfo(program,
                        "--nonpdfext -f " + group.Key + " --format text \"" + string.Join("\" \"", paths.Values) + "\"")
                    {
                        RedirectStandardOutput = true, UseShellExecute = false,
                    })!;
                    var lines = process.StandardOutput.ReadToEnd().Split('\n');
                    process.WaitForExit();
                    foreach (var path in paths)
                        verdicts[path.Key] = lines.Single(line => line.Contains(path.Value)).StartsWith("PASS ", StringComparison.Ordinal);
                }
                finally
                {
                    foreach (var path in paths.Values)
                        File.Delete(path);
                }
            }

            return verdicts;
        }

        [Fact]
        public void Metadata_IsTheSameInXmpAndInfo()
        {
            var document = CreateDocument().SetTitle("\u0416 <b> & \"q\" ]]>\r\n").SetAuthor("Siti O'Neil").SetSubject("\u00DCn\u00EF")
                .SetKeywords("a; b").SetCreator("");
            document.Metadata.CreationDate = new DateTime(2026, 5, 6, 7, 8, 9);
            document.Metadata.ModDate = new DateTime(2026, 6, 7, 8, 9, 10, DateTimeKind.Utc);

            var pdf = document.Render();

            var xml = XDocument.Load(new MemoryStream(GetMetadata(pdf)!), LoadOptions.PreserveWhitespace);
            string? Find(string name) => xml.Descendants().SingleOrDefault(item => item.Name.LocalName == name)?.Value;
            Find("title").Should().Be("\u0416 <b> & \"q\" ]]>\r\n");
            Find("creator").Should().Be("Siti O'Neil");
            Find("description").Should().Be("\u00DCn\u00EF");
            Find("Keywords").Should().Be("a; b");
            Find("CreatorTool").Should().BeNull();
            Find("part").Should().Be("2");
            Find("conformance").Should().Be("B");
            Find("CreateDate").Should().MatchRegex(@"^2026-05-06T07:08:09[+-]\d\d:\d\d$");
            Find("ModifyDate").Should().Be("2026-06-07T08:09:10+00:00");

            var parser = PdfParser.FromBytes(pdf);
            var info = (PdfDictionary)parser.Resolve(parser.Trailer.Get("Info"));
            info.GetString("ModDate").Should().Be("D:20260607080910+00'00'");
            info.GetString("CreationDate")!.Substring(16).Replace("'", "")
                .Should().Be(Find("CreateDate")!.Substring(19).Replace(":", ""));
        }

        [Fact]
        public void Metadata_ThatXmlCannotHoldIsRefused()
        {
            foreach (var title in new[] { "a\u0001b", "a\uD800b", "\uFFFE" })
            {
                Action render = () => CreateDocument().SetTitle(title).Render();
                render.Should().Throw<PdfAException>().WithMessage("*not allowed in XML*");
            }
        }

        [Fact]
        public void Profile_IsValid()
        {
            var profile = SrgbProfile.Create();
            int Read(int position) => (profile[position] << 24) | (profile[position + 1] << 16) | (profile[position + 2] << 8) | profile[position + 3];

            // The same bytes as from the PHP version of this library.
            using (var hash = SHA256.Create())
                BitConverter.ToString(hash.ComputeHash(profile)).Replace("-", "").Should().StartWith("4531E8192DCF395D");
            Read(0).Should().Be(profile.Length);
            Encoding.ASCII.GetString(profile, 12, 12).Should().Be("mntrRGB XYZ ");
            Encoding.ASCII.GetString(profile, 36, 4).Should().Be("acsp");
            for (var i = 0; i < Read(128); i++)
            {
                (Read(136 + 12 * i) % 4).Should().Be(0);
                (Read(136 + 12 * i) + Read(140 + 12 * i)).Should().BeLessOrEqualTo(profile.Length);
            }
        }

        [Fact]
        public void OrdinaryDocuments_AreNotChanged()
        {
            var catalog = PdfParser.FromBytes(CreateDocument(null).Render()).GetCatalog();

            catalog.Keys.Should().BeEquivalentTo("Type", "Pages");
        }

        public static IEnumerable<object[]> Forbidden()
        {
            object[] Case(string message, Action<PdfDocument> change) => new object[] { message, change };
            object[] Raw(string message, string content) => Case(message, document => document.GetPage(1).AddContent(content));
            return new[]
            {
                Case("Helvetica is not embedded", document => document.GetPage(1).AddText("A", 0, 0)),
                Raw("Helvetica is not embedded", "BT /F1 12 Tf (A) Tj ET"),
                Case("missing from its font", document => document.GetPage(1).AddText("\u4E2D", 0, 0, new TextStyle(Roboto(), 12))),
                Case("does not allow CMYK", document => document.GetPage(1).DrawImage(
                    Image.FromRawData(new byte[4], 1, 1, Image.ColorSpaceCmyk), 0, 0)),
                Case("Form fields are not supported", document => document.Form.AddTextField("a")),
                Case("PDF/A-2 cannot have attachments", document =>
                    document.AttachFile(Attachment.FromBytes("a", new byte[1], "text/plain"))),
                Case("from 1.0 to 1.7", document => document.SetVersion("2.0")),
                Case("3 to 14400 units", document => document.GetPage(1).MediaBox = new PdfLib.Page.PageBox(0, 0, 20000, 100)),
                Raw("unknown operator: XX", "XX"),
                Raw("28 levels", string.Concat(Enumerable.Repeat("q\n", 29))),
                Raw("Inline images", "BI /W 1 /H 1 /BPC 8 /CS /G ID x EI"),
                Raw("not defined", "/Nothing Do"),
                Raw("does not allow CMYK", "0 0 0 1 k"),
                Raw("does not allow CMYK", "/DeviceCMYK cs 0 0 0 1 sc"),
                Raw("unknown rendering intent", "/Nonsense ri"),
                Raw("too large", "99999999999 w"),
                Raw("malformed number", "1e5 w"),
                Raw("malformed number", "[--5] 0 d"),
                Raw("without a font", "BT (A) Tj ET"),
                Raw("limits names", "/" + new string('a', 128) + " BMC EMC"),
                Raw("limits strings", "/A <</B (" + new string('a', 32768) + ")>> BDC EMC"),
                Raw("names in UTF-8", "/#FF BMC EMC"),
                Raw("cannot be read", new string('[', 60)),
            };
        }

        [Theory]
        [MemberData(nameof(Forbidden))]
        public void ForbiddenContent_IsRefused(string message, Action<PdfDocument> change)
        {
            var document = CreateDocument();
            change(document);

            Action render = () => document.Render();
            render.Should().Throw<PdfAException>().WithMessage("*" + message + "*");

            // The same content is fine without PDF/A.
            document.SetPdfA(null).Render().Should().NotBeEmpty();
        }

        [Fact]
        public void EmptyDocuments_AreRefused()
        {
            Action render = () => PdfDocument.Create().SetPdfA(PdfAConformance.PdfA2b).Render();

            render.Should().Throw<PdfAException>().WithMessage("*at least one page*");
        }

        [Fact]
        public void TransparencyGroupWithCmyk_IsRefused()
        {
            var writer = new PdfWriter();
            var group = new PdfDictionary().Set("S", PdfName.Create("Transparency")).Set("CS", PdfName.DeviceRGB);
            var form = new PdfStream(new PdfDictionary().Set("Subtype", PdfName.Form).Set("Group", group), new byte[0]);
            AddPage(writer, new PdfDictionary().Set("XObject", new PdfDictionary().Set("X", writer.AddObject(form))));
            new PdfAChecker(writer).Check();

            group.Set("CS", PdfName.DeviceCMYK);
            Action check = () => new PdfAChecker(writer).Check();
            check.Should().Throw<PdfAException>().WithMessage("*does not allow CMYK*");
        }

        [Fact]
        public void Check_EndsOnResourcesThatContainThemselves()
        {
            var writer = new PdfWriter();
            var form = writer.ReserveObject();
            var resources = new PdfDictionary().Set("XObject", new PdfDictionary().Set("X", form));
            writer.SetObject(form, new PdfStream(new PdfDictionary().Set("Subtype", PdfName.Form).Set("Resources", resources),
                Encoding.ASCII.GetBytes("/X Do")));
            AddPage(writer, resources);

            new PdfAChecker(writer).Check();
        }

        private static void AddPage(PdfWriter writer, PdfDictionary resources) => writer.AddObject(new PdfDictionary()
            .Set("Type", PdfName.Page).Set("Resources", resources)
            .Set("Contents", writer.AddObject(new PdfStream(new PdfDictionary(), Encoding.ASCII.GetBytes("/X Do")))));

        [Fact]
        public void ChangedDocuments_DoNotClaimConformance()
        {
            var original = CreateDocument().SetAuthor("Siti & Budi").Render();
            string Read(byte[] pdf) => Encoding.UTF8.GetString(GetMetadata(pdf) ?? new byte[0]);
            Read(original).Should().Contain(Claim);
            var large = CreateLargeDocument();
            var optimized = new Optimizer().LoadContent(large).SetLevel(Optimizer.LevelMaximum).Optimize();
            optimized.Length.Should().BeLessThan(large.Length);
            Read(optimized).Should().Contain(Claim);

            var encrypted = new Encryptor().LoadContent(original).SetPasswords("", "b").Encrypt();
            foreach (var changed in new[]
            {
                new Rotator().LoadContent(original).RotatePages(90).Apply().GetBytes(),
                new Stamper().LoadContent(original).AddWatermark("x").Apply().GetBytes(),
                new Encryptor().LoadContent(encrypted, "b").RemoveEncryption(),
            })
            {
                var xmp = Read(changed);
                xmp.Should().NotContain(Claim).And.Contain("Siti &amp; Budi").And.StartWith("<?xpacket begin=");
                XDocument.Parse(xmp).Root!.Name.LocalName.Should().Be("xmpmeta");
            }
        }

        [Fact]
        public void Conformance_IsFoundInAttributesAndRemoved()
        {
            // Other programs prefer attributes.
            var xmp = Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">" +
                "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description " +
                "xmlns:a=\"http://www.aiim.org/pdfa/ns/id/\" a:part=\"2\" a:conformance=\"B\" rdf:about=\"\"/></rdf:RDF></x:xmpmeta>");
            XmpMetadata.HasConformance(xmp).Should().BeTrue();

            var removed = XmpMetadata.RemoveConformance(xmp)!;

            Encoding.UTF8.GetString(removed).Should().NotContain("a:part");
            XmpMetadata.HasConformance(removed).Should().BeFalse();
            XmpMetadata.RemoveConformance(removed).Should().BeSameAs(removed);
            XmpMetadata.RemoveConformance(Encoding.UTF8.GetBytes("<!DOCTYPE a [<!ENTITY b \"c\">]><a>&b;</a>")).Should().BeNull();
        }

        [Fact]
        public void UnreadableMetadata_IsNotKept()
        {
            var writer = new PdfWriter();
            var pages = writer.ReserveObject();
            var page = writer.AddObject(new PdfDictionary().Set("Type", PdfName.Page).Set("Parent", pages)
                .Set("MediaBox", PdfArray.Rectangle(0, 0, 100, 100)));
            writer.SetObject(pages, new PdfDictionary().Set("Type", PdfName.Pages).Set("Count", PdfNumber.Int(1))
                .Set("Kids", new PdfArray(page)));
            writer.Root = writer.AddObject(new PdfDictionary().Set("Type", PdfName.Catalog).Set("Pages", pages)
                .Set("Metadata", writer.AddObject(PdfAOutput.CreateMetadata(Encoding.ASCII.GetBytes("<x")))));

            GetMetadata(new Rotator().LoadContent(writer.ToArray()).RotatePages(90).Apply().GetBytes()).Should().BeNull();
        }

        [Fact]
        public void VisibleSignature_NeedsAnEmbeddedFont()
        {
            using var certificate = CreateCertificate();

            Action sign = () => new PdfSigner(certificate).Sign(CreateDocument().Render());

            sign.Should().Throw<PdfLib.Exception.SecurityException>().WithMessage("*SetFont()*");
            new PdfSigner(certificate).Sign(CreateDocument(null).Render()).Should().NotBeEmpty();
        }

        [Fact]
        public void CidSet_CoversTheWholeSubset()
        {
            var document = PdfDocument.Create().AddPage();
            document.GetPage(1).AddText("\u00AB", 0, 0, new TextStyle(Roboto(), 12));

            var parser = PdfParser.FromBytes(document.Render());
            var descriptor = Enumerable.Range(1, 30).Select(number => parser.Resolve(new PdfReference(number)))
                .OfType<PdfDictionary>().Single(item => item.GetTypeName() == "FontDescriptor");
            var program = new TrueTypeFile(parser.DecodeStream((PdfStream)parser.Resolve(descriptor.Get("FontFile2"))));
            var set = parser.DecodeStream((PdfStream)parser.Resolve(descriptor.Get("CIDSet")));

            set.Sum(value => Enumerable.Range(0, 8).Count(bit => (value >> bit & 1) == 1)).Should().Be(program.GlyphCount);
        }
    }
}
