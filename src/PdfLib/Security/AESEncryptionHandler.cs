using System;
using System.IO;
using System.Security.Cryptography;
using PdfLib.Parser.Objects;

namespace PdfLib.Security
{
    /// <summary>
    /// AES encryption handler for PDF documents (PDF 1.5+).
    /// </summary>
    public sealed class AESEncryptionHandler : EncryptionHandler
    {
        private readonly int _keyBits;

        /// <summary>
        /// Gets the OE value (AES-256).
        /// </summary>
        public byte[]? OEValue { get; private set; }

        /// <summary>
        /// Gets the UE value (AES-256).
        /// </summary>
        public byte[]? UEValue { get; private set; }

        /// <summary>
        /// Gets the Perms value (AES-256).
        /// </summary>
        public byte[]? PermsValue { get; private set; }

        /// <inheritdoc/>
        public override EncryptionAlgorithm Algorithm =>
            _keyBits <= 128 ? EncryptionAlgorithm.AES_128 : EncryptionAlgorithm.AES_256;

        /// <inheritdoc/>
        public override int KeyLength => _keyBits / 8;

        /// <summary>
        /// Creates a new AES encryption handler.
        /// </summary>
        public AESEncryptionHandler(int keyBits)
        {
            if (keyBits != 128 && keyBits != 256)
                throw new ArgumentException("Key bits must be 128 or 256", nameof(keyBits));
            _keyBits = keyBits;
        }

        /// <inheritdoc/>
        public override void Initialize(string? userPassword, string? ownerPassword)
        {
            if (DocumentId == null)
            {
                DocumentId = GenerateDocumentId();
            }

            if (string.IsNullOrEmpty(ownerPassword))
                ownerPassword = userPassword;

            if (_keyBits <= 128)
            {
                InitializeAES128(userPassword, ownerPassword);
            }
            else
            {
                InitializeAES256(userPassword, ownerPassword);
            }
        }

        private void InitializeAES128(string? userPassword, string? ownerPassword)
        {
            // AES-128 uses the same key derivation as RC4-128
            OValue = ComputeOValue(userPassword, ownerPassword);
            EncryptionKey = ComputeEncryptionKey(userPassword);
            UValue = ComputeUValue();
        }

        private void InitializeAES256(string? userPassword, string? ownerPassword)
        {
            // Generate random file encryption key
            EncryptionKey = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(EncryptionKey);
            }

            // Compute U, UE
            var userValidationSalt = new byte[8];
            var userKeySalt = new byte[8];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(userValidationSalt);
                rng.GetBytes(userKeySalt);
            }

            var userHash = ComputeHash256(userPassword, userValidationSalt, null);
            UValue = new byte[48];
            Array.Copy(userHash, UValue, 32);
            Array.Copy(userValidationSalt, 0, UValue, 32, 8);
            Array.Copy(userKeySalt, 0, UValue, 40, 8);

            var userKeyHash = ComputeHash256(userPassword, userKeySalt, null);
            UEValue = AESEncryptNoPadding(EncryptionKey, userKeyHash);

            // Compute O, OE
            var ownerValidationSalt = new byte[8];
            var ownerKeySalt = new byte[8];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(ownerValidationSalt);
                rng.GetBytes(ownerKeySalt);
            }

            var ownerHash = ComputeHash256(ownerPassword, ownerValidationSalt, UValue);
            OValue = new byte[48];
            Array.Copy(ownerHash, OValue, 32);
            Array.Copy(ownerValidationSalt, 0, OValue, 32, 8);
            Array.Copy(ownerKeySalt, 0, OValue, 40, 8);

            var ownerKeyHash = ComputeHash256(ownerPassword, ownerKeySalt, UValue);
            OEValue = AESEncryptNoPadding(EncryptionKey, ownerKeyHash);

            // Compute Perms
            var perms = new byte[16];
            var p = (int)Permissions;
            perms[0] = (byte)(p & 0xFF);
            perms[1] = (byte)((p >> 8) & 0xFF);
            perms[2] = (byte)((p >> 16) & 0xFF);
            perms[3] = (byte)((p >> 24) & 0xFF);
            perms[4] = 0xFF;
            perms[5] = 0xFF;
            perms[6] = 0xFF;
            perms[7] = 0xFF;
            perms[8] = (byte)(EncryptMetadata ? 'T' : 'F');
            perms[9] = (byte)'a';
            perms[10] = (byte)'d';
            perms[11] = (byte)'b';
            using (var rng = RandomNumberGenerator.Create())
            {
#if NET45
                var randomBytes = new byte[4];
                rng.GetBytes(randomBytes);
                Array.Copy(randomBytes, 0, perms, 12, 4);
#else
                rng.GetBytes(perms, 12, 4);
#endif
            }

            PermsValue = AESEncryptNoPadding(perms, EncryptionKey);
        }

        /// <inheritdoc/>
        public override bool ValidatePassword(string? password)
        {
            if (_keyBits <= 128)
            {
                return ValidatePassword128(password);
            }
            else
            {
                return ValidatePassword256(password);
            }
        }

        private bool ValidatePassword128(string? password)
        {
            if (OValue == null || UValue == null || DocumentId == null)
                return false;

            // Try as user password
            var testKey = ComputeEncryptionKey(password);
            var testU = ComputeUValueWithKey(testKey);

            if (CompareArrays(testU, UValue, 16))
            {
                EncryptionKey = testKey;
                return true;
            }

            return false;
        }

        private bool ValidatePassword256(string? password)
        {
            if (UValue == null || UEValue == null || OValue == null || OEValue == null)
                return false;

            // Try as user password
            var userValidationSalt = new byte[8];
            Array.Copy(UValue, 32, userValidationSalt, 0, 8);

            var userHash = ComputeHash256(password, userValidationSalt, null);
            if (CompareArrays(userHash, UValue, 32))
            {
                var userKeySalt = new byte[8];
                Array.Copy(UValue, 40, userKeySalt, 0, 8);
                var userKeyHash = ComputeHash256(password, userKeySalt, null);
                EncryptionKey = AESDecryptNoPadding(UEValue, userKeyHash);
                return true;
            }

            // Try as owner password
            var ownerValidationSalt = new byte[8];
            Array.Copy(OValue, 32, ownerValidationSalt, 0, 8);

            var ownerHash = ComputeHash256(password, ownerValidationSalt, UValue);
            if (CompareArrays(ownerHash, OValue, 32))
            {
                var ownerKeySalt = new byte[8];
                Array.Copy(OValue, 40, ownerKeySalt, 0, 8);
                var ownerKeyHash = ComputeHash256(password, ownerKeySalt, UValue);
                EncryptionKey = AESDecryptNoPadding(OEValue, ownerKeyHash);
                return true;
            }

            return false;
        }

        /// <inheritdoc/>
        public override byte[] Encrypt(byte[] data, int objectNumber, int generation)
        {
            byte[] key;
            if (_keyBits <= 128)
            {
                key = ComputeObjectKey(objectNumber, generation, true);
            }
            else
            {
                key = EncryptionKey!;
            }

            // Generate random IV
            var iv = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(iv);
            }

            var encrypted = AESEncryptCBC(data, key, iv);

            // Prepend IV to encrypted data
            var result = new byte[16 + encrypted.Length];
            Array.Copy(iv, result, 16);
            Array.Copy(encrypted, 0, result, 16, encrypted.Length);

            return result;
        }

        /// <inheritdoc/>
        public override byte[] Decrypt(byte[] data, int objectNumber, int generation)
        {
            if (data.Length < 16)
                return data;

            byte[] key;
            if (_keyBits <= 128)
            {
                key = ComputeObjectKey(objectNumber, generation, true);
            }
            else
            {
                key = EncryptionKey!;
            }

            // Extract IV
            var iv = new byte[16];
            Array.Copy(data, iv, 16);

            // Decrypt
            var ciphertext = new byte[data.Length - 16];
            Array.Copy(data, 16, ciphertext, 0, ciphertext.Length);

            return AESDecryptCBC(ciphertext, key, iv);
        }

        /// <inheritdoc/>
        public override PdfDictionary CreateEncryptionDictionary()
        {
            var dict = new PdfDictionary();

            dict.Set("Filter", PdfName.Create("Standard"));

            if (_keyBits <= 128)
            {
                dict.Set("V", PdfNumber.Int(4));
                dict.Set("R", PdfNumber.Int(4));
                dict.Set("Length", PdfNumber.Int(128));

                // Crypt filters
                var cf = new PdfDictionary();
                var stdCf = new PdfDictionary();
                stdCf.Set("CFM", PdfName.Create("AESV2"));
                stdCf.Set("AuthEvent", PdfName.Create("DocOpen"));
                stdCf.Set("Length", PdfNumber.Int(16));
                cf.Set("StdCF", stdCf);
                dict.Set("CF", cf);
                dict.Set("StmF", PdfName.Create("StdCF"));
                dict.Set("StrF", PdfName.Create("StdCF"));
            }
            else
            {
                dict.Set("V", PdfNumber.Int(5));
                dict.Set("R", PdfNumber.Int(6));
                dict.Set("Length", PdfNumber.Int(256));

                // Crypt filters for AES-256
                var cf = new PdfDictionary();
                var stdCf = new PdfDictionary();
                stdCf.Set("CFM", PdfName.Create("AESV3"));
                stdCf.Set("AuthEvent", PdfName.Create("DocOpen"));
                stdCf.Set("Length", PdfNumber.Int(32));
                cf.Set("StdCF", stdCf);
                dict.Set("CF", cf);
                dict.Set("StmF", PdfName.Create("StdCF"));
                dict.Set("StrF", PdfName.Create("StdCF"));

                if (OEValue != null)
                    dict.Set("OE", PdfString.FromBytes(OEValue, true));
                if (UEValue != null)
                    dict.Set("UE", PdfString.FromBytes(UEValue, true));
                if (PermsValue != null)
                    dict.Set("Perms", PdfString.FromBytes(PermsValue, true));
            }

            dict.Set("P", PdfNumber.Int((int)Permissions));
            dict.Set("O", PdfString.FromBytes(OValue ?? EmptyBytes, true));
            dict.Set("U", PdfString.FromBytes(UValue ?? EmptyBytes, true));

            if (!EncryptMetadata)
            {
                dict.Set("EncryptMetadata", PdfBoolean.False);
            }

            return dict;
        }

        // Helper methods for AES-128 (same key derivation as RC4)
        private byte[] ComputeOValue(string? userPassword, string? ownerPassword)
        {
            var ownerKey = ComputeOwnerKey(ownerPassword);
            var paddedUser = PadPassword(userPassword);
            var result = RC4Encrypt(paddedUser, ownerKey);

            for (var i = 1; i <= 19; i++)
            {
                var xorKey = new byte[ownerKey.Length];
                for (var j = 0; j < ownerKey.Length; j++)
                    xorKey[j] = (byte)(ownerKey[j] ^ i);
                result = RC4Encrypt(result, xorKey);
            }

            return result;
        }

        private byte[] ComputeOwnerKey(string? ownerPassword)
        {
            var padded = PadPassword(ownerPassword);

            using (var md5 = MD5.Create())
            {
                var hash = md5.ComputeHash(padded);
                for (var i = 0; i < 50; i++)
                {
                    hash = md5.ComputeHash(hash);
                }

                var key = new byte[16];
                Array.Copy(hash, key, 16);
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

                if (!EncryptMetadata)
                {
                    var noMetadata = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF };
                    md5.TransformBlock(noMetadata, 0, 4, null, 0);
                }

                md5.TransformFinalBlock(EmptyBytes, 0, 0);
                var hash = md5.Hash!;

                using (var md52 = MD5.Create())
                {
                    for (var i = 0; i < 50; i++)
                    {
                        hash = md52.ComputeHash(hash, 0, 16);
                    }
                }

                var key = new byte[16];
                Array.Copy(hash, key, 16);
                return key;
            }
        }

        private byte[] ComputeUValue()
        {
            return ComputeUValueWithKey(EncryptionKey!);
        }

        private byte[] ComputeUValueWithKey(byte[] key)
        {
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

                var padded = new byte[32];
                Array.Copy(result, padded, 16);
                return padded;
            }
        }

        private static byte[] ComputeHash256(string? password, byte[] salt, byte[]? uValue)
        {
            var passwordBytes = string.IsNullOrEmpty(password)
                ? EmptyBytes
                : System.Text.Encoding.UTF8.GetBytes(password);

            // Truncate to 127 bytes
            if (passwordBytes.Length > 127)
            {
                var truncated = new byte[127];
                Array.Copy(passwordBytes, truncated, 127);
                passwordBytes = truncated;
            }

            using (var sha256 = SHA256.Create())
            {
                sha256.TransformBlock(passwordBytes, 0, passwordBytes.Length, null, 0);
                sha256.TransformBlock(salt, 0, salt.Length, null, 0);
                if (uValue != null)
                    sha256.TransformBlock(uValue, 0, uValue.Length, null, 0);
                sha256.TransformFinalBlock(EmptyBytes, 0, 0);
                return sha256.Hash!;
            }
        }

        private static byte[] AESEncryptCBC(byte[] data, byte[] key, byte[] iv)
        {
            using (var aes = Aes.Create())
            {
                aes.Key = key;
                aes.IV = iv;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;

                using (var encryptor = aes.CreateEncryptor())
                {
                    return encryptor.TransformFinalBlock(data, 0, data.Length);
                }
            }
        }

        private static byte[] AESDecryptCBC(byte[] data, byte[] key, byte[] iv)
        {
            using (var aes = Aes.Create())
            {
                aes.Key = key;
                aes.IV = iv;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;

                using (var decryptor = aes.CreateDecryptor())
                {
                    return decryptor.TransformFinalBlock(data, 0, data.Length);
                }
            }
        }

        private static byte[] AESEncryptNoPadding(byte[] data, byte[] key)
        {
            using (var aes = Aes.Create())
            {
                aes.Key = key;
                aes.IV = new byte[16];
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.None;

                using (var encryptor = aes.CreateEncryptor())
                {
                    return encryptor.TransformFinalBlock(data, 0, data.Length);
                }
            }
        }

        private static byte[] AESDecryptNoPadding(byte[] data, byte[] key)
        {
            using (var aes = Aes.Create())
            {
                aes.Key = key;
                aes.IV = new byte[16];
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.None;

                using (var decryptor = aes.CreateDecryptor())
                {
                    return decryptor.TransformFinalBlock(data, 0, data.Length);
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
