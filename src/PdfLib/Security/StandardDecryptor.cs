using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Exception;
using PdfLib.Parser;
using PdfLib.Parser.Objects;

namespace PdfLib.Security
{
    /// <summary>
    /// Decrypts documents that use the standard security handler: RC4 with 40 to 128 bits, AES-128 and
    /// AES-256, each with the user or the owner password. Strings and streams can use different methods.
    /// </summary>
    internal sealed class StandardDecryptor
    {
        private enum Method
        {
            None,
            Rc4,
            Aes128,
            Aes256,
        }

        private readonly PdfDictionary _dictionary;
        private readonly Func<PdfObject?, PdfObject?> _resolve;
        private readonly byte[] _documentId;
        private readonly int _version;
        private readonly int _revision;
        private readonly int _keyLength;
        private readonly int _permissions;
        private readonly bool _encryptMetadata;
        private readonly byte[] _ownerKey;
        private readonly byte[] _userKey;
        private readonly byte[] _fileKey;
        private readonly Method _strings;
        private readonly Method _streams;
        private readonly Method _files;

        /// <param name="dictionary">The encryption dictionary</param>
        /// <param name="documentId">First part of the file identifier</param>
        /// <param name="password">User or owner password, or null to try the empty user password</param>
        /// <param name="resolve">Gets the objects behind references</param>
        public StandardDecryptor(PdfDictionary dictionary, byte[] documentId, string? password, Func<PdfObject?, PdfObject?> resolve)
        {
            _dictionary = dictionary;
            _documentId = documentId;
            _resolve = resolve;
            var filter = (resolve(dictionary.Get("Filter")) as PdfName)?.Value;
            if (filter != "Standard")
                throw new SecurityException("Documents encrypted with " + (filter ?? "an unknown method") + " are not supported");

            _version = GetInt("V");
            _revision = GetInt("R");
            _permissions = GetInt("P");
            _encryptMetadata = _version < 4 || !(resolve(dictionary.Get("EncryptMetadata")) is PdfBoolean flag) || flag.Value;
            var isSupported = _version == 1 || _version == 2 ? _revision == 2 || _revision == 3
                : _version == 4 ? _revision == 4
                : _version == 5 && (_revision == 5 || _revision == 6);
            if (!isSupported)
                throw new SecurityException($"Encryption with V {_version} and R {_revision} is not supported");

            _keyLength = FindKeyLength();
            _ownerKey = GetBytes("O", _revision >= 5 ? 48 : 32);
            _userKey = GetBytes("U", _revision >= 5 ? 48 : 32);
            _streams = FindDefaultMethod("StmF");
            _strings = FindDefaultMethod("StrF");
            _files = _version >= 4 && dictionary.Has("EFF") ? FindDefaultMethod("EFF") : _streams;
            _fileKey = Authenticate(password ?? "") ?? throw new InvalidPasswordException(password == null
                ? "The PDF is encrypted and needs a password to open"
                : "The password is wrong");
        }

        /// <summary>Gets whether the password was the owner password.</summary>
        public bool IsOwner { get; private set; }

        public PdfPermissions Permissions => (PdfPermissions)_permissions & PdfPermissions.All;

        /// <summary>
        /// Gets a decrypted copy of an object from the body of the file. Objects of object streams are not
        /// encrypted one by one, and neither is the encryption dictionary.
        /// </summary>
        public PdfObject Decrypt(PdfObject value, int number, int generation)
        {
            if (!(value is StreamSlice stream))
                return DecryptStrings(value, number, generation);

            // Cross-reference data has to be readable without the key.
            if ((_resolve(stream.Get("Type")) as PdfName)?.Value == "XRef")
                return stream;
            var method = FindStreamMethod(stream, out var hasCryptFilter);
            var dictionary = (PdfDictionary)DecryptStrings(new PdfDictionary(stream), number, generation);
            if (hasCryptFilter)
                RemoveCryptFilter(dictionary);
            return new StreamSlice(dictionary, stream.Start, stream.Length, data => Decrypt(data, method, number, generation));
        }

        /// <summary>Checks for a signature, whose value is never encrypted.</summary>
        public static bool IsSignatureValue(PdfDictionary dictionary, string key)
        {
            var type = dictionary.GetTypeName();
            return key == "Contents" && dictionary.Has("ByteRange") && (type == null || type == "Sig" || type == "DocTimeStamp");
        }

        // The parser limits how deep objects can be nested.
        private PdfObject DecryptStrings(PdfObject value, int number, int generation)
        {
            switch (value)
            {
                case PdfString text:
                    return PdfString.FromBytes(Decrypt(text.Bytes, _strings, number, generation), text.IsHexadecimal);
                case PdfArray array:
                    return new PdfArray(array.Select(item => DecryptStrings(item, number, generation)));
                case PdfDictionary dictionary:
                    var result = new PdfDictionary();
                    foreach (var entry in dictionary)
                    {
                        result.Set(entry.Key, IsSignatureValue(dictionary, entry.Key)
                            ? entry.Value
                            : DecryptStrings(entry.Value, number, generation));
                    }

                    return result;
                default:
                    return value;
            }
        }

        private byte[] Decrypt(byte[] data, Method method, int number, int generation)
        {
            switch (method)
            {
                case Method.Rc4:
                    return StandardSecurity.Rc4(data, StandardSecurity.ComputeObjectKey(_fileKey, number, generation, false));
                case Method.Aes128:
                    return StandardSecurity.DecryptAes(data, StandardSecurity.ComputeObjectKey(_fileKey, number, generation, true));
                case Method.Aes256:
                    return StandardSecurity.DecryptAes(data, _fileKey);
                default:
                    return data;
            }
        }

        private Method FindStreamMethod(PdfDictionary stream, out bool hasCryptFilter)
        {
            hasCryptFilter = false;
            if (_version < 4)
                return _streams;

            // A Crypt filter overrides the default of the document.
            var filter = _resolve(stream.Get("Filter"));
            var parameters = _resolve(stream.Get("DecodeParms"));
            if (filter is PdfArray filters)
            {
                filter = filters.Count > 0 ? _resolve(filters[0]) : null;
                if (parameters is PdfArray list)
                    parameters = list.Count > 0 ? _resolve(list[0]) : null;
            }

            if ((filter as PdfName)?.Value == "Crypt")
            {
                hasCryptFilter = true;
                return FindMethod((_resolve((parameters as PdfDictionary)?.Get("Name")) as PdfName)?.Value ?? "Identity");
            }

            var type = (_resolve(stream.Get("Type")) as PdfName)?.Value;
            if (type == "Metadata" && !_encryptMetadata)
                return Method.None;
            return type == "EmbeddedFile" ? _files : _streams;
        }

        /// <summary>The filter has done its work, and it means nothing without the encryption dictionary.</summary>
        private void RemoveCryptFilter(PdfDictionary dictionary)
        {
            var filters = _resolve(dictionary.Get("Filter")) as PdfArray;
            var parameters = _resolve(dictionary.Get("DecodeParms")) as PdfArray;
            dictionary.Remove("Filter");
            dictionary.Remove("DecodeParms");
            if (filters == null || filters.Count < 2)
                return;
            dictionary.Set("Filter", new PdfArray(filters.Skip(1)));
            if (parameters != null && parameters.Count > 1)
                dictionary.Set("DecodeParms", new PdfArray(parameters.Skip(1)));
        }

        private Method FindDefaultMethod(string entry)
        {
            return _version < 4 ? Method.Rc4 : FindMethod((_resolve(_dictionary.Get(entry)) as PdfName)?.Value ?? "Identity");
        }

        private Method FindMethod(string name)
        {
            if (name == "Identity")
                return Method.None;
            var filters = _resolve(_dictionary.Get("CF")) as PdfDictionary;
            if (!(_resolve(filters?.Get(name)) is PdfDictionary filter))
                throw new SecurityException("The crypt filter " + name + " is not defined");
            var method = (_resolve(filter.Get("CFM")) as PdfName)?.Value;
            switch (method)
            {
                case null:
                case "None":
                    return Method.None;
                case "V2" when _version == 4:
                    return Method.Rc4;
                case "AESV2" when _version == 4:
                    return Method.Aes128;
                case "AESV3" when _version == 5:
                    return Method.Aes256;
                default:
                    throw new SecurityException($"The crypt filter method {method} with V {_version} is not supported");
            }
        }

        private int FindKeyLength()
        {
            // Except for V 2, the length follows from V. The entry is often missing or wrong there.
            if (_version != 2)
                return _version == 1 ? 5 : _version == 4 ? 16 : 32;
            var bits = _dictionary.Has("Length") ? GetInt("Length") : 40;
            if (bits >= 5 && bits <= 16)
                bits *= 8; // Some producers give the length in bytes.
            return bits >= 40 && bits <= 128 && bits % 8 == 0
                ? bits / 8
                : throw new SecurityException("Invalid encryption key length " + bits);
        }

        private byte[]? Authenticate(string password)
        {
            foreach (var candidate in StandardSecurity.EncodePassword(password, _revision))
            {
                if (_revision >= 5)
                {
                    if (AuthenticateAes256(candidate) is { } key)
                        return key;
                    continue;
                }

                var userPassword = StandardSecurity.RecoverUserPassword(candidate, _ownerKey, _revision, _keyLength);
                if (AuthenticateUser(userPassword) is { } ownerResult)
                {
                    IsOwner = true;
                    return ownerResult;
                }

                if (AuthenticateUser(candidate) is { } userResult)
                    return userResult;
            }

            return null;
        }

        private byte[]? AuthenticateUser(byte[] password)
        {
            var key = StandardSecurity.ComputeFileKey(password, _ownerKey, _permissions, _documentId, _revision, _keyLength, _encryptMetadata);
            var expected = StandardSecurity.ComputeUserKey(key, _documentId, _revision);
            return IsSame(expected, _userKey, _revision == 2 ? 32 : 16) ? key : null;
        }

        private byte[]? AuthenticateAes256(byte[] password)
        {
            foreach (var isOwner in new[] { true, false })
            {
                var stored = isOwner ? _ownerKey : _userKey;
                var extra = isOwner ? _userKey : new byte[0];
                var hash = StandardSecurity.ComputeHash(password, StandardSecurity.Part(stored, 32, 8), extra, _revision);
                if (!IsSame(hash, stored, 32))
                    continue;
                IsOwner = isOwner;
                return StandardSecurity.Aes(GetBytes(isOwner ? "OE" : "UE", 32),
                    StandardSecurity.ComputeHash(password, StandardSecurity.Part(stored, 40, 8), extra, _revision), new byte[16], false);
            }

            return null;
        }

        private static bool IsSame(byte[] left, byte[] right, int length)
        {
            var difference = 0;
            for (var i = 0; i < length; i++)
                difference |= left[i] ^ right[i];
            return difference == 0;
        }

        /// <summary>Gets a string of the encryption dictionary. Some files have more bytes than needed.</summary>
        private byte[] GetBytes(string key, int length)
        {
            return _resolve(_dictionary.Get(key)) is PdfString text && text.Bytes.Length >= length
                ? StandardSecurity.Part(text.Bytes, 0, length)
                : throw new SecurityException("Invalid " + key + " entry in the encryption dictionary");
        }

        // Producers write P as a signed or an unsigned number.
        private int GetInt(string key) =>
            _resolve(_dictionary.Get(key)) is PdfNumber number ? unchecked((int)number.LongValue) : 0;
    }
}
