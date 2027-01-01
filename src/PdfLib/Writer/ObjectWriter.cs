using System;
using System.Globalization;
using System.IO;
using System.Text;
using PdfLib.Parser.Objects;

namespace PdfLib.Writer
{
    /// <summary>
    /// Writes PDF objects to a stream.
    /// </summary>
    public sealed class ObjectWriter
    {
        private readonly Stream _stream;
        private readonly Encoding _encoding;

        /// <summary>
        /// Gets the current position in the stream.
        /// </summary>
        public long Position => _stream.Position;

        /// <summary>
        /// Creates an object writer for the given stream.
        /// </summary>
        public ObjectWriter(Stream stream)
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
            _encoding = Encoding.GetEncoding("ISO-8859-1");
        }

        /// <summary>
        /// Writes raw bytes to the stream.
        /// </summary>
        public void WriteBytes(byte[] bytes)
        {
            _stream.Write(bytes, 0, bytes.Length);
        }

        /// <summary>
        /// Writes a string to the stream.
        /// </summary>
        public void Write(string text)
        {
            var bytes = _encoding.GetBytes(text);
            WriteBytes(bytes);
        }

        /// <summary>
        /// Writes a line to the stream.
        /// </summary>
        public void WriteLine(string text = "")
        {
            Write(text + "\n");
        }

        /// <summary>
        /// Writes any PDF object.
        /// </summary>
        public void WriteObject(PdfObject obj)
        {
            switch (obj)
            {
                case PdfNull _:
                    WriteNull();
                    break;

                case PdfBoolean b:
                    WriteBoolean(b);
                    break;

                case PdfNumber n:
                    WriteNumber(n);
                    break;

                case PdfString s:
                    WriteString(s);
                    break;

                case PdfName name:
                    WriteName(name);
                    break;

                case PdfArray array:
                    WriteArray(array);
                    break;

                case PdfStream stream:
                    WriteStream(stream);
                    break;

                case PdfDictionary dict:
                    WriteDictionary(dict);
                    break;

                case PdfReference reference:
                    WriteReference(reference);
                    break;

                case PdfPlaceholder placeholder:
                    placeholder.Position = Position;
                    Write(placeholder.Text);
                    break;

                default:
                    throw new Exception.WriterException($"Unknown object type: {obj.GetType()}");
            }
        }

        /// <summary>
        /// Writes a null object.
        /// </summary>
        public void WriteNull()
        {
            Write("null");
        }

        /// <summary>
        /// Writes a boolean object.
        /// </summary>
        public void WriteBoolean(PdfBoolean b)
        {
            Write(b.Value ? "true" : "false");
        }

        /// <summary>
        /// Writes a number object.
        /// </summary>
        public void WriteNumber(PdfNumber n)
        {
            if (n.IsInteger)
            {
                Write(n.LongValue.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                Write(FormatReal(n.Value));
            }
        }

        /// <summary>
        /// Writes a string object.
        /// </summary>
        public void WriteString(PdfString s)
        {
            if (s.IsHexadecimal)
            {
                WriteHexString(s);
            }
            else
            {
                WriteLiteralString(s);
            }
        }

        /// <summary>Writes all digits of a number, without an exponent, which PDF does not know.</summary>
        private static string FormatReal(double value)
        {
            var text = value.ToString("R", CultureInfo.InvariantCulture);
            var at = text.IndexOf('E');
            if (at < 0)
                return text;
            var exponent = int.Parse(text.Substring(at + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            var sign = text[0] == '-' ? "-" : "";
            var parts = text.Substring(sign.Length, at - sign.Length).Split('.');
            var digits = parts[0] + (parts.Length > 1 ? parts[1] : "");
            var point = parts[0].Length + exponent;
            return sign + (point <= 0
                ? "0." + new string('0', -point) + digits
                : point >= digits.Length ? digits.PadRight(point, '0') + ".0" : digits.Substring(0, point) + "." + digits.Substring(point));
        }

        private void WriteLiteralString(PdfString s)
        {
            var text = new StringBuilder("(", s.Bytes.Length + 2);
            foreach (var b in s.Bytes)
            {
                switch (b)
                {
                    case (byte)'\n': text.Append("\\n"); break;
                    case (byte)'\r': text.Append("\\r"); break;
                    case (byte)'\t': text.Append("\\t"); break;
                    case (byte)'\b': text.Append("\\b"); break;
                    case (byte)'\f': text.Append("\\f"); break;
                    case (byte)'(': text.Append("\\("); break;
                    case (byte)')': text.Append("\\)"); break;
                    case (byte)'\\': text.Append("\\\\"); break;
                    default:
                        // Escapes are octal.
                        if (b < 32 || b > 126)
                            text.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
                        else
                            text.Append((char)b);
                        break;
                }
            }

            Write(text.Append(')').ToString());
        }

        private void WriteHexString(PdfString s)
        {
            Write("<" + BitConverter.ToString(s.Bytes).Replace("-", "") + ">");
        }

        /// <summary>
        /// Writes a name.
        /// </summary>
        public void WriteName(PdfName name)
        {
            var text = new StringBuilder("/", name.Value.Length + 1);
            foreach (var c in name.Value)
            {
                if (c < 33 || c > 126 || "#/[]()<>{}%".IndexOf(c) >= 0)
                    text.Append('#').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
                else
                    text.Append(c);
            }

            Write(text.ToString());
        }

        /// <summary>
        /// Writes an array object.
        /// </summary>
        public void WriteArray(PdfArray array)
        {
            Write("[");
            var first = true;
            foreach (var item in array)
            {
                if (!first) Write(" ");
                first = false;
                WriteObject(item);
            }
            Write("]");
        }

        /// <summary>
        /// Writes a dictionary object.
        /// </summary>
        public void WriteDictionary(PdfDictionary dict)
        {
            Write("<<");
            foreach (var entry in dict)
            {
                WriteName(PdfName.Create(entry.Key));
                Write(" ");
                WriteObject(entry.Value);
                Write(" ");
            }
            Write(">>");
        }

        /// <summary>
        /// Writes a stream object.
        /// </summary>
        public void WriteStream(PdfStream stream)
        {
            // Update length in dictionary
            stream.Set("Length", PdfNumber.Int(stream.RawData.Length));

            // Write dictionary
            WriteDictionary(stream);
            WriteLine();

            // Write stream content
            WriteLine("stream");
            WriteBytes(stream.RawData);
            WriteLine();
            Write("endstream");
        }

        /// <summary>
        /// Writes an indirect reference.
        /// </summary>
        public void WriteReference(PdfReference reference)
        {
            Write($"{reference.ObjectNumber} {reference.Generation} R");
        }

        /// <summary>
        /// Writes an indirect object definition.
        /// </summary>
        public long WriteIndirectObject(int objectNumber, int generation, PdfObject obj)
        {
            var position = Position;
            WriteLine($"{objectNumber} {generation} obj");
            WriteObject(obj);
            WriteLine();
            WriteLine("endobj");
            return position;
        }
    }
}
