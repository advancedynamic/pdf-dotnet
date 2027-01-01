using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using PdfLib.Exception;
using PdfLib.Parser;
using PdfLib.Parser.Objects;

namespace PdfLib.Extraction
{
    /// <summary>
    /// Splits a content stream, or a CMap, which has the same syntax, into operations. Operands are long or double for
    /// numbers, <see cref="PdfString"/>, <see cref="PdfName"/>, bool, a list for arrays, and a dictionary by key.
    /// </summary>
    internal sealed class ContentTokenizer
    {
        private const int MaxOperands = 200000;
        private const int MaxNesting = 50;

        private readonly byte[] _data;
        private int _position;
        private int _valueCount;

        public ContentTokenizer(byte[] data)
        {
            _data = data;
        }

        /// <summary>Gets the operands of the operator that <see cref="Next"/> returned.</summary>
        public List<object?> Operands { get; private set; } = new List<object?>();

        /// <summary>Gets whether a number was not written as PDF asks for it, such as "1e5" or "--5".</summary>
        public bool HasMalformedNumbers { get; private set; }

        /// <summary>
        /// Reads up to and including the next operator. The result is null at the end of the data. An inline image is the
        /// operator "BI" without its data.
        /// </summary>
        public string? Next()
        {
            Operands = new List<object?>();
            _valueCount = 0;
            while (true)
            {
                var token = ReadToken(0);
                if (token == null)
                    return null;
                if (token is Operator op)
                {
                    if (op.Name == "BI")
                        SkipInlineImage();
                    return op.Name;
                }
                Operands.Add(token);
            }
        }

        /// <summary>Reads one operand or operator. The result is null at the end of the data.</summary>
        private object? ReadToken(int depth)
        {
            while (true)
            {
                SkipSpace();
                if (_position >= _data.Length)
                    return null;

                var b = _data[_position];
                switch (b)
                {
                    case (byte)'(':
                        return Count(ReadLiteral());
                    case (byte)'/':
                        _position++;
                        return Count(PdfName.Create(DecodeName(ReadRegular())));
                    case (byte)'<':
                        if (Peek(1) != '<')
                            return Count(ReadHex());
                        _position += 2;
                        return Count(ReadDictionary(depth + 1));
                    case (byte)'[':
                        _position++;
                        return Count(ReadArray(depth + 1));
                    case (byte)']':
                    case (byte)')':
                    case (byte)'{':
                    case (byte)'}':
                        // Stray delimiters are ignored, as viewers do.
                        _position++;
                        continue;
                    case (byte)'>':
                        _position += Peek(1) == '>' ? 2 : 1;
                        continue;
                }

                var token = ReadRegular();
                if ((b >= '0' && b <= '9') || b == '-' || b == '.' || b == '+')
                    return Count(ParseNumber(token));
                return token == "true" ? Count(true) : token == "false" ? Count(false) : new Operator(token);
            }
        }

        /// <summary>Counts a value against the limit, so that hostile input can not fill the memory.</summary>
        private object Count(object value)
        {
            if (++_valueCount > MaxOperands)
                throw new ParserException("Too many operands in a content stream", _position);

            return value;
        }

        private int Peek(int offset) => _position + offset < _data.Length ? _data[_position + offset] : -1;

        private void SkipSpace()
        {
            while (_position < _data.Length)
            {
                if (_data[_position] == '%')
                {
                    while (_position < _data.Length && _data[_position] != '\r' && _data[_position] != '\n')
                        _position++;
                }
                else if (TokenReader.IsSpace(_data[_position]))
                {
                    _position++;
                }
                else
                {
                    return;
                }
            }
        }

        private string ReadRegular()
        {
            var start = _position;
            while (_position < _data.Length && !TokenReader.IsSpace(_data[_position]) && !IsDelimiter(_data[_position]))
                _position++;

            return GetText(start, _position - start);
        }

        private string GetText(int start, int length)
        {
            var text = new StringBuilder(length);
            for (var i = start; i < start + length; i++)
                text.Append((char)_data[i]);
            return text.ToString();
        }

        private static bool IsDelimiter(byte b)
        {
            switch (b)
            {
                case (byte)'(':
                case (byte)')':
                case (byte)'<':
                case (byte)'>':
                case (byte)'[':
                case (byte)']':
                case (byte)'{':
                case (byte)'}':
                case (byte)'/':
                case (byte)'%':
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Malformed numbers such as "--5" or "1.2.3" are read up to the first problem.</summary>
        private object ParseNumber(string token)
        {
            var start = 0;
            while (start < token.Length && (token[start] == '+' || token[start] == '-'))
                start++;
            var end = start;
            while (end < token.Length && IsDigit(token[end]))
                end++;
            var digits = end - start;
            var isReal = end < token.Length && token[end] == '.';
            if (isReal)
            {
                end++;
                while (end < token.Length && IsDigit(token[end]))
                    end++;
            }

            HasMalformedNumbers |= end < token.Length || start > 1 || end - start == (isReal ? 1 : 0);
            var number = "0" + token.Substring(start, end - start);
            var isNegative = token[0] == '-';
            if (!isReal && digits <= 15)
            {
                var integer = long.Parse(number, NumberStyles.None, CultureInfo.InvariantCulture);
                return isNegative ? -integer : integer;
            }

            if (!double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
                value = double.MaxValue;
            return isNegative ? -value : value;
        }

        private static bool IsDigit(char c) => c >= '0' && c <= '9';

        private static string DecodeName(string name)
        {
            if (name.IndexOf('#') < 0)
                return name;

            var text = new StringBuilder();
            for (var i = 0; i < name.Length; i++)
            {
                if (name[i] == '#' && i + 2 < name.Length && GetHexValue(name[i + 1]) >= 0 && GetHexValue(name[i + 2]) >= 0)
                {
                    text.Append((char)(GetHexValue(name[i + 1]) * 16 + GetHexValue(name[i + 2])));
                    i += 2;
                }
                else
                {
                    text.Append(name[i]);
                }
            }

            return text.ToString();
        }

        private static int GetHexValue(char c) => TokenReader.HexValue((byte)c);

        private PdfString ReadHex()
        {
            var bytes = new MemoryStream();
            var high = -1;
            for (_position++; _position < _data.Length && _data[_position] != '>'; _position++)
            {
                var value = TokenReader.HexValue(_data[_position]);
                if (value < 0)
                    continue;
                if (high < 0)
                {
                    high = value;
                    continue;
                }
                bytes.WriteByte((byte)(high * 16 + value));
                high = -1;
            }
            if (high >= 0)
                bytes.WriteByte((byte)(high * 16));
            _position++;

            return PdfString.HexFromBytes(bytes.ToArray());
        }

        private PdfString ReadLiteral()
        {
            _position++;
            var bytes = new MemoryStream();
            var depth = 1;
            while (_position < _data.Length)
            {
                var b = _data[_position++];
                if (b == '(')
                {
                    depth++;
                }
                else if (b == ')')
                {
                    if (--depth == 0)
                        break;
                }
                else if (b == '\r')
                {
                    // Every end of line inside a string counts as a line feed.
                    SkipLineFeed();
                    b = (byte)'\n';
                }
                else if (b == '\\')
                {
                    if (ReadEscape() is byte escaped)
                        bytes.WriteByte(escaped);
                    continue;
                }
                bytes.WriteByte(b);
            }

            return PdfString.FromBytes(bytes.ToArray());
        }

        private byte? ReadEscape()
        {
            var code = 0;
            var digits = 0;
            for (; digits < 3 && Peek(0) >= '0' && Peek(0) <= '7'; digits++)
                code = code * 8 + _data[_position++] - '0';
            if (digits > 0)
                return (byte)code;
            if (_position >= _data.Length)
                return null;

            var b = _data[_position++];
            switch (b)
            {
                case (byte)'n': return (byte)'\n';
                case (byte)'r': return (byte)'\r';
                case (byte)'t': return (byte)'\t';
                case (byte)'b': return 8;
                case (byte)'f': return 12;
                case (byte)'\n': return null;
                case (byte)'\r':
                    SkipLineFeed();
                    return null;
                default: return b;
            }
        }

        private void SkipLineFeed()
        {
            if (Peek(0) == '\n')
                _position++;
        }

        private List<object?> ReadArray(int depth)
        {
            CheckDepth(depth);
            var items = new List<object?>();
            while (true)
            {
                SkipSpace();
                if (_position >= _data.Length || _data[_position] == ']')
                {
                    _position++;
                    return items;
                }

                var start = _position;
                var item = ReadToken(depth);
                if (item is Operator op)
                {
                    if (op.Name == "null")
                    {
                        items.Add(Count(Null.Instance));
                        continue;
                    }
                    // The closing bracket is missing: give the operator back.
                    _position = start;
                    return items;
                }
                items.Add(item);
            }
        }

        private Dictionary<string, object?> ReadDictionary(int depth)
        {
            CheckDepth(depth);
            var entries = new Dictionary<string, object?>(StringComparer.Ordinal);
            while (true)
            {
                SkipSpace();
                if (_position >= _data.Length || _data[_position] == '>')
                {
                    _position += 2;
                    return entries;
                }

                var start = _position;
                var key = ReadToken(depth);
                if (key is Operator)
                {
                    _position = start;
                    return entries;
                }
                if (!(key is PdfName name))
                    continue;

                SkipSpace();
                if (_position >= _data.Length || _data[_position] == '>')
                    continue;
                var value = ReadToken(depth);
                entries[name.Value] = value is Operator ? null : value;
            }
        }

        private void CheckDepth(int depth)
        {
            if (depth > MaxNesting)
                throw new ParserException("Content stream is nested too deeply", _position);
        }

        /// <summary>Moves behind the EI operator of an inline image.</summary>
        private void SkipInlineImage()
        {
            var entries = new Dictionary<string, object?>(StringComparer.Ordinal);
            while (true)
            {
                var key = ReadToken(0);
                if (key == null)
                    return;
                if (key is Operator op)
                {
                    if (op.Name == "ID")
                        break;
                    continue;
                }
                if (key is PdfName name)
                {
                    var value = ReadToken(0);
                    if (value is Operator next && next.Name == "ID")
                        break;
                    entries[name.Value] = value;
                }
            }

            // One white-space character separates ID from the data.
            var start = _position + 1;
            if (GetImageSize(entries) is long size && size <= (long)_data.Length - start)
            {
                var end = start + (int)size;
                while (end < _data.Length && IsImageSpace(_data[end]))
                    end++;
                if (IsEndOfImage(end) && (end + 2 == _data.Length || IsImageSpace(_data[end + 2]) || _data[end + 2] == '/' || _data[end + 2] == '%'))
                {
                    _position = end + 2;
                    return;
                }
            }

            // Otherwise take the first EI that is followed by something like operators.
            for (var i = Math.Max(0, start - 1); i + 2 < _data.Length; i++)
            {
                if (!IsImageSpace(_data[i]) || !IsEndOfImage(i + 1) || (i + 3 < _data.Length && !IsImageSpace(_data[i + 3])))
                    continue;
                var isText = true;
                for (var j = i + 3; j < _data.Length && j < i + 15; j++)
                {
                    var b = _data[j];
                    isText &= (b >= 0x20 && b <= 0x7E) || b == 9 || b == 10 || b == 12 || b == 13;
                }
                if (isText)
                {
                    _position = i + 3;
                    return;
                }
                i += 2;
            }

            _position = _data.Length;
        }

        private bool IsEndOfImage(int position) =>
            position + 2 <= _data.Length && _data[position] == 'E' && _data[position + 1] == 'I';

        private static bool IsImageSpace(byte b) => b == 32 || (b >= 9 && b <= 13);

        /// <summary>Gets the size of the image data, if the dictionary allows to compute it.</summary>
        private long? GetImageSize(Dictionary<string, object?> entries)
        {
            object? Get(string name, string other) => entries.TryGetValue(name, out var value) && value != null
                ? value : entries.TryGetValue(other, out value) ? value : null;

            if (Get("L", "Length") is long length && length >= 0)
                return length;
            if (Get("F", "Filter") != null || !(Get("W", "Width") is long width) || !(Get("H", "Height") is long height) ||
                width < 1 || height < 1 || width > _data.Length * 8L || height > _data.Length)
                return null;

            long bits = 1;
            if (!(Get("IM", "ImageMask") is bool isMask && isMask))
            {
                switch ((Get("CS", "ColorSpace") as PdfName)?.Value)
                {
                    case "G":
                    case "DeviceGray":
                        break;
                    case "RGB":
                    case "DeviceRGB":
                        bits = 3;
                        break;
                    case "CMYK":
                    case "DeviceCMYK":
                        bits = 4;
                        break;
                    default:
                        return null;
                }
                if (!(Get("BPC", "BitsPerComponent") is long depth) || depth < 1 || depth > 16)
                    return null;
                bits *= depth;
            }

            return (width * bits + 7) / 8 * height;
        }

        /// <summary>The value null in an array.</summary>
        private sealed class Null
        {
            public static readonly Null Instance = new Null();
        }

        private sealed class Operator
        {
            public Operator(string name)
            {
                Name = name;
            }

            public string Name { get; }
        }
    }
}
