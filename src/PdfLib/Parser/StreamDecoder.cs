using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using PdfLib.Exception;
using PdfLib.Parser.Objects;

namespace PdfLib.Parser
{
    /// <summary>Removes the filters of streams. The size of the result is limited.</summary>
    internal sealed class StreamDecoder
    {
        public const long DefaultMaxSize = 256L * 1024 * 1024;
        private const int MaxFilters = 16;

        private readonly Func<PdfObject?, PdfObject?> _resolve;
        private readonly long _maxSize;
        private readonly bool _isStrict;

        /// <param name="resolve">Gets the object behind a reference.</param>
        /// <param name="maxSize">Largest size of the decoded data.</param>
        /// <param name="isStrict">Refuse damaged data instead of using what can be read.</param>
        public StreamDecoder(Func<PdfObject?, PdfObject?> resolve, long maxSize = DefaultMaxSize, bool isStrict = false)
        {
            _resolve = resolve;
            _maxSize = maxSize;
            _isStrict = isStrict;
        }

        public byte[] Decode(PdfDictionary dictionary, byte[] data)
        {
            var filters = GetList(dictionary.Get("Filter"));
            if (filters.Count > MaxFilters)
                throw new ParserException("A stream has too many filters");
            var parameters = GetList(dictionary.Get("DecodeParms"));
            CheckSize(data.Length);
            for (var i = 0; i < filters.Count; i++)
            {
                if (filters[i] is PdfName filter)
                    data = Decode(filter.Value, data, i < parameters.Count ? parameters[i] as PdfDictionary : null);
            }

            return data;
        }

        private List<PdfObject?> GetList(PdfObject? value)
        {
            var result = new List<PdfObject?>();
            value = _resolve(value);
            if (value is PdfArray array)
            {
                foreach (var item in array)
                    result.Add(_resolve(item));
            }
            else if (value != null)
            {
                result.Add(value);
            }

            return result;
        }

        private byte[] Decode(string filter, byte[] data, PdfDictionary? parameters)
        {
            switch (filter)
            {
                case "FlateDecode":
                case "Fl":
                    return RemovePredictor(Inflate(data), parameters);
                case "LZWDecode":
                case "LZW":
                    return RemovePredictor(DecodeLzw(data, GetInt(parameters, "EarlyChange", 1) == 0 ? 0 : 1), parameters);
                case "ASCIIHexDecode":
                case "AHx":
                    return DecodeAsciiHex(data);
                case "ASCII85Decode":
                case "A85":
                    return DecodeAscii85(data);
                case "RunLengthDecode":
                case "RL":
                    return DecodeRunLength(data);
                case "Crypt":
                    return data; // Belongs to the encryption.
                default:
                    throw new NotSupportedException("Filter '" + filter + "' is not supported.");
            }
        }

        private int GetInt(PdfDictionary? parameters, string key, int fallback)
        {
            return _resolve(parameters?.Get(key)) is PdfNumber number && Math.Abs(number.Value) <= int.MaxValue
                ? (int)number.Value
                : fallback;
        }

        private void CheckSize(long size)
        {
            if (size > _maxSize)
                throw new ParserException("The document has too much compressed data");
        }

        private byte[] Inflate(byte[] data)
        {
            if (data.Length < 2)
                return _isStrict ? throw new ParserException("A compressed stream is damaged") : new byte[0];
            // Some files have no zlib header.
            var hasHeader = (data[0] & 0x0F) == 8 && (data[0] * 256 + data[1]) % 31 == 0;
            using var output = new MemoryStream();
            using var input = new MemoryStream(data);
            input.Position = hasHeader || _isStrict ? 2 : 0;
            using var inflate = new DeflateStream(input, CompressionMode.Decompress);
            var buffer = new byte[16384];
            try
            {
                int count;
                while ((count = inflate.Read(buffer, 0, buffer.Length)) > 0)
                {
                    CheckSize(output.Length + count);
                    output.Write(buffer, 0, count);
                }
            }
            catch (InvalidDataException e)
            {
                if (_isStrict || output.Length == 0)
                    throw new ParserException("A compressed stream is damaged", e);
            }

            return output.ToArray();
        }

        private byte[] RemovePredictor(byte[] data, PdfDictionary? parameters)
        {
            var predictor = GetInt(parameters, "Predictor", 1);
            if (predictor <= 1)
                return data;
            var colors = GetInt(parameters, "Colors", 1);
            var bits = GetInt(parameters, "BitsPerComponent", 8);
            var columns = GetInt(parameters, "Columns", 1);
            if (_isStrict && (predictor < 10 || predictor > 15 || colors != 1 || bits != 8))
                throw new ParserException("Unsupported predictor in a stream with document data");
            if (columns < 1 || columns > 1000000 || colors < 1 || colors > 32 ||
                (bits != 1 && bits != 2 && bits != 4 && bits != 8 && bits != 16))
                throw new ParserException("Wrong parameters of a compressed stream");

            var pixel = Math.Max(1, colors * bits / 8);
            var width = (int)(((long)columns * colors * bits + 7) / 8);
            return predictor == 2 ? RemoveTiffPredictor(data, width, colors, bits) : RemovePngPredictor(data, width, pixel);
        }

        private static byte[] RemoveTiffPredictor(byte[] data, int width, int colors, int bits)
        {
            if (bits != 8 && bits != 16)
                throw new NotSupportedException("TIFF predictors with " + bits + " bits are not supported.");
            var step = colors * bits / 8;
            var result = (byte[])data.Clone();
            for (var i = 0; i < result.Length; i++)
            {
                if (i % width < step)
                    continue;
                if (bits == 8)
                {
                    result[i] += result[i - step];
                }
                else if (i % 2 == 0 && i + 1 < result.Length)
                {
                    var sum = result[i] * 256 + result[i + 1] + result[i - step] * 256 + result[i - step + 1];
                    result[i] = (byte)(sum >> 8);
                    result[i + 1] = (byte)sum;
                }
            }

            return result;
        }

        private byte[] RemovePngPredictor(byte[] data, int width, int pixel)
        {
            if (_isStrict && data.Length % (width + 1) != 0)
                throw new ParserException("Wrong size of a stream with document data");
            var rows = (data.Length + width) / (width + 1);
            var result = new byte[data.Length - rows];
            for (var row = 0; row < rows; row++)
            {
                var source = row * (width + 1);
                var target = row * width;
                var type = data[source++];
                var count = Math.Min(width, data.Length - source);
                for (var i = 0; i < count; i++)
                {
                    var left = i >= pixel ? result[target + i - pixel] : 0;
                    var up = row > 0 ? result[target + i - width] : 0;
                    var corner = i >= pixel && row > 0 ? result[target + i - width - pixel] : 0;
                    int add;
                    switch (type)
                    {
                        case 0: add = 0; break;
                        case 1: add = left; break;
                        case 2: add = up; break;
                        case 3: add = (left + up) / 2; break;
                        case 4:
                            var estimate = left + up - corner;
                            int a = Math.Abs(estimate - left), b = Math.Abs(estimate - up), c = Math.Abs(estimate - corner);
                            add = a <= b && a <= c ? left : b <= c ? up : corner;
                            break;
                        default: throw new ParserException("Unknown predictor in a compressed stream");
                    }

                    result[target + i] = (byte)(data[source + i] + add);
                }
            }

            return result;
        }

        private static byte[] DecodeAsciiHex(byte[] data)
        {
            using var output = new MemoryStream(data.Length / 2);
            var high = -1;
            foreach (var b in data)
            {
                if (b == '>')
                    break;
                if (TokenReader.IsSpace(b))
                    continue;
                var digit = TokenReader.HexValue(b);
                if (digit < 0)
                    throw new ParserException("Hexadecimal data is damaged");
                if (high < 0)
                {
                    high = digit;
                    continue;
                }

                output.WriteByte((byte)(high * 16 + digit));
                high = -1;
            }

            if (high >= 0)
                output.WriteByte((byte)(high * 16));
            return output.ToArray();
        }

        private byte[] DecodeAscii85(byte[] data)
        {
            using var output = new MemoryStream();
            long value = 0;
            var count = 0;
            var start = 0;
            while (start < data.Length && TokenReader.IsSpace(data[start]))
                start++;
            // Some producers add the "<~" prefix, which is not part of the format.
            if (start + 1 < data.Length && data[start] == '<' && data[start + 1] == '~')
                start += 2;
            void Flush(int size)
            {
                if (value > uint.MaxValue)
                    throw new ParserException("ASCII85 data is damaged");
                for (var i = 0; i < size; i++)
                    output.WriteByte((byte)(value >> (24 - 8 * i)));
                CheckSize(output.Length);
                value = 0;
                count = 0;
            }

            for (var i = start; i < data.Length && data[i] != '~'; i++)
            {
                if (TokenReader.IsSpace(data[i]))
                    continue;
                if (data[i] == 'z' && count == 0)
                {
                    Flush(4);
                    continue;
                }

                if (data[i] < '!' || data[i] > 'u')
                    throw new ParserException("ASCII85 data is damaged");
                value = value * 85 + data[i] - '!';
                if (++count == 5)
                    Flush(4);
            }

            if (count == 0)
                return output.ToArray();
            if (count == 1)
                throw new ParserException("ASCII85 data is damaged");
            // Missing characters count as "u", the highest digit.
            var used = count - 1;
            for (; count < 5; count++)
                value = value * 85 + 84;
            Flush(used);
            return output.ToArray();
        }

        private byte[] DecodeRunLength(byte[] data)
        {
            using var output = new MemoryStream();
            for (var i = 0; i < data.Length && data[i] != 128;)
            {
                int length = data[i++];
                if (length < 128)
                {
                    length = Math.Min(length + 1, data.Length - i);
                    output.Write(data, i, length);
                    i += length;
                }
                else if (i < data.Length)
                {
                    for (var j = 257 - length; j > 0; j--)
                        output.WriteByte(data[i]);
                    i++;
                }

                CheckSize(output.Length);
            }

            return output.ToArray();
        }

        private byte[] DecodeLzw(byte[] data, int earlyChange)
        {
            // Each code stands for the text of an earlier one and one more byte.
            var previous = new int[4096];
            var last = new byte[4096];
            var length = new int[4096];
            for (var i = 0; i < 256; i++)
            {
                last[i] = (byte)i;
                length[i] = 1;
            }

            using var output = new MemoryStream();
            var text = new byte[4097];
            var next = 258;
            var width = 9;
            var before = -1;
            long buffer = 0;
            var bits = 0;
            var position = 0;
            while (true)
            {
                while (bits < width && position < data.Length)
                {
                    buffer = ((buffer << 8) | data[position++]) & 0xFFFFFFFF;
                    bits += 8;
                }

                if (bits < width)
                    break;
                bits -= width;
                var code = (int)(buffer >> bits) & ((1 << width) - 1);
                if (code == 257)
                    break;
                if (code == 256)
                {
                    next = 258;
                    width = 9;
                    before = -1;
                    continue;
                }

                if (code >= next && (code != next || before < 0))
                {
                    if (_isStrict || output.Length == 0)
                        throw new ParserException("LZW data is damaged");
                    break;
                }

                // A code that is not known yet is the text before it with its first byte again.
                var from = code < next ? code : before;
                var size = length[from];
                for (int i = size - 1, at = from; i >= 0; i--, at = previous[at])
                    text[i] = last[at];
                if (code == next)
                    text[size++] = text[0];
                output.Write(text, 0, size);
                CheckSize(output.Length);

                if (before >= 0 && next < 4096)
                {
                    previous[next] = before;
                    last[next] = text[0];
                    length[next] = length[before] + 1;
                    next++;
                }

                if (next + earlyChange >= 1 << width && width < 12)
                    width++;
                before = code;
            }

            return output.ToArray();
        }
    }
}
