using System;
using System.Linq;
using PdfLib.Parser.Objects;

namespace PdfLib.Security
{
    /// <summary>Encrypts the objects of a new file.</summary>
    internal sealed class StandardEncryption
    {
        // Bits that are always set.
        private const int ReservedPermissions = unchecked((int)0xFFFFF0C0);

        private readonly bool _isAes;
        private readonly byte[] _fileKey;
        private readonly bool _usesFileKey;

        public StandardEncryption(EncryptionAlgorithm algorithm, string userPassword, string ownerPassword,
            PdfPermissions permissions, byte[] documentId)
        {
            var (version, revision, keyLength) = algorithm switch
            {
                EncryptionAlgorithm.RC4_40 => (1, 2, 5),
                EncryptionAlgorithm.RC4_128 => (2, 3, 16),
                EncryptionAlgorithm.AES_128 => (4, 4, 16),
                EncryptionAlgorithm.AES_256 => (5, 6, 32),
                _ => throw new ArgumentException("Unknown encryption algorithm"),
            };
            _isAes = version >= 4;
            _usesFileKey = version == 5;
            var user = StandardSecurity.EncodeNewPassword(userPassword, revision);
            var owner = ownerPassword.Length == 0 ? user : StandardSecurity.EncodeNewPassword(ownerPassword, revision);
            var flags = (int)(permissions & PdfPermissions.All) | ReservedPermissions;

            Dictionary = new PdfDictionary()
                .Set("Filter", PdfName.Create("Standard"))
                .Set("V", PdfNumber.Int(version))
                .Set("R", PdfNumber.Int(revision))
                .Set("Length", PdfNumber.Int(keyLength * 8))
                .Set("P", PdfNumber.Int(flags));
            if (version == 5)
            {
                _fileKey = StandardSecurity.Random(32);
                AddAes256Keys(user, owner, flags);
            }
            else
            {
                var ownerKey = StandardSecurity.ComputeOwnerKey(owner, user, revision, keyLength);
                _fileKey = StandardSecurity.ComputeFileKey(user, ownerKey, flags, documentId, revision, keyLength, true);
                SetBytes("O", ownerKey);
                SetBytes("U", StandardSecurity.ComputeUserKey(_fileKey, documentId, revision));
            }

            if (!_isAes)
                return;
            var filter = new PdfDictionary()
                .Set("Type", PdfName.Create("CryptFilter"))
                .Set("AuthEvent", PdfName.Create("DocOpen"))
                .Set("CFM", PdfName.Create(version == 5 ? "AESV3" : "AESV2"))
                .Set("Length", PdfNumber.Int(keyLength));
            Dictionary.Set("CF", new PdfDictionary().Set("StdCF", filter))
                .Set("StmF", PdfName.Create("StdCF"))
                .Set("StrF", PdfName.Create("StdCF"));
        }

        public PdfDictionary Dictionary { get; }

        /// <summary>Gets an encrypted copy of an object.</summary>
        public PdfObject Encrypt(PdfObject value, int number)
        {
            switch (value)
            {
                case PdfString text:
                    return PdfString.HexFromBytes(Encrypt(text.Bytes, number));
                case PdfArray array:
                    return new PdfArray(array.Select(item => Encrypt(item, number)));
                case PdfDictionary dictionary:
                    var copy = new PdfDictionary();
                    foreach (var entry in dictionary)
                    {
                        copy.Set(entry.Key, StandardDecryptor.IsSignatureValue(dictionary, entry.Key)
                            ? entry.Value
                            : Encrypt(entry.Value, number));
                    }

                    return dictionary is PdfStream stream
                        ? new PdfStream(copy, Encrypt(stream.RawData, number), true)
                        : copy;
                default:
                    return value;
            }
        }

        private byte[] Encrypt(byte[] data, int number)
        {
            var key = _usesFileKey ? _fileKey : StandardSecurity.ComputeObjectKey(_fileKey, number, 0, _isAes);
            return _isAes ? StandardSecurity.EncryptAes(data, key) : StandardSecurity.Rc4(data, key);
        }

        private void AddAes256Keys(byte[] user, byte[] owner, int flags)
        {
            var userKey = AddKey("U", "UE", user, new byte[0]);
            AddKey("O", "OE", owner, userKey);

            // Lets readers notice changed permissions. One block in ECB mode is the same as CBC with an empty vector.
            var permissions = StandardSecurity.Join(StandardSecurity.LittleEndian(flags, 4), new byte[] { 255, 255, 255, 255 },
                new[] { (byte)'T', (byte)'a', (byte)'d', (byte)'b' }, StandardSecurity.Random(4));
            SetBytes("Perms", StandardSecurity.Aes(permissions, _fileKey, new byte[16], true));
        }

        private byte[] AddKey(string name, string keyName, byte[] password, byte[] userKey)
        {
            var validationSalt = StandardSecurity.Random(8);
            var keySalt = StandardSecurity.Random(8);
            var stored = StandardSecurity.Join(
                StandardSecurity.ComputeHash(password, validationSalt, userKey, 6), validationSalt, keySalt);
            SetBytes(name, stored);
            SetBytes(keyName, StandardSecurity.Aes(_fileKey,
                StandardSecurity.ComputeHash(password, keySalt, userKey, 6), new byte[16], true));
            return stored;
        }

        private void SetBytes(string name, byte[] value) => Dictionary.Set(name, PdfString.HexFromBytes(value));
    }
}
