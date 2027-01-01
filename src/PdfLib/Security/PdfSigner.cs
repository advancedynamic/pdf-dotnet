#if !NO_BOUNCYCASTLE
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
            var parser = PdfParser.FromBytes(pdfBytes);
            var latin1 = Encoding.GetEncoding("ISO-8859-1");

            var previousXref = FindStartXref(pdfBytes, latin1);
            if (previousXref < 0 || previousXref + 4 > pdfBytes.Length)
                throw new Exception.SecurityException("The document has no usable startxref.");
            var classicXref = latin1.GetString(pdfBytes, (int)previousXref, 4) == "xref";
            var trailer = new XrefParser(pdfBytes).Parse();
            if (trailer.Trailer.Has("Encrypt"))
                throw new Exception.SecurityException("Encrypted documents cannot be signed.");

            _signatureField.SignerName = CertificateInfo.GetDisplayName();
            var signDate = _signDate ?? DateTime.Now;

            var catalog = Copy(parser.GetCatalog());
            var acroForm = catalog.Get("AcroForm") is { } existing && parser.Resolve(existing) is PdfDictionary form
                ? Copy(form)
                : new PdfDictionary();
            var fields = new PdfArray();
            if (acroForm.Get("Fields") is { } list && parser.Resolve(list) is PdfArray current)
            {
                foreach (var field in current)
                {
                    if (parser.Resolve(field) is PdfDictionary dictionary && (dictionary.Get("T") as PdfString)?.Text == _signatureField.Name)
                        throw new Exception.SecurityException("The document already has a field named '" + _signatureField.Name + "'.");
                    fields.Add(field);
                }
            }

            var pageReference = FindPage(parser, Math.Max(1, _signatureField.Page));
            var page = Copy((PdfDictionary)parser.ResolveReference(pageReference));

            var size = trailer.Size;
            var valueNumber = size;
            var widgetNumber = size + 1;
            var appearanceNumber = size + 2;
            const int contentsSize = 8192; // Room for the PKCS#7 signature.

            fields.Add(new PdfReference(widgetNumber, 0));
            acroForm.Set("Fields", fields);
            acroForm.Set("SigFlags", PdfNumber.Int(3)); // SignaturesExist | AppendOnly
            catalog.Set("AcroForm", acroForm);

            var annotations = new PdfArray();
            if (page.Get("Annots") is { } annots && parser.Resolve(annots) is PdfArray present)
            {
                foreach (var annotation in present)
                    annotations.Add(annotation);
            }

            annotations.Add(new PdfReference(widgetNumber, 0));
            page.Set("Annots", annotations);

            using (var output = new MemoryStream())
            {
                void Write(string text)
                {
                    var bytes = latin1.GetBytes(text);
                    output.Write(bytes, 0, bytes.Length);
                }

                output.Write(pdfBytes, 0, pdfBytes.Length);
                Write("\n");
                var offsets = new SortedDictionary<int, long>();

                // The signature value is written by hand: ByteRange and Contents are patched in place later.
                offsets[valueNumber] = output.Position;
                Write(valueNumber + " 0 obj\n<</Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached");
                Write(Entry("Name", _signatureField.SignerName) + Entry("Reason", _reason) + Entry("Location", _location) +
                      Entry("ContactInfo", _contactInfo) + Entry("M", FormatPdfDate(signDate)));
                Write(" /ByteRange ");
                var byteRangePosition = (int)output.Position;
                const int byteRangeWidth = 36;
                Write(new string(' ', byteRangeWidth));
                Write(" /Contents ");
                var contentsPosition = (int)output.Position;
                Write("<" + new string('0', contentsSize * 2) + ">");
                Write(">>\nendobj\n");

                var rect = _signatureField.GetRect();
                offsets[widgetNumber] = output.Position;
                Write(widgetNumber + " 0 obj\n<</Type /Annot /Subtype /Widget /FT /Sig /F 132" +
                      Entry("T", _signatureField.Name) + " /V " + valueNumber + " 0 R /P " + pageReference.ObjectNumber + " " +
                      pageReference.Generation + " R /Rect " + rect.ToPdfString() + " /AP <</N " + appearanceNumber +
                      " 0 R>>>>\nendobj\n");

                var corners = rect.ToDoubleArray();
                var appearance = Appearance(signDate);
                offsets[appearanceNumber] = output.Position;
                Write(string.Format(CultureInfo.InvariantCulture,
                    "{0} 0 obj\n<</Type /XObject /Subtype /Form /BBox [0 0 {1:0.##} {2:0.##}] /Resources <</Font <</Helv " +
                    "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>>>>> /Length {3}>>\nstream\n{4}\nendstream\nendobj\n",
                    appearanceNumber, Math.Abs(corners[2] - corners[0]), Math.Abs(corners[3] - corners[1]),
                    latin1.GetByteCount(appearance), appearance));

                offsets[pageReference.ObjectNumber] = output.Position;
                WriteIndirectObject(output, latin1, pageReference.ObjectNumber, page);
                offsets[parser.RootRef!.ObjectNumber] = output.Position;
                WriteIndirectObject(output, latin1, parser.RootRef!.ObjectNumber, catalog);

                var xrefPosition = output.Position;
                var common = " /Root " + parser.RootRef!.ObjectNumber + " 0 R" +
                             (trailer.Info != null ? " /Info " + trailer.Info.ObjectNumber + " " + trailer.Info.Generation + " R" : "") +
                             (trailer.Id != null ? " /ID " + trailer.Id.ToPdfString() : "") + " /Prev " + previousXref;
                if (classicXref)
                {
                    Write("xref\n");
                    foreach (var entry in offsets)
                        Write(entry.Key + " 1\n" + entry.Value.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
                    Write("trailer\n<</Size " + (size + 3) + common + ">>\n");
                }
                else
                {
                    // The previous table is a cross-reference stream, so the update gets one too.
                    var streamNumber = size + 3;
                    offsets[streamNumber] = xrefPosition;
                    var rows = new MemoryStream();
                    var index = new StringBuilder();
                    foreach (var entry in offsets)
                    {
                        index.Append(entry.Key).Append(" 1 ");
                        rows.WriteByte(1);
                        for (var shift = 24; shift >= 0; shift -= 8) rows.WriteByte((byte)(entry.Value >> shift));
                        rows.WriteByte(0);
                        rows.WriteByte(0);
                    }

                    Write(streamNumber + " 0 obj\n<</Type /XRef /Size " + (size + 4) + " /W [1 4 2] /Index [" + index.ToString().TrimEnd() + "]" +
                          common + " /Length " + rows.Length + ">>\nstream\n");
                    output.Write(rows.ToArray(), 0, (int)rows.Length);
                    Write("\nendstream\nendobj\n");
                }

                Write("startxref\n" + xrefPosition + "\n%%EOF\n");

                var result = output.ToArray();

                // Everything except the Contents string is signed.
                var afterContents = contentsPosition + contentsSize * 2 + 2;
                var byteRange = ("[0 " + contentsPosition + " " + afterContents + " " + (result.Length - afterContents) + "]")
                    .PadRight(byteRangeWidth);
                if (byteRange.Length > byteRangeWidth)
                    throw new Exception.SecurityException("The document is too large to sign.");
                latin1.GetBytes(byteRange, 0, byteRange.Length, result, byteRangePosition);

                var signed = new byte[contentsPosition + (result.Length - afterContents)];
                Array.Copy(result, signed, contentsPosition);
                Array.Copy(result, afterContents, signed, contentsPosition, result.Length - afterContents);

                var signature = CreatePkcs7Signature(signed);
                if (signature.Length > contentsSize)
                    throw new Exception.SecurityException("The signature does not fit in the reserved space.");
                var hex = BitConverter.ToString(signature).Replace("-", "");
                latin1.GetBytes(hex, 0, hex.Length, result, contentsPosition + 1);
                return result;
            }
        }

        private static PdfDictionary Copy(PdfDictionary source)
        {
            var copy = new PdfDictionary();
            foreach (var entry in source)
                copy.Set(entry.Key, entry.Value);
            return copy;
        }

        /// <summary>A text string entry; text outside printable ASCII is written as UTF-16.</summary>
        private static string Entry(string key, string? value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var ascii = true;
            foreach (var c in value!)
                ascii &= c >= 32 && c < 127;
            var text = new StringBuilder(" /").Append(key).Append(' ');
            if (ascii)
                return text.Append('(').Append(value.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)")).Append(')').ToString();
            text.Append("<FEFF");
            foreach (var c in value)
                text.Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            return text.Append('>').ToString();
        }

        private string Appearance(DateTime signDate)
        {
            var lines = new List<string> { "Digitally signed by: " + _signatureField.SignerName };
            if (!string.IsNullOrEmpty(_reason)) lines.Add("Reason: " + _reason);
            lines.Add("Date: " + signDate.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

            var height = Math.Abs(_signatureField.GetRect().ToDoubleArray()[3] - _signatureField.GetRect().ToDoubleArray()[1]);
            var text = new StringBuilder("BT /Helv 8 Tf 10 TL ");
            text.AppendFormat(CultureInfo.InvariantCulture, "4 {0:0.##} Td", height - 10);
            foreach (var line in lines)
            {
                var safe = new StringBuilder();
                foreach (var c in line)
                    safe.Append(c >= 32 && c < 256 ? c : '?');
                text.Append(" (").Append(safe.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)")).Append(") Tj T*");
            }

            return text.Append(" ET").ToString();
        }

        private static PdfReference FindPage(PdfParser parser, int number)
        {
            var reference = parser.GetCatalog().GetReference("Pages")
                ?? throw new Exception.SecurityException("The document has no page tree.");
            var remaining = number - 1;
            for (var depth = 0; depth < 64; depth++)
            {
                var node = (PdfDictionary)parser.ResolveReference(reference);
                if (node.GetName("Type") == "Page")
                    return reference;
                PdfReference? next = null;
                foreach (var kid in node.GetArray("Kids") ?? new PdfArray())
                {
                    if (!(kid is PdfReference child)) continue;
                    var dictionary = (PdfDictionary)parser.ResolveReference(child);
                    var count = dictionary.GetName("Type") == "Pages" ? dictionary.GetInt("Count") ?? 0 : 1;
                    if (remaining < count)
                    {
                        next = child;
                        break;
                    }

                    remaining -= count;
                }

                reference = next ?? throw new Exception.SecurityException("The document has no page " + number + ".");
            }

            throw new Exception.SecurityException("The page tree is nested too deeply.");
        }

        private static long FindStartXref(byte[] data, Encoding encoding)
        {
            var from = Math.Max(0, data.Length - 2048);
            var tail = encoding.GetString(data, from, data.Length - from);
            var at = tail.LastIndexOf("startxref", StringComparison.Ordinal);
            if (at < 0) return -1;
            var digits = new StringBuilder();
            foreach (var c in tail.Substring(at + 9).TrimStart())
            {
                if (!char.IsDigit(c)) break;
                digits.Append(c);
            }

            return digits.Length == 0 ? -1 : long.Parse(digits.ToString(), CultureInfo.InvariantCulture);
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
                    .WithSignedAttributeGenerator(new DefaultSignedAttributeTableGenerator(CreateSignedAttributes(bcCert)))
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

            // PDF asks for DER. The default of BouncyCastle has indefinite lengths, which some readers refuse.
            return signedData.GetEncoded(Org.BouncyCastle.Asn1.Asn1Encodable.Der);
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

        private static void WriteIndirectObject(Stream stream, Encoding encoding, int objNum, PdfObject obj)
        {
            var writer = new Writer.ObjectWriter(stream);
            writer.WriteIndirectObject(objNum, 0, obj);
            var newline = encoding.GetBytes("\n");
            stream.Write(newline, 0, newline.Length);
        }

        private static string FormatPdfDate(DateTime date)
        {
            var offset = TimeZoneInfo.Local.GetUtcOffset(date);
            var sign = offset >= TimeSpan.Zero ? '+' : '-';
            var hours = Math.Abs(offset.Hours);
            var minutes = Math.Abs(offset.Minutes);
            return "D:" + date.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + sign +
                   hours.ToString("D2", CultureInfo.InvariantCulture) + "'" + minutes.ToString("D2", CultureInfo.InvariantCulture) + "'";
        }
    }
}
#endif
