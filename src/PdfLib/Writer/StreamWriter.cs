using System;
using System.IO;
using System.IO.Compression;
using PdfLib.Parser.Objects;

namespace PdfLib.Writer
{
    /// <summary>
    /// Handles stream encoding and compression for PDF writing.
    /// </summary>
    public static class StreamWriter
    {
        /// <summary>
        /// Encodes data using the specified filter.
        /// </summary>
        public static byte[] Encode(byte[] data, string filter)
        {
            switch (filter)
            {
                case "FlateDecode":
                    return FlateEncode(data);
                case "ASCIIHexDecode":
                    return AsciiHexEncode(data);
                case "ASCII85Decode":
                    return Ascii85Encode(data);
                case "RunLengthDecode":
                    return RunLengthEncode(data);
                default:
                    throw new Exception.WriterException($"Unsupported encoding filter: {filter}");
            }
        }

        /// <summary>
        /// Applies FlateDecode compression (zlib/deflate).
        /// </summary>
        public static byte[] FlateEncode(byte[] data)
        {
            using (var output = new MemoryStream())
            {
                // Write zlib header (default compression)
                output.WriteByte(0x78);
                output.WriteByte(0x9C);

                // Calculate Adler-32 checksum before compression
                var adler32 = CalculateAdler32(data);

                using (var deflate = new DeflateStream(output, CompressionMode.Compress, true))
                {
                    deflate.Write(data, 0, data.Length);
                }

                // Write Adler-32 checksum (big-endian)
                output.WriteByte((byte)((adler32 >> 24) & 0xFF));
                output.WriteByte((byte)((adler32 >> 16) & 0xFF));
                output.WriteByte((byte)((adler32 >> 8) & 0xFF));
                output.WriteByte((byte)(adler32 & 0xFF));

                return output.ToArray();
            }
        }

        /// <summary>
        /// Applies ASCIIHexDecode encoding.
        /// </summary>
        public static byte[] AsciiHexEncode(byte[] data)
        {
            var result = new byte[data.Length * 2 + 1];
            for (var i = 0; i < data.Length; i++)
            {
                var hex = data[i].ToString("X2");
                result[i * 2] = (byte)hex[0];
                result[i * 2 + 1] = (byte)hex[1];
            }
            result[result.Length - 1] = (byte)'>'; // EOD marker
            return result;
        }

        /// <summary>
        /// Applies ASCII85Decode encoding.
        /// </summary>
        public static byte[] Ascii85Encode(byte[] data)
        {
            using (var output = new MemoryStream())
            {
                // Process 4 bytes at a time
                var i = 0;
                while (i < data.Length)
                {
                    var remaining = data.Length - i;
                    var blockSize = Math.Min(4, remaining);

                    // Build 32-bit value (big-endian)
                    uint value = 0;
                    for (var j = 0; j < blockSize; j++)
                    {
                        value = (value << 8) | data[i + j];
                    }

                    // Pad with zeros if less than 4 bytes
                    for (var j = blockSize; j < 4; j++)
                    {
                        value <<= 8;
                    }

                    if (value == 0 && blockSize == 4)
                    {
                        // Special case: 4 zero bytes encode as 'z'
                        output.WriteByte((byte)'z');
                    }
                    else
                    {
                        // Encode to 5 ASCII85 characters
                        var encoded = new byte[5];
                        for (var j = 4; j >= 0; j--)
                        {
                            encoded[j] = (byte)((value % 85) + 33);
                            value /= 85;
                        }

                        // Write only needed characters (blockSize + 1)
                        var outputSize = blockSize + 1;
                        output.Write(encoded, 0, outputSize);
                    }

                    i += blockSize;
                }

                // Write EOD marker
                output.WriteByte((byte)'~');
                output.WriteByte((byte)'>');

                return output.ToArray();
            }
        }

        /// <summary>
        /// Applies RunLengthDecode encoding.
        /// </summary>
        public static byte[] RunLengthEncode(byte[] data)
        {
            using (var output = new MemoryStream())
            {
                var i = 0;
                while (i < data.Length)
                {
                    // Look for runs of identical bytes
                    var runStart = i;
                    while (i < data.Length - 1 && i - runStart < 127 && data[i] == data[i + 1])
                    {
                        i++;
                    }

                    var runLength = i - runStart + 1;
                    if (runLength > 1)
                    {
                        // Encode run
                        output.WriteByte((byte)(257 - runLength));
                        output.WriteByte(data[runStart]);
                        i++;
                    }
                    else
                    {
                        // Look for non-repeating sequence
                        var seqStart = i;
                        while (i < data.Length && i - seqStart < 128)
                        {
                            if (i < data.Length - 1 && data[i] == data[i + 1])
                                break;
                            i++;
                        }

                        var seqLength = i - seqStart;
                        if (seqLength > 0)
                        {
                            output.WriteByte((byte)(seqLength - 1));
                            for (var j = seqStart; j < seqStart + seqLength; j++)
                            {
                                output.WriteByte(data[j]);
                            }
                        }
                    }
                }

                // Write EOD marker
                output.WriteByte(128);

                return output.ToArray();
            }
        }

        /// <summary>
        /// Creates a PDF stream with the specified filter applied.
        /// </summary>
        public static PdfStream CreateEncodedStream(byte[] data, string filter)
        {
            var encodedData = Encode(data, filter);
            var stream = new PdfStream(new PdfDictionary(), encodedData, true);
            stream.Set("Filter", PdfName.Create(filter));
            stream.Set("Length", PdfNumber.Int(encodedData.Length));
            return stream;
        }

        /// <summary>
        /// Creates a PDF stream with FlateDecode compression.
        /// </summary>
        public static PdfStream CreateCompressedStream(byte[] data)
        {
            return CreateEncodedStream(data, "FlateDecode");
        }

        /// <summary>
        /// Applies predictor encoding for better compression.
        /// </summary>
        public static byte[] ApplyPngUpPredictor(byte[] data, int columns)
        {
            var rows = data.Length / columns;
            var output = new byte[rows * (columns + 1)];
            var pos = 0;

            for (var row = 0; row < rows; row++)
            {
                // PNG Up predictor (type 2)
                output[pos++] = 2;

                for (var col = 0; col < columns; col++)
                {
                    var current = data[row * columns + col];
                    var above = row > 0 ? data[(row - 1) * columns + col] : (byte)0;
                    output[pos++] = (byte)(current - above);
                }
            }

            return output;
        }

        private static uint CalculateAdler32(byte[] data)
        {
            uint a = 1, b = 0;
            const uint mod = 65521;

            foreach (var d in data)
            {
                a = (a + d) % mod;
                b = (b + a) % mod;
            }

            return (b << 16) | a;
        }
    }
}
