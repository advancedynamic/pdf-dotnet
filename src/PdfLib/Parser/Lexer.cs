using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PdfLib.Parser
{
    /// <summary>
    /// Token types recognized by the PDF lexer.
    /// </summary>
    public enum TokenType
    {
        Null,
        Boolean,
        Integer,
        Real,
        LiteralString,
        HexString,
        Name,
        ArrayStart,
        ArrayEnd,
        DictionaryStart,
        DictionaryEnd,
        StreamStart,
        StreamEnd,
        ObjectStart,
        ObjectEnd,
        Reference,
        Comment,
        Keyword,
        EndOfFile
    }

    /// <summary>
    /// Represents a token from the PDF lexer.
    /// </summary>
    public sealed class Token
    {
        public TokenType Type { get; }
        public object? Value { get; }
        public long Position { get; }

        public Token(TokenType type, object? value, long position)
        {
            Type = type;
            Value = value;
            Position = position;
        }

        public override string ToString()
        {
            return $"{Type}: {Value} @ {Position}";
        }
    }

    /// <summary>
    /// Lexer for tokenizing PDF byte streams.
    /// </summary>
    public sealed class Lexer
    {
        private readonly byte[] _data;
        private int _position;
        private readonly int _length;

        /// <summary>
        /// Gets the current position in the stream.
        /// </summary>
        public int Position => _position;

        /// <summary>
        /// Gets whether we've reached the end of the stream.
        /// </summary>
        public bool IsAtEnd => _position >= _length;

        /// <summary>
        /// Creates a lexer from a byte array.
        /// </summary>
        public Lexer(byte[] data)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            _position = 0;
            _length = data.Length;
        }

        /// <summary>
        /// Creates a lexer from a stream.
        /// </summary>
        public static Lexer FromStream(Stream stream)
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return new Lexer(ms.ToArray());
        }

        /// <summary>
        /// Creates a lexer from a file.
        /// </summary>
        public static Lexer FromFile(string path)
        {
            return new Lexer(File.ReadAllBytes(path));
        }

        /// <summary>
        /// Sets the current position.
        /// </summary>
        public void Seek(int position)
        {
            if (position < 0 || position > _length)
                throw new ArgumentOutOfRangeException(nameof(position));
            _position = position;
        }

        /// <summary>
        /// Gets the next token from the stream.
        /// </summary>
        public Token NextToken()
        {
            SkipWhitespaceAndComments();

            if (IsAtEnd)
                return new Token(TokenType.EndOfFile, null, _position);

            var startPos = _position;
            var b = _data[_position];

            // Check for delimiters
            switch (b)
            {
                case (byte)'[':
                    _position++;
                    return new Token(TokenType.ArrayStart, "[", startPos);

                case (byte)']':
                    _position++;
                    return new Token(TokenType.ArrayEnd, "]", startPos);

                case (byte)'(':
                    return ReadLiteralString(startPos);

                case (byte)'<':
                    if (_position + 1 < _length && _data[_position + 1] == '<')
                    {
                        _position += 2;
                        return new Token(TokenType.DictionaryStart, "<<", startPos);
                    }
                    return ReadHexString(startPos);

                case (byte)'>':
                    if (_position + 1 < _length && _data[_position + 1] == '>')
                    {
                        _position += 2;
                        return new Token(TokenType.DictionaryEnd, ">>", startPos);
                    }
                    throw new Exception.ParserException($"Unexpected '>' at position {_position}");

                case (byte)'/':
                    return ReadName(startPos);

                case (byte)'%':
                    return ReadComment(startPos);
            }

            // Check for numbers or keywords
            if (IsDigit(b) || b == '+' || b == '-' || b == '.')
            {
                return ReadNumber(startPos);
            }

            // Read keyword or regular token
            return ReadKeyword(startPos);
        }

        /// <summary>
        /// Peeks at the next token without consuming it.
        /// </summary>
        public Token PeekToken()
        {
            var savedPos = _position;
            var token = NextToken();
            _position = savedPos;
            return token;
        }

        /// <summary>
        /// Reads raw bytes from the current position.
        /// </summary>
        public byte[] ReadBytes(int count)
        {
            if (_position + count > _length)
                throw new Exception.ParserException("Unexpected end of stream");

            var result = new byte[count];
            Array.Copy(_data, _position, result, 0, count);
            _position += count;
            return result;
        }

        /// <summary>
        /// Reads a line of text.
        /// </summary>
        public string ReadLine()
        {
            var sb = new StringBuilder();
            while (_position < _length)
            {
                var b = _data[_position++];
                if (b == '\r')
                {
                    if (_position < _length && _data[_position] == '\n')
                        _position++;
                    break;
                }
                if (b == '\n')
                    break;
                sb.Append((char)b);
            }
            return sb.ToString();
        }

        private void SkipWhitespaceAndComments()
        {
            while (_position < _length)
            {
                var b = _data[_position];

                // Skip whitespace
                if (IsWhitespace(b))
                {
                    _position++;
                    continue;
                }

                // Skip comments
                if (b == '%')
                {
                    while (_position < _length && _data[_position] != '\r' && _data[_position] != '\n')
                        _position++;
                    continue;
                }

                break;
            }
        }

        private Token ReadLiteralString(int startPos)
        {
            _position++; // Skip opening (
            var sb = new StringBuilder();
            var depth = 1;

            while (_position < _length && depth > 0)
            {
                var b = _data[_position++];

                if (b == '\\' && _position < _length)
                {
                    b = _data[_position++];
                    switch (b)
                    {
                        case (byte)'n': sb.Append('\n'); break;
                        case (byte)'r': sb.Append('\r'); break;
                        case (byte)'t': sb.Append('\t'); break;
                        case (byte)'b': sb.Append('\b'); break;
                        case (byte)'f': sb.Append('\f'); break;
                        case (byte)'(': sb.Append('('); break;
                        case (byte)')': sb.Append(')'); break;
                        case (byte)'\\': sb.Append('\\'); break;
                        case (byte)'\r':
                            if (_position < _length && _data[_position] == '\n')
                                _position++;
                            break;
                        case (byte)'\n':
                            break;
                        default:
                            if (IsOctalDigit(b))
                            {
                                var octal = new StringBuilder();
                                octal.Append((char)b);
                                for (var i = 0; i < 2 && _position < _length && IsOctalDigit(_data[_position]); i++)
                                    octal.Append((char)_data[_position++]);
                                sb.Append((char)Convert.ToInt32(octal.ToString(), 8));
                            }
                            else
                            {
                                sb.Append((char)b);
                            }
                            break;
                    }
                }
                else if (b == '(')
                {
                    depth++;
                    sb.Append('(');
                }
                else if (b == ')')
                {
                    depth--;
                    if (depth > 0) sb.Append(')');
                }
                else
                {
                    sb.Append((char)b);
                }
            }

            return new Token(TokenType.LiteralString, sb.ToString(), startPos);
        }

        private Token ReadHexString(int startPos)
        {
            _position++; // Skip opening <
            var sb = new StringBuilder();

            while (_position < _length)
            {
                var b = _data[_position++];
                if (b == '>')
                    break;
                if (IsWhitespace(b))
                    continue;
                if (IsHexDigit(b))
                    sb.Append((char)b);
            }

            var hex = sb.ToString();
            if (hex.Length % 2 != 0)
                hex += "0";

            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);

            return new Token(TokenType.HexString, Encoding.GetEncoding("ISO-8859-1").GetString(bytes), startPos);
        }

        private Token ReadName(int startPos)
        {
            _position++; // Skip /
            var sb = new StringBuilder();

            while (_position < _length)
            {
                var b = _data[_position];
                if (IsWhitespace(b) || IsDelimiter(b))
                    break;

                _position++;

                if (b == '#' && _position + 1 < _length)
                {
                    var hex = new string(new[] { (char)_data[_position], (char)_data[_position + 1] });
                    _position += 2;
                    sb.Append((char)Convert.ToInt32(hex, 16));
                }
                else
                {
                    sb.Append((char)b);
                }
            }

            return new Token(TokenType.Name, sb.ToString(), startPos);
        }

        private Token ReadNumber(int startPos)
        {
            var sb = new StringBuilder();
            var isReal = false;

            while (_position < _length)
            {
                var b = _data[_position];
                if (IsDigit(b) || b == '+' || b == '-')
                {
                    sb.Append((char)b);
                    _position++;
                }
                else if (b == '.')
                {
                    isReal = true;
                    sb.Append((char)b);
                    _position++;
                }
                else
                {
                    break;
                }
            }

            var str = sb.ToString();

            // Check if this is actually an object reference (N N R)
            SkipWhitespaceAndComments();
            if (!IsAtEnd)
            {
                var savedPos = _position;
                var nextWord = ReadWord();
                if (!string.IsNullOrEmpty(nextWord) && int.TryParse(nextWord, out var gen))
                {
                    SkipWhitespaceAndComments();
                    if (!IsAtEnd && _data[_position] == 'R')
                    {
                        _position++;
                        var objNum = int.Parse(str, CultureInfo.InvariantCulture);
                        return new Token(TokenType.Reference, (objNum, gen), startPos);
                    }
                }
                _position = savedPos;
            }

            if (isReal)
            {
                var value = double.Parse(str, CultureInfo.InvariantCulture);
                return new Token(TokenType.Real, value, startPos);
            }
            else
            {
                var value = long.Parse(str, CultureInfo.InvariantCulture);
                return new Token(TokenType.Integer, value, startPos);
            }
        }

        private Token ReadKeyword(int startPos)
        {
            var word = ReadWord();

            switch (word)
            {
                case "null":
                    return new Token(TokenType.Null, null, startPos);
                case "true":
                    return new Token(TokenType.Boolean, true, startPos);
                case "false":
                    return new Token(TokenType.Boolean, false, startPos);
                case "obj":
                    return new Token(TokenType.ObjectStart, "obj", startPos);
                case "endobj":
                    return new Token(TokenType.ObjectEnd, "endobj", startPos);
                case "stream":
                    return new Token(TokenType.StreamStart, "stream", startPos);
                case "endstream":
                    return new Token(TokenType.StreamEnd, "endstream", startPos);
                default:
                    return new Token(TokenType.Keyword, word, startPos);
            }
        }

        private Token ReadComment(int startPos)
        {
            var sb = new StringBuilder();
            _position++; // Skip %

            while (_position < _length && _data[_position] != '\r' && _data[_position] != '\n')
            {
                sb.Append((char)_data[_position++]);
            }

            return new Token(TokenType.Comment, sb.ToString(), startPos);
        }

        private string ReadWord()
        {
            var sb = new StringBuilder();
            while (_position < _length)
            {
                var b = _data[_position];
                if (IsWhitespace(b) || IsDelimiter(b))
                    break;
                sb.Append((char)b);
                _position++;
            }
            return sb.ToString();
        }

        private static bool IsWhitespace(byte b)
        {
            return b == 0 || b == 9 || b == 10 || b == 12 || b == 13 || b == 32;
        }

        private static bool IsDelimiter(byte b)
        {
            return b == '(' || b == ')' || b == '<' || b == '>' ||
                   b == '[' || b == ']' || b == '{' || b == '}' ||
                   b == '/' || b == '%';
        }

        private static bool IsDigit(byte b)
        {
            return b >= '0' && b <= '9';
        }

        private static bool IsHexDigit(byte b)
        {
            return (b >= '0' && b <= '9') || (b >= 'A' && b <= 'F') || (b >= 'a' && b <= 'f');
        }

        private static bool IsOctalDigit(byte b)
        {
            return b >= '0' && b <= '7';
        }
    }
}
