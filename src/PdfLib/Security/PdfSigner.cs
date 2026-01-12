#if !NO_BOUNCYCASTLE
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Org.BouncyCastle.Cms;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Utilities.Collections;
using Org.BouncyCastle.X509;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using BcX509Certificate = Org.BouncyCastle.X509.X509Certificate;

namespace PdfLib.Security
{
    /// <summary>
    /// Signs PDF documents with digital signatures.
    /// Requires .NET Framework 4.8+, .NET Standard 2.0+, or .NET 8.0+.
    /// </summary>
    public sealed class PdfSigner
    {
        private readonly X509Certificate2 _certificate;
        private readonly SignatureField _signatureField;
        private string? _reason;
        private string? _location;
        private string? _contactInfo;
        private DateTime? _signDate;
        private bool _embedTimestamp;
        private string? _timestampUrl;

        /// <summary>
        /// Gets the certificate info.
        /// </summary>
        public CertificateInfo CertificateInfo { get; }

        /// <summary>
        /// Creates a new PDF signer.
        /// </summary>
        public PdfSigner(X509Certificate2 certificate, string fieldName = "Signature1")
        {
            _certificate = certificate ?? throw new ArgumentNullException(nameof(certificate));

            if (!certificate.HasPrivateKey)
                throw new Exception.SecurityException("Certificate must have a private key for signing");

            CertificateInfo = new CertificateInfo(certificate);
            _signatureField = new SignatureField(fieldName);
        }

        /// <summary>
        /// Creates a signer from a PFX file.
        /// </summary>
        public static PdfSigner FromPfxFile(string path, string? password = null, string fieldName = "Signature1")
        {
            var cert = new X509Certificate2(path, password, X509KeyStorageFlags.Exportable);
            return new PdfSigner(cert, fieldName);
        }

        /// <summary>
        /// Sets the signing reason.
        /// </summary>
        public PdfSigner SetReason(string reason)
        {
            _reason = reason;
            return this;
        }

        /// <summary>
        /// Sets the signing location.
        /// </summary>
        public PdfSigner SetLocation(string location)
        {
            _location = location;
            return this;
        }

        /// <summary>
        /// Sets the contact info.
        /// </summary>
        public PdfSigner SetContactInfo(string contactInfo)
        {
            _contactInfo = contactInfo;
            return this;
        }

        /// <summary>
        /// Sets the signing date.
        /// </summary>
        public PdfSigner SetSignDate(DateTime date)
        {
            _signDate = date;
            return this;
        }

        /// <summary>
        /// Sets the signature field position and size.
        /// </summary>
        public PdfSigner SetFieldPosition(float x, float y, float width, float height)
        {
            _signatureField.X = x;
            _signatureField.Y = y;
            _signatureField.Width = width;
            _signatureField.Height = height;
            return this;
        }

        /// <summary>
        /// Sets the signature field page.
        /// </summary>
        public PdfSigner SetFieldPage(int page)
        {
            _signatureField.Page = page;
            return this;
        }

        /// <summary>
        /// Enables timestamp embedding.
        /// </summary>
        public PdfSigner SetTimestampUrl(string url)
        {
            _embedTimestamp = true;
            _timestampUrl = url;
            return this;
        }

        /// <summary>
        /// Signs a PDF file.
        /// </summary>
        public void Sign(string inputPath, string outputPath)
        {
            var inputBytes = File.ReadAllBytes(inputPath);
            var signedBytes = Sign(inputBytes);
            File.WriteAllBytes(outputPath, signedBytes);
        }

        /// <summary>
        /// Signs PDF bytes.
        /// </summary>
        public byte[] Sign(byte[] pdfBytes)
        {
            // Parse the original PDF
            var parser = PdfParser.FromBytes(pdfBytes);

            // Prepare signature field
            _signatureField.SignerName = CertificateInfo.GetDisplayName();
            _signatureField.Reason = _reason;
            _signatureField.Location = _location;
            _signatureField.ContactInfo = _contactInfo;
            _signatureField.SignDate = _signDate ?? DateTime.Now;

            using (var output = new MemoryStream())
            {
                // Copy original PDF content
                output.Write(pdfBytes, 0, pdfBytes.Length);

                // Track positions for incremental update
                var modifiedObjects = new Dictionary<int, (long offset, PdfObject obj)>();
                var encoding = Encoding.GetEncoding("ISO-8859-1");

                // Allocate new object numbers
                var maxObjNum = GetMaxObjectNumber(parser);
                var sigFieldObjNum = maxObjNum + 1;
                var sigValueObjNum = maxObjNum + 2;
                var appearanceObjNum = maxObjNum + 3;

                // Create signature value dictionary with placeholder
                var contentsSize = 8192; // Reserve space for PKCS#7 signature
                var sigValueDict = CreateSignatureValueDictionary(contentsSize);

                // Build the modified PDF
                var beforeSig = output.Position;

                // Write signature value object
                var sigValueOffset = output.Position;
                WriteIndirectObject(output, encoding, sigValueObjNum, sigValueDict);

                // Record byte range positions
                var byteRangeStart = FindByteRangePosition(output.ToArray(), sigValueOffset);
                var contentsStart = FindContentsPosition(output.ToArray(), sigValueOffset);

                // Write signature field
                var sigFieldOffset = output.Position;
                var sigFieldDict = CreateSignatureFieldDictionary(sigValueObjNum, _signatureField.Page);
                WriteIndirectObject(output, encoding, sigFieldObjNum, sigFieldDict);

                // Write appearance stream
                var appearanceOffset = output.Position;
                var appearanceStream = _signatureField.CreateAppearanceStream();
                WriteIndirectObject(output, encoding, appearanceObjNum, appearanceStream);

                // Update catalog with AcroForm if needed
                var catalog = parser.GetCatalog();
                var updatedCatalog = UpdateCatalogWithSignature(catalog, sigFieldObjNum, parser);

                var catalogObjNum = parser.RootRef!.ObjectNumber;
                var catalogOffset = output.Position;
                WriteIndirectObject(output, encoding, catalogObjNum, updatedCatalog);

                // Write incremental xref
                var xrefOffset = output.Position;
                WriteIncrementalXref(output, encoding, new[]
                {
                    (sigValueObjNum, sigValueOffset),
                    (sigFieldObjNum, sigFieldOffset),
                    (appearanceObjNum, appearanceOffset),
                    (catalogObjNum, catalogOffset)
                }, parser, sigValueObjNum + 3);

                // Update byte range in signature
                var pdfData = output.ToArray();
                var afterSig = pdfData.Length;
                UpdateByteRange(pdfData, byteRangeStart, contentsStart, contentsSize);

                // Compute hash and sign
                var dataToSign = GetDataToSign(pdfData, contentsStart, contentsSize);
                var signature = CreatePkcs7Signature(dataToSign);

                // Insert signature into contents
                InsertSignature(pdfData, contentsStart, signature, contentsSize);

                return pdfData;
            }
        }

        private PdfDictionary CreateSignatureValueDictionary(int contentsSize)
        {
            var sig = new PdfDictionary();

            sig.Set("Type", PdfName.Create("Sig"));
            sig.Set("Filter", PdfName.Create("Adobe.PPKLite"));
            sig.Set("SubFilter", PdfName.Create("adbe.pkcs7.detached"));

            if (!string.IsNullOrEmpty(_signatureField.SignerName))
                sig.Set("Name", PdfString.Literal(_signatureField.SignerName));

            if (!string.IsNullOrEmpty(_reason))
                sig.Set("Reason", PdfString.Literal(_reason));

            if (!string.IsNullOrEmpty(_location))
                sig.Set("Location", PdfString.Literal(_location));

            if (!string.IsNullOrEmpty(_contactInfo))
                sig.Set("ContactInfo", PdfString.Literal(_contactInfo));

            var signDate = _signDate ?? DateTime.Now;
            sig.Set("M", PdfString.Literal(FormatPdfDate(signDate)));

            // ByteRange placeholder
            sig.Set("ByteRange", new PdfArray(new PdfObject[]
            {
                PdfNumber.Int(0),
                PdfNumber.Int(0),
                PdfNumber.Int(0),
                PdfNumber.Int(0)
            }));

            // Contents placeholder
            var placeholder = new string('0', contentsSize * 2);
            sig.Set("Contents", PdfString.Hex(placeholder));

            return sig;
        }

        private PdfDictionary CreateSignatureFieldDictionary(int sigValueObjNum, int page)
        {
            var dict = new PdfDictionary();

            dict.Set("Type", PdfName.Create("Annot"));
            dict.Set("Subtype", PdfName.Create("Widget"));
            dict.Set("FT", PdfName.Create("Sig"));
            dict.Set("T", PdfString.Literal(_signatureField.Name));
            dict.Set("V", new PdfReference(sigValueObjNum, 0));
            dict.Set("F", PdfNumber.Int(132)); // Print | Locked
            dict.Set("Rect", _signatureField.GetRect());

            return dict;
        }

        private PdfDictionary UpdateCatalogWithSignature(PdfDictionary catalog, int sigFieldObjNum, PdfParser parser)
        {
            var updated = new PdfDictionary();

            // Copy existing catalog entries
            foreach (var entry in catalog)
            {
                updated.Set(entry.Key, entry.Value);
            }

            // Add or update AcroForm
            var acroForm = catalog.Get("AcroForm") as PdfDictionary;
            if (acroForm != null)
            {
                acroForm = parser.Resolve(acroForm) as PdfDictionary ?? new PdfDictionary();
            }
            else
            {
                acroForm = new PdfDictionary();
            }

            var newAcroForm = new PdfDictionary();
            foreach (var entry in acroForm)
            {
                newAcroForm.Set(entry.Key, entry.Value);
            }

            // Add signature field to Fields array
            var fields = newAcroForm.GetArray("Fields") ?? new PdfArray();
            var newFields = new PdfArray();
            foreach (var field in fields)
            {
                newFields.Add(field);
            }
            newFields.Add(new PdfReference(sigFieldObjNum, 0));
            newAcroForm.Set("Fields", newFields);

            // Set signature flags
            newAcroForm.Set("SigFlags", PdfNumber.Int(3)); // SignaturesExist | AppendOnly

            updated.Set("AcroForm", newAcroForm);

            return updated;
        }

        private byte[] CreatePkcs7Signature(byte[] dataToSign)
        {
            // Convert .NET certificate to BouncyCastle
            var bcCert = DotNetUtilities.FromX509Certificate(_certificate);
            var bcPrivateKey = DotNetUtilities.GetKeyPair(_certificate.GetRSAPrivateKey()).Private;

            // Create CMS signed data generator
            var generator = new CmsSignedDataGenerator();

            // Add signer
            generator.AddSignerInfoGenerator(
                new Org.BouncyCastle.Cms.SignerInfoGeneratorBuilder()
                    .Build(
                        new Org.BouncyCastle.Crypto.Operators.Asn1SignatureFactory("SHA256WITHRSA", bcPrivateKey),
                        bcCert
                    )
            );

            // Add certificate using a simple collection store
            var certStore = new SimpleCertStore(new[] { bcCert });
            generator.AddCertificates(certStore);

            // Generate detached signature
            var cmsData = new CmsProcessableByteArray(dataToSign);
            var signedData = generator.Generate(cmsData, false); // Detached

            return signedData.GetEncoded();
        }

        /// <summary>
        /// Simple certificate store implementation for BouncyCastle CMS.
        /// </summary>
        private sealed class SimpleCertStore : IStore<BcX509Certificate>
        {
            private readonly List<BcX509Certificate> _certs;

            public SimpleCertStore(IEnumerable<BcX509Certificate> certs)
            {
                _certs = new List<BcX509Certificate>(certs);
            }

            public IEnumerable<BcX509Certificate> EnumerateMatches(ISelector<BcX509Certificate>? selector)
            {
                foreach (var cert in _certs)
                {
                    if (selector == null || selector.Match(cert))
                    {
                        yield return cert;
                    }
                }
            }
        }

        private static void WriteIndirectObject(Stream stream, Encoding encoding, int objNum, PdfObject obj)
        {
            var writer = new Writer.ObjectWriter(stream);
            writer.WriteIndirectObject(objNum, 0, obj);
            var newline = encoding.GetBytes("\n");
            stream.Write(newline, 0, newline.Length);
        }

        private static void WriteIncrementalXref(Stream stream, Encoding encoding,
            (int objNum, long offset)[] entries, PdfParser parser, int newSize)
        {
            var sb = new StringBuilder();
            sb.AppendLine("xref");

            // Group entries
            Array.Sort(entries, (a, b) => a.objNum.CompareTo(b.objNum));

            foreach (var (objNum, offset) in entries)
            {
                sb.AppendLine($"{objNum} 1");
                sb.AppendLine($"{offset:D10} 00000 n ");
            }

            // Trailer
            sb.AppendLine("trailer");
            sb.Append("<<");
            sb.Append($"/Size {newSize}");
            sb.Append($"/Root {parser.RootRef!.ObjectNumber} 0 R");
            sb.Append($"/Prev {FindStartXref(parser)}");
            sb.AppendLine(">>");

            var xrefOffset = stream.Position;
            var bytes = encoding.GetBytes(sb.ToString());
            stream.Write(bytes, 0, bytes.Length);

            var startxref = encoding.GetBytes($"startxref\n{xrefOffset}\n%%EOF\n");
            stream.Write(startxref, 0, startxref.Length);
        }

        private static int GetMaxObjectNumber(PdfParser parser)
        {
            return parser.Xref.Size - 1;
        }

        private static long FindStartXref(PdfParser parser)
        {
            // This would need to find the startxref position in the original PDF
            return 0; // Simplified - would need actual implementation
        }

        private static long FindByteRangePosition(byte[] data, long searchStart)
        {
            var pattern = Encoding.ASCII.GetBytes("/ByteRange");
            for (var i = (int)searchStart; i < data.Length - pattern.Length; i++)
            {
                var match = true;
                for (var j = 0; j < pattern.Length && match; j++)
                {
                    if (data[i + j] != pattern[j])
                        match = false;
                }
                if (match)
                    return i;
            }
            return -1;
        }

        private static long FindContentsPosition(byte[] data, long searchStart)
        {
            var pattern = Encoding.ASCII.GetBytes("/Contents<");
            for (var i = (int)searchStart; i < data.Length - pattern.Length; i++)
            {
                var match = true;
                for (var j = 0; j < pattern.Length && match; j++)
                {
                    if (data[i + j] != pattern[j])
                        match = false;
                }
                if (match)
                    return i + 9; // Position after "/Contents"
            }
            return -1;
        }

        private static void UpdateByteRange(byte[] data, long byteRangePos, long contentsPos, int contentsSize)
        {
            // Find the actual hex string positions
            var hexStart = contentsPos + 1; // Skip '<'
            var hexEnd = hexStart + contentsSize * 2; // Each byte = 2 hex chars

            // ByteRange: [0, beforeContents, afterContents, toEnd]
            var beforeContents = (int)contentsPos;
            var afterContents = (int)(hexEnd + 1); // Skip '>'
            var toEnd = data.Length - afterContents;

            // Update the ByteRange array in the PDF
            // This is simplified - actual implementation needs to find and replace
        }

        private static byte[] GetDataToSign(byte[] data, long contentsPos, int contentsSize)
        {
            var hexStart = contentsPos + 1;
            var hexEnd = hexStart + contentsSize * 2;

            var beforeContents = new byte[(int)contentsPos];
            Array.Copy(data, 0, beforeContents, 0, beforeContents.Length);

            var afterContentsStart = (int)hexEnd + 1;
            var afterContents = new byte[data.Length - afterContentsStart];
            Array.Copy(data, afterContentsStart, afterContents, 0, afterContents.Length);

            var result = new byte[beforeContents.Length + afterContents.Length];
            Array.Copy(beforeContents, result, beforeContents.Length);
            Array.Copy(afterContents, 0, result, beforeContents.Length, afterContents.Length);

            return result;
        }

        private static void InsertSignature(byte[] data, long contentsPos, byte[] signature, int maxSize)
        {
            var hexStart = (int)contentsPos + 1;
            var hexSignature = BitConverter.ToString(signature).Replace("-", "");

            // Pad with zeros if needed
            hexSignature = hexSignature.PadRight(maxSize * 2, '0');

            var hexBytes = Encoding.ASCII.GetBytes(hexSignature);
            Array.Copy(hexBytes, 0, data, hexStart, Math.Min(hexBytes.Length, maxSize * 2));
        }

        private static string FormatPdfDate(DateTime date)
        {
            var offset = TimeZoneInfo.Local.GetUtcOffset(date);
            var sign = offset >= TimeSpan.Zero ? '+' : '-';
            var hours = Math.Abs(offset.Hours);
            var minutes = Math.Abs(offset.Minutes);
            return $"D:{date:yyyyMMddHHmmss}{sign}{hours:D2}'{minutes:D2}'";
        }
    }
}
#endif
