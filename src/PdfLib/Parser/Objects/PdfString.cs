using System;
using System.Text;

namespace PdfLib.Parser.Objects
{
    /// <summary>
    /// Represents a PDF string object.
    /// Supports both literal strings (parentheses) and hexadecimal strings (angle brackets).
    /// </summary>
    public sealed class PdfString : PdfObject
    {
        private readonly byte[] _bytes;
        private readonly bool _isHex;

        /// <summary>
        /// Gets the raw bytes of the string.
        /// </summary>
        public byte[] Bytes => _bytes;

        /// <summary>
        /// Gets the string value decoded as Latin-1.
        /// </summary>
        public string Value => Encoding.GetEncoding("ISO-8859-1").GetString(_bytes);

        /// <summary>
        /// Gets the string value (alias for Value).
        /// </summary>
        public string Text => Value;

        /// <summary>
        /// Gets whether this is a hexadecimal string.
        /// </summary>
        public bool IsHexadecimal => _isHex;

        private PdfString(byte[] bytes, bool isHex)
        {
            _bytes = bytes;
            _isHex = isHex;
        }

        /// <inheritdoc />
        public override string TypeName => "string";

        /// <inheritdoc />
        public override string ToPdfString()
        {
            if (_isHex)
            {
                return ToHexString();
            }
            return ToLiteralString();
        }

        /// <inheritdoc />
        public override object GetValue() => Value;

        /// <summary>
        /// Converts to a literal string representation.
        /// </summary>
        public string ToLiteralString()
        {
            var sb = new StringBuilder();
            sb.Append('(');

            foreach (var b in _bytes)
            {
                switch (b)
                {
                    case (byte)'\n':
                        sb.Append("\\n");
                        break;
                    case (byte)'\r':
                        sb.Append("\\r");
                        break;
                    case (byte)'\t':
                        sb.Append("\\t");
                        break;
                    case (byte)'\b':
                        sb.Append("\\b");
                        break;
                    case (byte)'\f':
                        sb.Append("\\f");
                        break;
                    case (byte)'(':
                        sb.Append("\\(");
                        break;
                    case (byte)')':
                        sb.Append("\\)");
                        break;
                    case (byte)'\\':
                        sb.Append("\\\\");
                        break;
                    default:
                        if (b < 32 || b > 126)
                        {
                            // PDF escapes are octal.
                            sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
                        }
                        else
                        {
                            sb.Append((char)b);
                        }
                        break;
                }
            }

            sb.Append(')');
            return sb.ToString();
        }

        /// <summary>
        /// Converts to a hexadecimal string representation.
        /// </summary>
        public string ToHexString()
        {
            var sb = new StringBuilder();
            sb.Append('<');

            foreach (var b in _bytes)
            {
                sb.AppendFormat("{0:X2}", b);
            }

            sb.Append('>');
            return sb.ToString();
        }

        /// <summary>
        /// Creates a literal string from text.
        /// </summary>
        public static PdfString Literal(string text)
        {
            var bytes = Encoding.GetEncoding("ISO-8859-1").GetBytes(text);
            return new PdfString(bytes, false);
        }

        /// <summary>
        /// Creates a hexadecimal string from text.
        /// </summary>
        public static PdfString Hex(string text)
        {
            var bytes = Encoding.GetEncoding("ISO-8859-1").GetBytes(text);
            return new PdfString(bytes, true);
        }

        /// <summary>
        /// Creates a string from raw bytes.
        /// </summary>
        public static PdfString FromBytes(byte[] bytes, bool isHex = false)
        {
            return new PdfString(bytes, isHex);
        }

        /// <summary>
        /// Creates a hexadecimal string from raw bytes.
        /// </summary>
        public static PdfString HexFromBytes(byte[] bytes)
        {
            return new PdfString(bytes, true);
        }

        /// <summary>
        /// Parses a hexadecimal string (without angle brackets).
        /// </summary>
        public static PdfString ParseHex(string hexString)
        {
            // Remove any whitespace
            hexString = hexString.Replace(" ", "").Replace("\n", "").Replace("\r", "");

            // Pad with 0 if odd length
            if (hexString.Length % 2 != 0)
            {
                hexString += "0";
            }

            var bytes = new byte[hexString.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = Convert.ToByte(hexString.Substring(i * 2, 2), 16);
            }

            return new PdfString(bytes, true);
        }

        /// <summary>
        /// Gets the string decoded as UTF-16BE if it has a BOM, otherwise as PDFDocEncoding.
        /// </summary>
        public string GetTextValue()
        {
            if (_bytes.Length >= 2 && _bytes[0] == 0xFE && _bytes[1] == 0xFF)
            {
                // UTF-16BE with BOM
                return Encoding.BigEndianUnicode.GetString(_bytes, 2, _bytes.Length - 2);
            }

            if (_bytes.Length >= 3 && _bytes[0] == 0xEF && _bytes[1] == 0xBB && _bytes[2] == 0xBF)
            {
                // UTF-8 with BOM
                return Encoding.UTF8.GetString(_bytes, 3, _bytes.Length - 3);
            }

            if (_bytes.Length >= 2 && _bytes[0] == 0xFF && _bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(_bytes, 2, _bytes.Length - 2); // Not allowed, but it exists.

            return PdfDocEncoding.Decode(_bytes);
        }

        /// <summary>
        /// Creates a string for text that people read, with any Unicode characters.
        /// </summary>
        public static PdfString FromText(string text)
        {
            foreach (var c in text)
            {
                if (c > '~' || (c < ' ' && c != '\n' && c != '\r' && c != '\t'))
                    return Utf16Be(text);
            }

            return Literal(text);
        }

        /// <summary>
        /// Creates a UTF-16BE encoded string with BOM.
        /// </summary>
        public static PdfString Utf16Be(string text)
        {
            var utf16Bytes = Encoding.BigEndianUnicode.GetBytes(text);
            var bytes = new byte[utf16Bytes.Length + 2];
            bytes[0] = 0xFE; // BOM
            bytes[1] = 0xFF;
            Array.Copy(utf16Bytes, 0, bytes, 2, utf16Bytes.Length);
            return new PdfString(bytes, false);
        }

        /// <summary>
        /// Implicit conversion from string.
        /// </summary>
        public static implicit operator PdfString(string value) => Literal(value);

        /// <summary>
        /// Implicit conversion to string.
        /// </summary>
        public static implicit operator string(PdfString pdfString) => pdfString.Value;
    }
}
