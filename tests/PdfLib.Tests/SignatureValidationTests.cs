using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using FluentAssertions;
using Org.BouncyCastle.Cms;
using PdfLib.Exception;
using PdfLib.Parser.Objects;
using PdfLib.Security;
using PdfLib.Writer;
using Xunit;

namespace PdfLib.Tests
{
    /// <summary>What may and what may not happen to a document after it was signed.</summary>
    public class SignatureValidationTests
    {
        private const string Page = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Contents 4 0 R /Annots [5 0 R]>>";
        private const string Evil = "BT /F1 20 Tf 20 200 Td (Pay 9999) Tj ET";

        private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");
        private static readonly X509Certificate2 Alice = SelfSigned("Alice");
        private static readonly X509Certificate2 Bob = SelfSigned("Bob");

        // ---- Genuine documents ----

        [Fact]
        public void GenuineSignature_IsValid()
        {
            var result = Single(Sign(Document()));

            result.Errors.Should().BeEmpty();
            result.IsValid.Should().BeTrue();
            result.IsIntact.Should().BeTrue();
            result.DocumentModified.Should().BeFalse();
            result.CoversWholeDocument.Should().BeTrue();
            result.LaterChanges.Should().Be(SignatureChanges.None);
            result.SignerName.Should().Be("Alice");
        }

        [Theory]
        [InlineData("no form")]
        [InlineData("form in its own object")]
        [InlineData("lists in their own objects")]
        [InlineData("special values")]
        [InlineData("length in its own object")]
        public void SeveralSignatures_AreValid(string kind)
        {
            var objects = Objects();
            switch (kind)
            {
                case "no form":
                    objects[1] = "<</Type /Catalog /Pages 2 0 R>>";
                    break;
                case "lists in their own objects":
                    objects[3] = Page.Replace("[5 0 R]", "7 0 R");
                    objects[6] = "<</Fields 8 0 R>>";
                    objects[7] = objects[8] = "[5 0 R]";
                    break;
                case "special values":
                    objects[3] = Page.Replace("300]", "300.123456789]").Replace("/Annots",
                        "/A#20#2fB (\\351\\377\\r\\\\x) /Hex <00FF> /Small [0.00000012 -0.000000000123456 595.2799999999999 0.30000000000000004 100000000000000000.5] /Annots");
                    break;
                case "length in its own object":
                    objects[4] = Stream(Evil).Replace("/Length " + Evil.Length, "/Length 7 0 R");
                    objects[7] = Evil.Length.ToString(CultureInfo.InvariantCulture);
                    break;
            }

            var pdf = Sign(Sign(Sign(Build(objects), "A"), "B", Bob), "C");
            var results = new SignatureValidator(pdf).ValidateAll();

            results.SelectMany(r => r.Errors).Should().BeEmpty();
            results.Should().HaveCount(3).And.OnlyContain(r => r.IsValid);
            results.Select(r => r.LaterChanges).Should()
                .Equal(SignatureChanges.Signatures, SignatureChanges.Signatures, SignatureChanges.None);
        }

        [Fact]
        public void ValidationData_IsHarmless()
        {
            var result = Single(AddStore(Sign(Document())));

            result.Errors.Should().BeEmpty();
            result.IsValid.Should().BeTrue();
            result.LaterChanges.Should().Be(SignatureChanges.ValidationData);
            result.CoversWholeDocument.Should().BeFalse();
        }

        // ---- Changes after signing ----

        public static IEnumerable<object[]> Changes() => new[]
        {
            new object[] { "page content", 4, Stream(Evil) },
            new object[] { "page size", 3, Page.Replace("300 300", "9 9") },
            new object[] { "other content", 3, Page.Replace("4 0 R", "20 0 R") },
            new object[] { "removed annotation", 3, Page.Replace("[5 0 R]", "[]") },
            new object[] { "direct annotation", 3, Page.Replace("[5 0 R]", "[5 0 R <</Type /Annot /Subtype /FreeText>>]") },
            new object[] { "number of pages", 2, "<</Type /Pages /Kids [3 0 R 3 0 R] /Count 2>>" },
            new object[] { "action", 1, "<</Type /Catalog /Pages 2 0 R /AcroForm 6 0 R /OpenAction <</S /JavaScript /JS (1)>>>>" },
            new object[] { "form setting", 1, "<</Type /Catalog /Pages 2 0 R /AcroForm 6 0 R>>" },
            new object[] { "field value", 5, "<</Type /Annot /Subtype /Widget /FT /Tx /T (name) /V (Mallory) /Rect [0 0 50 20]>>" },
            new object[] { "unused object", 20, Stream(Evil) },
        };

        [Theory]
        [MemberData(nameof(Changes))]
        public void Change_IsReported_AndSigningAgainDoesNotHideIt(string name, int number, string body)
        {
            var objects = Current(Sign(Document(), "First"));
            // Keep the entries the signature needed, so that only the change is left to find.
            if (number == 3)
                body = body.Replace("5 0 R", "5 0 R " + objects.Widget);
            if (number == 1)
                body = body.Replace("/AcroForm 6 0 R", "/AcroForm " + (name == "form setting"
                    ? objects.Form.Replace(">>", "/NeedAppearances true>>")
                    : objects.Form));
            var changed = Update(objects.Pdf, new Dictionary<int, string> { [number] = body });

            var before = new SignatureValidator(changed).ValidateAll();
            before.Should().ContainSingle(name);
            AssertChanged(before[0]);

            var results = new SignatureValidator(Sign(changed, "Second", Bob))
                .AddTrustedRoot(Alice).AddTrustedRoot(Bob).ValidateAll();
            AssertChanged(results[0]);
            results[1].IsValid.Should().BeTrue();
        }

        [Theory]
        [InlineData("\n")]
        [InlineData("\n% comment\n")]
        [InlineData("\n4 0 obj\n<</Length 1>>\nstream\nq\nendstream\nendobj\n")]
        public void AppendedData_IsReported(string appended)
        {
            AssertChanged(Single(Sign(Document()).Concat(Latin1.GetBytes(appended)).ToArray()));
        }

        [Fact]
        public void ModifiedByte_IsReported()
        {
            var pdf = Sign(Document());
            pdf[Find(pdf, "Pay 10")] ^= 1;

            var result = Single(pdf);

            result.IsValid.Should().BeFalse();
            result.IsIntact.Should().BeFalse();
            result.DocumentModified.Should().BeTrue();
            result.SignerName.Should().BeNull();
        }

        [Fact]
        public void OnlyAPureStoreUpdate_IsHarmless()
        {
            var signed = Sign(Document());

            AssertChanged(Single(AddStore(signed, new Dictionary<int, string> { [4] = Stream(Evil) })));
            AssertChanged(Single(AddStore(signed, new Dictionary<int, string> { [40] = Stream(Evil) })));
            AssertChanged(Single(AddStore(signed, null, "/OpenAction <</S /JavaScript /JS (1)>>")));
        }

        [Fact]
        public void DanglingReference_MustNotBeFilledLater()
        {
            var objects = Objects();
            objects[3] = Page.Replace("4 0 R", "30 0 R");
            var signed = Sign(Build(objects));
            Single(signed).IsValid.Should().BeTrue();

            AssertChanged(Single(AddStore(signed)), "object 30 is the certificate in the store");
        }

        [Fact]
        public void ObjectsOutsideOfTheCrossReferenceData_AreReported()
        {
            var signed = Sign(Document());
            var hidden = Latin1.GetBytes("4 0 obj\n" + Stream(Evil) + "\nendobj\n");

            AssertChanged(Single(AddStore(signed.Concat(hidden).ToArray())), "plain");
            AssertChanged(Single(AddStore(signed, null, "", Stream("\n4 0 obj\n<</Length 1>>\nstream\nq\nendstream\nendobj\n"))), "in a stream");
            Action outOfReach = () => Single(AddStore(signed).Concat(new byte[2000]).ToArray());
            outOfReach.Should().Throw<ParserException>("startxref is out of reach");

            var objects = Objects();
            objects[4] += "\nendobj\n4 0 obj\n" + Stream(Evil);
            signed = Sign(Build(objects));
            Single(signed).IsValid.Should().BeTrue();
            AssertChanged(Single(AddStore(signed)), "in the signed part");
        }

        [Fact]
        public void StreamThatGoesOnInTheAppendedPart_IsReported()
        {
            byte[] Signed(int length)
            {
                var objects = Objects();
                objects[4] = Stream(Evil).Replace("/Length " + Evil.Length, "/Length " + length.ToString("D8", CultureInfo.InvariantCulture));
                return Sign(Build(objects));
            }

            var signed = Signed(0);
            var start = Find(signed, Evil);
            var end = Latin1.GetString(AddStore(signed)).IndexOf("\nendstream", signed.Length, StringComparison.Ordinal);

            AssertChanged(Single(AddStore(Signed(end - start))));
        }

        [Fact]
        public void WrongCrossReferenceEntry_IsNeverValid()
        {
            var pdf = Latin1.GetString(Document());
            string Entry(int number) => pdf.IndexOf("\n" + number + " 0 obj", StringComparison.Ordinal) is var at
                ? (at + 1).ToString("D10", CultureInfo.InvariantCulture) + " 00000 n" : "";

            Action sign = () => Sign(Latin1.GetBytes(pdf.Replace(Entry(4), Entry(5))));
            sign.Should().Throw<SecurityException>();

            var signed = Latin1.GetBytes(Latin1.GetString(Sign(Document())).Replace(Entry(4), Entry(5)));
            var result = Single(Replace(signed, Cms(SignedPart(signed), "SHA256", false)));

            result.IsValid.Should().BeFalse();
            result.Errors.Should().ContainSingle().Which.Should().Contain("cross-reference");
        }

        [Fact]
        public void RepeatedEntry_IsReported()
        {
            var signed = Sign(Document());
            AssertChanged(Single(AddStore(signed, null, "/Lang (en) /Lang (en)")));
            Single(AddStore(signed, null, "")).IsValid.Should().BeTrue();
        }

        [Fact]
        public void Metadata_MayOnlyBeUpdated()
        {
            string Xmp(string title, string date) => Stream(
                "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'>" +
                "<rdf:Description xmlns:dc='http://purl.org/dc/elements/1.1/' xmlns:xmp='http://ns.adobe.com/xap/1.0/' " +
                "xmp:ModifyDate='" + date + "'><dc:title>" + title + "</dc:title></rdf:Description></rdf:RDF></x:xmpmeta>",
                "/Type /Metadata /Subtype /XML ");
            var objects = Objects();
            objects[1] = "<</Type /Catalog /Pages 2 0 R /AcroForm 6 0 R /Metadata 8 0 R>>";
            objects[7] = "<</Title (Offer) /ModDate (D:2026)>>";
            objects[8] = Xmp("Offer", "2026");
            var signed = Sign(Build(objects, "/Info 7 0 R"));

            SignatureValidationResult Check(int number, string body) =>
                Single(AddStore(signed, new Dictionary<int, string> { [number] = body }));

            Check(7, "<</Title (Offer) /ModDate (D:2027)>>").IsValid.Should().BeTrue();
            Check(8, Xmp("Offer", "2027")).IsValid.Should().BeTrue();
            AssertChanged(Check(7, "<</Title (Contract) /ModDate (D:2027)>>"));
            AssertChanged(Check(8, Xmp("Contract", "2027")));
            AssertChanged(Check(8, Stream(new StringBuilder().Insert(0, "<a>", 200000).ToString(), "/Type /Metadata ")));
        }

        // ---- Fields and values ----

        [Theory]
        [InlineData("", true)]
        [InlineData("/TU (Sign here)", true)]
        [InlineData("/AA <<>>", false)]
        [InlineData("/A <</S /JavaScript>>", false)]
        [InlineData("/AP <</N 4 0 R /R 4 0 R>>", false)]
        public void FurtherSignatureField_HasOnlyKnownEntries(string entries, bool isHarmless)
        {
            var pdf = Sign(Sign(Document(), "First"), "Second", Bob, "/F 132", ("/F 132 " + entries).Trim());

            var result = new SignatureValidator(pdf).Validate("First");

            result.IsValid.Should().Be(isHarmless);
        }

        [Fact]
        public void FakeFurtherSignature_IsReported()
        {
            var pdf = Sign(Sign(Document(), "First"), "Second", Bob);
            var text = Latin1.GetString(pdf);
            var at = text.LastIndexOf("/Contents <", StringComparison.Ordinal) + 400;
            pdf[at] = (byte)(pdf[at] == '0' ? '1' : '0');

            var validator = new SignatureValidator(pdf);

            validator.Validate("Second").IsValid.Should().BeFalse();
            AssertChanged(validator.Validate("First"), "the field could show anything");
        }

        [Theory]
        [InlineData("[0 1 0 1]")]
        [InlineData("[1 START END REST]")]
        [InlineData("[0 END START REST]")]
        [InlineData("[0 START-9 END REST]")]
        [InlineData("[0 START END+9 9]")]
        [InlineData("[0 START+1 END-1 REST]")]
        [InlineData("[0 START END REST+1]")]
        [InlineData("[0 START END]")]
        [InlineData("[0 START END 5 6 7]")]
        [InlineData("[0.5 START END REST]")]
        [InlineData("[0 START END -5]")]
        [InlineData("[0 START END 99999999999]")]
        public void WrongByteRange_IsNotAccepted(string range)
        {
            var pdf = Sign(Document());
            var (start, end) = Gap(pdf);
            var rest = pdf.Length - end;
            foreach (var item in new[]
                     {
                         ("START+1", start + 1), ("START-9", start - 9), ("START", start), ("END-1", end - 1),
                         ("END+9", end + 9), ("END", end), ("REST+1", rest + 1), ("REST", rest),
                     })
                range = range.Replace(item.Item1, item.Item2.ToString(CultureInfo.InvariantCulture));
            var at = Find(pdf, "/ByteRange ") + 11;
            Latin1.GetBytes(range.PadRight(36)).CopyTo(pdf, at);

            var result = Single(pdf);

            result.IsValid.Should().BeFalse();
            result.IsIntact.Should().BeFalse();
            result.Errors.Should().ContainSingle().Which.Should().Contain("ByteRange");
        }

        [Fact]
        public void GapWithAnotherString_IsNotAccepted()
        {
            // The signature itself is added later through a reference.
            var pdf = Latin1.GetString(Sign(Document(), "First", Alice, "/Contents <", "/Contents 30 0 R /Other <"));
            var (start, end) = Gap(Latin1.GetBytes(pdf));
            var changed = Update(Latin1.GetBytes(pdf), new Dictionary<int, string> { [30] = pdf.Substring(start, end - start) });

            var result = Single(changed);

            result.IsIntact.Should().BeFalse();
            result.Errors.Should().ContainSingle().Which.Should().Contain("something else");
        }

        [Fact]
        public void DataAfterTheSignatureValue_IsNotAccepted()
        {
            var pdf = Sign(Document());
            pdf[Gap(pdf).End - 2] = (byte)'1';
            Single(pdf).Errors.Should().ContainSingle().Which.Should().Contain("unexpected data");
        }

        [Fact]
        public void SignatureOverEmbeddedData_IsNotAccepted()
        {
            var pdf = Sign(Document());
            var content = SignedPart(pdf);
            Single(Replace(pdf, Cms(content, "SHA256", false))).Errors.Should().BeEmpty();

            var result = Single(Replace(pdf, Cms(content, "SHA256", true)));

            result.IsIntact.Should().BeFalse();
            result.Errors.Should().ContainSingle().Which.Should().Contain("embedded data");
        }

        [Fact]
        public void SignatureValueOfAnotherType_IsNotAccepted()
        {
            var signed = Sign(Document());
            var (start, _) = Gap(signed);
            // The last byte of the object identifier at the start of the value.
            var at = Latin1.GetString(signed).IndexOf("2A864886F70D010702", start, StringComparison.Ordinal);
            signed[at + 17] = (byte)'3';
            var result = Single(signed);
            result.IsIntact.Should().BeFalse();
            result.Errors.Should().Equal("The signature value is not signed data");
        }

        [Fact]
        public void ChangedCertificate_IsReported()
        {
            var pdf = Sign(Document());
            var name = BitConverter.ToString(Latin1.GetBytes("Alice")).Replace("-", "");
            var text = Latin1.GetString(pdf);
            var subject = text.IndexOf(name, text.IndexOf(name, StringComparison.Ordinal) + 1, StringComparison.Ordinal);
            Latin1.GetBytes(BitConverter.ToString(Latin1.GetBytes("Mallo")).Replace("-", "")).CopyTo(pdf, subject);

            var result = Single(pdf);

            result.IsValid.Should().BeFalse();
            result.SignerName.Should().BeNull();
        }

        [Fact]
        public void SignatureValue_IsDer_AndOldOnesAreStillRead()
        {
            var pdf = Sign(Document());
            Latin1.GetString(pdf, Gap(pdf).Start, 5).Should().Be("<3082");

            var old = new CmsSignedData(Cms(SignedPart(pdf), "SHA256", false)).GetEncoded("BER");
            old[1].Should().Be(0x80, "the length is indefinite");
            Single(Replace(pdf, old)).Errors.Should().BeEmpty();
        }

        [Theory]
        [InlineData("3080")]
        [InlineData("3080020101A080")] // as the content of a sequence
        [InlineData("30820FA004820F9C")] // in an octet string
        [InlineData("30820FA003820F9C00")] // in a bit string, like the key of a certificate
        public void DeeplyNestedSignatureValue_IsRefused(string start)
        {
            var value = new byte[4004];
            for (var i = 0; i < value.Length; i++)
                value[i] = i < start.Length / 2 ? Convert.ToByte(start.Substring(2 * i, 2), 16)
                    : (i - start.Length / 2) % 2 == 0 ? (byte)0x30 : (byte)0x80;

            var pdf = Sign(Document());

            Single(Replace(pdf, value)).Errors.Should().ContainSingle().Which.Should().Contain("too deeply");
        }

        [Theory]
        [InlineData("30082406040130040180", true)]
        [InlineData("300C040A300824060401300401800000", true)] // within another string
        [InlineData("3012041024060401300401801122334455667788", false)] // only looks like one
        public void StringInSeveralParts_IsRefused(string hex, bool isRefused)
        {
            var value = Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(2 * i, 2), 16)).ToArray();
            var error = Single(Replace(Sign(Document()), value)).Errors.Should().ContainSingle().Which;
            error.Contains("several parts").Should().Be(isRefused);
        }

        [Fact]
        public void WeakDigest_IsNotAccepted()
        {
            var pdf = Sign(Document());
            foreach (var digest in new[] { "SHA1", "MD5" })
            {
                var result = Single(Replace(pdf, Cms(SignedPart(pdf), digest, false)));
                result.IsIntact.Should().BeFalse();
                result.Errors.Should().ContainSingle().Which.Should().Contain("not accepted");
            }
        }

        [Fact]
        public void FieldsCannotShareASignature()
        {
            var signed = Current(Sign(Document(), "First"));
            var value = Latin1.GetString(signed.Pdf).Split(new[] { "/V " }, StringSplitOptions.None)[1].Split(' ')[0];
            var pdf = Update(signed.Pdf, new Dictionary<int, string>
            {
                [1] = "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R " + signed.Widget + " 30 0 R]>>>>",
                [30] = "<</FT /Sig /T (Copy) /V " + value + " 0 R>>",
            });

            var results = new SignatureValidator(pdf).ValidateAll();

            results.Should().HaveCount(2).And.OnlyContain(r => !r.IsValid);
        }

        [Fact]
        public void FieldsWithTheSameName_AreAllValidated()
        {
            var pdf = Sign(Document(), "Twin");
            pdf = Latin1.GetBytes(Latin1.GetString(Sign(pdf, "Same", Bob)).Replace("/T (Same)", "/T (Twin)"));

            var validator = new SignatureValidator(pdf);

            validator.ValidateAll().Should().HaveCount(2);
            validator.Validate("Twin").IsValid.Should().BeFalse();
        }

        [Fact]
        public void EmptyField_IsNotASignature()
        {
            var objects = Objects();
            objects[5] = "<</Type /Annot /Subtype /Widget /FT /Sig /T (Empty) /Rect [0 0 50 20]>>";
            var validator = new SignatureValidator(Build(objects));

            validator.HasSignatures().Should().BeFalse();
            validator.GetSignatureFieldNames().Should().Equal("Empty");
            validator.ValidateAll().Should().BeEmpty();
            validator.Validate("Empty").IsValid.Should().BeFalse();
            validator.Validate("Missing").IsValid.Should().BeFalse();
        }

        [Fact]
        public void FieldInsideOfAnotherField_IsFound()
        {
            var signed = Current(Sign(Document(), "First"));
            var pdf = Update(signed.Pdf, new Dictionary<int, string>
            {
                [1] = "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [30 0 R]>>>>",
                [30] = "<</T (Group) /Kids [" + signed.Widget + "]>>",
            });

            new SignatureValidator(pdf).ValidateAll().Should().ContainSingle().Which.FieldName.Should().Be("Group.First");
        }

        // ---- Certificates ----

        [Fact]
        public void Trust_IsNeverImplied()
        {
            var pdf = Sign(Document());
            Single(pdf).CertificateTrusted.Should().BeFalse();
            new SignatureValidator(pdf).AddTrustedRoot(Bob).ValidateAll()[0].CertificateTrusted.Should().BeFalse();
            new SignatureValidator(pdf).AddTrustedRoot(SelfSigned("Alice")).ValidateAll()[0].CertificateTrusted
                .Should().BeFalse("only the name is the same");
            new SignatureValidator(pdf).AddTrustedRoot(Alice).ValidateAll()[0].CertificateTrusted.Should().BeTrue();
        }

        [Theory]
        [InlineData(null, true)]
        [InlineData("1.3.6.1.5.5.7.3.36", true)]
        [InlineData("1.3.6.1.5.5.7.3.1", false)]
        public void Chain_LeadsToTheRoot(string? purpose, bool isTrusted)
        {
            using var rootKey = RSA.Create(2048);
            var rootRequest = new CertificateRequest("CN=Root", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
            using var root = rootRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddYears(2));
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=Carol", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            if (purpose != null)
                request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid(purpose) }, true));
            using var issued = request.Create(root, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1), new byte[] { 7 });
            var pdf = Sign(Document(), "First", issued.CopyWithPrivateKey(key));

            var result = new SignatureValidator(pdf).AddTrustedRoot(root).ValidateAll()[0];

            result.IsValid.Should().BeTrue();
            result.CertificateTrusted.Should().Be(isTrusted, string.Join(", ", result.Warnings));
            new SignatureValidator(pdf).AddTrustedRoot(Bob).ValidateAll()[0].CertificateTrusted.Should().BeFalse();
        }

        [Fact]
        public void ExpiredCertificate_IsNotTrusted()
        {
            var expired = SelfSigned("Old", -1);
            var result = new SignatureValidator(Sign(Document(), "First", expired)).AddTrustedRoot(expired).ValidateAll()[0];

            result.IsValid.Should().BeTrue("the signature itself is fine");
            result.CertificateExpired.Should().BeTrue();
            result.CertificateTrusted.Should().BeFalse();
        }

        [Fact]
        public void Signer_RefusesWhatItCannotDo()
        {
            Action timestamp = () => new PdfSigner(Alice).SetTimestampUrl("http://example.com");
            timestamp.Should().Throw<NotSupportedException>();

            Action encrypted = () => Sign(Build(Objects(), "/Encrypt <</Filter /Standard>>"));
            encrypted.Should().Throw<PdfLib.Exception.SecurityException>();
        }

        // ---- Files made to do harm ----

        [Fact]
        public void HarmfulFiles_EndWithAnException()
        {
            var deep = new StringBuilder().Insert(0, "[", 300000).ToString();
            foreach (var catalog in new[] { deep, "1 0 R", "<</AcroForm " + deep })
            {
                Action read = () => new SignatureValidator(Build(new SortedDictionary<int, string> { [1] = catalog })).ValidateAll();
                read.Should().Throw<ParserException>();
            }

            // Each length is in the next object, which is a stream again.
            var chain = new SortedDictionary<int, string> { [1] = "<</Type /Catalog /AcroForm 2 0 R>>", [20000] = "1" };
            for (var i = 2; i < 20000; i++)
                chain[i] = "<</Length " + (i + 1) + " 0 R>>\nstream\n\nendstream";
            Action lengths = () => new SignatureValidator(Build(chain)).ValidateAll();
            lengths.Should().Throw<ParserException>();

            var pdf = Latin1.GetString(Document());
            var xref = pdf.LastIndexOf("xref\n0", StringComparison.Ordinal);
            Action loop = () => new SignatureValidator(Latin1.GetBytes(pdf.Replace("/Size", "/Prev " + xref + " /Size")));
            loop.Should().Throw<ParserException>();

            foreach (var data in new[] { new byte[0], new byte[] { 1, 2, 3 }, Latin1.GetBytes("%PDF-1.7\nstartxref\n999\n%%EOF") })
            {
                Action read = () => new SignatureValidator(data);
                read.Should().Throw<ParserException>();
            }
        }

        [Fact]
        public void EveryTruncatedOrDamagedFile_IsHandled()
        {
            var signed = Sign(Sign(Document(), "First"), "Second", Bob);
            var random = new Random(7);
            for (var i = 0; i < 400; i++)
            {
                var copy = (byte[])signed.Clone();
                var (start, end) = Gap(copy);
                var at = random.Next(copy.Length);
                copy[at] = (byte)(copy[at] ^ (1 << random.Next(8)));
                try
                {
                    var results = new SignatureValidator(copy).ValidateAll();
                    // Parts of the newest signature value itself are not signed, such as its padding of zeros.
                    if (at < start || at >= end)
                        (results.Count == 2 && results.All(r => r.IsValid)).Should().BeFalse("byte " + at);
                }
                catch (ParserException)
                {
                    // Fine: it is not called valid.
                }
            }
        }

        // ---- Helpers ----

        private static void AssertChanged(SignatureValidationResult result, string because = "")
        {
            result.IsIntact.Should().BeTrue(because);
            result.IsValid.Should().BeFalse(because);
            result.DocumentModified.Should().BeTrue(because);
            result.LaterChanges.Should().Be(SignatureChanges.Other, because);
        }

        private static SignatureValidationResult Single(byte[] pdf) =>
            new SignatureValidator(pdf).ValidateAll().Should().ContainSingle().Subject;

        private static X509Certificate2 SelfSigned(string name, int years = 1)
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var now = DateTimeOffset.UtcNow;
            return years > 0
                ? request.CreateSelfSigned(now.AddDays(-1), now.AddYears(years))
                : request.CreateSelfSigned(now.AddYears(years).AddDays(-1), now.AddDays(-1));
        }

        private static SortedDictionary<int, string> Objects() => new SortedDictionary<int, string>
        {
            [1] = "<</Type /Catalog /Pages 2 0 R /AcroForm 6 0 R>>",
            [2] = "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            [3] = Page,
            [4] = Stream("BT /F1 20 Tf 20 200 Td (Pay 10) Tj ET"),
            [5] = "<</Type /Annot /Subtype /Widget /FT /Tx /T (name) /Rect [0 0 50 20]>>",
            [6] = "<</Fields [5 0 R]>>",
        };

        private static byte[] Document() => Build(Objects());

        private static string Stream(string data, string entries = "") =>
            "<<" + entries + "/Length " + data.Length + ">>\nstream\n" + data + "\nendstream";

        private static byte[] Build(SortedDictionary<int, string> objects, string trailer = "")
        {
            var pdf = new StringBuilder("%PDF-1.7\n");
            var size = objects.Keys.Max() + 1;
            var entries = Enumerable.Repeat("0000000000 65535 f \n", size).ToArray();
            foreach (var item in objects)
            {
                entries[item.Key] = pdf.Length.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n";
                pdf.Append(item.Key).Append(" 0 obj\n").Append(item.Value).Append("\nendobj\n");
            }

            var xref = pdf.Length;
            pdf.Append("xref\n0 ").Append(size).Append('\n').Append(string.Concat(entries));
            pdf.Append("trailer\n<</Size ").Append(size).Append(" /Root 1 0 R ").Append(trailer);
            pdf.Append(">>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
            return Latin1.GetBytes(pdf.ToString());
        }

        private static byte[] Update(byte[] source, IDictionary<int, string> objects)
        {
            var pdf = new StringBuilder(Latin1.GetString(source));
            var previous = Latin1.GetString(source).Split(new[] { "startxref\n" }, StringSplitOptions.None).Last().Split('\n')[0];
            var table = new StringBuilder("xref\n");
            foreach (var item in objects.OrderBy(o => o.Key))
            {
                table.Append(item.Key).Append(" 1\n").Append(pdf.Length.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
                pdf.Append(item.Key).Append(" 0 obj\n").Append(item.Value).Append("\nendobj\n");
            }

            var xref = pdf.Length;
            var info = Latin1.GetString(source).Contains("/Info 7 0 R") ? " /Info 7 0 R" : "";
            pdf.Append(table).Append("trailer\n<</Size 50 /Root 1 0 R").Append(info).Append(" /Prev ").Append(previous)
                .Append(">>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
            return Latin1.GetBytes(pdf.ToString());
        }

        /// <summary>Adds a document security store with one certificate, and other changes.</summary>
        private static byte[] AddStore(byte[] pdf, IDictionary<int, string>? changes = null, string catalog = "", string? certificate = null)
        {
            var text = Latin1.GetString(pdf);
            var at = text.LastIndexOf("\n1 0 obj\n", StringComparison.Ordinal) + 9;
            var current = text.Substring(at, text.IndexOf("\nendobj", at, StringComparison.Ordinal) - at);
            var objects = new Dictionary<int, string>(changes ?? new Dictionary<int, string>())
            {
                [1] = current.Substring(0, current.Length - 2) + " /DSS <</Certs [30 0 R]>> " + catalog + ">>",
                [30] = certificate ?? Stream("certificate"),
            };
            return Update(pdf, objects);
        }

        /// <summary>Finds what the signature added to a document.</summary>
        private static (byte[] Pdf, string Widget, string Form) Current(byte[] pdf)
        {
            var text = Latin1.GetString(pdf);
            var at = text.LastIndexOf("\n6 0 obj\n", StringComparison.Ordinal) + 9;
            var form = text.Substring(at, text.IndexOf("\nendobj", at, StringComparison.Ordinal) - at);
            var widget = form.Substring(form.IndexOf("5 0 R ", StringComparison.Ordinal) + 6);
            return (pdf, widget.Substring(0, widget.IndexOf(']')), form);
        }

        private static byte[] Sign(byte[] pdf, string field = "First", X509Certificate2? certificate = null,
            string? search = null, string replace = "")
        {
            certificate ??= Alice;
            var signed = new PdfSigner(certificate, field).SetFieldPosition(100, 100, 100, 40).Sign(pdf);
            if (search == null)
                return signed;

            // Change what the signer wrote, and sign it again.
            var text = Latin1.GetString(signed);
            var old = text.Substring(pdf.Length);
            var at = old.IndexOf(search, StringComparison.Ordinal);
            at.Should().BeGreaterThan(0);
            var body = old.Substring(0, at) + replace + old.Substring(at + search.Length);
            var xref = body.LastIndexOf("xref\n", body.LastIndexOf("startxref", StringComparison.Ordinal), StringComparison.Ordinal);
            var lines = body.Substring(xref).Split('\n');
            for (var i = 1; lines[i] != "trailer"; i++)
            {
                var first = int.Parse(lines[i].Split(' ')[0], CultureInfo.InvariantCulture);
                var last = first + int.Parse(lines[i].Split(' ')[1], CultureInfo.InvariantCulture);
                for (var number = first; number < last; number++)
                {
                    // The first object follows the line end of the original file.
                    var start = ("\n" + body).LastIndexOf("\n" + number + " 0 obj\n", StringComparison.Ordinal);
                    lines[++i] = (pdf.Length + start).ToString("D10", CultureInfo.InvariantCulture) + " 00000 n ";
                }
            }

            lines[Array.IndexOf(lines, "startxref") + 1] = (pdf.Length + xref).ToString(CultureInfo.InvariantCulture);
            signed = Latin1.GetBytes(text.Substring(0, pdf.Length) + body.Substring(0, xref) + string.Join("\n", lines));
            var (from, to) = Gap(signed);
            var range = Latin1.GetString(signed).LastIndexOf("/ByteRange ", StringComparison.Ordinal) + 11;
            Latin1.GetBytes($"[0 {from} {to} {signed.Length - to}]".PadRight(36)).CopyTo(signed, range);
            return Replace(signed, Cms(SignedPart(signed), "SHA256", false, certificate));
        }

        /// <summary>Position of the newest signature value with its delimiters.</summary>
        private static (int Start, int End) Gap(byte[] pdf)
        {
            var text = Latin1.GetString(pdf);
            var start = text.IndexOf('<', text.LastIndexOf("/ByteRange ", StringComparison.Ordinal));
            return (start, text.IndexOf('>', start) + 1);
        }

        private static byte[] SignedPart(byte[] pdf)
        {
            var (start, end) = Gap(pdf);
            return pdf.Take(start).Concat(pdf.Skip(end)).ToArray();
        }

        private static byte[] Replace(byte[] pdf, byte[] value)
        {
            var copy = (byte[])pdf.Clone();
            var (start, end) = Gap(pdf);
            var hex = BitConverter.ToString(value).Replace("-", "").PadRight(end - start - 2, '0');
            hex.Length.Should().Be(end - start - 2);
            Latin1.GetBytes(hex).CopyTo(copy, start + 1);
            return copy;
        }

        private static byte[] Cms(byte[] content, string digest, bool embed, X509Certificate2? signer = null)
        {
            signer ??= Alice;
            var certificate = Org.BouncyCastle.Security.DotNetUtilities.FromX509Certificate(signer);
            var key = Org.BouncyCastle.Security.DotNetUtilities.GetRsaKeyPair(signer.GetRSAPrivateKey()!.ExportParameters(true)).Private;
            var generator = new CmsSignedDataGenerator();
            generator.AddSignerInfoGenerator(new SignerInfoGeneratorBuilder().Build(
                new Org.BouncyCastle.Crypto.Operators.Asn1SignatureFactory(digest + "WITHRSA", key), certificate));
            generator.AddCertificates(Org.BouncyCastle.Utilities.Collections.CollectionUtilities.CreateStore(new[] { certificate }));
            return generator.Generate(new CmsProcessableByteArray(content), embed).GetEncoded();
        }

        private static int Find(byte[] pdf, string text) => Latin1.GetString(pdf).IndexOf(text, StringComparison.Ordinal);
    }
}
