using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using FluentAssertions;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Cms;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Cms;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using PdfLib.Document;
using PdfLib.Security;
using PdfLib.Security.Experimental;
using Xunit;
using ContentInfo = Org.BouncyCastle.Asn1.Cms.ContentInfo;
using SignedData = Org.BouncyCastle.Asn1.Cms.SignedData;
using BcX509Certificate = Org.BouncyCastle.X509.X509Certificate;
using SecurityException = PdfLib.Exception.SecurityException;
using SignerInfo = Org.BouncyCastle.Asn1.Cms.SignerInfo;

namespace PdfLib.Tests.Security
{
    /// <summary>The switch holds for the whole process, so nothing else may run at the same time.</summary>
    [CollectionDefinition("ML-DSA", DisableParallelization = true)]
    public class MlDsaCollection
    {
    }

    [Collection("ML-DSA")]
    public sealed class MlDsaTests : IDisposable
    {
        private const string Rsa = "RSA";
        private const string Ec = "EC";
        private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");
        private static readonly Dictionary<string, Pair> Pairs = new Dictionary<string, Pair>();

        public MlDsaTests() => MlDsa.Enable();

        public void Dispose() => MlDsa.Disable();

        public static IEnumerable<object[]> ParameterSets() => new[]
        {
            new object[] { MlDsaParameterSet.MlDsa44, 2420 },
            new object[] { MlDsaParameterSet.MlDsa65, 3309 },
            new object[] { MlDsaParameterSet.MlDsa87, 4627 },
        };

        [Theory]
        [MemberData(nameof(ParameterSets))]
        public void PureSignature_FollowsRfc9882(MlDsaParameterSet parameterSet, int size)
        {
            var pair = Create(Name(parameterSet));
            var pdf = new PdfSigner(pair.ToMlDsa()).Sign(Document());

            var signer = Cms(pdf).GetSignerInfos().GetSigners().Single();
            signer.DigestAlgOid.Should().Be("2.16.840.1.101.3.4.2.3");
            signer.SignerInfo.SignatureAlgorithm.Parameters.Should().BeNull();
            signer.GetSignature().Should().HaveCount(size);
            signer.SignedAttributes.ToDictionary().Keys.Should().Contain(CmsAttributes.ContentType)
                .And.Contain(CmsAttributes.MessageDigest).And.Contain(PkcsObjectIdentifiers.IdAASigningCertificateV2);

            var result = Validate(pdf, pair);
            result.Errors.Should().BeEmpty();
            result.IsValid.Should().BeTrue();
            result.CertificateTrusted.Should().BeTrue();
            result.SignerName.Should().Be("Alice");
            var layer = result.PostQuantum!;
            (layer.Mode, layer.Status, layer.ParameterSet).Should().Be((PostQuantumMode.Pure, PostQuantumStatus.Valid, (MlDsaParameterSet?)parameterSet));
            layer.IsProtected.Should().BeTrue();
            layer.Errors.Should().BeEmpty();
        }

        [Theory]
        [MemberData(nameof(ParameterSets))]
        public void HybridSignature_HasBothLayers(MlDsaParameterSet parameterSet, int size)
        {
            Pair first = Create(Rsa), second = Create(Name(parameterSet));
            var pdf = Hybrid(first, second);

            var counterSignature = CounterSignature(pdf);
            counterSignature.Signature.GetOctets().Should().HaveCount(size);
            // RFC 5652, 11.4: there is no content type.
            counterSignature.SignedAttrs.Select(item => Org.BouncyCastle.Asn1.Cms.Attribute.GetInstance(item).AttrType)
                .Should().BeEquivalentTo(new[] { CmsAttributes.MessageDigest, PkcsObjectIdentifiers.IdAASigningCertificateV2 });
            // BouncyCastle agrees.
            var signer = Cms(pdf).GetSignerInfos().GetSigners().Single();
            signer.Verify(first.Certificate.GetPublicKey()).Should().BeTrue();
            signer.GetCounterSignatures().GetSigners().Single().Verify(second.Certificate.GetPublicKey()).Should().BeTrue();

            var result = Validate(pdf, first, second);
            result.Errors.Should().BeEmpty();
            (result.IsValid, result.CertificateTrusted).Should().Be((true, true));
            var layer = result.PostQuantum!;
            (layer.Mode, layer.Status, layer.ParameterSet).Should().Be((PostQuantumMode.Hybrid, PostQuantumStatus.Valid, (MlDsaParameterSet?)parameterSet));
            layer.IsProtected.Should().BeTrue();
            layer.Certificate!.CommonName.Should().Be("Alice");
        }

        [Fact]
        public void EverythingIsOffByDefault()
        {
            Pair first = Create(Rsa), second = Create("ML-DSA-65");
            var certificate = second.ToMlDsa();
            byte[] pure = new PdfSigner(certificate).Sign(Document()), hybrid = Hybrid(first, second);
            MlDsa.Disable();

            var result = Validate(pure, second);
            (result.IsIntact, result.IsValid, result.CertificateTrusted).Should().Be((false, false, false));
            result.Errors.Should().Equal("The key of the signer is too short or not supported");
            result.PostQuantum.Should().BeNull();

            result = Validate(hybrid, first, second);
            (result.IsValid, result.CertificateTrusted).Should().Be((true, true));
            result.PostQuantum.Should().BeNull();

            Invoking(() => second.ToMlDsa()).Should().Throw<SecurityException>().WithMessage("*MlDsa.Enable()*");
            Invoking(() => new PdfSigner(certificate).Sign(Document())).Should().Throw<SecurityException>().WithMessage("*MlDsa.Enable()*");
            Invoking(() => Signer(first).SetCounterSigner(certificate).Sign(Document())).Should().Throw<SecurityException>();
        }

        [Fact]
        public void OrdinarySignature_HasNoLayer()
        {
            var layer = Validate(Signer(Create(Rsa)).Sign(Document()), Create(Rsa)).PostQuantum!;
            (layer.Mode, layer.Status, layer.IsProtected).Should().Be((PostQuantumMode.None, PostQuantumStatus.Missing, false));

            // A signature that cannot be read at all.
            layer = new SignatureValidator(Document()).Validate("Nothing").PostQuantum!;
            (layer.Mode, layer.Status, layer.IsProtected).Should().Be((PostQuantumMode.None, PostQuantumStatus.Invalid, false));
        }

        [Fact]
        public void RemovedLayer_IsMissing()
        {
            Pair first = Create(Rsa), second = Create("ML-DSA-65");
            var result = Validate(WithUnsigned(Hybrid(first, second), new Asn1Encodable[0]), first, second);
            result.IsValid.Should().BeTrue();
            (result.PostQuantum!.Status, result.PostQuantum.IsProtected).Should().Be((PostQuantumStatus.Missing, false));
        }

        [Fact]
        public void DamagedLayer_DoesNotAffectTheFirst()
        {
            Pair first = Create(Rsa), second = Create("ML-DSA-65");
            var pdf = Hybrid(first, second);
            var changed = new Dictionary<string, byte[]>
            {
                ["signature value"] = Damage(pdf, CounterSignature(pdf).Signature.GetOctets()),
                ["null"] = WithUnsigned(pdf, new[] { Counter(DerNull.Instance) }),
                ["empty sequence"] = WithUnsigned(pdf, new[] { Counter(new DerSequence()) }),
                ["sequence of null"] = WithUnsigned(pdf, new[] { Counter(new DerSequence(DerNull.Instance)) }),
                ["another signature"] = WithUnsigned(pdf, new[] { Counter(CounterSignature(Hybrid(first, second, "Other"))) }),
            };
            foreach (var item in changed)
            {
                var result = Validate(item.Value, first, second);
                result.Errors.Should().BeEmpty(item.Key);
                (result.IsValid, result.CertificateTrusted).Should().Be((true, true), item.Key);
                var layer = result.PostQuantum!;
                (layer.Mode, layer.Status, layer.IsProtected).Should().Be((PostQuantumMode.Hybrid, PostQuantumStatus.Invalid, false), item.Key);
                layer.Errors.Should().NotBeEmpty(item.Key);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DamagedDocumentOrSignature_FailsBothLayers(bool isPure)
        {
            Pair first = Create(Rsa), second = Create("ML-DSA-65");
            var pdf = isPure ? new PdfSigner(second.ToMlDsa()).Sign(Document()) : Hybrid(first, second);
            var document = (byte[])pdf.Clone();
            document[Latin1.GetString(pdf).IndexOf("/MediaBox", StringComparison.Ordinal) + 13] ^= 1;
            var value = Cms(pdf).GetSignerInfos().GetSigners().Single().GetSignature();

            foreach (var damaged in new[] { document, Damage(pdf, value) })
            {
                var result = Validate(damaged, first, second);
                (result.IsIntact, result.IsValid).Should().Be((false, false));
                var layer = result.PostQuantum!;
                (layer.Mode, layer.Status, layer.IsProtected).Should()
                    .Be((isPure ? PostQuantumMode.Pure : PostQuantumMode.Hybrid, PostQuantumStatus.Invalid, false));
                layer.Errors.Should().Equal("The signature is not intact");
            }
        }

        [Fact]
        public void AddedLayers_DoNotHideAGoodOne()
        {
            Pair first = Create(Rsa), second = Create("ML-DSA-65"), other = Create("ML-DSA-44");
            var pdf = Hybrid(first, second);
            var value = Cms(pdf).GetSignerInfos().GetSigners().Single().GetSignature();
            var untrusted = Counter(PostQuantumLayer.CounterSign(value, first.Certificate, other.ToMlDsa()));
            var good = Counter(CounterSignature(pdf));

            var result = Validate(WithUnsigned(pdf, new[] { Counter(DerNull.Instance), Counter(new DerSequence()), untrusted, good }, other), first, second);
            result.IsValid.Should().BeTrue();
            (result.PostQuantum!.ParameterSet, result.PostQuantum.IsProtected).Should().Be((MlDsaParameterSet.MlDsa65, true));

            // Same name and another key, which nobody trusts.
            result = Validate(WithUnsigned(pdf, new[] { untrusted }, other), first, second);
            (result.PostQuantum!.ParameterSet, result.PostQuantum.Status, result.PostQuantum.IsProtected).Should()
                .Be((MlDsaParameterSet.MlDsa44, PostQuantumStatus.Valid, false));
        }

        /// <summary>A signature value can fit another document under another key, so the layer names the certificate too.</summary>
        [Fact]
        public void Layer_IsBoundToTheCertificateOfTheFirst()
        {
            Pair first = Create(Rsa), other = Create(Ec), second = Create("ML-DSA-65");
            var value = new byte[] { 1, 2, 3 };
            var counterSignature = PostQuantumLayer.CounterSign(value, first.Certificate, second.ToMlDsa());
            var certificates = new[] { second.Certificate };
            PostQuantumLayer.Verify(counterSignature, value, first.Certificate, certificates).Should().Be(second.Certificate);

            Invoking(() => PostQuantumLayer.Verify(counterSignature, value, other.Certificate, certificates))
                .Should().Throw<SecurityException>().WithMessage("*does not name the certificate of the signature");
            Invoking(() => PostQuantumLayer.Verify(counterSignature, new byte[] { 1, 2 }, first.Certificate, certificates))
                .Should().Throw<SecurityException>().WithMessage("*belongs to another signature");
            Invoking(() => PostQuantumLayer.Verify(counterSignature, value, first.Certificate, new[] { first.Certificate }))
                .Should().Throw<SecurityException>().WithMessage("*is missing");
        }

        [Fact]
        public void CounterSignature_HasExactlyTheRightForm()
        {
            Pair first = Create(Rsa), second = Create("ML-DSA-65");
            var value = new byte[] { 1, 2, 3 };
            var good = PostQuantumLayer.CounterSign(value, first.Certificate, second.ToMlDsa());
            var attributes = good.SignedAttrs.ToArray();
            var contentType = new Org.BouncyCastle.Asn1.Cms.Attribute(CmsAttributes.ContentType, new DerSet(CmsObjectIdentifiers.Data));
            var sha256 = new AlgorithmIdentifier(Org.BouncyCastle.Asn1.Nist.NistObjectIdentifiers.IdSha256);
            var parameters = new AlgorithmIdentifier(good.SignatureAlgorithm.Algorithm, DerNull.Instance);
            var wrongSet = new AlgorithmIdentifier(Org.BouncyCastle.Asn1.Nist.NistObjectIdentifiers.id_ml_dsa_44);

            SignerInfo Build(Asn1Encodable[] signed, AlgorithmIdentifier? digest = null, AlgorithmIdentifier? algorithm = null)
            {
                var set = new DerSet(signed);
                var signature = MlDsa.Sign(set.GetEncoded(Asn1Encodable.Der), second.ToMlDsa().PrivateKey);
                return new SignerInfo(good.SignerID, digest ?? good.DigestAlgorithm, set, algorithm ?? good.SignatureAlgorithm, new DerOctetString(signature), null);
            }

            void Verify(SignerInfo item) => PostQuantumLayer.Verify(item, value, first.Certificate, new[] { second.Certificate });
            Verify(Build(attributes));
            var wrong = new Dictionary<string, SignerInfo>
            {
                ["*must not have a content type"] = Build(attributes.Append(contentType).ToArray()),
                ["*SHA-512"] = Build(attributes, sha256),
                ["*with the key in the certificate"] = Build(attributes, null, parameters),
                ["*with the key in the certificat?"] = Build(attributes, null, wrongSet),
                ["*not unique"] = Build(attributes.Append(attributes[0]).ToArray()),
            };
            foreach (var item in wrong)
                Invoking(() => Verify(item.Value)).Should().Throw<SecurityException>().WithMessage(item.Key);
        }

        [Fact]
        public void PureSignature_NeedsTheRightAlgorithms()
        {
            var pair = Create("ML-DSA-65");
            var pdf = new PdfSigner(pair.ToMlDsa()).Sign(Document());
            var value = Contents(pdf);
            // The identifier of the digest, which is not signed itself.
            var signer = Cms(pdf).GetSignerInfos().GetSigners().Single().SignerInfo;
            var sha256 = new AlgorithmIdentifier(Org.BouncyCastle.Asn1.Nist.NistObjectIdentifiers.IdSha256);
            var parameters = new AlgorithmIdentifier(signer.SignatureAlgorithm.Algorithm, DerNull.Instance);
            foreach (var changed in new[]
            {
                new SignerInfo(signer.SignerID, sha256, signer.SignedAttrs, signer.SignatureAlgorithm, signer.Signature, null),
                new SignerInfo(signer.SignerID, signer.DigestAlgorithm, signer.SignedAttrs, parameters, signer.Signature, null),
            })
            {
                var result = Validate(Replace(pdf, WithSigner(value, changed)), pair);
                result.IsIntact.Should().BeFalse();
                result.PostQuantum!.IsProtected.Should().BeFalse();
            }
        }

        [Fact]
        public void OrdinaryCounterSignature_IsNoLayer()
        {
            Pair first = Create(Rsa), second = Create("ML-DSA-65");
            var pdf = Hybrid(first, second);
            var signer = Cms(pdf).GetSignerInfos().GetSigners().Single().SignerInfo;
            var ordinary = new SignerInfo(signer.SignerID, signer.DigestAlgorithm, signer.SignedAttrs, signer.SignatureAlgorithm, signer.Signature, null);
            Validate(WithUnsigned(pdf, new[] { Counter(ordinary) }), first, second).PostQuantum!.Status.Should().Be(PostQuantumStatus.Missing);
        }

        [Theory]
        [InlineData("ML-DSA-87", true)]
        [InlineData(Ec, false)]
        public void WholeChain_HasToBePostQuantum(string algorithm, bool isProtected)
        {
            var root = Create(algorithm, "Root", isAuthority: true);
            var signer = Create("ML-DSA-65", "Alice", root);
            var result = Validate(new PdfSigner(signer.ToMlDsa()).Sign(Document()), root);
            (result.IsValid, result.CertificateTrusted).Should().Be((true, true));
            (result.PostQuantum!.Status, result.PostQuantum.IsProtected).Should().Be((PostQuantumStatus.Valid, isProtected));
            result.PostQuantum.Errors.Should().HaveCount(isProtected ? 0 : 1);
        }

        [Fact]
        public void UntrustedSigner_IsNotProtected()
        {
            var pdf = new PdfSigner(Create("ML-DSA-65").ToMlDsa()).Sign(Document());
            foreach (var trusted in new[] { new Pair[0], new[] { Create("ML-DSA-65", "Mallory") } })
            {
                var layer = Validate(pdf, trusted).PostQuantum!;
                (layer.Status, layer.IsProtected).Should().Be((PostQuantumStatus.Valid, false));
                layer.Errors.Should().ContainSingle().Which.Should().Contain("not trusted");
            }
        }

        [Fact]
        public void Subjects_HaveToMatch()
        {
            Pair alice = Create(Rsa), bob = Create("ML-DSA-65", "Bob");
            Invoking(() => Hybrid(alice, bob)).Should().Throw<SecurityException>().WithMessage("*same subject");
            Invoking(() => Hybrid(alice, Create("ML-DSA-65", "alice"))).Should().Throw<SecurityException>();

            // Bob leaves out the check and countersigns what Alice signed.
            var pdf = Hybrid(alice, Create("ML-DSA-65"));
            var value = Cms(pdf).GetSignerInfos().GetSigners().Single().GetSignature();
            var forged = Counter(PostQuantumLayer.CounterSign(value, alice.Certificate, bob.ToMlDsa()));
            var layer = Validate(WithUnsigned(pdf, new[] { forged }, bob), alice, bob).PostQuantum!;
            (layer.Status, layer.IsProtected).Should().Be((PostQuantumStatus.Valid, false));
            layer.Errors.Should().ContainSingle().Which.Should().Contain("another subject");
        }

        [Fact]
        public void EverySignature_HasItsOwnLayer()
        {
            Pair first = Create(Rsa), second = Create("ML-DSA-65");
            var pdf = Signer(first, "Second").Sign(Hybrid(first, second));
            pdf = new PdfSigner(second.ToMlDsa(), "Third").Sign(pdf);
            var validator = new SignatureValidator(pdf).AddTrustedRoot(first.ToDotNet()).AddTrustedRoot(second.ToDotNet());
            var results = validator.ValidateAll();
            results.Should().OnlyContain(item => item.IsValid);
            results.Select(item => item.PostQuantum!.IsProtected).Should().Equal(true, false, true);
        }

        [Fact]
        public void LaterChange_IsReported()
        {
            var pair = Create("ML-DSA-65");
            var pdf = new PdfSigner(pair.ToMlDsa()).Sign(Document()).Concat(Latin1.GetBytes("\n% more\n")).ToArray();
            Validate(pdf, pair).IsValid.Should().BeFalse();
        }

        [Fact]
        public void UnsuitableCertificates_AreRefused()
        {
            Pair first = Create(Rsa), second = Create("ML-DSA-65");
            Invoking(() => MlDsaCertificate.FromPem(first.CertificatePem, second.KeyPem)).Should().Throw<SecurityException>();
            Invoking(() => MlDsaCertificate.FromPem(second.CertificatePem, first.KeyPem)).Should().Throw<SecurityException>();
            Invoking(() => MlDsaCertificate.FromPem(second.CertificatePem, Create("ML-DSA-65", "Bob").KeyPem)).Should().Throw<SecurityException>();
            Invoking(() => MlDsaCertificate.FromPem(second.CertificatePem, Create("ML-DSA-44").KeyPem)).Should().Throw<SecurityException>();
            Invoking(() => MlDsaCertificate.FromPem("", "")).Should().Throw<SecurityException>();
            Invoking(() => Create("ML-DSA-65", "Alice", null, true).ToMlDsa()).Should().Throw<SecurityException>().WithMessage("*not meant for signatures");
            Invoking(() => new PdfSigner(second.ToMlDsa()).SetCounterSigner(second.ToMlDsa())).Should().Throw<SecurityException>();
        }

        [Fact]
        public void Keys_AreReadFromAllFormats()
        {
            var pair = Create("ML-DSA-65");
            var encrypted = new StringWriter();
            using (var writer = new PemWriter(encrypted))
                writer.WriteObject(new Pkcs8Generator(pair.Key, PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc.Id) { Password = "secret".ToCharArray(), SecureRandom = new SecureRandom() });
            MlDsaCertificate.FromPem(pair.CertificatePem, encrypted.ToString(), "secret").ParameterSet.Should().Be(MlDsaParameterSet.MlDsa65);
            Invoking(() => MlDsaCertificate.FromPem(pair.CertificatePem, encrypted.ToString(), "wrong")).Should().Throw<SecurityException>();
            Invoking(() => MlDsaCertificate.FromPem(pair.CertificatePem, encrypted.ToString())).Should().Throw<SecurityException>();

            var store = new Pkcs12StoreBuilder().Build();
            store.SetKeyEntry("key", new AsymmetricKeyEntry(pair.Key), new[] { new X509CertificateEntry(pair.Certificate) });
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".p12");
            try
            {
                using (var file = File.Create(path))
                    store.Save(file, "secret".ToCharArray(), new SecureRandom());
                MlDsaCertificate.FromPfxFile(path, "secret").Certificates.Should().Equal(pair.Certificate);
                Invoking(() => MlDsaCertificate.FromPfxFile(path, "wrong")).Should().Throw<SecurityException>();
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Theory]
        [MemberData(nameof(ParameterSets))]
        public void GeneratedKey_CanBeUsed(MlDsaParameterSet parameterSet, int size)
        {
            var key = (MLDsaPrivateKeyParameters)new PemReader(new StringReader(MlDsa.GeneratePrivateKey(parameterSet))).ReadObject();
            var signature = MlDsa.Sign(new byte[10], key);
            signature.Should().HaveCount(size);
            MlDsa.Verify(new byte[10], signature, key.GetPublicKey()).Should().BeTrue();
            MlDsa.Verify(new byte[11], signature, key.GetPublicKey()).Should().BeFalse();
        }

        private static Action Invoking(Action action) => action;

        private static string Name(MlDsaParameterSet parameterSet) => parameterSet.ToString().Replace("MlDsa", "ML-DSA-");

        private static byte[] Document() => new PdfDocument().AddPage().Render();

        private static PdfSigner Signer(Pair pair, string field = "First") => new PdfSigner(pair.ToDotNetWithKey(), field);

        private static byte[] Hybrid(Pair first, Pair second, string field = "First") =>
            Signer(first, field).SetCounterSigner(second.ToMlDsa()).Sign(Document());

        private static SignatureValidationResult Validate(byte[] pdf, params Pair[] trusted)
        {
            var validator = new SignatureValidator(pdf);
            foreach (var pair in trusted)
                validator.AddTrustedRoot(pair.ToDotNet());
            return validator.ValidateAll().Should().ContainSingle().Subject;
        }

        private static (int Start, int End) Gap(byte[] pdf)
        {
            var text = Latin1.GetString(pdf);
            var start = text.IndexOf('<', text.LastIndexOf("/ByteRange ", StringComparison.Ordinal));
            return (start, text.IndexOf('>', start) + 1);
        }

        private static byte[] Contents(byte[] pdf)
        {
            var (start, end) = Gap(pdf);
            var hex = Latin1.GetString(pdf, start + 1, end - start - 2);
            var bytes = Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(2 * i, 2), 16)).ToArray();
            return new Asn1InputStream(bytes).ReadObject().GetEncoded();
        }

        private static CmsSignedData Cms(byte[] pdf)
        {
            var (start, end) = Gap(pdf);
            return new CmsSignedData(new CmsProcessableByteArray(pdf.Take(start).Concat(pdf.Skip(end)).ToArray()), Contents(pdf));
        }

        private static byte[] Replace(byte[] pdf, byte[] value)
        {
            var copy = (byte[])pdf.Clone();
            var (start, end) = Gap(pdf);
            Latin1.GetBytes(BitConverter.ToString(value).Replace("-", "").PadRight(end - start - 2, '0')).CopyTo(copy, start + 1);
            return copy;
        }

        private static SignerInfo CounterSignature(byte[] pdf) => SignerInfo.GetInstance(
            Cms(pdf).GetSignerInfos().GetSigners().Single().UnsignedAttributes[CmsAttributes.CounterSignature].AttrValues[0]);

        private static Asn1Encodable Counter(Asn1Encodable value) => new DerSequence(CmsAttributes.CounterSignature, new DerSet(value));

        /// <summary>Replaces the unsigned attributes, which needs no key.</summary>
        private static byte[] WithUnsigned(byte[] pdf, Asn1Encodable[] attributes, params Pair[] certificates)
        {
            var signer = Cms(pdf).GetSignerInfos().GetSigners().Single().SignerInfo;
            var unsigned = attributes.Length == 0 ? null : new BerSet(attributes);
            return Replace(pdf, WithSigner(Contents(pdf), new SignerInfo(signer.SignerID, signer.DigestAlgorithm, signer.SignedAttrs,
                signer.SignatureAlgorithm, signer.Signature, unsigned), certificates));
        }

        private static byte[] WithSigner(byte[] cms, SignerInfo signer, params Pair[] certificates)
        {
            var data = SignedData.GetInstance(ContentInfo.GetInstance(Asn1Object.FromByteArray(cms)).Content);
            var embedded = new DerSet(data.Certificates.Concat(certificates.Select(item => (Asn1Encodable)item.Certificate.CertificateStructure)).ToArray());
            return new ContentInfo(CmsObjectIdentifiers.SignedData,
                new SignedData(data.DigestAlgorithms, data.EncapContentInfo, embedded, null, new DerSet(signer))).GetEncoded(Asn1Encodable.Der);
        }

        /// <summary>Changes one bit in the middle of a value inside of the signature.</summary>
        private static byte[] Damage(byte[] pdf, byte[] value)
        {
            var at = Latin1.GetString(pdf).IndexOf(BitConverter.ToString(value).Replace("-", ""), StringComparison.Ordinal);
            at.Should().BeGreaterThan(0);
            var copy = (byte[])pdf.Clone();
            at += value.Length / 2 * 2 + 1;
            copy[at] = (byte)(copy[at] == '0' ? '1' : '0');
            return copy;
        }

        private static Pair Create(string algorithm, string subject = "Alice", Pair? issuer = null, bool isAuthority = false)
        {
            var id = string.Join("|", algorithm, subject, issuer?.Algorithm, isAuthority);
            if (Pairs.TryGetValue(id, out var known))
                return known;

            var random = new SecureRandom();
            AsymmetricKeyParameter privateKey, publicKey;
            if (algorithm.StartsWith("ML-DSA"))
            {
                var key = (MLDsaPrivateKeyParameters)new PemReader(new StringReader(
                    MlDsa.GeneratePrivateKey((MlDsaParameterSet)Enum.Parse(typeof(MlDsaParameterSet), algorithm.Replace("ML-DSA-", "MlDsa"))))).ReadObject();
                (privateKey, publicKey) = (key, key.GetPublicKey());
            }
            else
            {
                var generator = GeneratorUtilities.GetKeyPairGenerator(algorithm);
                generator.Init(algorithm == Rsa
                    ? new KeyGenerationParameters(random, 2048)
                    : new ECKeyGenerationParameters(Org.BouncyCastle.Asn1.Sec.SecObjectIdentifiers.SecP256r1, random));
                var keys = generator.GenerateKeyPair();
                (privateKey, publicKey) = (keys.Private, keys.Public);
            }

            var builder = new Org.BouncyCastle.X509.X509V3CertificateGenerator();
            var name = new X509Name("CN=" + subject);
            builder.SetSerialNumber(new BigInteger(64, random));
            builder.SetSubjectDN(name);
            builder.SetIssuerDN(issuer?.Certificate.SubjectDN ?? name);
            builder.SetNotBefore(DateTime.UtcNow.AddDays(-1));
            builder.SetNotAfter(DateTime.UtcNow.AddDays(30));
            builder.SetPublicKey(publicKey);
            builder.AddExtension(X509Extensions.BasicConstraints, true, new BasicConstraints(isAuthority));
            builder.AddExtension(X509Extensions.KeyUsage, true, new KeyUsage(isAuthority ? KeyUsage.KeyCertSign : KeyUsage.DigitalSignature));
            var signing = issuer?.Algorithm ?? algorithm;
            var factory = new Asn1SignatureFactory(
                signing == Rsa ? "SHA256WITHRSA" : signing == Ec ? "SHA256WITHECDSA" : signing, issuer?.Key ?? privateKey, random);
            return Pairs[id] = new Pair(algorithm, builder.Generate(factory), privateKey);
        }

        private sealed class Pair
        {
            public Pair(string algorithm, BcX509Certificate certificate, AsymmetricKeyParameter key)
            {
                Algorithm = algorithm;
                Certificate = certificate;
                Key = key;
            }

            public string Algorithm { get; }

            public BcX509Certificate Certificate { get; }

            public AsymmetricKeyParameter Key { get; }

            public string CertificatePem => Pem(Certificate);

            public string KeyPem => Pem(new Pkcs8Generator(Key));

            public MlDsaCertificate ToMlDsa() => MlDsaCertificate.FromPem(CertificatePem, KeyPem);

            public X509Certificate2 ToDotNet() => new X509Certificate2(Certificate.GetEncoded());

            public X509Certificate2 ToDotNetWithKey()
            {
                var store = new Pkcs12StoreBuilder().Build();
                store.SetKeyEntry("key", new AsymmetricKeyEntry(Key), new[] { new X509CertificateEntry(Certificate) });
                using var data = new MemoryStream();
                store.Save(data, "x".ToCharArray(), new SecureRandom());
                return new X509Certificate2(data.ToArray(), "x", X509KeyStorageFlags.Exportable);
            }

            private static string Pem(object value)
            {
                var text = new StringWriter();
                using (var writer = new PemWriter(text))
                    writer.WriteObject(value);
                return text.ToString();
            }
        }
    }
}
