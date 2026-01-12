using System;
using System.Security.Cryptography;
using PdfLib.Parser.Objects;

namespace PdfLib.Security
{
    /// <summary>
    /// RC4 encryption handler for PDF documents.
    /// </summary>
    public sealed class RC4EncryptionHandler : EncryptionHandler
    {
        private readonly int _keyBits;

        /// <inheritdoc/>
        public override EncryptionAlgorithm Algorithm =>
            _keyBits <= 40 ? EncryptionAlgorithm.RC4_40 : EncryptionAlgorithm.RC4_128;

        /// <inheritdoc/>
        public override int KeyLength => _keyBits / 8;

        /// <summary>
        /// Creates a new RC4 encryption handler.
        /// </summary>
        public RC4EncryptionHandler(int keyBits)
        {
            if (keyBits != 40 && keyBits != 128)
                throw new ArgumentException("Key bits must be 40 or 128", nameof(keyBits));
            _keyBits = keyBits;
        }

        /// <inheritdoc/>
        public override void Initialize(string? userPassword, string? ownerPassword)
        {
            if (DocumentId == null)
            {
                DocumentId = GenerateDocumentId();
            }

            // If no owner password, use user password
            if (string.IsNullOrEmpty(ownerPassword))
                ownerPassword = userPassword;

            // Compute O value
            OValue = ComputeOValue(userPassword, ownerPassword);

            // Compute encryption key
            EncryptionKey = ComputeEncryptionKey(userPassword);

            // Compute U value
            UValue = ComputeUValue();
        }

        /// <inheritdoc/>
        public override bool ValidatePassword(string? password)
        {
            if (OValue == null || UValue == null || DocumentId == null)
                return false;

            // Try as user password
            var testKey = ComputeEncryptionKey(password);
            var testU = ComputeUValueWithKey(testKey);

            if (CompareArrays(testU, UValue, _keyBits <= 40 ? 32 : 16))
            {
                EncryptionKey = testKey;
                return true;
            }

            // Try as owner password
            var ownerKey = ComputeOwnerKey(password);
            var decryptedUserPwd = RC4Decrypt(OValue, ownerKey);

            if (_keyBits > 40)
            {
                // PDF 1.4+ uses multiple rounds
                for (var i = 19; i >= 0; i--)
                {
                    var xorKey = new byte[ownerKey.Length];
                    for (var j = 0; j < ownerKey.Length; j++)
                        xorKey[j] = (byte)(ownerKey[j] ^ i);
                    decryptedUserPwd = RC4Decrypt(decryptedUserPwd, xorKey);
                }
            }

            var userPwd = System.Text.Encoding.GetEncoding("ISO-8859-1").GetString(decryptedUserPwd).TrimEnd('\0');
            testKey = ComputeEncryptionKey(userPwd);
            testU = ComputeUValueWithKey(testKey);

            if (CompareArrays(testU, UValue, _keyBits <= 40 ? 32 : 16))
            {
                EncryptionKey = testKey;
                return true;
            }

            return false;
        }

        /// <inheritdoc/>
        public override byte[] Encrypt(byte[] data, int objectNumber, int generation)
        {
            var key = ComputeObjectKey(objectNumber, generation);
            return RC4Encrypt(data, key);
        }

        /// <inheritdoc/>
        public override byte[] Decrypt(byte[] data, int objectNumber, int generation)
        {
            return Encrypt(data, objectNumber, generation); // RC4 is symmetric
        }

        /// <inheritdoc/>
        public override PdfDictionary CreateEncryptionDictionary()
        {
            var dict = new PdfDictionary();

            dict.Set("Filter", PdfName.Create("Standard"));
            dict.Set("V", PdfNumber.Int(_keyBits <= 40 ? 1 : 2));
            dict.Set("R", PdfNumber.Int(_keyBits <= 40 ? 2 : 3));
            dict.Set("Length", PdfNumber.Int(_keyBits));
            dict.Set("P", PdfNumber.Int((int)Permissions));
            dict.Set("O", PdfString.FromBytes(OValue ?? EmptyBytes, true));
            dict.Set("U", PdfString.FromBytes(UValue ?? EmptyBytes, true));

            if (!EncryptMetadata)
            {
                dict.Set("EncryptMetadata", PdfBoolean.False);
            }

            return dict;
        }

        private byte[] ComputeOValue(string? userPassword, string? ownerPassword)
        {
            var ownerKey = ComputeOwnerKey(ownerPassword);
            var paddedUser = PadPassword(userPassword);
            var result = RC4Encrypt(paddedUser, ownerKey);

            if (_keyBits > 40)
            {
                // PDF 1.4+ uses 20 rounds
                for (var i = 1; i <= 19; i++)
                {
                    var xorKey = new byte[ownerKey.Length];
                    for (var j = 0; j < ownerKey.Length; j++)
                        xorKey[j] = (byte)(ownerKey[j] ^ i);
                    result = RC4Encrypt(result, xorKey);
                }
            }

            return result;
        }

        private byte[] ComputeOwnerKey(string? ownerPassword)
        {
            var padded = PadPassword(ownerPassword);

            using (var md5 = MD5.Create())
            {
                var hash = md5.ComputeHash(padded);

                if (_keyBits > 40)
                {
                    // PDF 1.4+ uses 50 rounds
                    for (var i = 0; i < 50; i++)
                    {
                        hash = md5.ComputeHash(hash);
                    }
                }

                var keyLen = _keyBits / 8;
                var key = new byte[keyLen];
                Array.Copy(hash, key, keyLen);
                return key;
            }
        }

        private byte[] ComputeEncryptionKey(string? userPassword)
        {
            using (var md5 = MD5.Create())
            {
                var padded = PadPassword(userPassword);

                md5.TransformBlock(padded, 0, padded.Length, null, 0);
                md5.TransformBlock(OValue!, 0, OValue!.Length, null, 0);

                var pBytes = BitConverter.GetBytes((int)Permissions);
                if (!BitConverter.IsLittleEndian)
                    Array.Reverse(pBytes);
                md5.TransformBlock(pBytes, 0, 4, null, 0);

                md5.TransformBlock(DocumentId!, 0, DocumentId!.Length, null, 0);

                if (!EncryptMetadata && _keyBits > 40)
                {
                    var noMetadata = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF };
                    md5.TransformBlock(noMetadata, 0, 4, null, 0);
                }

                md5.TransformFinalBlock(EmptyBytes, 0, 0);
                var hash = md5.Hash!;

                if (_keyBits > 40)
                {
                    using (var md52 = MD5.Create())
                    {
                        for (var i = 0; i < 50; i++)
                        {
                            hash = md52.ComputeHash(hash, 0, _keyBits / 8);
                        }
                    }
                }

                var key = new byte[_keyBits / 8];
                Array.Copy(hash, key, key.Length);
                return key;
            }
        }

        private byte[] ComputeUValue()
        {
            return ComputeUValueWithKey(EncryptionKey!);
        }

        private byte[] ComputeUValueWithKey(byte[] key)
        {
            if (_keyBits <= 40)
            {
                // PDF 1.3 and earlier: encrypt padding
                return RC4Encrypt(Padding, key);
            }
            else
            {
                // PDF 1.4+: MD5(padding || documentId) then 20 rounds
                using (var md5 = MD5.Create())
                {
                    md5.TransformBlock(Padding, 0, Padding.Length, null, 0);
                    md5.TransformFinalBlock(DocumentId!, 0, DocumentId!.Length);
                    var hash = md5.Hash!;

                    var result = RC4Encrypt(hash, key);

                    for (var i = 1; i <= 19; i++)
                    {
                        var xorKey = new byte[key.Length];
                        for (var j = 0; j < key.Length; j++)
                            xorKey[j] = (byte)(key[j] ^ i);
                        result = RC4Encrypt(result, xorKey);
                    }

                    // Pad to 32 bytes
                    var padded = new byte[32];
                    Array.Copy(result, padded, 16);
                    return padded;
                }
            }
        }

        private static byte[] RC4Encrypt(byte[] data, byte[] key)
        {
            var s = new byte[256];
            for (var i = 0; i < 256; i++)
                s[i] = (byte)i;

            var j = 0;
            for (var i = 0; i < 256; i++)
            {
                j = (j + s[i] + key[i % key.Length]) & 0xFF;
                (s[i], s[j]) = (s[j], s[i]);
            }

            var result = new byte[data.Length];
            var x = 0;
            var y = 0;

            for (var i = 0; i < data.Length; i++)
            {
                x = (x + 1) & 0xFF;
                y = (y + s[x]) & 0xFF;
                (s[x], s[y]) = (s[y], s[x]);
                result[i] = (byte)(data[i] ^ s[(s[x] + s[y]) & 0xFF]);
            }

            return result;
        }

        private static byte[] RC4Decrypt(byte[] data, byte[] key)
        {
            return RC4Encrypt(data, key); // RC4 is symmetric
        }

        private static byte[] GenerateDocumentId()
        {
            var id = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(id);
            }
            return id;
        }

        private static bool CompareArrays(byte[] a, byte[] b, int length)
        {
            if (a.Length < length || b.Length < length)
                return false;

            for (var i = 0; i < length; i++)
            {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }
    }
}
