using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
#if !NO_BOUNCYCASTLE
using Org.BouncyCastle.Cms;
using Org.BouncyCastle.Security;
#endif
using PdfLib.Parser;
using PdfLib.Parser.Objects;

namespace PdfLib.Security
{
    /// <summary>
    /// Validation result for a PDF signature.
    /// </summary>
    public sealed class SignatureValidationResult
    {
        /// <summary>
        /// Gets whether the signature is valid.
        /// </summary>
        public bool IsValid { get; set; }

        /// <summary>
        /// Gets whether the document was modified after signing.
        /// </summary>
        public bool DocumentModified { get; set; }

        /// <summary>
        /// Gets whether the certificate is trusted.
        /// </summary>
        public bool CertificateTrusted { get; set; }

        /// <summary>
        /// Gets whether the certificate is expired.
        /// </summary>
        public bool CertificateExpired { get; set; }

        /// <summary>
        /// Gets the signer name.
        /// </summary>
        public string? SignerName { get; set; }

        /// <summary>
        /// Gets the signing reason.
        /// </summary>
        public string? Reason { get; set; }

        /// <summary>
        /// Gets the signing location.
        /// </summary>
        public string? Location { get; set; }

        /// <summary>
        /// Gets the signing date.
        /// </summary>
        public DateTime? SignDate { get; set; }

        /// <summary>
        /// Gets the certificate information.
        /// </summary>
        public CertificateInfo? Certificate { get; set; }

        /// <summary>
        /// Gets any validation errors.
        /// </summary>
        public List<string> Errors { get; } = new List<string>();

        /// <summary>
        /// Gets any validation warnings.
        /// </summary>
        public List<string> Warnings { get; } = new List<string>();
    }

#if !NO_BOUNCYCASTLE
    /// <summary>
    /// Validates digital signatures in PDF documents.
    /// Requires .NET Framework 4.8+, .NET Standard 2.0+, or .NET 8.0+.
    /// </summary>
    public sealed class SignatureValidator
    {
        private readonly PdfParser _parser;
        private readonly byte[] _pdfData;

        /// <summary>
        /// Creates a signature validator for a PDF file.
        /// </summary>
        public SignatureValidator(string path)
        {
            _pdfData = File.ReadAllBytes(path);
            _parser = PdfParser.FromBytes(_pdfData);
        }

        /// <summary>
        /// Creates a signature validator for PDF bytes.
        /// </summary>
        public SignatureValidator(byte[] pdfData)
        {
            _pdfData = pdfData;
            _parser = PdfParser.FromBytes(pdfData);
        }

        /// <summary>
        /// Gets whether the document has any signatures.
        /// </summary>
        public bool HasSignatures()
        {
            var acroForm = _parser.GetAcroForm();
            if (acroForm == null)
                return false;

            var fields = acroForm.GetArray("Fields");
            if (fields == null)
                return false;

            foreach (var fieldObj in fields)
            {
                var field = _parser.Resolve(fieldObj) as PdfDictionary;
                if (field == null)
                    continue;

                if (field.GetName("FT") == "Sig" && field.Has("V"))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Gets all signature fields in the document.
        /// </summary>
        public List<string> GetSignatureFieldNames()
        {
            var names = new List<string>();
            var acroForm = _parser.GetAcroForm();
            if (acroForm == null)
                return names;

            var fields = acroForm.GetArray("Fields");
            if (fields == null)
                return names;

            foreach (var fieldObj in fields)
            {
                var field = _parser.Resolve(fieldObj) as PdfDictionary;
                if (field == null)
                    continue;

                if (field.GetName("FT") == "Sig")
                {
                    var name = (field.Get("T") as PdfString)?.Text;
                    if (name != null)
                        names.Add(name);
                }
            }

            return names;
        }

        /// <summary>
        /// Validates all signatures in the document.
        /// </summary>
        public List<SignatureValidationResult> ValidateAll()
        {
            var results = new List<SignatureValidationResult>();
            var fieldNames = GetSignatureFieldNames();

            foreach (var name in fieldNames)
            {
                results.Add(Validate(name));
            }

            return results;
        }

        /// <summary>
        /// Validates a specific signature by field name.
        /// </summary>
        public SignatureValidationResult Validate(string fieldName)
        {
            var result = new SignatureValidationResult();

            try
            {
                var sigField = FindSignatureField(fieldName);
                if (sigField == null)
                {
                    result.Errors.Add($"Signature field '{fieldName}' not found");
                    return result;
                }

                var sigValue = _parser.Resolve(sigField.Get("V")!) as PdfDictionary;
                if (sigValue == null)
                {
                    result.Errors.Add("Signature value not found");
                    return result;
                }

                // Extract signature info
                result.SignerName = (sigValue.Get("Name") as PdfString)?.Text;
                result.Reason = (sigValue.Get("Reason") as PdfString)?.Text;
                result.Location = (sigValue.Get("Location") as PdfString)?.Text;

                var dateStr = (sigValue.Get("M") as PdfString)?.Text;
                if (dateStr != null)
                    result.SignDate = ParsePdfDate(dateStr);

                // Get byte range and contents
                var byteRange = sigValue.GetArray("ByteRange");
                var contents = sigValue.Get("Contents") as PdfString;

                if (byteRange == null || contents == null)
                {
                    result.Errors.Add("Invalid signature structure");
                    return result;
                }

                // Extract the signed data
                var signedData = ExtractSignedData(byteRange);
                var signatureBytes = TrimPadding(contents.Bytes);

                // Verify the PKCS#7 signature
                var verificationResult = VerifyPkcs7Signature(signedData, signatureBytes);
                result.IsValid = verificationResult.IsValid;
                result.DocumentModified = verificationResult.DocumentModified;
                result.CertificateTrusted = verificationResult.CertificateTrusted;
                result.CertificateExpired = verificationResult.CertificateExpired;
                result.Certificate = verificationResult.Certificate;
                result.Errors.AddRange(verificationResult.Errors);
                result.Warnings.AddRange(verificationResult.Warnings);
            }
            catch (System.Exception ex)
            {
                result.Errors.Add($"Validation error: {ex.Message}");
            }

            return result;
        }

        private PdfDictionary? FindSignatureField(string name)
        {
            var acroForm = _parser.GetAcroForm();
            if (acroForm == null)
                return null;

            var fields = acroForm.GetArray("Fields");
            if (fields == null)
                return null;

            foreach (var fieldObj in fields)
            {
                var field = _parser.Resolve(fieldObj) as PdfDictionary;
                if (field == null)
                    continue;

                var fieldName = (field.Get("T") as PdfString)?.Text;
                if (fieldName == name && field.GetName("FT") == "Sig")
                    return field;
            }

            return null;
        }

        /// <summary>Drops the zero padding after the DER encoded signature.</summary>
        private static byte[] TrimPadding(byte[] bytes)
        {
            if (bytes.Length < 2 || bytes[0] != 0x30 || (bytes[1] & 0x80) == 0 || (bytes[1] & 0x7F) > 3) return bytes;
            var count = bytes[1] & 0x7F;
            if (count == 0 || bytes.Length < 2 + count) return bytes;
            var length = 0;
            for (var i = 0; i < count; i++)
                length = (length << 8) | bytes[2 + i];
            var total = 2 + count + length;
            if (total >= bytes.Length) return bytes;
            var trimmed = new byte[total];
            Array.Copy(bytes, trimmed, total);
            return trimmed;
        }

        private byte[] ExtractSignedData(PdfArray byteRange)
        {
            var ranges = byteRange.ToDoubleArray();
            if (ranges.Length != 4)
                throw new Exception.SecurityException("Invalid ByteRange array");

            var offset1 = (int)ranges[0];
            var length1 = (int)ranges[1];
            var offset2 = (int)ranges[2];
            var length2 = (int)ranges[3];

            var signedData = new byte[length1 + length2];
            Array.Copy(_pdfData, offset1, signedData, 0, length1);
            Array.Copy(_pdfData, offset2, signedData, length1, length2);

            return signedData;
        }

        private SignatureValidationResult VerifyPkcs7Signature(byte[] signedData, byte[] signatureBytes)
        {
            var result = new SignatureValidationResult();

            try
            {
                // Parse the CMS signed data using BouncyCastle
                var cmsSignedData = new CmsSignedData(new CmsProcessableByteArray(signedData), signatureBytes);
                var signerInfos = cmsSignedData.GetSignerInfos();
                var signers = signerInfos.GetSigners();

                foreach (SignerInformation signer in signers)
                {
                    // Get the signer's certificate
                    var certStore = cmsSignedData.GetCertificates();
                    var certCollection = certStore.EnumerateMatches(signer.SignerID);

                    foreach (Org.BouncyCastle.X509.X509Certificate bcCert in certCollection)
                    {
                        try
                        {
                            // Verify signature
                            if (signer.Verify(bcCert))
                            {
                                result.IsValid = true;
                            }
                            else
                            {
                                result.IsValid = false;
                                result.DocumentModified = true;
                                result.Errors.Add("Document has been modified after signing");
                            }

                            // Convert to .NET certificate for additional checks
                            var certBytes = bcCert.GetEncoded();
                            var netCert = new X509Certificate2(certBytes);
                            result.Certificate = new CertificateInfo(netCert);
                            result.SignerName = result.Certificate.GetDisplayName();

                            // Check certificate validity
                            result.CertificateExpired = !result.Certificate.IsValid;
                            if (result.CertificateExpired)
                                result.Warnings.Add("Certificate has expired");

                            // Check trust
                            result.CertificateTrusted = VerifyCertificateChain(netCert);
                            if (!result.CertificateTrusted)
                                result.Warnings.Add("Certificate is not trusted");

                            break;
                        }
                        catch (System.Exception ex)
                        {
                            result.IsValid = false;
                            result.Errors.Add($"Signature verification failed: {ex.Message}");
                        }
                    }
                    break; // Only process first signer
                }
            }
            catch (System.Exception ex)
            {
                result.Errors.Add($"Failed to verify signature: {ex.Message}");
            }

            return result;
        }

        private static bool VerifyCertificateChain(X509Certificate2 cert)
        {
            using (var chain = new X509Chain())
            {
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;

                return chain.Build(cert);
            }
        }

        private static DateTime? ParsePdfDate(string dateStr)
        {
            // PDF date format: D:YYYYMMDDHHmmss+HH'mm'
            if (!dateStr.StartsWith("D:"))
                return null;

            try
            {
                var s = dateStr.Substring(2);
                var year = int.Parse(s.Substring(0, 4));
                var month = s.Length > 4 ? int.Parse(s.Substring(4, 2)) : 1;
                var day = s.Length > 6 ? int.Parse(s.Substring(6, 2)) : 1;
                var hour = s.Length > 8 ? int.Parse(s.Substring(8, 2)) : 0;
                var minute = s.Length > 10 ? int.Parse(s.Substring(10, 2)) : 0;
                var second = s.Length > 12 ? int.Parse(s.Substring(12, 2)) : 0;

                return new DateTime(year, month, day, hour, minute, second);
            }
            catch
            {
                return null;
            }
        }
    }
#endif
}
