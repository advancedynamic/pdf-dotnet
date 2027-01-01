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
            _data = Array.Empty<byte>();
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
            return _isEncoded ? new StreamDecoder(value => value).Decode(this, _data) : _data;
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
            Remove("DecodeParms");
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
    }
}
