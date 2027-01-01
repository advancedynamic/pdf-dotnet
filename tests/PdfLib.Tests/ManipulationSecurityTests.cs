using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using FluentAssertions;
using PdfLib.Document;
using PdfLib.Manipulation;
using PdfLib.Exception;
using PdfLib.Page;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Security;
using Xunit;

namespace PdfLib.Tests
{
    /// <summary>
    /// Tests for Manipulation (merge, split, stamp, rotate, crop) and Security (encryption, signatures).
    /// </summary>
    public class ManipulationSecurityTests : IDisposable
    {
        private readonly string _targetDir;
        private readonly string _tempDir;

        public ManipulationSecurityTests()
        {
            var testDir = Directory.GetCurrentDirectory();
            _targetDir = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", "target"));
            _tempDir = Path.Combine(_targetDir, "temp");

            if (!Directory.Exists(_targetDir))
                Directory.CreateDirectory(_targetDir);
            if (!Directory.Exists(_tempDir))
                Directory.CreateDirectory(_tempDir);
        }

        public void Dispose()
        {
            // Cleanup temp files if needed
        }

        #region Helper Methods

        private byte[] CreateTestPdf(string title, int pageCount = 1)
        {
            var doc = PdfDocument.Create()
                .SetTitle(title)
                .SetVersion("1.4");

            for (int i = 1; i <= pageCount; i++)
            {
                doc.AddPage(PageSize.A4());
                doc.CurrentPage.AddText($"{title} - Page {i}", 72, 750);
                doc.CurrentPage.AddText($"This is test content for page {i}.", 72, 700);
            }

            return doc.Render();
        }

        private void SaveTestPdf(string filename, byte[] content)
        {
            File.WriteAllBytes(Path.Combine(_targetDir, filename), content);
        }

        #endregion

        #region Merger Tests

        [Fact]
        public void Merger_MergeTwoDocuments()
        {
            // Create two PDFs
            var pdf1 = CreateTestPdf("Document 1", 2);
            var pdf2 = CreateTestPdf("Document 2", 3);

            // Merge them
            var merger = new Merger();
            merger.AddContent(pdf1)
                  .AddContent(pdf2);

            var merged = merger.Merge();

            merged.Should().NotBeNull();
            merged.Length.Should().BeGreaterThan(0);

            SaveTestPdf("20_merged_documents.pdf", merged);
        }

        [Fact]
        public void Merger_MergeWithPageSelection()
        {
            // Create source PDFs
            var pdf1 = CreateTestPdf("Source 1", 5);
            var pdf2 = CreateTestPdf("Source 2", 5);

            // Merge specific pages
            var merger = new Merger();
            merger.AddContent(pdf1, new[] { 1, 3, 5 })  // Pages 1, 3, 5 from first doc
                  .AddContent(pdf2, "2-4");             // Pages 2-4 from second doc

            var merged = merger.Merge();

            merged.Should().NotBeNull();
            SaveTestPdf("21_merged_selected_pages.pdf", merged);
        }

        [Fact]
        public void Merger_MergeMultipleDocuments()
        {
            // Create multiple PDFs
            var pdfs = new[]
            {
                CreateTestPdf("Part 1: Introduction", 1),
                CreateTestPdf("Part 2: Content", 2),
                CreateTestPdf("Part 3: Summary", 1),
                CreateTestPdf("Part 4: Appendix", 2)
            };

            var merger = new Merger();
            foreach (var pdf in pdfs)
            {
                merger.AddContent(pdf);
            }

            var merged = merger.Merge();
            merged.Should().NotBeNull();

            SaveTestPdf("22_merged_multiple.pdf", merged);
        }

        #endregion

        #region Splitter Tests

        [Fact]
        public void Splitter_SplitIntoSinglePages()
        {
            // Create a multi-page PDF
            var pdf = CreateTestPdf("Multi-Page Document", 5);
            File.WriteAllBytes(Path.Combine(_tempDir, "source_multi.pdf"), pdf);

            // Split into single pages
            var splitter = new Splitter();
            splitter.LoadContent(pdf);
            var results = splitter.SplitByPageCount(1);

            results.Should().NotBeNull();
            results.Length.Should().Be(5);

            // Save each part
            for (int i = 0; i < results.Length; i++)
            {
                SaveTestPdf($"23_split_page_{i + 1}.pdf", results[i].GetBytes());
            }
        }

        [Fact]
        public void Splitter_ExtractPageRange()
        {
            var pdf = CreateTestPdf("Extract Source", 10);

            var splitter = new Splitter();
            splitter.LoadContent(pdf);
            var extracted = splitter.ExtractPages(new[] { 2, 4, 6, 8 });

            extracted.Should().NotBeNull();
            SaveTestPdf("24_extracted_pages.pdf", extracted.GetBytes());
        }

        #endregion

        #region Rotator Tests

        [Fact]
        public void Rotator_RotatePages()
        {
            var pdf = CreateTestPdf("Rotation Test", 4);

            // Rotate different pages by different amounts
            var rotator = new Rotator();
            rotator.LoadContent(pdf);
            rotator.RotatePage(1, 90);   // First page 90 degrees
            rotator.RotatePage(2, 180);  // Second page 180 degrees
            rotator.RotatePage(3, 270);  // Third page 270 degrees
            // Fourth page stays at 0

            var rotated = rotator.Apply();
            rotated.Should().NotBeNull();

            SaveTestPdf("25_rotated_pages.pdf", rotated.GetBytes());
        }

        [Fact]
        public void Rotator_RotateAllPages()
        {
            var pdf = CreateTestPdf("Rotate All", 3);

            var rotator = new Rotator();
            rotator.LoadContent(pdf);
            rotator.RotatePages(90); // Rotate all pages

            var rotated = rotator.Apply();
            SaveTestPdf("26_rotated_all_90.pdf", rotated.GetBytes());
        }

        #endregion

        #region Cropper Tests

        [Fact]
        public void Cropper_CropToBox()
        {
            var pdf = CreateTestPdf("Crop Test", 1);

            var cropper = new Cropper();
            cropper.LoadContent(pdf);
            cropper.SetCropBox(100, 100, 400, 600); // llx, lly, urx, ury

            var cropped = cropper.Apply();
            cropped.Should().NotBeNull();

            SaveTestPdf("27_cropped_document.pdf", cropped.GetBytes());
        }

        [Fact]
        public void Cropper_SetMediaBox()
        {
            var pdf = CreateTestPdf("MediaBox Test", 1);

            var cropper = new Cropper();
            cropper.LoadContent(pdf);
            cropper.SetMediaBox(0, 0, 400, 400); // Square page

            var result = cropper.Apply();
            SaveTestPdf("28_custom_mediabox.pdf", result.GetBytes());
        }

        #endregion

        #region Stamper Tests

        [Fact]
        public void Stamper_AddTextWatermark()
        {
            var pdf = CreateTestPdf("Watermark Test", 2);

            var stamper = new Stamper();
            stamper.LoadContent(pdf);
            stamper.AddWatermark("CONFIDENTIAL", rotation: 45, opacity: 0.3, new StampOptions
            {
                FontSize = 48
            });

            var stamped = stamper.Apply();
            stamped.Should().NotBeNull();

            SaveTestPdf("29_watermarked.pdf", stamped.GetBytes());
        }

        [Fact]
        public void Stamper_AddHeaderFooter()
        {
            var pdf = CreateTestPdf("Header/Footer Test", 3);

            var stamper = new Stamper();
            stamper.LoadContent(pdf);
            stamper.AddHeader("Company Name - Confidential", new StampOptions { FontSize = 12 });
            stamper.AddFooter("Page {page} of {total}", new StampOptions { FontSize = 10 });

            var stamped = stamper.Apply();
            SaveTestPdf("30_header_footer.pdf", stamped.GetBytes());
        }

        [Fact]
        public void Stamper_AddPageNumbers()
        {
            var pdf = CreateTestPdf("Page Numbers Test", 5);

            var stamper = new Stamper();
            stamper.LoadContent(pdf);
            stamper.AddPageNumbers("Page {page}", Stamper.PositionBottomRight);

            var stamped = stamper.Apply();
            SaveTestPdf("31_page_numbers.pdf", stamped.GetBytes());
        }

        #endregion

        #region Encryption Tests

        [Theory]
        [InlineData(EncryptionAlgorithm.RC4_40)]
        [InlineData(EncryptionAlgorithm.RC4_128)]
        [InlineData(EncryptionAlgorithm.AES_128)]
        [InlineData(EncryptionAlgorithm.AES_256)]
        public void Encryption_NeedsOneOfThePasswords(EncryptionAlgorithm algorithm)
        {
            var pdf = CreateTestPdf("Secret report", 2);
            var encrypted = new Encryptor().LoadContent(pdf).SetAlgorithm(algorithm)
                .SetPasswords("l\u00F6sen \u20AC", "author").SetPermissions(PdfPermissions.Print | PdfPermissions.Copy).Encrypt();

            System.Text.Encoding.ASCII.GetString(encrypted).Should().NotContain("Secret report");
            foreach (var wrong in new[] { null, "", "wrong" })
            {
                Action open = () => PdfParser.FromBytes(encrypted, wrong);
                open.Should().Throw<InvalidPasswordException>();
            }

            var original = PdfParser.FromBytes(pdf);
            foreach (var password in new[] { "l\u00F6sen \u20AC", "author" })
            {
                var parser = PdfParser.FromBytes(encrypted, password);
                parser.IsEncrypted.Should().BeTrue();
                parser.WasRepaired.Should().BeFalse();
                parser.IsOwner.Should().Be(password == "author");
                parser.Permissions.Should().Be(PdfPermissions.Print | PdfPermissions.Copy);
                parser.GetMetadata()!.Title.Should().Be("Secret report");
                parser.DecodeStream((PdfStream)parser.Resolve(parser.GetPage(1).Get("Contents"))).Should().Equal(
                    original.DecodeStream((PdfStream)original.Resolve(original.GetPage(1).Get("Contents"))));
            }

            // The protection is never dropped silently.
            Action merge = () => new Merger().AddContent(encrypted).Merge();
            merge.Should().Throw<SecurityException>();
            var open2 = PdfParser.FromBytes(new Encryptor().LoadContent(encrypted, "author").RemoveEncryption());
            open2.IsEncrypted.Should().BeFalse();
            open2.GetMetadata()!.Title.Should().Be("Secret report");
        }

        [Fact]
        public void Encryption_OfADamagedFile_IsStillRead()
        {
            var encrypted = new Encryptor().LoadContent(CreateTestPdf("Secret report")).SetPasswords("user").Encrypt();
            var text = System.Text.Encoding.GetEncoding("ISO-8859-1").GetString(encrypted);
            var at = text.LastIndexOf("startxref", StringComparison.Ordinal);
            var damaged = System.Text.Encoding.GetEncoding("ISO-8859-1").GetBytes(text.Substring(0, at) + "startxref\n3\n%%EOF");

            var parser = PdfParser.FromBytes(damaged, "user");

            parser.WasRepaired.Should().BeTrue();
            parser.GetMetadata()!.Title.Should().Be("Secret report");
            Action open = () => PdfParser.FromBytes(damaged);
            open.Should().Throw<InvalidPasswordException>();
        }

        [Fact]
        public void Encryption_NeedsAPassword()
        {
            Action encrypt = () => new Encryptor().LoadContent(CreateTestPdf("Open")).Encrypt();
            encrypt.Should().Throw<SecurityException>();
        }

        #endregion

        #region Digital Signature Tests

        [Fact]
        public void Signature_CreateTestCertificate()
        {
            // Create a self-signed certificate for testing
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest(
                "CN=Test Signer, O=PdfLib Tests",
                rsa,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);

            request.CertificateExtensions.Add(
                new X509KeyUsageExtension(
                    X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                    critical: true));

            var cert = request.CreateSelfSigned(
                DateTimeOffset.UtcNow.AddDays(-1),
                DateTimeOffset.UtcNow.AddYears(1));

            // Export to PFX
            var pfxBytes = cert.Export(X509ContentType.Pfx, "testpassword");
            var pfxPath = Path.Combine(_tempDir, "test_certificate.pfx");
            File.WriteAllBytes(pfxPath, pfxBytes);

            // Verify certificate info
            var certInfo = new CertificateInfo(cert);
            certInfo.Subject.Should().Contain("Test Signer");
            cert.HasPrivateKey.Should().BeTrue();
        }

        [Fact]
        public void Signature_SignDocument()
        {
            // Create test certificate
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest(
                "CN=PDF Signer, O=PdfLib, C=US",
                rsa,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);

            request.CertificateExtensions.Add(
                new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));

            var cert = request.CreateSelfSigned(
                DateTimeOffset.UtcNow.AddDays(-1),
                DateTimeOffset.UtcNow.AddYears(1));

            // Create PDF to sign
            var pdf = CreateTestPdf("Document to Sign", 1);
            var inputPath = Path.Combine(_tempDir, "unsigned.pdf");
            var outputPath = Path.Combine(_targetDir, "32_signed_document.pdf");
            File.WriteAllBytes(inputPath, pdf);

            // Sign the document
            var signer = new PdfSigner(cert, "Signature1");
            signer.SetReason("Test Signature")
                  .SetLocation("Test Location")
                  .SetContactInfo("test@example.com")
                  .SetFieldPosition(100, 100, 200, 50)
                  .SetFieldPage(1);

            signer.Sign(inputPath, outputPath);

            var signed = File.ReadAllBytes(outputPath);
            var result = new SignatureValidator(signed).Validate("Signature1");
            result.Errors.Should().BeEmpty();
            result.IsValid.Should().BeTrue();

            // Changing a signed byte must break the signature.
            var text = System.Text.Encoding.GetEncoding("ISO-8859-1").GetString(signed);
            signed[text.IndexOf("Document to Sign", StringComparison.Ordinal)] ^= 1;
            new SignatureValidator(signed).Validate("Signature1").IsValid.Should().BeFalse();
        }

        [Fact]
        public void Signature_MultipleSignatures()
        {
            // Create two certificates
            using var rsa1 = RSA.Create(2048);
            var request1 = new CertificateRequest("CN=Signer 1, O=Company A", rsa1, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request1.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            var cert1 = request1.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));

            using var rsa2 = RSA.Create(2048);
            var request2 = new CertificateRequest("CN=Signer 2, O=Company B", rsa2, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request2.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            var cert2 = request2.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));

            // Create PDF
            var pdf = CreateTestPdf("Multi-Signature Document", 1);
            var inputPath = Path.Combine(_tempDir, "multi_sign_input.pdf");
            var output1Path = Path.Combine(_tempDir, "signed_once.pdf");
            var output2Path = Path.Combine(_targetDir, "33_multi_signed.pdf");
            File.WriteAllBytes(inputPath, pdf);

            // First signature
            var signer1 = new PdfSigner(cert1, "Signature1");
            signer1.SetReason("First Approval")
                   .SetLocation("Office A")
                   .SetFieldPosition(100, 100, 150, 50)
                   .SetFieldPage(1);
            signer1.Sign(inputPath, output1Path);

            // Second signature
            var signer2 = new PdfSigner(cert2, "Signature2");
            signer2.SetReason("Second Approval")
                   .SetLocation("Office B")
                   .SetFieldPosition(300, 100, 150, 50)
                   .SetFieldPage(1);
            signer2.Sign(output1Path, output2Path);

            var validator = new SignatureValidator(output2Path);
            validator.GetSignatureFieldNames().Should().Equal("Signature1", "Signature2");
            validator.ValidateAll().Should().OnlyContain(r => r.IsValid);
        }

        [Fact]
        public void Signature_DocumentWithXrefStream_IsSignedAndValid()
        {
            var latin1 = System.Text.Encoding.GetEncoding("ISO-8859-1");
            var body = new System.IO.MemoryStream();
            var offsets = new long[4];
            void Put(string text) { var b = latin1.GetBytes(text); body.Write(b, 0, b.Length); }
            Put("%PDF-1.5\n");
            offsets[1] = body.Position; Put("1 0 obj\n<</Type /Catalog /Pages 2 0 R>>\nendobj\n");
            offsets[2] = body.Position; Put("2 0 obj\n<</Type /Pages /Kids [3 0 R] /Count 1>>\nendobj\n");
            offsets[3] = body.Position; Put("3 0 obj\n<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300]>>\nendobj\n");
            var xrefAt = body.Position;
            var rows = new System.IO.MemoryStream();
            rows.Write(new byte[] { 0, 0, 0, 0, 0, 0xFF, 0xFF }, 0, 7);
            for (var i = 1; i <= 3; i++)
                rows.Write(new byte[] { 1, 0, 0, (byte)(offsets[i] >> 8), (byte)offsets[i], 0, 0 }, 0, 7);
            rows.Write(new byte[] { 1, 0, 0, (byte)(xrefAt >> 8), (byte)xrefAt, 0, 0 }, 0, 7);
            Put("4 0 obj\n<</Type /XRef /Size 5 /W [1 4 2] /Root 1 0 R /Length " + rows.Length + ">>\nstream\n");
            body.Write(rows.ToArray(), 0, (int)rows.Length);
            Put("\nendstream\nendobj\nstartxref\n" + xrefAt + "\n%%EOF\n");

            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=Stream Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));

            var signed = new PdfSigner(cert, "Signature1").Sign(body.ToArray());

            var result = new SignatureValidator(signed).Validate("Signature1");
            result.Errors.Should().BeEmpty();
            result.IsValid.Should().BeTrue();
        }

        [Fact]
        public void Signature_ValidateSignature()
        {
            // Create and sign a document
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=Validator Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));

            var pdf = CreateTestPdf("Validation Test", 1);
            var inputPath = Path.Combine(_tempDir, "validate_input.pdf");
            var signedPath = Path.Combine(_tempDir, "validate_signed.pdf");
            File.WriteAllBytes(inputPath, pdf);

            var signer = new PdfSigner(cert, "Signature1");
            signer.SetReason("Validation Test")
                  .SetFieldPosition(100, 100, 200, 50);
            signer.Sign(inputPath, signedPath);

            // Validate the signature
            var validator = new SignatureValidator(signedPath);
            var hasSignatures = validator.HasSignatures();

            hasSignatures.Should().BeTrue();
        }

        #endregion

        #region Combined Operations

        [Fact]
        public void Combined_MergeRotateWatermark()
        {
            // Create source documents
            var pdf1 = CreateTestPdf("Report Part 1", 2);
            var pdf2 = CreateTestPdf("Report Part 2", 2);

            // Merge
            var merger = new Merger();
            merger.AddContent(pdf1).AddContent(pdf2);
            var merged = merger.Merge();

            // Rotate all pages
            var rotator = new Rotator();
            rotator.LoadContent(merged);
            rotator.RotatePages(0); // Ensure consistent orientation
            var rotated = rotator.Apply();

            // Add watermark
            var stamper = new Stamper();
            stamper.LoadContent(rotated.GetBytes());
            stamper.AddWatermark("DRAFT", rotation: 45, opacity: 0.2, new StampOptions
            {
                FontSize = 72
            });
            var final = stamper.Apply();

            SaveTestPdf("34_combined_operations.pdf", final.GetBytes());
        }

        #endregion
    }
}
