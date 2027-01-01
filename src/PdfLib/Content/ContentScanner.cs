using System;
using System.Collections.Generic;
using PdfLib.Exception;
using PdfLib.Parser;
using PdfLib.Parser.Objects;

namespace PdfLib.Content
{
    /// <summary>An operator of a content stream with its operands and their positions in the data.</summary>
    internal readonly struct ContentOperation
    {
        public ContentOperation(string name, IReadOnlyList<(PdfObject Value, int Start, int End)> operands)
        {
            Name = name;
            Operands = operands;
        }

        public string Name { get; }

        public IReadOnlyList<(PdfObject Value, int Start, int End)> Operands { get; }

        public double Number(int index) => index < Operands.Count && Operands[index].Value is PdfNumber number ? number.Value : 0;
    }

    /// <summary>Reads the operators of a content stream. It stops at data that cannot be understood.</summary>
    internal static class ContentScanner
    {
        private const int MaxOperands = 1000;

        public static IEnumerable<ContentOperation> Read(byte[] data)
        {
            var reader = new TokenReader(data, 0, data.Length, true);
            var operands = new List<(PdfObject, int, int)>();
            while (true)
            {
                var name = ReadNext(reader, data, operands);
                if (name == null)
                    yield break;
                if (name == "")
                    continue;
                yield return new ContentOperation(name, operands);
                operands = new List<(PdfObject, int, int)>();
                if (name == "ID" && !SkipImage(reader, data))
                    yield break;
            }
        }

        /// <summary>
        /// Gets how often the graphics state must be saved before and restored after this content,
        /// so that what follows is not affected by it.
        /// </summary>
        public static (int Saves, int Restores) GetIsolation(byte[]? data)
        {
            if (data == null)
                return (1, 1);
            int depth = 0, lowest = 0;
            foreach (var operation in Read(data))
            {
                if (operation.Name == "q")
                    depth++;
                else if (operation.Name == "Q")
                    lowest = Math.Min(lowest, --depth);
            }

            return (1 - lowest, 1 + depth - lowest);
        }

        /// <summary>Gets an operator, an empty string for an operand, or null at the end.</summary>
        private static string? ReadNext(TokenReader reader, byte[] data, List<(PdfObject, int, int)> operands)
        {
            reader.SkipSpace();
            var start = reader.Position;
            if (start >= data.Length)
                return null;
            var b = data[start];
            if (b == '%')
            {
                while (reader.Position < data.Length && data[reader.Position] != '\r' && data[reader.Position] != '\n')
                    reader.Position++;
                return "";
            }

            if (TokenReader.IsLetter(b) || b == '\'' || b == '"')
            {
                var end = start + 1;
                while (end < data.Length && end - start < 16 &&
                       (TokenReader.IsLetter(data[end]) || data[end] == '*' || (data[end] >= '0' && data[end] <= '9')))
                    end++;
                var name = System.Text.Encoding.ASCII.GetString(data, start, end - start);
                reader.Position = end;
                if (name != "true" && name != "false" && name != "null")
                    return name;
                operands.Add((name == "null" ? PdfNull.Instance : (PdfObject)PdfBoolean.Create(name == "true"), start, end));
                return "";
            }

            try
            {
                var value = reader.ReadValue(0);
                if (operands.Count == MaxOperands || reader.Position == start)
                    return null;
                operands.Add((value, start, reader.Position));
                return "";
            }
            catch (ParserException)
            {
                return null;
            }
        }

        /// <summary>Goes behind the data of an inline image, which can have any bytes.</summary>
        private static bool SkipImage(TokenReader reader, byte[] data)
        {
            for (var i = reader.Position + 1; i + 2 < data.Length; i++)
            {
                if (data[i] != 'E' || data[i + 1] != 'I' || !TokenReader.IsSpace(data[i - 1]) || !TokenReader.IsSpace(data[i + 2]))
                    continue;

                // Image data can contain these bytes as well. What follows the real end is text.
                var isText = true;
                for (var j = i + 3; j < Math.Min(data.Length, i + 13); j++)
                    isText &= data[j] < 127 && (data[j] >= 32 || TokenReader.IsSpace(data[j])) && data[j] != 0;
                if (!isText)
                    continue;
                reader.Position = i + 2;
                return true;
            }

            return false;
        }
    }
}
