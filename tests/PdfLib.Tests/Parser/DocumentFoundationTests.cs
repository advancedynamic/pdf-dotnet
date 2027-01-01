using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using FluentAssertions;
using PdfLib.Exception;
using PdfLib.Manipulation;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Security;
using PdfLib.Writer;
using Xunit;

namespace PdfLib.Tests.Parser
{
    /// <summary>Reading, repairing, copying and updating files.</summary>
    public class DocumentFoundationTests
    {
        private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

        // ---- Reading ----

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Pages_AreRead(bool compressed)
        {
            var parser = PdfParser.FromBytes(compressed ? Compressed() : Build(Objects()));

            parser.WasRepaired.Should().BeFalse();
            parser.Version.Should().Be("1.7");
            Contents(parser).Should().Equal("(One) Tj", "(Two) Tj");
            parser.GetPageReference(1)!.ObjectNumber.Should().Be(5);
            parser.GetPage(1).GetArray("MediaBox")!.ToDoubleArray().Should().Equal(0, 0, 200, 300);
            parser.Resolve(parser.GetPage(0).Get("Resources")).Should().BeOfType<PdfDictionary>("it is inherited");
        }

        [Fact]
        public void WrongCountsInThePageTree_AreIgnored()
        {
            var objects = Objects();
            objects[2] = objects[2].Replace("/Count 2", "/Count 999999999");
            PdfParser.FromBytes(Build(objects)).GetPageCount().Should().Be(2);
        }

        public static IEnumerable<object[]> DamagedFiles()
        {
            var good = Latin1.GetString(Build(Objects()));
            yield return new object[] { "offset of the table", good.Substring(0, good.LastIndexOf("startxref", StringComparison.Ordinal)) + "startxref\n7\n%%EOF" };
            yield return new object[] { "no table at all", good.Substring(0, good.LastIndexOf("xref\n0", StringComparison.Ordinal)) };
            yield return new object[] { "moved objects", good.Replace("%PDF-1.7\n", "%PDF-1.7\n% a comment that was added\n") };
            yield return new object[] { "one moved object", good.Replace("endobj\n5 0 obj", "endobj \n\n\n 5 0 obj") };
            var compressed = Latin1.GetString(Compressed());
            yield return new object[] { "object stream", compressed.Substring(0, compressed.LastIndexOf("startxref", StringComparison.Ordinal)) + "startxref\n7\n%%EOF" };
        }

        [Theory]
        [MemberData(nameof(DamagedFiles))]
        public void DamagedFile_IsRepaired_ButNotUpdated(string name, string file)
        {
            var data = Latin1.GetBytes(file);
            var parser = PdfParser.FromBytes(data);

            Contents(parser).Should().Equal(new[] { "(One) Tj", "(Two) Tj" }, name);
            parser.WasRepaired.Should().BeTrue();
            Action sign = () => new PdfSigner(Certificate()).Sign(data);
            sign.Should().Throw<PdfException>();
        }

        [Theory]
        [InlineData("/Length 8", "/Length 3")]
        [InlineData("/Length 8", "/Length 99999")]
        [InlineData("/Length 8", "/Length 7 0 R")]
        [InlineData("/Length 8", "")]
        public void WrongStreamLength_IsCorrected(string search, string replace)
        {
            var objects = Objects();
            objects[4] = objects[4].Replace(search, replace);
            Contents(PdfParser.FromBytes(Build(objects)))[0].Should().Be("(One) Tj");
        }

        [Fact]
        public void DataInFrontOfTheHeader_IsSkipped()
        {
            var parser = PdfParser.FromBytes(Latin1.GetBytes("HTTP/1.1 200\r\n\r\n").Concat(Build(Objects())).ToArray());
            Contents(parser).Should().HaveCount(2);
            parser.WasRepaired.Should().BeFalse();
        }

        [Fact]
        public void HarmfulFiles_EndQuickly()
        {
            const int count = 20000;
            string Catalog(int i) => i == 1 ? "<</Type /Catalog /Pages 2 0 R>>" : "";
            var files = new Dictionary<string, byte[]>
            {
                ["reference to itself"] = Build(Many(3, i => i + " 0 R")),
                ["cycle of pages"] = Build(Many(3, i => i == 1 ? Catalog(1) : "<</Type /Pages /Kids [2 0 R 3 0 R]>>")),
                ["deep tree"] = Build(Many(count, i => i == 1 ? Catalog(1) : "<</Type /Pages /Kids [" + (i + 1) + " 0 R]>>")),
                ["chain of lengths"] = Build(Many(count, i => i == 1
                    ? "<</Type /Catalog /Pages 2 0 R>>" : "<</Length " + (i + 1) + " 0 R>>\nstream\n\nendstream")),
                ["nested arrays"] = Build(Many(3, i => i == 1 ? Catalog(1) : "<</Kids " + new string('[', count) + new string(']', count) + ">>")),
                ["open strings"] = Build(Many(count, i => i == 1
                    ? Catalog(1) : i == 2 ? "<</Kids [" + string.Join(" ", Enumerable.Range(3, count - 3).Select(n => n + " 0 R")) + "]>>" : "(")),
                ["repeated page"] = Build(Many(3, i => i == 1 ? Catalog(1) : i == 2
                    ? "<</Kids [" + string.Concat(Enumerable.Repeat("3 0 R ", 100000)) + "]>>"
                    : "<</Type /Page /A [" + string.Concat(Enumerable.Repeat("0 ", 1000)) + "]>>")),
            };
            foreach (var file in files)
            {
                try
                {
                    new Merger().AddContent(file.Value).Merge().Length.Should().BeLessThan(50000000, file.Key);
                }
                catch (PdfException)
                {
                    // Fine as well.
                }
            }
        }

        [Fact]
        public void PagesRepeatedTooOften_AreRefused()
        {
            byte[] File(int count) => Build(Many(3, i => i == 1 ? "<</Type /Catalog /Pages 2 0 R>>" : i == 2
                ? "<</Kids [" + string.Concat(Enumerable.Repeat("3 0 R ", count)) + "]>>" : "<</Type /Page>>"));

            PdfParser.FromBytes(new Merger().AddContent(File(500)).Merge()).GetPageCount().Should().Be(500);
            Action merge = () => new Merger().AddContent(File(50000)).Merge();
            merge.Should().Throw<WriterException>();
        }

        [Fact]
        public void RandomDamage_NeverCausesOtherExceptions()
        {
            var random = new Random(3);
            foreach (var original in new[] { Build(Objects()), Compressed() })
            {
                for (var i = 0; i < 500; i++)
                {
                    var copy = (byte[])original.Clone();
                    for (var j = 0; j < 5; j++)
                        copy[random.Next(copy.Length)] = (byte)random.Next(256);
                    try
                    {
                        var parser = PdfParser.FromBytes(copy.Take(random.Next(copy.Length / 2, copy.Length)).ToArray());
                        for (var page = 0; page < parser.GetPageCount(); page++)
                            parser.GetPage(page);
                    }
                    catch (PdfException)
                    {
                        // Too damaged
                    }
                }
            }
        }

        // ---- Filters ----

        [Theory]
        [InlineData("LZWDecode", "", "800B6050220C0C8501", "2D2D2D2D2D412D2D2D42")]
        [InlineData("ASCII85Decode", "", "3C7E3837635552445D692C227E3E", "48656C6C6F20576F")]
        [InlineData("RunLengthDecode", "", "02414243FE5A80", "4142435A5A5A")]
        [InlineData("ASCIIHexDecode", "", "34 31 20 34 3E", "4140")]
        [InlineData("ASCIIHexDecode", "/Predictor 15 /Columns 2", "343134323E", "4142")] // no predictor for this filter
        public void Filters_AreDecoded(string filter, string parameters, string data, string expected)
        {
            var stream = new PdfStream(new PdfDictionary(), Hex(data), true);
            stream.Set("Filter", PdfName.Create(filter));
            if (parameters != "")
                stream.Set("DecodeParms", new PdfDictionary().Set("Predictor", PdfNumber.Int(15)).Set("Columns", PdfNumber.Int(2)));
            ToHex(stream.GetDecodedData()).Should().Be(expected);
        }

        [Fact]
        public void Predictor_IsRemoved()
        {
            // One row for each of the five types, with two colors per pixel.
            var rows = Hex("00 01020304 01 01010101 02 01010101 03 02020202 04 01010101");
            var stream = new PdfStream().SetData(rows);
            stream.Set("DecodeParms", new PdfDictionary().Set("Predictor", PdfNumber.Int(12))
                .Set("Columns", PdfNumber.Int(2)).Set("Colors", PdfNumber.Int(2)));
            ToHex(stream.GetDecodedData()).Should().Be("01020304" + "01010202" + "02020303" + "03030505" + "04040606");
        }

        // ---- Merging ----

        [Fact]
        public void Merge_ReadsObjectStreams()
        {
            var merged = new Merger().AddContent(Compressed()).AddContent(Build(Objects()), "2").Merge();
            var parser = PdfParser.FromBytes(merged);
            parser.WasRepaired.Should().BeFalse();
            Contents(parser).Should().Equal("(One) Tj", "(Two) Tj", "(Two) Tj");
            parser.Resolve(parser.GetPage(0).Get("Resources")).Should().BeOfType<PdfDictionary>();
        }

        [Fact]
        public void Merge_CopiesSharedObjectsOnce_AndNoOtherPages()
        {
            var objects = Objects();
            objects[3] = objects[3].Replace(">>", "/Annots [<</Type /Annot /Subtype /Link /Dest [5 0 R /Fit]>>]>>");
            var source = Build(objects);

            var both = Latin1.GetString(new Merger().AddContent(source).Merge());
            both.Split(new[] { "/Helvetica" }, StringSplitOptions.None).Should().HaveCount(2, "the font is shared");
            both.Should().MatchRegex(@"/Dest \[\d+ 0 R /Fit\]");

            var first = Latin1.GetString(new Merger().AddContent(source, "1").Merge());
            first.Should().Contain("/Dest [null /Fit]").And.NotContain("(Two)");
        }

        [Fact]
        public void EncryptedDocument_IsRefused()
        {
            // The empty user password opens it without being asked for.
            var pdf = new Encryptor().LoadContent(Build(Objects())).SetPasswords("", "owner").Encrypt();
            PdfParser.FromBytes(pdf).IsEncrypted.Should().BeTrue();
            Action merge = () => new Merger().AddContent(pdf).Merge();
            merge.Should().Throw<SecurityException>();
            Action update = () => new IncrementalWriter(pdf);
            update.Should().Throw<SecurityException>();
        }

        // ---- Writing ----

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Update_KeepsTheOriginalBytes_AndTheKindOfSection(bool compressed)
        {
            var original = compressed ? Compressed() : Build(Objects());
            var writer = new IncrementalWriter(original);
            var info = writer.AddObject(new PdfDictionary().Set("Note", PdfString.Literal("a (b) \\ \u00E9")));
            var page = (PdfDictionary)writer.GetObject(new PdfReference(3))!;
            writer.UpdateObject(new PdfReference(3), new PdfDictionary(page).Set("Info", info).Set("Rotate", PdfNumber.Int(90)));

            var updated = writer.ToArray();

            updated.Take(original.Length).Should().Equal(original);
            Latin1.GetString(updated, original.Length, updated.Length - original.Length)
                .Contains("trailer").Should().Be(!compressed);
            var parser = PdfParser.FromBytes(updated);
            parser.WasRepaired.Should().BeFalse();
            parser.GetPage(0).GetInt("Rotate").Should().Be(90);
            ((PdfDictionary)parser.Resolve(info)).GetString("Note").Should().Be("a (b) \\ \u00E9");
            Contents(parser).Should().Equal("(One) Tj", "(Two) Tj");
        }

        [Fact]
        public void Update_RefusesUnknownObjects()
        {
            var writer = new IncrementalWriter(Build(Objects()));
            foreach (var reference in new[] { new PdfReference(99), new PdfReference(3, 1) })
            {
                Action update = () => writer.UpdateObject(reference, PdfNull.Instance);
                update.Should().Throw<WriterException>();
            }

            writer.ReserveObject();
            Action write = () => writer.ToArray();
            write.Should().Throw<WriterException>("the reserved object was never set");
        }

        [Fact]
        public void FileWithObjectStreams_CanBeSigned()
        {
            var signed = new PdfSigner(Certificate(), "A").Sign(Compressed());
            signed = new PdfSigner(Certificate(), "B").SetFieldPage(2).Sign(signed);
            new SignatureValidator(signed).ValidateAll().Select(result => result.IsValid).Should().Equal(true, true);

            Action page = () => new PdfSigner(Certificate(), "C").SetFieldPage(3).Sign(signed);
            page.Should().Throw<SecurityException>();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Writer_WritesReadableFiles(bool useXrefStream)
        {
            var writer = new PdfWriter { Version = "1.4", UseXrefStream = useXrefStream };
            var pages = writer.ReserveObject();
            writer.Root = writer.AddObject(new PdfDictionary().Set("Type", PdfName.Create("Catalog")).Set("Pages", pages));
            var page = writer.AddObject(new PdfDictionary().Set("Type", PdfName.Create("Page")).Set("Name#", PdfName.Create("a b")));
            writer.SetObject(pages, new PdfDictionary().Set("Type", PdfName.Create("Pages")).Set("Kids", new PdfArray(page)));

            var parser = PdfParser.FromBytes(writer.ToArray());

            parser.WasRepaired.Should().BeFalse();
            parser.Version.Should().Be(useXrefStream ? "1.5" : "1.4");
            parser.GetPage(0).GetName("Name#").Should().Be("a b");
            new IncrementalWriter(writer.ToArray()).Root.Should().Be(writer.Root);
        }

        // ---- Helpers ----

        private static SortedDictionary<int, string> Objects() => new SortedDictionary<int, string>
        {
            [1] = "<</Type /Catalog /Pages 2 0 R>>",
            [2] = "<</Type /Pages /Kids [3 0 R 5 0 R] /Count 2 /MediaBox [0 0 200 300] /Resources <</Font <</F1 8 0 R>>>>>>",
            [3] = "<</Type /Page /Parent 2 0 R /Contents 4 0 R>>",
            [4] = "<</Length 8>>\nstream\n(One) Tj\nendstream",
            [5] = "<</Type /Page /Parent 2 0 R /Contents [6 0 R]>>",
            [6] = "<</Length 8>>\nstream\n(Two) Tj\nendstream",
            [8] = "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>",
        };

        private static SortedDictionary<int, string> Many(int count, Func<int, string> body)
        {
            var result = new SortedDictionary<int, string>();
            for (var i = 1; i <= count; i++)
                result[i] = body(i);
            return result;
        }

        private static byte[] Build(SortedDictionary<int, string> objects, string trailer = "")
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
                .Append(" /Root 1 0 R ").Append(trailer).Append(">>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
            return Latin1.GetBytes(pdf.ToString());
        }

        /// <summary>The same document with everything but the streams in an object stream.</summary>
        private static byte[] Compressed()
        {
            var pdf = new StringBuilder("%PDF-1.7\n");
            var rows = Enumerable.Range(0, 11).Select(_ => new byte[5]).ToArray();
            void Add(int number, string body)
            {
                rows[number] = new byte[] { 1, (byte)(pdf.Length >> 8), (byte)pdf.Length, 0, 0 };
                pdf.Append(number).Append(" 0 obj\n").Append(body).Append("\nendobj\n");
            }

            string Stream(string entries, byte[] data)
            {
                var stream = new PdfStream().SetData(data);
                return "<<" + entries + " /Filter /FlateDecode /Length " + stream.RawData.Length + ">>\nstream\n" +
                       Latin1.GetString(stream.RawData) + "\nendstream";
            }

            var index = new StringBuilder();
            var values = new StringBuilder();
            var count = 0;
            foreach (var item in Objects())
            {
                if (item.Value.Contains("stream"))
                {
                    Add(item.Key, item.Value);
                    continue;
                }

                index.Append(item.Key).Append(' ').Append(values.Length).Append(' ');
                values.Append(item.Value).Append(' ');
                rows[item.Key] = new byte[] { 2, 0, 9, 0, (byte)count++ };
            }

            Add(9, Stream("/Type /ObjStm /N " + count + " /First " + index.Length, Latin1.GetBytes(index.ToString() + values)));
            var xref = pdf.Length;
            Add(10, "");
            pdf.Length = xref;
            // Most writers store the difference to the row above.
            var table = rows.SelectMany((row, i) => new byte[] { 2 }.Concat(row.Select((b, j) => (byte)(b - (i > 0 ? rows[i - 1][j] : 0)))));
            pdf.Append("10 0 obj\n").Append(Stream("/Type /XRef /Size 11 /Root 1 0 R /W [1 2 2] /DecodeParms <</Predictor 12 /Columns 5>>",
                table.ToArray())).Append("\nendobj\nstartxref\n").Append(xref).Append("\n%%EOF\n");
            return Latin1.GetBytes(pdf.ToString());
        }

        private static List<string> Contents(PdfParser parser)
        {
            var result = new List<string>();
            for (var i = 0; i < parser.GetPageCount(); i++)
            {
                var contents = parser.Resolve(parser.GetPage(i).Get("Contents"));
                var streams = contents is PdfArray array ? array.Select(item => parser.Resolve(item)) : new[] { contents };
                result.Add(string.Concat(streams.Cast<PdfStream>().Select(stream => Latin1.GetString(parser.DecodeStream(stream)))));
            }

            return result;
        }

        private static X509Certificate2 Certificate()
        {
            using var key = RSA.Create(2048);
            return new CertificateRequest("CN=Test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        }

        private static byte[] Hex(string text)
        {
            text = text.Replace(" ", "");
            return Enumerable.Range(0, text.Length / 2).Select(i => Convert.ToByte(text.Substring(2 * i, 2), 16)).ToArray();
        }

        private static string ToHex(byte[] data) => BitConverter.ToString(data).Replace("-", "");
    }
}
