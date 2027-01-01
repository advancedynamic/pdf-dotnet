using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using BcX509Certificate = Org.BouncyCastle.X509.X509Certificate;
using SecurityException = PdfLib.Exception.SecurityException;

namespace PdfLib.Security.Experimental
{
    /// <summary>The sizes of ML-DSA (FIPS 204), the larger the stronger.</summary>
    public enum MlDsaParameterSet
    {
        /// <summary>ML-DSA-44, security category 2.</summary>
        MlDsa44,

        /// <summary>ML-DSA-65, security category 3.</summary>
        MlDsa65,

        /// <summary>ML-DSA-87, security category 5.</summary>
        MlDsa87,
    }

    /// <summary>
    /// EXPERIMENTAL: signatures with ML-DSA, which are meant to withstand quantum computers.
    /// </summary>
    /// <remarks>
    /// <para>The PDF standard does not define them yet, common PDF viewers cannot validate them, and the format may
    /// change in any release. That is why they are off until <see cref="Enable"/> is called, which holds for the
    /// whole process. There are two ways to use them:</para>
    /// <para>Hybrid: an ordinary signature with an ML-DSA countersignature, see
    /// <see cref="PdfSigner.SetCounterSigner"/>. Viewers validate the ordinary signature and ignore the rest.</para>
    /// <para>Pure: the signature itself uses ML-DSA as in RFC 9882, see
    /// <see cref="PdfSigner(MlDsaCertificate, string)"/>. Common viewers report such a signature as invalid or unknown.</para>
    /// </remarks>
    public static class MlDsa
    {
        private static volatile bool _isEnabled;

        /// <summary>Gets whether the experimental support is on.</summary>
        public static bool IsEnabled => _isEnabled;

        /// <summary>Turns the experimental support on for this process.</summary>
        public static void Enable() => _isEnabled = true;

        /// <summary>Turns the experimental support off again.</summary>
        public static void Disable() => _isEnabled = false;

        /// <summary>Creates a private key, for which a certification authority can issue a certificate.</summary>
        /// <returns>An unencrypted PKCS#8 key in PEM.</returns>
        public static string GeneratePrivateKey(MlDsaParameterSet parameterSet = MlDsaParameterSet.MlDsa65)
        {
            var generator = new MLDsaKeyPairGenerator();
            generator.Init(new MLDsaKeyGenerationParameters(new SecureRandom(), GetParameters(parameterSet)));
            using var text = new StringWriter { NewLine = "\n" };
            using (var writer = new PemWriter(text))
                writer.WriteObject(new Pkcs8Generator(generator.GenerateKeyPair().Private));
            return text.ToString();
        }

        internal static void AssertEnabled()
        {
            if (!_isEnabled)
                throw new SecurityException("ML-DSA signatures are experimental and off by default, call MlDsa.Enable()");
        }

        /// <returns>Null if it is not an ML-DSA key. Keys for HashML-DSA are not accepted either.</returns>
        internal static MLDsaPublicKeyParameters? GetPublicKey(BcX509Certificate certificate)
        {
            try
            {
                return certificate.GetPublicKey() is MLDsaPublicKeyParameters key && GetParameterSet(key) != null &&
                       certificate.SubjectPublicKeyInfo.Algorithm.Parameters == null ? key : null;
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        internal static MlDsaParameterSet? GetParameterSet(MLDsaKeyParameters key)
        {
            foreach (MlDsaParameterSet parameterSet in Enum.GetValues(typeof(MlDsaParameterSet)))
            {
                if (GetParameters(parameterSet).Equals(key.Parameters))
                    return parameterSet;
            }

            return null;
        }

        /// <summary>Checks the algorithm of a signature: RFC 9882 allows no parameters, and it has to be that of the key.</summary>
        internal static bool IsAlgorithmOf(AlgorithmIdentifier algorithm, MLDsaPublicKeyParameters key) =>
            algorithm.Parameters == null && algorithm.Algorithm.Equals(GetOid(key));

        internal static bool IsAlgorithm(string oid) =>
            Enum.GetValues(typeof(MlDsaParameterSet)).Cast<MlDsaParameterSet>().Any(item => GetOid(GetParameters(item)).Id == oid);

        internal static Org.BouncyCastle.Asn1.DerObjectIdentifier GetOid(MLDsaKeyParameters key) => GetOid(key.Parameters);

        private static Org.BouncyCastle.Asn1.DerObjectIdentifier GetOid(MLDsaParameters parameters) =>
            SignerUtilities.GetObjectIdentifier(parameters.Name);

        private static MLDsaParameters GetParameters(MlDsaParameterSet parameterSet)
        {
            switch (parameterSet)
            {
                case MlDsaParameterSet.MlDsa44: return MLDsaParameters.ml_dsa_44;
                case MlDsaParameterSet.MlDsa65: return MLDsaParameters.ml_dsa_65;
                case MlDsaParameterSet.MlDsa87: return MLDsaParameters.ml_dsa_87;
                default: throw new ArgumentOutOfRangeException(nameof(parameterSet));
            }
        }

        internal static byte[] Sign(byte[] message, MLDsaPrivateKeyParameters key)
        {
            var signer = SignerUtilities.InitSigner(GetOid(key), true, key, new SecureRandom());
            signer.BlockUpdate(message, 0, message.Length);
            return signer.GenerateSignature();
        }

        internal static bool Verify(byte[] message, byte[] signature, MLDsaPublicKeyParameters key)
        {
            var signer = SignerUtilities.GetSigner(GetOid(key));
            signer.Init(false, key);
            signer.BlockUpdate(message, 0, message.Length);
            return signer.VerifySignature(signature);
        }
    }

    /// <summary>
    /// EXPERIMENTAL: an ML-DSA certificate with its private key, see <see cref="MlDsa"/>.
    /// </summary>
    /// <remarks>It has a class of its own because <c>X509Certificate2</c> cannot load ML-DSA keys everywhere.</remarks>
    public sealed class MlDsaCertificate
    {
        private MlDsaCertificate(IReadOnlyList<BcX509Certificate> certificates, MLDsaPrivateKeyParameters privateKey)
        {
            MlDsa.AssertEnabled();
            var publicKey = MlDsa.GetPublicKey(certificates[0]) ?? throw new SecurityException("This needs an ML-DSA certificate");
            // The first two bits: digital signature and non-repudiation.
            if (certificates[0].GetKeyUsage() is { } usage && !usage[0] && !usage[1])
                throw new SecurityException("The ML-DSA certificate is not meant for signatures");
            var message = new byte[] { 1, 2, 3 };
            if (!privateKey.Parameters.Equals(publicKey.Parameters) ||
                !MlDsa.Verify(message, MlDsa.Sign(message, privateKey), publicKey))
                throw new SecurityException("The private key does not belong to the ML-DSA certificate");

            Certificates = certificates;
            PrivateKey = privateKey;
            ParameterSet = MlDsa.GetParameterSet(publicKey)!.Value;
        }

        /// <summary>Gets the parameter set of the key.</summary>
        public MlDsaParameterSet ParameterSet { get; }

        /// <summary>The certificate of the signer, then others that help to build the chain.</summary>
        internal IReadOnlyList<BcX509Certificate> Certificates { get; }

        internal MLDsaPrivateKeyParameters PrivateKey { get; }

        /// <summary>Uses a certificate and a PKCS#8 key in PEM.</summary>
        /// <param name="certificate">The certificate. Further ones in the text are embedded to help build the chain.</param>
        /// <param name="privateKey">The private key.</param>
        /// <param name="password">The password of an encrypted key.</param>
        public static MlDsaCertificate FromPem(string certificate, string privateKey, string? password = null)
        {
            if (certificate == null)
                throw new ArgumentNullException(nameof(certificate));
            if (privateKey == null)
                throw new ArgumentNullException(nameof(privateKey));

            List<BcX509Certificate> certificates;
            try
            {
                certificates = ReadPem(certificate, null).OfType<BcX509Certificate>().ToList();
            }
            catch (System.Exception e)
            {
                throw new SecurityException("The ML-DSA certificate cannot be read: " + e.Message, e);
            }

            if (certificates.Count == 0)
                throw new SecurityException("The text does not contain a certificate");

            MLDsaPrivateKeyParameters? key;
            try
            {
                key = ReadPem(privateKey, password).OfType<MLDsaPrivateKeyParameters>().FirstOrDefault();
            }
            catch (System.Exception e)
            {
                throw new SecurityException("The ML-DSA key cannot be read, or the password is wrong", e);
            }

            return new MlDsaCertificate(certificates, key ?? throw new SecurityException("The text does not contain an ML-DSA key"));
        }

        /// <summary>Uses a certificate and a PKCS#8 key from PEM files.</summary>
        public static MlDsaCertificate FromPemFiles(string certificatePath, string privateKeyPath, string? password = null) =>
            FromPem(File.ReadAllText(certificatePath), File.ReadAllText(privateKeyPath), password);

        /// <summary>Uses the first ML-DSA key of a PKCS#12 file.</summary>
        public static MlDsaCertificate FromPfxFile(string path, string? password = null)
        {
            var data = File.ReadAllBytes(path);
            var store = new Pkcs12StoreBuilder().Build();
            try
            {
                store.Load(new MemoryStream(data), (password ?? "").ToCharArray());
            }
            catch (System.Exception e)
            {
                throw new SecurityException("The PKCS#12 file cannot be read, or the password is wrong", e);
            }

            foreach (var alias in store.Aliases)
            {
                if (store.IsKeyEntry(alias) && store.GetKey(alias).Key is MLDsaPrivateKeyParameters key &&
                    store.GetCertificateChain(alias) is { Length: > 0 } chain)
                    return new MlDsaCertificate(chain.Select(entry => entry.Certificate).ToList(), key);
            }

            throw new SecurityException("The PKCS#12 file does not contain an ML-DSA key with its certificate");
        }

        private static IEnumerable<object> ReadPem(string text, string? password)
        {
            using var reader = new PemReader(new StringReader(text), new Password(password));
            while (reader.ReadObject() is { } item)
                yield return item;
        }

        private sealed class Password : IPasswordFinder
        {
            private readonly string? _value;

            public Password(string? value) => _value = value;

            public char[] GetPassword() => (_value ?? "").ToCharArray();
        }
    }
}
