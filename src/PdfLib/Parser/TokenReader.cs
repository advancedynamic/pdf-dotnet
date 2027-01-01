using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using PdfLib.Exception;
using PdfLib.Parser.Objects;

namespace PdfLib.Parser
{
    /// <summary>Reads values from the bytes of a file, an object stream or a content stream.</summary>
    internal sealed class TokenReader
    {
        private const int MaxDepth = 100;
        private const int MaxItems = 1000000;

        private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

        private readonly byte[] _data;
        private readonly int _end;
        private readonly bool _isLenient;
        private int _items;

        public TokenReader(byte[] data, int position, int end, bool isLenient = false)
        {
            _data = data;
            Position = position;
            _end = end;
            _isLenient = isLenient;
        }

        public int Position { get; set; }

        public bool HasDuplicate { get; private set; }

        public static bool IsSpace(byte b) => b == 0 || b == 9 || b == 10 || b == 12 || b == 13 || b == 32;

        public static bool IsLetter(byte b) => (b >= 'a' && b <= 'z') || (b >= 'A' && b <= 'Z');

        private static bool IsDelimiter(byte b) =>
            b == '(' || b == ')' || b == '<' || b == '>' || b == '[' || b == ']' || b == '{' || b == '}' ||
            b == '/' || b == '%';

        public static int HexValue(byte b) =>
            b >= '0' && b <= '9' ? b - '0' : b >= 'a' && b <= 'f' ? b - 'a' + 10 : b >= 'A' && b <= 'F' ? b - 'A' + 10 : -1;

        public void SkipSpace()
        {
            while (Position < _end && IsSpace(_data[Position]))
                Position++;
        }

        public bool Accept(string text)
        {
            if (Position + text.Length > _end)
                return false;
            for (var i = 0; i < text.Length; i++)
            {
                if (_data[Position + i] != text[i])
                    return false;
            }

            Position += text.Length;
            return true;
        }

        public void SkipStreamEol()
        {
            if (!Accept("\r\n") && !Accept("\n"))
                throw new ParserException("There is no line end after \"stream\"");
        }

        public int ReadInteger()
        {
            var value = ReadLong();
            return value <= int.MaxValue ? (int)value : throw new ParserException("A number is out of range");
        }

        public long ReadLong()
        {
            SkipSpaceAndComments();
            long value = 0;
            var start = Position;
            while (Position < _end && _data[Position] >= '0' && _data[Position] <= '9')
            {
                if (Position - start == 15)
                    throw new ParserException("A number is out of range");
                value = value * 10 + _data[Position++] - '0';
            }

            if (Position == start || (Position < _end && !IsSpace(_data[Position]) && !IsDelimiter(_data[Position])))
                throw new ParserException("Expected a number at position " + start);
            return value;
        }

        public string ReadKeyword()
        {
            SkipSpaceAndComments();
            var text = new StringBuilder();
            while (Position < _end && IsLetter(_data[Position]) && text.Length < 16)
                text.Append((char)_data[Position++]);
            return text.ToString();
        }

        public PdfObject ReadValue(int depth)
        {
            if (depth > MaxDepth)
                throw new ParserException("Objects are nested too deeply");
            _items = depth == 0 ? 0 : _items + 1;
            if (_items > MaxItems)
                throw new ParserException("An object has too many items");
            SkipSpaceAndComments();
            if (Position >= _end)
                throw new ParserException("An object goes on behind the end of its data");

            var b = _data[Position];
            switch (b)
            {
                case (byte)'/':
                    Position++;
                    return PdfName.Create(ReadName());
                case (byte)'(':
                    Position++;
                    return PdfString.FromBytes(ReadLiteral());
                case (byte)'[':
                    Position++;
                    return ReadArray(depth);
                case (byte)'<':
                    Position++;
                    return Accept("<") ? ReadDictionary(depth) : (PdfObject)PdfString.HexFromBytes(ReadHex());
            }

            if ((b >= '0' && b <= '9') || b == '+' || b == '-' || b == '.')
                return ReadNumberOrReference();
            var start = Position;
            switch (ReadKeyword())
            {
                case "null": return PdfNull.Instance;
                case "true": return PdfBoolean.Create(true);
                case "false": return PdfBoolean.Create(false);
                default: throw new ParserException("Unexpected data at position " + start);
            }
        }

        private void SkipSpaceAndComments()
        {
            while (true)
            {
                SkipSpace();
                if (Position >= _end || _data[Position] != '%')
                    return;
                while (Position < _end && _data[Position] != '\r' && _data[Position] != '\n')
                    Position++;
            }
        }

        private PdfArray ReadArray(int depth)
        {
            var result = new PdfArray();
            while (true)
            {
                SkipSpaceAndComments();
                if (Accept("]"))
                    return result;
                result.Add(ReadValue(depth + 1));
            }
        }

        private PdfDictionary ReadDictionary(int depth)
        {
            var result = new PdfDictionary();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            while (true)
            {
                SkipSpaceAndComments();
                if (Accept(">>"))
                    return result;
                if (!Accept("/"))
                    throw new ParserException("Expected a name at position " + Position);
                var key = ReadName();
                HasDuplicate |= !keys.Add(key);
                var value = ReadValue(depth + 1);
                // An entry with null is the same as no entry.
                if (value is PdfNull)
                    result.Remove(key);
                else
                    result.Set(key, value);
            }
        }

        private string ReadName()
        {
            var text = new StringBuilder();
            while (Position < _end && !IsSpace(_data[Position]) && !IsDelimiter(_data[Position]))
            {
                var b = _data[Position++];
                if (b == '#' && Position + 1 < _end && HexValue(_data[Position]) >= 0 && HexValue(_data[Position + 1]) >= 0)
                {
                    text.Append((char)(HexValue(_data[Position]) * 16 + HexValue(_data[Position + 1])));
                    Position += 2;
                }
                else
                {
                    text.Append((char)b);
                }
            }

            return text.ToString();
        }

        private byte[] ReadHex()
        {
            using var result = new MemoryStream();
            var high = -1;
            while (Position < _end)
            {
                var b = _data[Position++];
                if (b == '>')
                {
                    if (high >= 0)
                        result.WriteByte((byte)(high * 16));
                    return result.ToArray();
                }

                if (IsSpace(b))
                    continue;
                var digit = HexValue(b);
                if (digit < 0)
                    break;
                if (high < 0)
                {
                    high = digit;
                    continue;
                }

                result.WriteByte((byte)(high * 16 + digit));
                high = -1;
            }

            throw new ParserException("A hexadecimal string is damaged");
        }

        private byte[] ReadLiteral()
        {
            using var result = new MemoryStream();
            var depth = 1;
            while (Position < _end)
            {
                var b = _data[Position++];
                switch (b)
                {
                    case (byte)'(':
                        depth++;
                        break;
                    case (byte)')':
                        if (--depth == 0)
                            return result.ToArray();
                        break;
                    case (byte)'\r':
                        Accept("\n");
                        b = (byte)'\n';
                        break;
                    case (byte)'\\':
                        if (!ReadEscape(out b))
                            continue;
                        break;
                }

                result.WriteByte(b);
            }

            throw new ParserException("A string has no end");
        }

        private bool ReadEscape(out byte value)
        {
            value = 0;
            if (Position >= _end)
                return false;
            value = _data[Position++];
            switch (value)
            {
                case (byte)'n': value = 10; return true;
                case (byte)'r': value = 13; return true;
                case (byte)'t': value = 9; return true;
                case (byte)'b': value = 8; return true;
                case (byte)'f': value = 12; return true;
                case (byte)'\n': return false;
                case (byte)'\r':
                    Accept("\n");
                    return false;
            }

            if (value < '0' || value > '7')
                return true;
            var code = value - '0';
            for (var i = 0; i < 2 && Position < _end && _data[Position] >= '0' && _data[Position] <= '7'; i++)
                code = code * 8 + _data[Position++] - '0';
            value = (byte)code;
            return true;
        }

        private PdfObject ReadNumberOrReference()
        {
            var start = Position;
            var digits = 0;
            var isReal = false;
            if (_data[Position] == '+' || _data[Position] == '-')
                Position++;
            while (Position < _end && ((_data[Position] >= '0' && _data[Position] <= '9') || _data[Position] == '.'))
            {
                if (_data[Position] == '.')
                {
                    if (isReal && _isLenient)
                        break;
                    if (isReal)
                        throw new ParserException("Wrong number at position " + start);
                    isReal = true;
                }
                else
                {
                    digits++;
                }

                Position++;
            }

            if (digits > 300 || (!_isLenient && (digits == 0 ||
                (Position < _end && !IsSpace(_data[Position]) && !IsDelimiter(_data[Position])))))
                throw new ParserException("Wrong number at position " + start);
            if (digits == 0)
                return PdfNumber.Int(0);
            var text = Latin1.GetString(_data, start, Position - start);
            if (isReal)
                return PdfNumber.Real(double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture));
            if (digits > 15 && !_isLenient)
                throw new ParserException("A number is out of range");
            if (digits > 15)
                return PdfNumber.Real(double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture));

            var value = long.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            if (_data[start] >= '0' && _data[start] <= '9' && value <= int.MaxValue)
            {
                var saved = Position;
                SkipSpaceAndComments();
                var generation = 0;
                var count = 0;
                while (Position < _end && count < 6 && _data[Position] >= '0' && _data[Position] <= '9')
                {
                    generation = generation * 10 + _data[Position++] - '0';
                    count++;
                }

                if (count > 0 && Position < _end && (_isLenient || IsSpace(_data[Position])))
                {
                    SkipSpaceAndComments();
                    if (Accept("R") && (Position >= _end || IsSpace(_data[Position]) || IsDelimiter(_data[Position])))
                        return new PdfReference((int)value, generation);
                }

                Position = saved;
            }

            return PdfNumber.Int(value);
        }
    }
}
