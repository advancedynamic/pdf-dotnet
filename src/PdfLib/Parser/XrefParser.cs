using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using PdfLib.Parser.Objects;

namespace PdfLib.Parser
{
    /// <summary>
    /// Represents an entry in the cross-reference table.
    /// </summary>
    public sealed class XrefEntry
    {
        /// <summary>
        /// Object number.
        /// </summary>
        public int ObjectNumber { get; }

        /// <summary>
        /// Generation number.
        /// </summary>
        public int Generation { get; }

        /// <summary>
        /// Byte offset in the file (for in-use objects).
        /// </summary>
        public long Offset { get; }

        /// <summary>
        /// Whether this object is in use (vs free).
        /// </summary>
        public bool InUse { get; }

        /// <summary>
        /// For compressed objects: the object stream number.
        /// </summary>
        public int? ObjectStreamNumber { get; }

        /// <summary>
        /// For compressed objects: the index within the object stream.
        /// </summary>
        public int? ObjectStreamIndex { get; }

        /// <summary>
        /// Whether this object is stored in an object stream.
        /// </summary>
        public bool IsCompressed => ObjectStreamNumber.HasValue;

        public XrefEntry(int objectNumber, int generation, long offset, bool inUse)
        {
            ObjectNumber = objectNumber;
            Generation = generation;
            Offset = offset;
            InUse = inUse;
        }

        public XrefEntry(int objectNumber, int objectStreamNumber, int objectStreamIndex)
        {
            ObjectNumber = objectNumber;
            Generation = 0;
            Offset = 0;
            InUse = true;
            ObjectStreamNumber = objectStreamNumber;
            ObjectStreamIndex = objectStreamIndex;
        }
    }

    /// <summary>
    /// Represents the parsed cross-reference table and trailer.
    /// </summary>
    public sealed class XrefTable
    {
        private readonly Dictionary<int, XrefEntry> _entries;

        /// <summary>
        /// Gets the trailer dictionary.
        /// </summary>
        public PdfDictionary Trailer { get; }

        /// <summary>
        /// Gets all xref entries.
        /// </summary>
        public IReadOnlyDictionary<int, XrefEntry> Entries => _entries;

        /// <summary>
        /// Gets the total number of objects.
        /// </summary>
        public int Size => Trailer.GetInt("Size") ?? 0;

        /// <summary>
        /// Gets the root catalog reference.
        /// </summary>
        public PdfReference? Root => Trailer.GetReference("Root");

        /// <summary>
        /// Gets the info dictionary reference.
        /// </summary>
        public PdfReference? Info => Trailer.GetReference("Info");

        /// <summary>
        /// Gets the encrypt dictionary reference.
        /// </summary>
        public PdfReference? Encrypt => Trailer.GetReference("Encrypt");

        /// <summary>
        /// Gets the ID array.
        /// </summary>
        public PdfArray? Id => Trailer.GetArray("ID");

        /// <summary>
        /// Gets the previous xref offset (for incremental updates).
        /// </summary>
        public long? Prev => (long?)Trailer.GetNumber("Prev");

        public XrefTable(PdfDictionary trailer)
        {
            Trailer = trailer;
            _entries = new Dictionary<int, XrefEntry>();
        }

        /// <summary>
        /// Adds an entry to the table.
        /// </summary>
        public void AddEntry(XrefEntry entry)
        {
            _entries[entry.ObjectNumber] = entry;
        }

        /// <summary>
        /// Gets an entry by object number.
        /// </summary>
        public XrefEntry? GetEntry(int objectNumber)
        {
            return _entries.TryGetValue(objectNumber, out var entry) ? entry : null;
        }

        /// <summary>
        /// Checks if an object number exists.
        /// </summary>
        public bool HasObject(int objectNumber)
        {
            return _entries.ContainsKey(objectNumber);
        }
    }

    /// <summary>
    /// Parses PDF cross-reference tables (both traditional and stream format).
    /// </summary>
    public sealed class XrefParser
    {
        private readonly byte[] _data;

        public XrefParser(byte[] data)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
        }

        /// <summary>
        /// Finds and parses the cross-reference table.
        /// </summary>
        public XrefTable Parse()
        {
            var startxrefPos = FindStartXref();
            var xrefOffset = ReadStartXref(startxrefPos);

            return ParseXrefAt(xrefOffset);
        }

        /// <summary>
        /// Parses the xref at the given offset.
        /// </summary>
        public XrefTable ParseXrefAt(long offset)
        {
            // Check if it's a traditional xref or xref stream
            var lexer = new Lexer(_data);
            lexer.Seek((int)offset);

            var token = lexer.PeekToken();

            if (token.Type == TokenType.Keyword && (string)token.Value! == "xref")
            {
                return ParseTraditionalXref(lexer);
            }
            else if (token.Type == TokenType.Integer)
            {
                return ParseXrefStream(lexer);
            }
            else
            {
                throw new Exception.ParserException($"Expected xref or xref stream at offset {offset}");
            }
        }

        /// <summary>
        /// Parses a traditional xref table.
        /// </summary>
        private XrefTable ParseTraditionalXref(Lexer lexer)
        {
            // Skip 'xref' keyword
            lexer.NextToken();
            lexer.ReadLine(); // Skip newline

            var entries = new List<XrefEntry>();

            // Parse subsections
            while (true)
            {
                var line = lexer.ReadLine().Trim();
                if (string.IsNullOrEmpty(line))
                    continue;

                if (line.StartsWith("trailer"))
                    break;

                // Parse subsection header: startObj count
                var parts = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2)
                    throw new Exception.ParserException($"Invalid xref subsection header: {line}");

                var startObj = int.Parse(parts[0], CultureInfo.InvariantCulture);
                var count = int.Parse(parts[1], CultureInfo.InvariantCulture);

                // Read entries
                for (var i = 0; i < count; i++)
                {
                    var entryLine = lexer.ReadLine();
                    if (entryLine.Length < 18)
                        throw new Exception.ParserException($"Invalid xref entry: {entryLine}");

                    var offset = long.Parse(entryLine.Substring(0, 10), CultureInfo.InvariantCulture);
                    var gen = int.Parse(entryLine.Substring(11, 5), CultureInfo.InvariantCulture);
                    var type = entryLine[17];

                    entries.Add(new XrefEntry(startObj + i, gen, offset, type == 'n'));
                }
            }

            // Parse trailer dictionary
            var parser = new ObjectParser(lexer);
            var trailer = parser.Parse() as PdfDictionary;
            if (trailer == null)
                throw new Exception.ParserException("Expected trailer dictionary");

            var table = new XrefTable(trailer);
            foreach (var entry in entries)
            {
                table.AddEntry(entry);
            }

            // Handle previous xref (incremental updates)
            if (table.Prev.HasValue)
            {
                var prevTable = ParseXrefAt(table.Prev.Value);
                foreach (var entry in prevTable.Entries.Values)
                {
                    if (!table.HasObject(entry.ObjectNumber))
                    {
                        table.AddEntry(entry);
                    }
                }
            }

            return table;
        }

        /// <summary>
        /// Parses an xref stream (PDF 1.5+).
        /// </summary>
        private XrefTable ParseXrefStream(Lexer lexer)
        {
            var parser = new ObjectParser(lexer);
            var (objNum, gen, obj) = parser.ParseIndirectObject();

            if (!(obj is PdfStream stream))
                throw new Exception.ParserException("Expected xref stream object");

            var table = new XrefTable(stream);

            // Get field widths
            var wArray = stream.GetArray("W");
            if (wArray == null || wArray.Count != 3)
                throw new Exception.ParserException("Invalid xref stream W array");

            var w = wArray.ToDoubleArray();
            var w0 = (int)w[0];
            var w1 = (int)w[1];
            var w2 = (int)w[2];
            var entrySize = w0 + w1 + w2;

            // Get index array (or default)
            var indexArray = stream.GetArray("Index");
            var indices = new List<(int start, int count)>();

            if (indexArray != null)
            {
                for (var i = 0; i < indexArray.Count; i += 2)
                {
                    var start = indexArray.GetInt(i) ?? 0;
                    var count = indexArray.GetInt(i + 1) ?? 0;
                    indices.Add((start, count));
                }
            }
            else
            {
                var size = stream.GetInt("Size") ?? 0;
                indices.Add((0, size));
            }

            // Decode stream data
            var data = stream.GetDecodedData();
            var pos = 0;

            foreach (var (start, count) in indices)
            {
                for (var i = 0; i < count; i++)
                {
                    var type = w0 > 0 ? ReadInt(data, pos, w0) : 1;
                    pos += w0;

                    var field1 = ReadInt(data, pos, w1);
                    pos += w1;

                    var field2 = w2 > 0 ? ReadInt(data, pos, w2) : 0;
                    pos += w2;

                    var objNumber = start + i;

                    switch (type)
                    {
                        case 0: // Free object
                            table.AddEntry(new XrefEntry(objNumber, field2, field1, false));
                            break;

                        case 1: // Uncompressed object
                            table.AddEntry(new XrefEntry(objNumber, field2, field1, true));
                            break;

                        case 2: // Compressed object
                            table.AddEntry(new XrefEntry(objNumber, field1, field2));
                            break;
                    }
                }
            }

            // Handle previous xref
            if (table.Prev.HasValue)
            {
                var prevTable = ParseXrefAt(table.Prev.Value);
                foreach (var entry in prevTable.Entries.Values)
                {
                    if (!table.HasObject(entry.ObjectNumber))
                    {
                        table.AddEntry(entry);
                    }
                }
            }

            return table;
        }

        private static int ReadInt(byte[] data, int pos, int size)
        {
            var result = 0;
            for (var i = 0; i < size; i++)
            {
                result = (result << 8) | data[pos + i];
            }
            return result;
        }

        /// <summary>
        /// Finds the 'startxref' keyword position.
        /// </summary>
        private long FindStartXref()
        {
            // Search backwards from end of file
            var searchStart = Math.Max(0, _data.Length - 1024);
            var pattern = Encoding.ASCII.GetBytes("startxref");

            for (var i = _data.Length - pattern.Length; i >= searchStart; i--)
            {
                var match = true;
                for (var j = 0; j < pattern.Length && match; j++)
                {
                    if (_data[i + j] != pattern[j])
                        match = false;
                }
                if (match)
                    return i;
            }

            throw new Exception.ParserException("startxref not found");
        }

        /// <summary>
        /// Reads the xref offset from startxref position.
        /// </summary>
        private long ReadStartXref(long startxrefPos)
        {
            var lexer = new Lexer(_data);
            lexer.Seek((int)startxrefPos);

            // Skip 'startxref'
            lexer.ReadLine();

            // Read offset
            var offsetLine = lexer.ReadLine().Trim();
            return long.Parse(offsetLine, CultureInfo.InvariantCulture);
        }
    }
}
