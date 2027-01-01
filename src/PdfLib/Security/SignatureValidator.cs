using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using PdfLib.Exception;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Cms;
using Org.BouncyCastle.Asn1.Ess;
using Org.BouncyCastle.Asn1.Nist;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Cms;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Pkix;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Tsp;
using Org.BouncyCastle.Utilities;
using Org.BouncyCastle.Utilities.Collections;
using Org.BouncyCastle.X509;
using Org.BouncyCastle.X509.Store;
using PdfLib.Security.Experimental;
using PdfLib.Security.Validation;
using BcX509Certificate = Org.BouncyCastle.X509.X509Certificate;
using SecurityException = PdfLib.Exception.SecurityException;

namespace PdfLib.Security
{
    /// <summary>
    /// What was appended to a file after a signature.
    /// </summary>
    public enum SignatureChanges
    {
        /// <summary>Nothing: the signature covers the whole file.</summary>
        None,

        /// <summary>Only data for the validation of signatures, such as certificates.</summary>
        ValidationData,

        /// <summary>Further signatures, also together with validation data. All of them are intact.</summary>
        Signatures,

        /// <summary>Anything that is not known to be harmless.</summary>
        Other,
    }

    /// <summary>
    /// Validation result for a PDF signature.
    /// </summary>
    public sealed class SignatureValidationResult
    {
        /// <summary>
        /// Gets the full name of the signature field.
        /// </summary>
        public string? FieldName { get; set; }

        /// <summary>
        /// Gets whether the signature is intact and nothing was added to the document afterwards but
        /// further signatures and validation data. Says nothing about who signed: see
        /// <see cref="CertificateTrusted"/>.
        /// </summary>
        public bool IsValid { get; set; }

        /// <summary>
        /// Gets whether the signed bytes match the signature value. The document can have been changed
        /// by an update that the signature does not cover: see <see cref="LaterChanges"/>.
        /// </summary>
        public bool IsIntact { get; set; }

        /// <summary>
        /// Gets whether the document was modified after signing.
        /// </summary>
        public bool DocumentModified { get; set; }

        /// <summary>
        /// Gets whether the signature covers the file to the last byte.
        /// </summary>
        public bool CoversWholeDocument { get; set; }

        /// <summary>
        /// Gets what was appended to the file after this signature.
        /// </summary>
        public SignatureChanges LaterChanges { get; set; } = SignatureChanges.Other;

        /// <summary>
        /// Gets whether this is a document timestamp and not the signature of a person.
        /// </summary>
        public bool IsTimestamp { get; set; }

        /// <summary>
        /// Gets whether the certificate leads to one of the trusted roots given to
        /// the validator and is meant for signatures. Always false without roots.
        /// Revocation is not checked.
        /// </summary>
        public bool CertificateTrusted { get; set; }

        /// <summary>
        /// Gets whether the certificate is expired.
        /// </summary>
        public bool CertificateExpired { get; set; }

        /// <summary>
        /// Gets the name in the certificate of the signer. Null if the signature is not intact.
        /// </summary>
        public string? SignerName { get; set; }

        /// <summary>
        /// Gets the name in the signature dictionary, which the signer chose freely.
        /// </summary>
        public string? ClaimedName { get; set; }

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
        /// EXPERIMENTAL: gets the state of the ML-DSA layer. Null if it was not checked: for timestamps, and always
        /// unless <see cref="MlDsa.Enable"/> was called. In hybrid mode all other properties describe the ordinary
        /// signature, whatever the state of this layer.
        /// </summary>
        public PostQuantumResult? PostQuantum { get; internal set; }

        /// <summary>
        /// Gets any validation errors.
        /// </summary>
        public List<string> Errors { get; } = new List<string>();

        /// <summary>
        /// Gets any validation warnings.
        /// </summary>
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>
    /// Validates digital signatures in PDF documents.
    /// Requires .NET Framework 4.8+, .NET Standard 2.0+, or .NET 8.0+.
    /// </summary>
    public sealed class SignatureValidator
    {
        private const int MaxSignatures = 200;
        private const int MaxCertificates = 50;
        private const int MaxPathLength = 8;
        private const int MinimumRsaBits = 1024;

        private static readonly HashSet<string> SecureDigests = new HashSet<string>
        {
            NistObjectIdentifiers.IdSha256.Id, NistObjectIdentifiers.IdSha384.Id, NistObjectIdentifiers.IdSha512.Id,
        };

        /// <summary>Purposes of certificates for documents. Only matters for certificates that name any.</summary>
        private static readonly HashSet<string> SigningPurposes = new HashSet<string>
        {
            "1.3.6.1.5.5.7.3.36", // document signing
            "1.3.6.1.5.5.7.3.4", // e-mail protection
            "2.5.29.37.0", // any
            "1.2.840.113583.1.1.5", // Adobe authentic documents
            "1.3.6.1.4.1.311.10.3.12", // Microsoft document signing
        };

        private readonly bool _checksMlDsa = MlDsa.IsEnabled;
        private readonly byte[] _pdfData;
        private readonly DocumentReader _reader;
        private readonly RevisionComparer _comparer;
        private readonly List<BcX509Certificate> _trustedRoots = new List<BcX509Certificate>();
        private readonly Dictionary<int, SignatureCheck> _checks = new Dictionary<int, SignatureCheck>();
        private List<FieldNode>? _fields;
        private bool? _hasWrongEntry;

        /// <summary>
        /// Creates a signature validator for a PDF file.
        /// </summary>
        /// <exception cref="ParserException">The structure of the file is damaged.</exception>
        public SignatureValidator(string path) : this(File.ReadAllBytes(path))
        {
        }

        /// <summary>
        /// Creates a signature validator for PDF bytes.
        /// </summary>
        /// <exception cref="ParserException">The structure of the file is damaged.</exception>
        public SignatureValidator(byte[] pdfData)
        {
            _pdfData = pdfData ?? throw new ArgumentNullException(nameof(pdfData));
            _reader = new DocumentReader(pdfData, pdfData.Length);
            _comparer = new RevisionComparer(pdfData, _reader, IsIntact);
        }

        /// <summary>
        /// Adds a certificate that ends a chain of trust: usually the root of a certification authority.
        /// Without any, no signer is trusted. The certificates of the operating system are not used.
        /// </summary>
        public SignatureValidator AddTrustedRoot(X509Certificate2 certificate)
        {
            if (certificate == null)
                throw new ArgumentNullException(nameof(certificate));
            _trustedRoots.Add(new X509CertificateParser().ReadCertificate(certificate.RawData));
            return this;
        }

        /// <summary>
        /// Gets whether the document has any signatures.
        /// </summary>
        public bool HasSignatures()
        {
            return GetFields().Any(IsSigned);
        }

        /// <summary>
        /// Gets the full names of all signature fields in the document, also of empty ones.
        /// </summary>
        public List<string> GetSignatureFieldNames()
        {
            return GetFields().Select(field => field.Name).ToList();
        }

        /// <summary>
        /// Validates all signatures in the document. Empty signature fields are left out.
        /// </summary>
        /// <returns>
        /// One result for each signature. The list is empty if the document has none, so check that as well.
        /// </returns>
        public List<SignatureValidationResult> ValidateAll()
        {
            return GetFields().Where(IsSigned).Select(Validate).ToList();
        }

        /// <summary>
        /// Validates a specific signature by field name.
        /// </summary>
        public SignatureValidationResult Validate(string fieldName)
        {
            var fields = GetFields().Where(field => field.Name == fieldName).ToList();
            if (fields.Count == 1)
                return Validate(fields[0]);

            var result = CreateResult(fieldName);
            result.Errors.Add(fields.Count == 0
                ? $"Signature field '{fieldName}' not found"
                : $"The document has several signature fields with the name '{fieldName}'");
            return result;
        }

        private List<FieldNode> GetFields()
        {
            return _fields ??= SignedForm.GetFields(_reader).Where(field => field.IsSignature).ToList();
        }

        private bool IsSigned(FieldNode field) => field.Dictionary.Has("V");

        private bool IsIntact(PdfReference value)
        {
            return GetFields().FirstOrDefault(field => value.Equals(field.Dictionary.Get("V") as PdfReference)) is { } found &&
                   GetCheck(found).Error == null;
        }

        private SignatureValidationResult CreateResult(string name) => new SignatureValidationResult
        {
            FieldName = name,
            PostQuantum = _checksMlDsa ? new PostQuantumResult(PostQuantumMode.None, PostQuantumStatus.Invalid) : null,
        };

        private SignatureValidationResult Validate(FieldNode field)
        {
            var result = CreateResult(field.Name);
            try
            {
                if (!IsSigned(field))
                    throw new SecurityException("The signature field is empty");
                if (_reader.GetDictionary(field.Dictionary.Get("V")) is { } signature)
                {
                    result.ClaimedName = _reader.GetText(signature.Get("Name"));
                    result.Reason = _reader.GetText(signature.Get("Reason"));
                    result.Location = _reader.GetText(signature.Get("Location"));
                    if (_reader.GetText(signature.Get("M")) is { } date)
                        result.SignDate = ParsePdfDate(date);
                    result.IsTimestamp = _reader.GetName(signature.Get("SubFilter")) == "ETSI.RFC3161";
                }

                var check = GetCheck(field);
                if (_checksMlDsa)
                    result.PostQuantum = result.IsTimestamp ? null : CheckPostQuantumLayer(check);
                result.DocumentModified = check.IsDigestWrong;
                if (check.Error != null)
                    throw new SecurityException(check.Error);

                result.IsIntact = true;
                result.CoversWholeDocument = check.End == _pdfData.Length;
                result.LaterChanges = _comparer.Compare(check.End);
                result.DocumentModified = result.LaterChanges == SignatureChanges.Other;
                if (result.DocumentModified)
                {
                    result.Errors.Add(_comparer.IsIncomplete
                        ? "The document is too large to check what was changed after this signature"
                        : "The document was changed after this signature");
                }

                var isForbidden = result.LaterChanges == SignatureChanges.Signatures && check.CertificationLevel == 1;
                if (isForbidden)
                    result.Errors.Add("The certification does not allow the later changes");
                _hasWrongEntry ??= _reader.FindWrongEntry() != null;
                if (_hasWrongEntry == true)
                    result.Errors.Add("The cross-reference data of the document is damaged");
                result.IsValid = !result.DocumentModified && !isForbidden && _hasWrongEntry == false;

                DescribeCertificate(result, check);
            }
            catch (System.Exception ex)
            {
                // Files can be damaged in many ways. All of them mean that the signature is not valid.
                result.IsValid = false;
                result.Errors.Add(ex.Message);
            }

            return result;
        }

        private void DescribeCertificate(SignatureValidationResult result, SignatureCheck check)
        {
            var certificate = check.Certificate!;
            result.Certificate = new CertificateInfo(new X509Certificate2(certificate.GetEncoded()));
            result.SignerName = result.Certificate.GetDisplayName();
            result.CertificateExpired = !result.Certificate.IsValid;
            if (result.CertificateExpired)
                result.Warnings.Add("The certificate is expired or not valid yet");

            var problem = FindTrustProblem(certificate, check.Certificates, result.IsTimestamp, _trustedRoots);
            result.CertificateTrusted = problem == null;
            if (problem != null)
                result.Warnings.Add("The certificate is not trusted: " + problem);
        }

        private PostQuantumResult CheckPostQuantumLayer(SignatureCheck check)
        {
            if (check.Certificate == null || check.Signer == null)
                return new PostQuantumResult(PostQuantumMode.None, PostQuantumStatus.Invalid);

            try
            {
                var isPure = MlDsa.GetPublicKey(check.Certificate) != null;
                var counterSignatures = isPure ? null : PostQuantumLayer.FindCounterSignatures(check.Signer);
                if (counterSignatures?.Count == 0)
                    return new PostQuantumResult(PostQuantumMode.None, PostQuantumStatus.Missing);
                var mode = isPure ? PostQuantumMode.Pure : PostQuantumMode.Hybrid;
                var invalid = new PostQuantumResult(mode, PostQuantumStatus.Invalid);
                if (check.Error != null)
                {
                    invalid.Errors.Add("The signature is not intact");
                    return invalid;
                }

                if (counterSignatures == null)
                    return DescribePostQuantumLayer(mode, check.Certificate, check);

                // One good countersignature is enough, whatever somebody may have added to it.
                PostQuantumResult? best = null;
                foreach (var counterSignature in counterSignatures)
                {
                    try
                    {
                        var counterSigner = PostQuantumLayer.Verify(counterSignature, check.Signer.GetSignature(), check.Certificate, check.Certificates);
                        var result = DescribePostQuantumLayer(mode, counterSigner, check);
                        if (result.IsProtected)
                            return result;
                        best ??= result;
                    }
                    catch (System.Exception ex)
                    {
                        invalid.Errors.Add(ex.Message);
                    }
                }

                return best ?? invalid;
            }
            catch (System.Exception ex)
            {
                var result = new PostQuantumResult(PostQuantumMode.None, PostQuantumStatus.Invalid);
                result.Errors.Add(ex.Message);
                return result;
            }
        }

        /// <summary>Describes an ML-DSA layer whose signature is valid.</summary>
        private PostQuantumResult DescribePostQuantumLayer(PostQuantumMode mode, BcX509Certificate certificate, SignatureCheck check)
        {
            var result = new PostQuantumResult(mode, PostQuantumStatus.Valid)
            {
                ParameterSet = MlDsa.GetParameterSet(MlDsa.GetPublicKey(certificate)!),
                Certificate = new CertificateInfo(new X509Certificate2(certificate.GetEncoded())),
            };

            // A certificate issued with RSA or ECDSA gives no protection: who can break that could issue one for any
            // ML-DSA key. So the chain has to work with the ML-DSA certificates alone.
            var roots = _trustedRoots.Where(root => MlDsa.GetPublicKey(root) != null).ToList();
            var others = check.Certificates.Where(item => MlDsa.GetPublicKey(item) != null).ToList();
            if (FindTrustProblem(certificate, others, false, roots) != null)
            {
                var problem = FindTrustProblem(certificate, check.Certificates, false, _trustedRoots);
                result.Errors.Add(problem != null
                    ? "The ML-DSA certificate is not trusted: " + problem
                    : "The ML-DSA certificate was issued with another algorithm, which a quantum computer may break");
            }

            if (!PostQuantumLayer.HasSameSubject(certificate, check.Certificate!))
                result.Errors.Add("The ML-DSA certificate has another subject than the signer certificate");
            result.IsProtected = result.Errors.Count == 0;
            return result;
        }

        private SignatureCheck GetCheck(FieldNode field)
        {
            var number = (field.Dictionary.Get("V") as PdfReference)?.ObjectNumber ?? 0;
            if (_checks.TryGetValue(number, out var known))
                return known;
            var check = new SignatureCheck();
            try
            {
                if (_reader.IsEncrypted)
                    throw new SecurityException("Signatures of encrypted documents cannot be validated");
                if (GetFields().Count(IsSigned) > MaxSignatures)
                    throw new SecurityException("The document has too many signatures");
                if (number == 0)
                    throw new SecurityException("The signature dictionary is not an indirect object");
                if (GetFields().Count(other => (other.Dictionary.Get("V") as PdfReference)?.ObjectNumber == number) > 1)
                    throw new SecurityException("Several fields use the same signature");
                Verify(check, (PdfReference)field.Dictionary.Get("V")!);
            }
            catch (System.Exception ex)
            {
                check.Error = ex.Message;
            }

            return _checks[number] = check;
        }

        private void Verify(SignatureCheck check, PdfReference reference)
        {
            var signature = _reader.GetDictionary(reference) ?? throw new SecurityException("The signature dictionary is missing");
            check.CertificationLevel = GetCertificationLevel(signature);
            var (start, resume, end) = ReadByteRange(signature, reference);
            check.End = end;
            var content = new SignedRanges(_pdfData, start, resume, end);
            var value = ReadContents(signature);

            switch (_reader.GetName(signature.Get("SubFilter")))
            {
                case "ETSI.RFC3161":
                    VerifyTimestamp(check, value, content);
                    break;
                case "adbe.pkcs7.detached":
                    VerifySignature(check, value, content, false);
                    break;
                case "ETSI.CAdES.detached":
                    VerifySignature(check, value, content, true);
                    break;
                default:
                    throw new SecurityException("The format of the signature is not supported");
            }
        }

        /// <summary>
        /// Checks the shape of /ByteRange: everything up to a certain position is signed, except the value
        /// of /Contents in this very dictionary.
        /// </summary>
        private (int Start, int Resume, int End) ReadByteRange(PdfDictionary signature, PdfReference reference)
        {
            var range = new List<int>();
            foreach (var item in _reader.GetItems(signature.Get("ByteRange")))
            {
                if (!(item is PdfNumber number) || !number.IsInteger || number.Value < 0 || number.Value > _pdfData.Length)
                    throw new SecurityException("The ByteRange does not match the file");
                range.Add((int)number.Value);
            }

            if (range.Count != 4)
                throw new SecurityException("The ByteRange does not have four numbers");

            int start = range[1], resume = range[2], rest = range[3];
            if (range[0] != 0 || start < 1 || resume < start + 2L || rest < 1 || rest > _pdfData.Length - resume)
                throw new SecurityException("The ByteRange does not match the file");

            // The gap has to be one hexadecimal string with its delimiters.
            if (_pdfData[start] != '<' || _pdfData[resume - 1] != '>')
                throw new SecurityException("The ByteRange leaves out more than the signature value");
            for (var i = start + 1; i < resume - 1; i++)
            {
                var b = _pdfData[i];
                if (!((b >= '0' && b <= '9') || (b >= 'a' && b <= 'f') || (b >= 'A' && b <= 'F')))
                    throw new SecurityException("The ByteRange leaves out more than the signature value");
            }

            var entry = _reader.Entries[reference.ObjectNumber];
            if (entry.Kind != EntryKind.InUse || entry.Position >= start)
                throw new SecurityException("The ByteRange belongs to another signature");

            // Put a marker into the gap and read the object again: it has to come back as /Contents.
            var marker = Guid.NewGuid().ToString("N");
            var copy = DocumentReader.ReadWithMarker(_pdfData, entry.Position, reference.ObjectNumber, start, resume, marker);
            if (!(copy?.Get("Contents") is PdfString value) || value.Value != marker)
                throw new SecurityException("The ByteRange leaves out something else than the signature value");

            return (start, resume, resume + rest);
        }

        /// <summary>Gets the signature value without the padding.</summary>
        private byte[] ReadContents(PdfDictionary signature)
        {
            if (!(_reader.Resolve(signature.Get("Contents")) is PdfString text))
                throw new SecurityException("The signature value is missing");

            var bytes = text.Bytes;
            var total = Asn1Scanner.GetLength(bytes);
            for (var i = total; i < bytes.Length; i++)
            {
                if (bytes[i] != 0)
                    throw new SecurityException("There is unexpected data after the signature value");
            }

            var result = new byte[total];
            Buffer.BlockCopy(bytes, 0, result, 0, total);
            return result;
        }

        private void VerifySignature(SignatureCheck check, byte[] value, SignedRanges content, bool isCades)
        {
            var cms = new CmsSignedData(content, value);
            if (Org.BouncyCastle.Asn1.Cms.SignedData.GetInstance(cms.ContentInfo.Content).EncapContentInfo.Content != null)
                throw new SecurityException("The signature is for embedded data, not for the document");

            var signer = ReadSigner(check, cms);
            CheckAlgorithms(signer, check.Certificate!, _checksMlDsa);
            var type = GetSignedAttribute(signer, CmsAttributes.ContentType);
            if (!CmsObjectIdentifiers.Data.Equals(type))
                throw new SecurityException("The signature is for another type of content");
            CheckDigest(check, signer, content);
            CheckSigningCertificate(signer, check.Certificate!, isCades);

            // With the key and not with the certificate, which would bring in the time that the signer claims.
            if (!signer.Verify(check.Certificate!.GetPublicKey()))
                throw new SecurityException("The signature value is wrong");
        }

        private static void VerifyTimestamp(SignatureCheck check, byte[] value, SignedRanges content)
        {
            var cms = new CmsSignedData(value);
            CheckAlgorithms(ReadSigner(check, cms), check.Certificate!, false);
            var token = new TimeStampToken(cms);
            var imprint = token.TimeStampInfo.MessageImprintAlgOid;
            if (!SecureDigests.Contains(imprint))
                throw new SecurityException("The digest algorithm of the timestamp is not accepted");
            if (!Arrays.FixedTimeEquals(content.GetDigest(imprint), token.TimeStampInfo.GetMessageImprintDigest()))
            {
                check.IsDigestWrong = true;
                throw new SecurityException("The document does not match the digest in the timestamp");
            }

            // Also checks the purpose of the certificate and that it was valid at the time.
            token.Validate(check.Certificate!);
        }

        private static SignerInformation ReadSigner(SignatureCheck check, CmsSignedData cms)
        {
            if (!CmsObjectIdentifiers.SignedData.Equals(cms.ContentInfo.ContentType))
                throw new SecurityException("The signature value is not signed data");
            var signers = cms.GetSignerInfos().GetSigners();
            if (signers.Count != 1)
                throw new SecurityException("The signature value does not have exactly one signer");
            var signer = signers.First();
            var store = cms.GetCertificates();
            check.Certificate = store.EnumerateMatches(signer.SignerID).FirstOrDefault()
                ?? throw new SecurityException("The certificate of the signer is missing");
            check.Certificates = store.EnumerateMatches(null).Take(MaxCertificates).ToList();
            check.Signer = signer;
            return signer;
        }

        private static void CheckAlgorithms(SignerInformation signer, BcX509Certificate certificate, bool allowsMlDsa)
        {
            if (!SecureDigests.Contains(signer.DigestAlgOid))
                throw new SecurityException("The digest algorithm of the signature is not accepted");
            if (signer.EncryptionAlgOid == PkcsObjectIdentifiers.IdRsassaPss.Id)
            {
                var parameters = RsassaPssParameters.GetInstance(signer.EncryptionAlgParams);
                if (parameters.HashAlgorithm.Algorithm.Id != signer.DigestAlgOid)
                    throw new SecurityException("The signature uses two different digest algorithms");
            }

            switch (certificate.GetPublicKey())
            {
                case RsaKeyParameters rsa when rsa.Modulus.BitLength >= MinimumRsaBits:
                case ECPublicKeyParameters _:
                    return;
                case MLDsaPublicKeyParameters _ when allowsMlDsa && MlDsa.GetPublicKey(certificate) is { } key:
                    if (signer.DigestAlgOid != NistObjectIdentifiers.IdSha512.Id)
                        throw new SecurityException("ML-DSA signatures need the digest algorithm SHA-512");
                    if (!MlDsa.IsAlgorithmOf(signer.SignerInfo.SignatureAlgorithm, key))
                        throw new SecurityException("The signature was not made with the key in the certificate");
                    return;
                default:
                    throw new SecurityException("The key of the signer is too short or not supported");
            }
        }

        private static void CheckDigest(SignatureCheck check, SignerInformation signer, SignedRanges content)
        {
            if (!(GetSignedAttribute(signer, CmsAttributes.MessageDigest) is Asn1OctetString digest))
                throw new SecurityException("The signature has no digest of the document");
            if (Arrays.FixedTimeEquals(content.GetDigest(signer.DigestAlgOid), digest.GetOctets()))
                return;
            check.IsDigestWrong = true;
            throw new SecurityException("The document does not match the signed digest: it was modified");
        }

        /// <summary>Gets the only value of an attribute, which must not be present twice.</summary>
        private static Asn1Encodable? GetSignedAttribute(SignerInformation signer, DerObjectIdentifier type)
        {
            var attributes = signer.SignedAttributes?.GetAll(type);
            if (attributes == null || attributes.Count == 0)
                return null;
            if (attributes.Count > 1 || !(attributes[0] is Org.BouncyCastle.Asn1.Cms.Attribute attribute) || attribute.AttrValues.Count != 1)
                throw new SecurityException("An attribute of the signature is not unique");
            return attribute.AttrValues[0];
        }

        private static void CheckSigningCertificate(SignerInformation signer, BcX509Certificate certificate, bool isRequired)
        {
            var encoded = certificate.GetEncoded();
            byte[] expected, actual;
            if (GetSignedAttribute(signer, PkcsObjectIdentifiers.IdAASigningCertificateV2) is { } second)
            {
                var identifier = SigningCertificateV2.GetInstance(second).GetCerts().First();
                if (!SecureDigests.Contains(identifier.HashAlgorithm.Algorithm.Id))
                    throw new SecurityException("The digest algorithm of the signature is not accepted");
                expected = identifier.GetCertHash();
                actual = DigestUtilities.CalculateDigest(identifier.HashAlgorithm.Algorithm.Id, encoded);
            }
            else if (GetSignedAttribute(signer, PkcsObjectIdentifiers.IdAASigningCertificate) is { } first)
            {
                expected = SigningCertificate.GetInstance(first).GetCerts().First().GetCertHash();
                actual = DigestUtilities.CalculateDigest("SHA-1", encoded);
            }
            else if (isRequired)
            {
                throw new SecurityException("The signature does not name the certificate of the signer");
            }
            else
            {
                return;
            }

            if (!Arrays.FixedTimeEquals(expected, actual))
                throw new SecurityException("The signature was made with another certificate");
        }

        private int GetCertificationLevel(PdfDictionary signature)
        {
            foreach (var item in _reader.GetItems(signature.Get("Reference")))
            {
                var reference = _reader.GetDictionary(item);
                if (_reader.GetName(reference?.Get("TransformMethod")) != "DocMDP")
                    continue;
                var level = _reader.Resolve(_reader.GetDictionary(reference!.Get("TransformParams"))?.Get("P")) as PdfNumber;
                return level != null && (level.Value == 1 || level.Value == 3) ? (int)level.Value : 2;
            }

            return 0;
        }

        /// <returns>Null if the certificate is trusted.</returns>
        private static string? FindTrustProblem(BcX509Certificate certificate, List<BcX509Certificate> others, bool isTimestamp,
            List<BcX509Certificate> trustedRoots)
        {
            if (trustedRoots.Count == 0)
                return "no trusted roots were given";

            if (!isTimestamp)
            {
                // The first two bits: digital signature and non-repudiation.
                var usage = certificate.GetKeyUsage();
                var purposes = certificate.GetExtendedKeyUsage();
                if ((usage != null && !usage[0] && !usage[1]) ||
                    (purposes != null && !purposes.Any(purpose => SigningPurposes.Contains(purpose.Id))))
                    return "it is not meant for signatures of documents";
            }

            var now = DateTime.UtcNow;
            if (!certificate.IsValid(now))
                return "it is expired or not valid yet";
            if (trustedRoots.Any(certificate.Equals))
                return null;

            try
            {
                var anchors = new HashSet<TrustAnchor>(trustedRoots.Where(root => root.IsValid(now))
                    .Select(root => new TrustAnchor(root, null)));
                if (anchors.Count == 0)
                    return "the trusted roots are expired";
                var parameters = new PkixBuilderParameters(anchors, new X509CertStoreSelector { Certificate = certificate })
                {
                    IsRevocationEnabled = false,
                    MaxPathLength = MaxPathLength,
                    Date = now,
                };
                parameters.AddStoreCert(CollectionUtilities.CreateStore(others));
                new PkixCertPathBuilder().Build(parameters);
                return null;
            }
            catch (System.Exception)
            {
                return "it does not lead to a trusted root";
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

        /// <summary>What does not depend on later changes of the document.</summary>
        private sealed class SignatureCheck
        {
            public string? Error { get; set; }

            public bool IsDigestWrong { get; set; }

            /// <summary>End of the signed part of the file.</summary>
            public int End { get; set; }

            /// <summary>0, or the DocMDP level 1 to 3.</summary>
            public int CertificationLevel { get; set; }

            public BcX509Certificate? Certificate { get; set; }

            public SignerInformation? Signer { get; set; }

            public List<BcX509Certificate> Certificates { get; set; } = new List<BcX509Certificate>();
        }

        /// <summary>The signed part of a file, without a copy of it.</summary>
        private sealed class SignedRanges : CmsProcessable
        {
            private readonly byte[] _data;
            private readonly int _start;
            private readonly int _resume;
            private readonly int _end;

            public SignedRanges(byte[] data, int start, int resume, int end)
            {
                _data = data;
                _start = start;
                _resume = resume;
                _end = end;
            }

            public void Write(Stream outStream)
            {
                outStream.Write(_data, 0, _start);
                outStream.Write(_data, _resume, _end - _resume);
            }

            public byte[] GetDigest(string algorithm)
            {
                var digest = DigestUtilities.GetDigest(algorithm);
                digest.BlockUpdate(_data, 0, _start);
                digest.BlockUpdate(_data, _resume, _end - _resume);
                return DigestUtilities.DoFinal(digest);
            }
        }
    }
}
