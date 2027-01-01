using System;
using System.Collections.Generic;
using System.Linq;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Cms;
using Org.BouncyCastle.Asn1.Ess;
using Org.BouncyCastle.Asn1.Nist;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Cms;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Utilities;
using Attribute = Org.BouncyCastle.Asn1.Cms.Attribute;
using AttributeTable = Org.BouncyCastle.Asn1.Cms.AttributeTable;
using BcX509Certificate = Org.BouncyCastle.X509.X509Certificate;
using SecurityException = PdfLib.Exception.SecurityException;
using SignerInfo = Org.BouncyCastle.Asn1.Cms.SignerInfo;

namespace PdfLib.Security.Experimental
{
    /// <summary>How a signature uses ML-DSA.</summary>
    public enum PostQuantumMode
    {
        /// <summary>Not at all, or the signature is unreadable.</summary>
        None,

        /// <summary>An ordinary signature with an ML-DSA countersignature.</summary>
        Hybrid,

        /// <summary>The signature itself uses ML-DSA.</summary>
        Pure,
    }

    /// <summary>State of the ML-DSA layer of a signature.</summary>
    public enum PostQuantumStatus
    {
        /// <summary>There is none. Anybody can remove a countersignature, which looks the same.</summary>
        Missing,

        /// <summary>There is one, but it is wrong, or the signature as a whole is not intact.</summary>
        Invalid,

        /// <summary>The layer is intact. Says nothing about who made it.</summary>
        Valid,
    }

    /// <summary>
    /// EXPERIMENTAL: what <see cref="SignatureValidator"/> found out about the ML-DSA layer of a signature,
    /// see <see cref="MlDsa"/>.
    /// </summary>
    public sealed class PostQuantumResult
    {
        internal PostQuantumResult(PostQuantumMode mode, PostQuantumStatus status)
        {
            Mode = mode;
            Status = status;
        }

        /// <summary>Gets how the signature uses ML-DSA.</summary>
        public PostQuantumMode Mode { get; }

        /// <summary>Gets the state of the layer.</summary>
        public PostQuantumStatus Status { get; }

        /// <summary>
        /// Gets whether the layer is valid, its certificate leads to a trusted root through ML-DSA certificates only,
        /// and it has the same subject as the signer. Says nothing about later changes of the document: that is
        /// <see cref="SignatureValidationResult.IsValid"/>, and both have to be true for every signature.
        /// </summary>
        public bool IsProtected { get; internal set; }

        /// <summary>Gets the parameter set, null if the layer is not valid.</summary>
        public MlDsaParameterSet? ParameterSet { get; internal set; }

        /// <summary>Gets the ML-DSA certificate, null if the layer is not valid.</summary>
        public CertificateInfo? Certificate { get; internal set; }

        /// <summary>Gets why the layer is not valid or does not protect.</summary>
        public List<string> Errors { get; } = new List<string>();
    }

    /// <summary>
    /// Makes and checks ML-DSA countersignatures.
    /// </summary>
    /// <remarks>
    /// The layer is a CMS countersignature (RFC 5652, 11.4) over the signature value. It also names the certificate of
    /// the ordinary signature. Without that, somebody who can issue forged RSA or ECDSA certificates could find another
    /// key under which the same signature value fits another document.
    /// </remarks>
    internal static class PostQuantumLayer
    {
        private const int MaxCounterSignatures = 5;
        private const int MaxIdentifiers = 10;

        private static readonly AlgorithmIdentifier Digest = new AlgorithmIdentifier(NistObjectIdentifiers.IdSha512);

        /// <summary>Compares the subjects, whatever string types they are encoded with.</summary>
        public static bool HasSameSubject(BcX509Certificate first, BcX509Certificate second)
        {
            X509Name a = first.SubjectDN, b = second.SubjectDN;
            return a.GetOidList().Count > 0 && a.GetOidList().SequenceEqual(b.GetOidList()) &&
                   a.GetValueList().SequenceEqual(b.GetValueList());
        }

        public static SignerInfo CounterSign(byte[] signature, BcX509Certificate certificate, MlDsaCertificate counterSigner)
        {
            var own = counterSigner.Certificates[0];
            // RFC 5652 does not allow the content type attribute here.
            var attributes = new DerSet(
                new Attribute(CmsAttributes.MessageDigest, new DerSet(new DerOctetString(Hash(signature)))),
                new Attribute(PkcsObjectIdentifiers.IdAASigningCertificateV2, new DerSet(IdentifyCertificates(own, certificate))));
            var value = MlDsa.Sign(attributes.GetEncoded(Asn1Encodable.Der), counterSigner.PrivateKey);
            return new SignerInfo(
                new SignerIdentifier(new Org.BouncyCastle.Asn1.Cms.IssuerAndSerialNumber(own.IssuerDN, own.SerialNumber)),
                Digest, attributes, new AlgorithmIdentifier(MlDsa.GetOid(counterSigner.PrivateKey)), new DerOctetString(value), null);
        }

        /// <summary>Builds the attribute that names certificates by their digest, the one of the signer first.</summary>
        public static SigningCertificateV2 IdentifyCertificates(params BcX509Certificate[] certificates) =>
            new SigningCertificateV2(certificates.Select(item => new EssCertIDv2(Digest, Hash(item.GetEncoded()))).ToArray());

        /// <summary>
        /// Gets the ML-DSA countersignatures without checking them. Those with other algorithms are left out. What
        /// cannot be read is null, because it may have been one.
        /// </summary>
        public static List<SignerInfo?> FindCounterSignatures(SignerInformation signer)
        {
            var found = new List<SignerInfo?>();
            var attributes = signer.SignerInfo.UnsignedAttrs;
            foreach (var item in attributes ?? Enumerable.Empty<Asn1Encodable>())
            {
                // One by one: somebody may have added garbage next to a good one.
                if (!(item.ToAsn1Object() is Asn1Sequence attribute) || attribute.Count != 2 ||
                    !CmsAttributes.CounterSignature.Equals(attribute[0]) || !(attribute[1].ToAsn1Object() is Asn1Set values))
                    continue;
                foreach (var value in values)
                {
                    SignerInfo? counterSignature = null;
                    try
                    {
                        counterSignature = SignerInfo.GetInstance(value);
                        if (!MlDsa.IsAlgorithm(counterSignature.SignatureAlgorithm.Algorithm.Id))
                            continue;
                    }
                    catch (System.Exception)
                    {
                        counterSignature = null;
                    }

                    found.Add(counterSignature);
                    if (found.Count == MaxCounterSignatures)
                        return found;
                }
            }

            return found;
        }

        /// <summary>
        /// Verifies one countersignature and that it belongs to this very signature. The caller has to verify the
        /// signature itself: this layer covers the document only by way of it.
        /// </summary>
        /// <returns>The certificate of the countersigner, not checked for trust.</returns>
        public static BcX509Certificate Verify(SignerInfo? counterSignature, byte[] signature, BcX509Certificate certificate,
            IEnumerable<BcX509Certificate> others)
        {
            if (counterSignature == null)
                throw new SecurityException("The countersignature cannot be read");
            if (!counterSignature.DigestAlgorithm.Algorithm.Equals(NistObjectIdentifiers.IdSha512))
                throw new SecurityException("ML-DSA signatures need the digest algorithm SHA-512");
            var signed = counterSignature.SignedAttrs ?? throw new SecurityException("The countersignature has no signed attributes");
            var attributes = new AttributeTable(signed);
            if (attributes.GetAll(CmsAttributes.ContentType).Count > 0)
                throw new SecurityException("A countersignature must not have a content type");
            if (!(GetOnlyValue(attributes, CmsAttributes.MessageDigest) is Asn1OctetString digest) ||
                !Arrays.FixedTimeEquals(Hash(signature), digest.GetOctets()))
                throw new SecurityException("The countersignature belongs to another signature");

            // The first identifier is that of the countersigner.
            var identifiers = SigningCertificateV2.GetInstance(GetOnlyValue(attributes, PkcsObjectIdentifiers.IdAASigningCertificateV2)
                ?? throw new SecurityException("The countersignature does not name the certificate of the signer")).GetCerts();
            var issuer = Org.BouncyCastle.Asn1.Cms.IssuerAndSerialNumber.GetInstance(counterSignature.SignerID.ID);
            var counterSigner = others.FirstOrDefault(item => identifiers.Length > 0 && Matches(identifiers[0], item) &&
                    item.SerialNumber.Equals(issuer.SerialNumber.Value) && item.IssuerDN.Equivalent(issuer.Issuer))
                ?? throw new SecurityException("The ML-DSA certificate is missing");
            var key = MlDsa.GetPublicKey(counterSigner);
            if (key == null || !MlDsa.IsAlgorithmOf(counterSignature.SignatureAlgorithm, key))
                throw new SecurityException("The countersignature was not made with the key in the certificate");
            if (!MlDsa.Verify(signed.GetEncoded(Asn1Encodable.Der), counterSignature.Signature.GetOctets(), key))
                throw new SecurityException("The value of the countersignature is wrong");
            if (!identifiers.Skip(1).Take(MaxIdentifiers).Any(item => Matches(item, certificate)))
                throw new SecurityException("The countersignature does not name the certificate of the signature");
            return counterSigner;
        }

        private static Asn1Encodable? GetOnlyValue(AttributeTable attributes, DerObjectIdentifier type)
        {
            var found = attributes.GetAll(type);
            if (found.Count == 0)
                return null;
            if (found.Count > 1 || !(found[0] is Attribute attribute) || attribute.AttrValues.Count != 1)
                throw new SecurityException("An attribute of the countersignature is not unique");
            return attribute.AttrValues[0];
        }

        private static bool Matches(EssCertIDv2 identifier, BcX509Certificate certificate)
        {
            var algorithm = identifier.HashAlgorithm.Algorithm;
            return (algorithm.Equals(NistObjectIdentifiers.IdSha256) || algorithm.Equals(NistObjectIdentifiers.IdSha384) ||
                    algorithm.Equals(NistObjectIdentifiers.IdSha512)) &&
                   Arrays.FixedTimeEquals(DigestUtilities.CalculateDigest(algorithm.Id, certificate.GetEncoded()), identifier.GetCertHash());
        }

        private static byte[] Hash(byte[] data) => DigestUtilities.CalculateDigest(NistObjectIdentifiers.IdSha512.Id, data);
    }
}
