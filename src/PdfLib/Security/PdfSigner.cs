using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Org.BouncyCastle.Cms;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Utilities.Collections;
using Org.BouncyCastle.X509;
using PdfLib.Archive;
using PdfLib.Document;
using PdfLib.Font;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Security.Experimental;
using PdfLib.Writer;
using BcX509Certificate = Org.BouncyCastle.X509.X509Certificate;

namespace PdfLib.Security
{
    /// <summary>
    /// Signs PDF documents with digital signatures.
    /// Requires .NET Framework 4.8+, .NET Standard 2.0+, or .NET 8.0+.
    /// </summary>
    public sealed class PdfSigner
    {
        private const int DefaultContentsSize = 8192; // Room for the PKCS#7 signature.

        private readonly X509Certificate2? _certificate;
        private readonly MlDsaCertificate? _mlDsaCertificate;
        private MlDsaCertificate? _counterSigner;
        private readonly SignatureField _signatureField;
        private string? _reason;
        private string? _location;
        private string? _contactInfo;
        private DateTime? _signDate;
        private TrueTypeFont? _font;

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
        /// EXPERIMENTAL: creates a signer that uses ML-DSA alone. The PDF standard does not define this yet and common
        /// PDF viewers cannot validate the signature, see <see cref="MlDsa"/>.
        /// </summary>
        public PdfSigner(MlDsaCertificate certificate, string fieldName = "Signature1")
        {
            _mlDsaCertificate = certificate ?? throw new ArgumentNullException(nameof(certificate));
            CertificateInfo = new CertificateInfo(new X509Certificate2(certificate.Certificates[0].GetEncoded()));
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
        /// Sets the signature field position and size. With a size of 0 the signature is invisible.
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
        /// Sets the font of the visible signature. Documents that conform to PDF/A need one, because it gets embedded.
        /// </summary>
        public PdfSigner SetFont(TrueTypeFont font)
        {
            _font = font ?? throw new ArgumentNullException(nameof(font));
            return this;
        }

        /// <summary>
        /// EXPERIMENTAL: adds an ML-DSA countersignature to the ordinary signature, see <see cref="MlDsa"/>.
        /// </summary>
        /// <remarks>
        /// Common PDF viewers validate the ordinary signature and do not report the countersignature. Anybody can
        /// remove it, and the ordinary signature stays valid: who depends on it has to check
        /// <see cref="PostQuantumResult.IsProtected"/>. That needs both certificates to have the same subject.
        /// </remarks>
        /// <exception cref="Exception.SecurityException">The subjects differ, or the signature itself uses ML-DSA.</exception>
        public PdfSigner SetCounterSigner(MlDsaCertificate certificate)
        {
            if (certificate == null)
                throw new ArgumentNullException(nameof(certificate));
            if (_certificate == null)
                throw new Exception.SecurityException("A hybrid signature needs an ordinary certificate for the first layer");
            if (!PostQuantumLayer.HasSameSubject(certificate.Certificates[0], DotNetUtilities.FromX509Certificate(_certificate)))
                throw new Exception.SecurityException("The ML-DSA certificate and the signer certificate must have the same subject");
            _counterSigner = certificate;
            return this;
        }

        /// <summary>
        /// Timestamps are not supported yet.
        /// </summary>
        /// <exception cref="NotSupportedException">Always, so that nobody relies on a timestamp that is not there.</exception>
        public PdfSigner SetTimestampUrl(string url)
        {
            throw new NotSupportedException("Timestamps in signatures are not supported yet.");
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
        /// Signs PDF bytes. The signature is added as an incremental update, so earlier signatures stay valid.
        /// Encrypted documents are not supported.
        /// </summary>
        public byte[] Sign(byte[] pdfBytes)
        {
            var writer = new IncrementalWriter(pdfBytes);
            var reader = writer.Reader;
            if (reader.FindWrongEntry() is { } wrong)
                throw new Exception.SecurityException("The document cannot be signed: the entry of object " + wrong + " is damaged.");

            var pages = PageTree.Collect(reader);
            var number = Math.Max(1, _signatureField.Page);
            if (number > pages.Count)
                throw new Exception.SecurityException("The document has no page " + number + ".");
            var pageReference = pages[number - 1].Reference
                ?? throw new Exception.SecurityException("Page " + number + " is not an object of its own.");

            _signatureField.SignerName = CertificateInfo.GetDisplayName();
            var signDate = _signDate ?? DateTime.Now;
            var contentsSize = GetContentsSize();

            // Everything except the Contents string is signed, so both are filled in at the end.
            var byteRange = new PdfPlaceholder(new string(' ', 36));
            var contents = new PdfPlaceholder("<" + new string('0', contentsSize * 2) + ">");
            var signature = Dictionary("Sig");
            signature.Set("Filter", PdfName.Create("Adobe.PPKLite"));
            signature.Set("SubFilter", PdfName.Create("adbe.pkcs7.detached"));
            SetText(signature, "Name", _signatureField.SignerName);
            SetText(signature, "Reason", _reason);
            SetText(signature, "Location", _location);
            SetText(signature, "ContactInfo", _contactInfo);
            SetText(signature, "M", Metadata.FormatPdfDate(signDate));
            signature.Set("ByteRange", byteRange);
            signature.Set("Contents", contents);

            var rect = _signatureField.GetRect();
            var normal = new PdfDictionary();
            normal.Set("N", writer.AddObject(Appearance(writer, signDate)));
            var widget = Dictionary("Annot");
            widget.Set("Subtype", PdfName.Create("Widget"));
            widget.Set("FT", PdfName.Create("Sig"));
            widget.Set("F", PdfNumber.Int(132));
            SetText(widget, "T", _signatureField.Name);
            widget.Set("V", writer.AddObject(signature));
            widget.Set("P", pageReference);
            widget.Set("Rect", rect);
            widget.Set("AP", normal);
            var widgetReference = writer.AddObject(widget);

            var page = Copy(pages[number - 1].Dictionary);
            var annotations = new PdfArray(reader.GetItems(page.Get("Annots")));
            annotations.Add(widgetReference);
            page.Set("Annots", annotations);
            writer.UpdateObject(pageReference, page);
            AddField(writer, widgetReference);

            var result = writer.ToArray();
            var start = (int)contents.Position;
            var end = start + contents.Text.Length;
            var range = "[0 " + start + " " + end + " " + (result.Length - end) + "]";
            if (range.Length > byteRange.Text.Length)
                throw new Exception.SecurityException("The document is too large to sign.");
            Encoding.ASCII.GetBytes(range, 0, range.Length, result, (int)byteRange.Position);

            var signed = new byte[start + (result.Length - end)];
            Array.Copy(result, signed, start);
            Array.Copy(result, end, signed, start, result.Length - end);
            var value = CreatePkcs7Signature(signed);
            if (value.Length > contentsSize)
                throw new Exception.SecurityException("The signature does not fit in the reserved space.");
            var hex = BitConverter.ToString(value).Replace("-", "");
            Encoding.ASCII.GetBytes(hex, 0, hex.Length, result, start + 1);
            return result;
        }

        /// <summary>Gets the room for the signature. ML-DSA needs far more than RSA.</summary>
        private int GetContentsSize()
        {
            const int largestMlDsaSignature = 4627;
            var size = DefaultContentsSize;
            foreach (var certificate in new[] { _mlDsaCertificate, _counterSigner })
            {
                if (certificate == null)
                    continue;
                size += largestMlDsaSignature;
                foreach (var item in certificate.Certificates)
                    size += item.GetEncoded().Length;
            }

            return size;
        }

        /// <summary>Adds the field to the form, which is an object of its own or a part of the catalog.</summary>
        private void AddField(IncrementalWriter writer, PdfReference widget)
        {
            var reader = writer.Reader;
            var catalog = reader.GetCatalog();
            var form = reader.GetDictionary(catalog.Get("AcroForm")) is { } existing ? Copy(existing) : new PdfDictionary();
            var fields = new PdfArray(reader.GetItems(form.Get("Fields")));
            foreach (var field in fields)
            {
                if (reader.GetDictionary(field) is { } dictionary && reader.GetText(dictionary.Get("T")) == _signatureField.Name)
                    throw new Exception.SecurityException("The document already has a field named '" + _signatureField.Name + "'.");
            }

            fields.Add(widget);
            form.Set("Fields", fields);
            form.Set("SigFlags", PdfNumber.Int(3)); // SignaturesExist | AppendOnly
            if (catalog.Get("AcroForm") is PdfReference reference && reader.Resolve(reference) != null)
            {
                writer.UpdateObject(reference, form);
                return;
            }

            catalog = Copy(catalog);
            catalog.Set("AcroForm", form);
            writer.UpdateObject(writer.Root, catalog);
        }

        private static PdfDictionary Dictionary(string type)
        {
            var result = new PdfDictionary();
            result.Set("Type", PdfName.Create(type));
            return result;
        }

        private static PdfDictionary Copy(PdfDictionary source)
        {
            var copy = new PdfDictionary();
            foreach (var entry in source)
                copy.Set(entry.Key, entry.Value);
            return copy;
        }

        /// <summary>A text string entry; text outside printable ASCII is written as UTF-16.</summary>
        private static void SetText(PdfDictionary target, string key, string? value)
        {
            if (string.IsNullOrEmpty(value))
                return;
            var isAscii = true;
            foreach (var c in value!)
                isAscii &= c >= 32 && c < 127;
            target.Set(key, isAscii ? PdfString.Literal(value) : PdfString.Utf16Be(value));
        }

        private PdfStream Appearance(IncrementalWriter writer, DateTime signDate)
        {
            var lines = new List<string> { "Digitally signed by: " + _signatureField.SignerName };
            if (!string.IsNullOrEmpty(_reason)) lines.Add("Reason: " + _reason);
            lines.Add("Date: " + signDate.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

            var corners = _signatureField.GetRect().ToDoubleArray();
            var width = Math.Abs(corners[2] - corners[0]);
            var height = Math.Abs(corners[3] - corners[1]);
            var form = Dictionary("XObject");
            form.Set("Subtype", PdfName.Create("Form"));
            form.Set("BBox", PdfArray.FromNumbers(0, 0, width, height));
            form.Set("Resources", new PdfDictionary());
            if (width <= 0 || height <= 0)
                return new PdfStream(form, new byte[0]);
            if (_font == null && DeclaresPdfA(writer.Reader))
                throw new Exception.SecurityException("The document conforms to PDF/A, which needs embedded fonts. " +
                    "Use SetFont(), or make the signature invisible with SetFieldPosition(0, 0, 0, 0).");

            IEmbeddableFont? embedded = _font;
            var text = new StringBuilder("BT /Helv 8 Tf 10 TL ");
            text.AppendFormat(CultureInfo.InvariantCulture, "4 {0:0.##} Td", height - 10);
            foreach (var line in lines)
            {
                var safe = new StringBuilder();
                if (embedded != null)
                {
                    foreach (var c in line)
                        safe.Append(embedded.HasCharacter(c) ? c : '?');
                    text.Append(" <").Append(BitConverter.ToString(embedded.EncodeText(safe.ToString())).Replace("-", "")).Append("> Tj T*");
                    continue;
                }

                foreach (var c in line)
                    safe.Append(c >= 32 && c < 256 ? c : '?');
                text.Append(" (").Append(safe.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)")).Append(") Tj T*");
            }

            var font = Dictionary("Font");
            font.Set("Subtype", PdfName.Create("Type1"));
            font.Set("BaseFont", PdfName.Create("Helvetica"));
            font.Set("Encoding", PdfName.Create("WinAnsiEncoding"));
            var fonts = new PdfDictionary();
            fonts.Set("Helv", embedded != null ? embedded.WriteTo(writer.AddObject) : (PdfObject)font);
            form.Set("Resources", new PdfDictionary().Set("Font", fonts));
            return new PdfStream(form, Encoding.GetEncoding("ISO-8859-1").GetBytes(text.Append(" ET").ToString()));
        }

        /// <summary>Checks if the metadata says that the document conforms to PDF/A.</summary>
        private static bool DeclaresPdfA(DocumentReader reader)
        {
            try
            {
                return reader.Resolve(reader.GetCatalog().Get("Metadata")) is StreamSlice metadata &&
                    XmpMetadata.HasConformance(reader.Decode(metadata));
            }
            catch (System.Exception e) when (e is Exception.PdfException || e is NotSupportedException || e is InvalidDataException)
            {
                return false;
            }
        }

        private byte[] CreatePkcs7Signature(byte[] dataToSign)
        {
            if (_mlDsaCertificate != null || _counterSigner != null)
                MlDsa.AssertEnabled();
            if (_mlDsaCertificate != null)
                return CreateMlDsaSignature(dataToSign, _mlDsaCertificate);

            // Convert .NET certificate to BouncyCastle
            var bcCert = DotNetUtilities.FromX509Certificate(_certificate);
            var bcPrivateKey = DotNetUtilities.GetKeyPair(_certificate!.GetRSAPrivateKey()).Private;

            // Create CMS signed data generator
            var generator = new CmsSignedDataGenerator();

            // Add signer
            generator.AddSignerInfoGenerator(
                new Org.BouncyCastle.Cms.SignerInfoGeneratorBuilder()
                    .WithSignedAttributeGenerator(new DefaultSignedAttributeTableGenerator(CreateSignedAttributes(bcCert)))
                    .Build(
                        new Org.BouncyCastle.Crypto.Operators.Asn1SignatureFactory("SHA256WITHRSA", bcPrivateKey),
                        bcCert
                    )
            );

            // Add certificate using a simple collection store
            var certificates = new List<BcX509Certificate> { bcCert };
            if (_counterSigner != null)
                certificates.AddRange(_counterSigner.Certificates);
            generator.AddCertificates(new SimpleCertStore(certificates));

            // Generate detached signature
            var cmsData = new CmsProcessableByteArray(dataToSign);
            var signedData = generator.Generate(cmsData, false); // Detached
            if (_counterSigner != null)
                signedData = AddCounterSignature(signedData, bcCert, _counterSigner);

            // PDF asks for DER. The default of BouncyCastle has indefinite lengths, which some readers refuse.
            return signedData.GetEncoded(Org.BouncyCastle.Asn1.Asn1Encodable.Der);
        }

        private static CmsSignedData AddCounterSignature(CmsSignedData signedData, BcX509Certificate certificate, MlDsaCertificate counterSigner)
        {
            var signers = new List<SignerInformation>();
            foreach (var signer in signedData.GetSignerInfos().GetSigners())
            {
                var counterSignature = PostQuantumLayer.CounterSign(signer.GetSignature(), certificate, counterSigner);
                signers.Add(SignerInformation.ReplaceUnsignedAttributes(signer, new Org.BouncyCastle.Asn1.Cms.AttributeTable(
                    new Org.BouncyCastle.Asn1.Asn1EncodableVector(new Org.BouncyCastle.Asn1.Cms.Attribute(
                        Org.BouncyCastle.Asn1.Cms.CmsAttributes.CounterSignature, new Org.BouncyCastle.Asn1.DerSet(counterSignature))))));
            }

            return CmsSignedData.ReplaceSigners(signedData, new SignerInformationStore(signers));
        }

        /// <summary>Signs as in RFC 9882: pure ML-DSA over the signed attributes, which have a SHA-512 digest.</summary>
        private static byte[] CreateMlDsaSignature(byte[] dataToSign, MlDsaCertificate certificate)
        {
            var type = Org.BouncyCastle.Asn1.Pkcs.PkcsObjectIdentifiers.IdAASigningCertificateV2;
            var attributes = new Org.BouncyCastle.Asn1.Cms.AttributeTable(
                new Org.BouncyCastle.Asn1.Asn1EncodableVector(new Org.BouncyCastle.Asn1.Cms.Attribute(
                    type, new Org.BouncyCastle.Asn1.DerSet(PostQuantumLayer.IdentifyCertificates(certificate.Certificates[0])))));
            var generator = new CmsSignedDataGenerator();
            generator.AddSignerInfoGenerator(new SignerInfoGeneratorBuilder()
                .WithSignedAttributeGenerator(new DefaultSignedAttributeTableGenerator(attributes))
                .Build(new Org.BouncyCastle.Crypto.Operators.Asn1SignatureFactory(
                    MlDsa.GetOid(certificate.PrivateKey).Id, certificate.PrivateKey, new SecureRandom()), certificate.Certificates[0]));
            generator.AddCertificates(new SimpleCertStore(certificate.Certificates));
            return generator.Generate(new CmsProcessableByteArray(dataToSign), false).GetEncoded(Org.BouncyCastle.Asn1.Asn1Encodable.Der);
        }

        /// <summary>
        /// Names the certificate in the signed data. Without it, the certificate next to the signature
        /// could be replaced by another one with the same key.
        /// </summary>
        private static Org.BouncyCastle.Asn1.Cms.AttributeTable CreateSignedAttributes(BcX509Certificate certificate)
        {
            var hash = DigestUtilities.CalculateDigest("SHA-256", certificate.GetEncoded());
            var type = Org.BouncyCastle.Asn1.Pkcs.PkcsObjectIdentifiers.IdAASigningCertificateV2;
            var value = new Org.BouncyCastle.Asn1.Ess.SigningCertificateV2(new Org.BouncyCastle.Asn1.Ess.EssCertIDv2(hash));
            return new Org.BouncyCastle.Asn1.Cms.AttributeTable(
                new Org.BouncyCastle.Asn1.Asn1EncodableVector(
                    new Org.BouncyCastle.Asn1.Cms.Attribute(type, new Org.BouncyCastle.Asn1.DerSet(value))));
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
    }
}
