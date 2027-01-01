using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PdfLib.Security
{
    /// <summary>Keys and ciphers of the standard security handler (ISO 32000-2, 7.6).</summary>
    internal static class StandardSecurity
    {
        private const int MaxPasswordLength = 127;

        private static readonly byte[] Padding =
        {
            0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
            0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A,
        };

        // Characters of PDFDocEncoding that differ from ISO 8859-1: codes 18 to 1F, 80 to 9E and A0.
        private const string LowSpecial = "\u02D8\u02C7\u02C6\u02D9\u02DD\u02DB\u02DA\u02DC";
        private const string HighSpecial =
            "\u2022\u2020\u2021\u2026\u2014\u2013\u0192\u2044\u2039\u203A\u2212\u2030\u201E\u201C\u201D\u2018" +
            "\u2019\u201A\u2122\uFB01\uFB02\u0141\u0152\u0160\u0178\u017D\u0131\u0142\u0153\u0161\u017E";

        /// <summary>
        /// Gets the bytes that can stand for a password, the standard form first. Up to revision 4 that is
        /// PDFDocEncoding, later UTF-8 after SASLprep. Not all producers do that, so plain UTF-8 follows.
        /// </summary>
        public static List<byte[]> EncodePassword(string password, int revision)
        {
            var result = new List<byte[]>();
            if (Encode(password, revision) is { } encoded)
                result.Add(encoded);
            var plain = Encoding.UTF8.GetBytes(password);
            if (result.Count == 0 || !result[0].SequenceEqual(plain))
                result.Add(plain);
            return result;
        }

        public static byte[] EncodeNewPassword(string password, int revision)
        {
            return Encode(password, revision) ?? throw new ArgumentException(revision <= 4
                ? "The password has characters that only AES-256 supports"
                : "The password is not valid Unicode");
        }

        private static byte[]? Encode(string password, int revision)
        {
            if (revision > 4)
            {
                var mapped = new StringBuilder();
                foreach (var c in password)
                {
                    if (c == '\u00AD' || c == '\u034F' || c == '\u1806' || (c >= '\u180B' && c <= '\u180D') ||
                        (c >= '\u200B' && c <= '\u200D') || c == '\u2060' || (c >= '\uFE00' && c <= '\uFE0F') || c == '\uFEFF')
                        continue;
                    var isSpace = c == '\u00A0' || c == '\u1680' || (c >= '\u2000' && c <= '\u200A') || c == '\u202F' ||
                                  c == '\u205F' || c == '\u3000';
                    mapped.Append(isSpace ? ' ' : c);
                }

                try
                {
                    return new UTF8Encoding(false, true).GetBytes(mapped.ToString().Normalize(NormalizationForm.FormKC));
                }
                catch (ArgumentException)
                {
                    return null;
                }
            }

            var result = new byte[password.Length];
            for (var i = 0; i < password.Length; i++)
            {
                var c = password[i];
                if (c < 0x80 || (c > 0xA0 && c <= 0xFF && c != 0xAD))
                    result[i] = (byte)c;
                else if (c == '\u20AC')
                    result[i] = 0xA0;
                else if (LowSpecial.IndexOf(c) is var low && low >= 0)
                    result[i] = (byte)(0x18 + low);
                else if (HighSpecial.IndexOf(c) is var high && high >= 0)
                    result[i] = (byte)(0x80 + high);
                else
                    return null;
            }

            return result;
        }

        /// <summary>Computes the key of a file from the user password (algorithm 2).</summary>
        public static byte[] ComputeFileKey(byte[] userPassword, byte[] ownerKey, int permissions, byte[] documentId,
            int revision, int keyLength, bool encryptMetadata)
        {
            using var md5 = MD5.Create();
            var hash = md5.ComputeHash(Join(Pad(userPassword), ownerKey, LittleEndian(permissions, 4), documentId,
                revision >= 4 && !encryptMetadata ? new byte[] { 255, 255, 255, 255 } : new byte[0]));
            for (var i = 0; revision >= 3 && i < 50; i++)
                hash = md5.ComputeHash(hash, 0, keyLength);
            return Part(hash, 0, keyLength);
        }

        /// <summary>Computes the O entry up to revision 4 (algorithm 3).</summary>
        public static byte[] ComputeOwnerKey(byte[] ownerPassword, byte[] userPassword, int revision, int keyLength)
        {
            return Rc4Rounds(Pad(userPassword), ComputeOwnerRc4Key(ownerPassword, revision, keyLength),
                Enumerable.Range(0, revision >= 3 ? 20 : 1));
        }

        /// <summary>Gets the padded user password from the O entry (algorithm 7).</summary>
        public static byte[] RecoverUserPassword(byte[] ownerPassword, byte[] ownerKey, int revision, int keyLength)
        {
            return Rc4Rounds(ownerKey, ComputeOwnerRc4Key(ownerPassword, revision, keyLength),
                Enumerable.Range(0, revision >= 3 ? 20 : 1).Reverse());
        }

        /// <summary>Computes the U entry up to revision 4 (algorithms 4 and 5). From revision 3 on, 16 bytes matter.</summary>
        public static byte[] ComputeUserKey(byte[] fileKey, byte[] documentId, int revision)
        {
            if (revision == 2)
                return Rc4(Padding, fileKey);
            using var md5 = MD5.Create();
            return Join(Rc4Rounds(md5.ComputeHash(Join(Padding, documentId)), fileKey, Enumerable.Range(0, 20)), new byte[16]);
        }

        /// <summary>Computes the key for the strings and streams of one object (algorithm 1).</summary>
        public static byte[] ComputeObjectKey(byte[] fileKey, int number, int generation, bool isAes)
        {
            using var md5 = MD5.Create();
            var hash = md5.ComputeHash(Join(fileKey, LittleEndian(number, 3), LittleEndian(generation, 2),
                isAes ? Encoding.ASCII.GetBytes("sAlT") : new byte[0]));
            return Part(hash, 0, Math.Min(fileKey.Length + 5, 16));
        }

        /// <summary>Computes the hash of a password for revisions 5 and 6 (algorithm 2.B).</summary>
        public static byte[] ComputeHash(byte[] password, byte[] salt, byte[] userKey, int revision)
        {
            if (password.Length > MaxPasswordLength)
                password = Part(password, 0, MaxPasswordLength);
            using var sha256 = SHA256.Create();
            using var sha384 = SHA384.Create();
            using var sha512 = SHA512.Create();
            var key = sha256.ComputeHash(Join(password, salt, userKey));
            if (revision == 5)
                return key;

            // The condition ends after 287 rounds at the latest.
            for (var round = 1; ; round++)
            {
                var block = Join(password, key, userKey);
                var data = new byte[block.Length * 64];
                for (var i = 0; i < 64; i++)
                    Buffer.BlockCopy(block, 0, data, i * block.Length, block.Length);
                data = Aes(data, Part(key, 0, 16), Part(key, 16, 16), true);

                // 256 is 1 modulo 3, so the sum of the bytes has the same remainder as the number made of them.
                var sum = 0;
                for (var i = 0; i < 16; i++)
                    sum += data[i];
                key = (sum % 3 == 0 ? sha256 : sum % 3 == 1 ? (HashAlgorithm)sha384 : sha512).ComputeHash(data);
                if (round >= 64 && data[data.Length - 1] <= round - 32)
                    return Part(key, 0, 32);
            }
        }

        /// <summary>Encrypts or decrypts with RC4, which is the same.</summary>
        public static byte[] Rc4(byte[] data, byte[] key)
        {
            var state = new byte[256];
            for (var i = 0; i < 256; i++)
                state[i] = (byte)i;
            for (int i = 0, j = 0; i < 256; i++)
            {
                j = (j + state[i] + key[i % key.Length]) & 255;
                (state[i], state[j]) = (state[j], state[i]);
            }

            var result = new byte[data.Length];
            for (int k = 0, i = 0, j = 0; k < data.Length; k++)
            {
                i = (i + 1) & 255;
                j = (j + state[i]) & 255;
                (state[i], state[j]) = (state[j], state[i]);
                result[k] = (byte)(data[k] ^ state[(state[i] + state[j]) & 255]);
            }

            return result;
        }

        /// <summary>Applies AES-CBC to whole blocks, without padding.</summary>
        public static byte[] Aes(byte[] data, byte[] key, byte[] vector, bool isEncryption)
        {
            using var aes = System.Security.Cryptography.Aes.Create();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.None;
            using var transform = isEncryption ? aes.CreateEncryptor(key, vector) : aes.CreateDecryptor(key, vector);
            return transform.TransformFinalBlock(data, 0, data.Length);
        }

        /// <summary>Encrypts data with padding, and puts the random initialization vector in front of it.</summary>
        public static byte[] EncryptAes(byte[] data, byte[] key)
        {
            var vector = Random(16);
            var padding = 16 - data.Length % 16;
            var padded = Join(data, Enumerable.Repeat((byte)padding, padding).ToArray());
            return Join(vector, Aes(padded, key, vector, true));
        }

        /// <summary>
        /// Decrypts data that starts with the initialization vector. Incomplete blocks and wrong padding are
        /// tolerated as in other readers; nothing protects the data from changes anyway.
        /// </summary>
        public static byte[] DecryptAes(byte[] data, byte[] key)
        {
            var length = data.Length - data.Length % 16;
            if (length < 32)
                return new byte[0];
            var result = Aes(Part(data, 16, length - 16), key, Part(data, 0, 16), false);
            var padding = result[result.Length - 1];
            return padding >= 1 && padding <= 16 ? Part(result, 0, result.Length - padding) : result;
        }

        public static byte[] Random(int length)
        {
            var result = new byte[length];
            using var random = RandomNumberGenerator.Create();
            random.GetBytes(result);
            return result;
        }

        public static byte[] Join(params byte[][] parts)
        {
            var result = new byte[parts.Sum(part => part.Length)];
            var position = 0;
            foreach (var part in parts)
            {
                Buffer.BlockCopy(part, 0, result, position, part.Length);
                position += part.Length;
            }

            return result;
        }

        public static byte[] Part(byte[] data, int start, int length)
        {
            var result = new byte[length];
            Buffer.BlockCopy(data, start, result, 0, length);
            return result;
        }

        public static byte[] LittleEndian(int value, int length) =>
            Enumerable.Range(0, length).Select(i => (byte)(value >> (8 * i))).ToArray();

        private static byte[] Pad(byte[] password) => Part(Join(password, Padding), 0, 32);

        private static byte[] ComputeOwnerRc4Key(byte[] password, int revision, int keyLength)
        {
            using var md5 = MD5.Create();
            var hash = md5.ComputeHash(Pad(password));
            for (var i = 0; revision >= 3 && i < 50; i++)
                hash = md5.ComputeHash(hash);
            return Part(hash, 0, keyLength);
        }

        /// <summary>Applies RC4 repeatedly, with every byte of the key changed by the number of the round.</summary>
        private static byte[] Rc4Rounds(byte[] data, byte[] key, IEnumerable<int> rounds)
        {
            foreach (var round in rounds)
                data = Rc4(data, key.Select(b => (byte)(b ^ round)).ToArray());
            return data;
        }
    }
}
