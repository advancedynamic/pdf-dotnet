using System;
using System.Security.Cryptography;
using System.Text;
using PdfLib.Parser.Objects;

namespace PdfLib.Security
{
    /// <summary>
    /// Permission flags for encrypted PDFs.
    /// </summary>
    [Flags]
    public enum PdfPermissions
    {
        None = 0,
        Print = 1 << 2,
        Modify = 1 << 3,
        Copy = 1 << 4,
        AnnotForms = 1 << 5,
        FillForms = 1 << 8,
        ExtractForAccessibility = 1 << 9,
        Assemble = 1 << 10,
        PrintHighQuality = 1 << 11,
        All = Print | Modify | Copy | AnnotForms | FillForms | ExtractForAccessibility | Assemble | PrintHighQuality
    }

    /// <summary>
    /// Encryption algorithm types.
    /// </summary>
    public enum EncryptionAlgorithm
    {
        /// <summary>RC4 with 40-bit key (PDF 1.1)</summary>
        RC4_40,
        /// <summary>RC4 with 128-bit key (PDF 1.4)</summary>
        RC4_128,
        /// <summary>AES with 128-bit key (PDF 1.5)</summary>
        AES_128,
        /// <summary>AES with 256-bit key (PDF 1.6)</summary>
        AES_256
    }

    /// <summary>
    /// Base class for PDF encryption handling.
    /// </summary>
    public abstract class EncryptionHandler
    {
        /// <summary>
        /// Empty byte array for compatibility with older frameworks.
        /// </summary>
#if NET45
        protected static readonly byte[] EmptyBytes = new byte[0];
#else
        protected static readonly byte[] EmptyBytes = Array.Empty<byte>();
#endif

        /// <summary>
        /// Standard encryption padding bytes.
        /// </summary>
        protected static readonly byte[] Padding = new byte[]
        {
            0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41,
            0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
            0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80,
            0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A
        };

        /// <summary>
        /// Gets the encryption algorithm.
        /// </summary>
        public abstract EncryptionAlgorithm Algorithm { get; }

        /// <summary>
        /// Gets the key length in bytes.
        /// </summary>
        public abstract int KeyLength { get; }

        /// <summary>
        /// Gets or sets the permissions.
        /// </summary>
        public PdfPermissions Permissions { get; set; } = PdfPermissions.All;

        /// <summary>
        /// Gets or sets the document ID.
        /// </summary>
        public byte[]? DocumentId { get; set; }

        /// <summary>
        /// Gets or sets whether metadata is encrypted.
        /// </summary>
        public bool EncryptMetadata { get; set; } = true;

        /// <summary>
        /// Gets the computed O value (owner hash).
        /// </summary>
        public byte[]? OValue { get; protected set; }

        /// <summary>
        /// Gets the computed U value (user hash).
        /// </summary>
        public byte[]? UValue { get; protected set; }

        /// <summary>
        /// Gets the encryption key.
        /// </summary>
        protected byte[]? EncryptionKey { get; set; }

        /// <summary>
        /// Initializes encryption with the given passwords.
        /// </summary>
        public abstract void Initialize(string? userPassword, string? ownerPassword);

        /// <summary>
        /// Validates a password and returns true if valid.
        /// </summary>
        public abstract bool ValidatePassword(string? password);

        /// <summary>
        /// Encrypts data for a specific object.
        /// </summary>
        public abstract byte[] Encrypt(byte[] data, int objectNumber, int generation);

        /// <summary>
        /// Decrypts data for a specific object.
        /// </summary>
        public abstract byte[] Decrypt(byte[] data, int objectNumber, int generation);

        /// <summary>
        /// Creates the encryption dictionary.
        /// </summary>
        public abstract PdfDictionary CreateEncryptionDictionary();

        /// <summary>
        /// Computes the object key for encryption/decryption.
        /// </summary>
        protected byte[] ComputeObjectKey(int objectNumber, int generation, bool useAes = false)
        {
            if (EncryptionKey == null)
                throw new InvalidOperationException("Encryption not initialized");

            using (var md5 = MD5.Create())
            {
                var keyLen = Math.Min(EncryptionKey.Length + 5, 16);
                var data = new byte[EncryptionKey.Length + 5 + (useAes ? 4 : 0)];

                Array.Copy(EncryptionKey, data, EncryptionKey.Length);
                var offset = EncryptionKey.Length;

                data[offset++] = (byte)(objectNumber & 0xFF);
                data[offset++] = (byte)((objectNumber >> 8) & 0xFF);
                data[offset++] = (byte)((objectNumber >> 16) & 0xFF);
                data[offset++] = (byte)(generation & 0xFF);
                data[offset++] = (byte)((generation >> 8) & 0xFF);

                if (useAes)
                {
                    data[offset++] = 0x73; // 's'
                    data[offset++] = 0x41; // 'A'
                    data[offset++] = 0x6C; // 'l'
                    data[offset++] = 0x54; // 'T'
                }

                var hash = md5.ComputeHash(data, 0, offset);
                var keySize = Math.Min(keyLen, 16);
                var key = new byte[keySize];
                Array.Copy(hash, key, keySize);
                return key;
            }
        }

        /// <summary>
        /// Pads a password to 32 bytes.
        /// </summary>
        protected static byte[] PadPassword(string? password)
        {
            var result = new byte[32];
            var passwordBytes = string.IsNullOrEmpty(password) ? EmptyBytes : Encoding.GetEncoding("ISO-8859-1").GetBytes(password);
            var len = Math.Min(passwordBytes.Length, 32);

            Array.Copy(passwordBytes, result, len);
            Array.Copy(Padding, 0, result, len, 32 - len);

            return result;
        }

        /// <summary>
        /// Creates an encryption handler for the specified algorithm.
        /// </summary>
        public static EncryptionHandler Create(EncryptionAlgorithm algorithm)
        {
            switch (algorithm)
            {
                case EncryptionAlgorithm.RC4_40:
                    return new RC4EncryptionHandler(40);
                case EncryptionAlgorithm.RC4_128:
                    return new RC4EncryptionHandler(128);
                case EncryptionAlgorithm.AES_128:
                    return new AESEncryptionHandler(128);
                case EncryptionAlgorithm.AES_256:
                    return new AESEncryptionHandler(256);
                default:
                    throw new ArgumentException($"Unsupported algorithm: {algorithm}");
            }
        }

        /// <summary>
        /// Creates an encryption handler from an encryption dictionary.
        /// </summary>
        public static EncryptionHandler FromDictionary(PdfDictionary encryptDict, byte[] documentId)
        {
            var filter = encryptDict.GetName("Filter");
            if (filter != "Standard")
                throw new Exception.SecurityException($"Unsupported encryption filter: {filter}");

            var v = encryptDict.GetInt("V") ?? 0;
            var length = encryptDict.GetInt("Length") ?? 40;

            EncryptionHandler handler;

            switch (v)
            {
                case 1:
                    handler = new RC4EncryptionHandler(40);
                    break;
                case 2:
                    handler = new RC4EncryptionHandler(length);
                    break;
                case 4:
                    var cf = encryptDict.Get("CF") as PdfDictionary;
                    var stmF = encryptDict.GetName("StmF");
                    if (stmF == "AESV2" || (cf != null && cf.Get(stmF ?? "StdCF") is PdfDictionary stdCf && stdCf.GetName("CFM") == "AESV2"))
                    {
                        handler = new AESEncryptionHandler(128);
                    }
                    else
                    {
                        handler = new RC4EncryptionHandler(128);
                    }
                    break;
                case 5:
                    handler = new AESEncryptionHandler(256);
                    break;
                default:
                    throw new Exception.SecurityException($"Unsupported encryption version: {v}");
            }

            handler.DocumentId = documentId;
            handler.OValue = (encryptDict.Get("O") as PdfString)?.Bytes;
            handler.UValue = (encryptDict.Get("U") as PdfString)?.Bytes;
            handler.Permissions = (PdfPermissions)(encryptDict.GetInt("P") ?? 0);
            handler.EncryptMetadata = !(encryptDict.GetBoolean("EncryptMetadata") == false);

            return handler;
        }
    }
}
