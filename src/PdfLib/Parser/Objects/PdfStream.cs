using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PdfLib.Parser.Objects
{
    /// <summary>
    /// Represents a PDF stream object.
    /// Streams consist of a dictionary followed by binary data.
    /// </summary>
    public sealed class PdfStream : PdfDictionary
    {
        private byte[] _data;
        private bool _isEncoded;

        /// <summary>
        /// Gets the raw stream data (possibly encoded).
        /// </summary>
        public byte[] RawData => _data;

        /// <summary>
        /// Gets whether the stream data is currently encoded.
        /// </summary>
        public bool IsEncoded => _isEncoded;

        /// <summary>
        /// Creates an empty PDF stream.
        /// </summary>
        public PdfStream() : base()
        {
#if NET45
            _data = new byte[0];
#else
            _data = Array.Empty<byte>();
#endif
            _isEncoded = false;
        }

        /// <summary>
        /// Creates a PDF stream with dictionary and data.
        /// </summary>
        public PdfStream(PdfDictionary dictionary, byte[] data, bool isEncoded = false)
            : base()
        {
            foreach (var entry in dictionary)
            {
                Set(entry.Key, entry.Value);
            }
            _data = data;
            _isEncoded = isEncoded;
        }

        /// <inheritdoc />
        public override string TypeName => "stream";

        /// <inheritdoc />
        public override string ToPdfString()
        {
            var sb = new StringBuilder();

            // Update length
            Set("Length", PdfNumber.Int(_data.Length));

            // Write dictionary
            sb.Append(base.ToPdfString());
            sb.Append("\nstream\n");

            // Note: In actual PDF writing, we'd include the binary data here
            // For string representation, we just indicate the data length
            sb.Append($"[{_data.Length} bytes of stream data]");

            sb.Append("\nendstream");
            return sb.ToString();
        }

        /// <summary>
        /// Gets the decoded stream data.
        /// </summary>
        public byte[] GetDecodedData()
        {
            if (!_isEncoded)
            {
                return _data;
            }

            var filterObj = Get("Filter");
            if (filterObj == null)
            {
                return _data;
            }

            // Handle single filter
            if (filterObj is PdfName filterName)
            {
                return DecodeFilter(filterName.Value, _data);
            }

            // Handle filter array
            if (filterObj is PdfArray filterArray)
            {
                var result = _data;
                foreach (var filter in filterArray)
                {
                    if (filter is PdfName name)
                    {
                        result = DecodeFilter(name.Value, result);
                    }
                }
                return result;
            }

            return _data;
        }

        /// <summary>
        /// Sets the stream data and optionally encodes it.
        /// </summary>
        public PdfStream SetData(byte[] data, bool encode = true, string? filter = null)
        {
            if (encode)
            {
                filter ??= "FlateDecode";
                _data = EncodeFilter(filter, data);
                _isEncoded = true;
                Set("Filter", PdfName.Create(filter));
            }
            else
            {
                _data = data;
                _isEncoded = false;
                Remove("Filter");
            }

            Set("Length", PdfNumber.Int(_data.Length));
            return this;
        }

        /// <summary>
        /// Sets the stream data from a string (UTF-8 encoded).
        /// </summary>
        public PdfStream SetContent(string content, bool encode = true)
        {
            return SetData(Encoding.UTF8.GetBytes(content), encode);
        }

        /// <summary>
        /// Gets the stream content as a string.
        /// </summary>
        public string GetContent()
        {
            var data = GetDecodedData();
            return Encoding.UTF8.GetString(data);
        }

        private static byte[] DecodeFilter(string filterName, byte[] data)
        {
            switch (filterName)
            {
                case "FlateDecode":
                    return DecodeFlateDecode(data);

                case "ASCIIHexDecode":
                    return DecodeAsciiHex(data);

                case "ASCII85Decode":
                    return DecodeAscii85(data);

                case "LZWDecode":
                    return DecodeLzw(data);

                case "RunLengthDecode":
                    return DecodeRunLength(data);

                default:
                    throw new NotSupportedException($"Filter '{filterName}' is not supported.");
            }
        }

        private static byte[] EncodeFilter(string filterName, byte[] data)
        {
            switch (filterName)
            {
                case "FlateDecode":
                    return EncodeFlateDecode(data);

                case "ASCIIHexDecode":
                    return EncodeAsciiHex(data);

                default:
                    throw new NotSupportedException($"Encoding with filter '{filterName}' is not supported.");
            }
        }

        private static byte[] DecodeFlateDecode(byte[] data)
        {
            // Skip zlib header (first 2 bytes)
            if (data.Length < 2)
                return data;

            using (var inputStream = new MemoryStream(data, 2, data.Length - 2))
            using (var deflateStream = new DeflateStream(inputStream, CompressionMode.Decompress))
            using (var outputStream = new MemoryStream())
            {
                deflateStream.CopyTo(outputStream);
                return outputStream.ToArray();
            }
        }

        private static byte[] EncodeFlateDecode(byte[] data)
        {
            using (var outputStream = new MemoryStream())
            {
                // Write zlib header
                outputStream.WriteByte(0x78); // CM=8, CINFO=7 (32K window)
                outputStream.WriteByte(0x9C); // FLEVEL=2, no dict, check bits

                using (var deflateStream = new DeflateStream(outputStream, CompressionLevel.Optimal, true))
                {
                    deflateStream.Write(data, 0, data.Length);
                }

                // Calculate and write Adler-32 checksum
                var adler = CalculateAdler32(data);
                outputStream.WriteByte((byte)(adler >> 24));
                outputStream.WriteByte((byte)(adler >> 16));
                outputStream.WriteByte((byte)(adler >> 8));
                outputStream.WriteByte((byte)adler);

                return outputStream.ToArray();
            }
        }

        private static uint CalculateAdler32(byte[] data)
        {
            const uint MOD_ADLER = 65521;
            uint a = 1, b = 0;

            foreach (byte c in data)
            {
                a = (a + c) % MOD_ADLER;
                b = (b + a) % MOD_ADLER;
            }

            return (b << 16) | a;
        }

        private static byte[] DecodeAsciiHex(byte[] data)
        {
            var sb = new StringBuilder();
            foreach (byte b in data)
            {
                char c = (char)b;
                if (c == '>') break; // End of data
                if (char.IsWhiteSpace(c)) continue;
                sb.Append(c);
            }

            var hex = sb.ToString();
            if (hex.Length % 2 != 0) hex += "0";

            var result = new byte[hex.Length / 2];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            }

            return result;
        }

        private static byte[] EncodeAsciiHex(byte[] data)
        {
            var sb = new StringBuilder();
            foreach (byte b in data)
            {
                sb.AppendFormat("{0:X2}", b);
            }
            sb.Append('>');
            return Encoding.ASCII.GetBytes(sb.ToString());
        }

        private static byte[] DecodeAscii85(byte[] data)
        {
            // Find the end marker ~>
            var endIndex = -1;
            for (int i = 0; i < data.Length - 1; i++)
            {
                if (data[i] == '~' && data[i + 1] == '>')
                {
                    endIndex = i;
                    break;
                }
            }

            var input = endIndex >= 0
                ? Encoding.ASCII.GetString(data, 0, endIndex)
                : Encoding.ASCII.GetString(data);

            // Remove whitespace
            input = System.Text.RegularExpressions.Regex.Replace(input, @"\s", "");

            using (var output = new MemoryStream())
            {
                var i = 0;
                while (i < input.Length)
                {
                    if (input[i] == 'z')
                    {
                        // Special case: z = 00000000
                        output.Write(new byte[4], 0, 4);
                        i++;
                        continue;
                    }

                    var chunk = input.Substring(i, Math.Min(5, input.Length - i));
                    i += chunk.Length;

                    // Pad with 'u' if needed
                    while (chunk.Length < 5) chunk += 'u';

                    // Decode 5 characters to 4 bytes
                    long value = 0;
                    foreach (char c in chunk)
                    {
                        value = value * 85 + (c - 33);
                    }

                    var bytes = new byte[4];
                    bytes[0] = (byte)(value >> 24);
                    bytes[1] = (byte)(value >> 16);
                    bytes[2] = (byte)(value >> 8);
                    bytes[3] = (byte)value;

                    // Only write the appropriate number of bytes
                    var bytesToWrite = chunk.Length - 1;
                    output.Write(bytes, 0, bytesToWrite);
                }

                return output.ToArray();
            }
        }

        private static byte[] DecodeLzw(byte[] data)
        {
            // Basic LZW decoder
            using (var output = new MemoryStream())
            {
                var table = new System.Collections.Generic.List<byte[]>();
                for (int i = 0; i < 256; i++)
                {
                    table.Add(new byte[] { (byte)i });
                }
#if NET45
                table.Add(new byte[0]); // Clear table code (256)
                table.Add(new byte[0]); // EOD code (257)
#else
                table.Add(Array.Empty<byte>()); // Clear table code (256)
                table.Add(Array.Empty<byte>()); // EOD code (257)
#endif

                var bits = new BitReader(data);
                var codeSize = 9;
                var prevCode = -1;

                while (true)
                {
                    var code = bits.ReadBits(codeSize);
                    if (code == -1 || code == 257) break; // EOF or EOD

                    if (code == 256)
                    {
                        // Clear table
                        table.Clear();
                        for (int i = 0; i < 256; i++)
                        {
                            table.Add(new byte[] { (byte)i });
                        }
#if NET45
                        table.Add(new byte[0]);
                        table.Add(new byte[0]);
#else
                        table.Add(Array.Empty<byte>());
                        table.Add(Array.Empty<byte>());
#endif
                        codeSize = 9;
                        prevCode = -1;
                        continue;
                    }

                    byte[] entry;
                    if (code < table.Count)
                    {
                        entry = table[code];
                    }
                    else if (code == table.Count && prevCode >= 0)
                    {
                        var prev = table[prevCode];
                        entry = new byte[prev.Length + 1];
                        Array.Copy(prev, entry, prev.Length);
                        entry[prev.Length] = prev[0];
                    }
                    else
                    {
                        break; // Invalid code
                    }

                    output.Write(entry, 0, entry.Length);

                    if (prevCode >= 0 && table.Count < 4096)
                    {
                        var prev = table[prevCode];
                        var newEntry = new byte[prev.Length + 1];
                        Array.Copy(prev, newEntry, prev.Length);
                        newEntry[prev.Length] = entry[0];
                        table.Add(newEntry);

                        if (table.Count == 512) codeSize = 10;
                        else if (table.Count == 1024) codeSize = 11;
                        else if (table.Count == 2048) codeSize = 12;
                    }

                    prevCode = code;
                }

                return output.ToArray();
            }
        }

        private static byte[] DecodeRunLength(byte[] data)
        {
            using (var output = new MemoryStream())
            {
                var i = 0;
                while (i < data.Length)
                {
                    var length = (int)data[i++];

                    if (length == 128)
                    {
                        break; // EOD
                    }
                    else if (length < 128)
                    {
                        // Copy next (length + 1) bytes literally
                        var count = length + 1;
                        output.Write(data, i, count);
                        i += count;
                    }
                    else
                    {
                        // Repeat next byte (257 - length) times
                        var count = 257 - length;
                        var b = data[i++];
                        for (var j = 0; j < count; j++)
                        {
                            output.WriteByte(b);
                        }
                    }
                }

                return output.ToArray();
            }
        }

        /// <summary>
        /// Applies a filter to encode the current data.
        /// </summary>
        public PdfStream ApplyFilter(string filterName)
        {
            if (_isEncoded)
            {
                // Already encoded, need to decode first then re-encode
                var decoded = GetDecodedData();
                _data = EncodeFilter(filterName, decoded);
            }
            else
            {
                _data = EncodeFilter(filterName, _data);
            }

            _isEncoded = true;
            Set("Filter", PdfName.Create(filterName));
            Set("Length", PdfNumber.Int(_data.Length));
            return this;
        }

        /// <summary>
        /// Creates a content stream with the given operators.
        /// </summary>
        public static PdfStream Content(string content, bool compress = true)
        {
            var stream = new PdfStream();
            stream.SetContent(content, compress);
            return stream;
        }

        private class BitReader
        {
            private readonly byte[] _data;
            private int _bytePos;
            private int _bitPos;

            public BitReader(byte[] data)
            {
                _data = data;
                _bytePos = 0;
                _bitPos = 0;
            }

            public int ReadBits(int count)
            {
                if (_bytePos >= _data.Length) return -1;

                var result = 0;
                for (var i = 0; i < count; i++)
                {
                    if (_bytePos >= _data.Length) return -1;

                    var bit = (_data[_bytePos] >> (7 - _bitPos)) & 1;
                    result = (result << 1) | bit;

                    _bitPos++;
                    if (_bitPos == 8)
                    {
                        _bitPos = 0;
                        _bytePos++;
                    }
                }

                return result;
            }
        }
    }
}
