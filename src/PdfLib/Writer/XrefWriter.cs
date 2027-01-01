using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using PdfLib.Parser.Objects;

namespace PdfLib.Writer
{
    /// <summary>
    /// Represents an entry for writing to the xref table.
    /// </summary>
    public sealed class XrefWriteEntry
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
        /// Byte offset in the file.
        /// </summary>
        public long Offset { get; }

        /// <summary>
        /// Whether this object is in use.
        /// </summary>
        public bool InUse { get; }

        public XrefWriteEntry(int objectNumber, int generation, long offset, bool inUse = true)
        {
            ObjectNumber = objectNumber;
            Generation = generation;
            Offset = offset;
            InUse = inUse;
        }
    }

    /// <summary>
    /// Writes PDF cross-reference tables.
    /// </summary>
    public sealed class XrefWriter
    {
        private readonly List<XrefWriteEntry> _entries;

        /// <summary>
        /// Gets the entries to be written.
        /// </summary>
        public IReadOnlyList<XrefWriteEntry> Entries => _entries;

        /// <summary>
        /// Creates a new xref writer.
        /// </summary>
        public XrefWriter()
        {
            _entries = new List<XrefWriteEntry>();
        }

        /// <summary>
        /// Adds an entry to the xref table.
        /// </summary>
        public void AddEntry(int objectNumber, int generation, long offset, bool inUse = true)
        {
            _entries.Add(new XrefWriteEntry(objectNumber, generation, offset, inUse));
        }

        /// <summary>
        /// Adds a free entry (object number 0).
        /// </summary>
        public void AddFreeEntry(int objectNumber = 0, int generation = 65535)
        {
            _entries.Add(new XrefWriteEntry(objectNumber, generation, 0, false));
        }

        /// <summary>
        /// Writes the traditional xref table format.
        /// </summary>
        public long WriteTraditionalXref(Stream stream, PdfDictionary trailer)
        {
            var encoding = Encoding.GetEncoding("ISO-8859-1");
            var xrefOffset = stream.Position;

            // Sort entries by object number
            _entries.Sort((a, b) => a.ObjectNumber.CompareTo(b.ObjectNumber));

            // Write xref keyword
            WriteString(stream, encoding, "xref\n");

            // Group entries into subsections
            var subsections = GroupIntoSubsections();

            foreach (var subsection in subsections)
            {
                // Write subsection header
                WriteString(stream, encoding, $"{subsection.Start} {subsection.Count}\n");

                // Write entries
                foreach (var entry in subsection.Entries)
                {
                    var type = entry.InUse ? 'n' : 'f';
                    var line = string.Format(CultureInfo.InvariantCulture,
                        "{0:D10} {1:D5} {2} \n",
                        entry.Offset, entry.Generation, type);
                    WriteString(stream, encoding, line);
                }
            }

            // Write trailer
            WriteString(stream, encoding, "trailer\n");
            var objectWriter = new ObjectWriter(stream);
            objectWriter.WriteDictionary(trailer);
            WriteString(stream, encoding, "\n");

            // Write startxref
            WriteString(stream, encoding, "startxref\n");
            WriteString(stream, encoding, xrefOffset.ToString(CultureInfo.InvariantCulture) + "\n");
            WriteString(stream, encoding, "%%EOF\n");

            return xrefOffset;
        }

        /// <summary>
        /// Writes an xref stream (PDF 1.5+).
        /// </summary>
        public long WriteXrefStream(Stream stream, PdfDictionary trailer, int xrefObjectNumber)
        {
            var encoding = Encoding.GetEncoding("ISO-8859-1");
            var xrefOffset = stream.Position;

            // The stream is an object as well
            AddEntry(xrefObjectNumber, 0, xrefOffset);

            // Sort entries by object number
            _entries.Sort((a, b) => a.ObjectNumber.CompareTo(b.ObjectNumber));

            // Calculate field widths
            var maxOffset = 0L;
            foreach (var entry in _entries)
            {
                if (entry.Offset > maxOffset)
                    maxOffset = entry.Offset;
            }

            var w1 = CalculateByteWidth(maxOffset);
            var w2 = 2; // Generation number (up to 65535)
            const int w0 = 1; // Type field

            // Build stream data
            var data = new List<byte>();
            foreach (var entry in _entries)
            {
                // Type: 0 = free, 1 = uncompressed, 2 = compressed
                data.Add((byte)(entry.InUse ? 1 : 0));

                // Field 1: offset or object stream number
                WriteIntBytes(data, entry.Offset, w1);

                // Field 2: generation or index
                WriteIntBytes(data, entry.Generation, w2);
            }

            // Build index array
            var subsections = GroupIntoSubsections();
            var indexArray = new PdfArray();
            foreach (var subsection in subsections)
            {
                indexArray.Add(PdfNumber.Int(subsection.Start));
                indexArray.Add(PdfNumber.Int(subsection.Count));
            }

            // Create xref stream dictionary
            var xrefStream = new PdfStream(new PdfDictionary(), data.ToArray(), false);
            xrefStream.Set("Type", PdfName.Create("XRef"));
            xrefStream.Set("Size", PdfNumber.Int(Math.Max(trailer.GetInt("Size") ?? 0, _entries[_entries.Count - 1].ObjectNumber + 1)));
            xrefStream.Set("W", new PdfArray(new PdfObject[]
            {
                PdfNumber.Int(w0),
                PdfNumber.Int(w1),
                PdfNumber.Int(w2)
            }));
            xrefStream.Set("Index", indexArray);

            // Copy trailer entries
            foreach (var entry in trailer)
            {
                if (entry.Key != "Size")
                {
                    xrefStream.Set(entry.Key, entry.Value);
                }
            }

            // Apply compression
            xrefStream.ApplyFilter("FlateDecode");

            // Write the xref stream as indirect object
            var objectWriter = new ObjectWriter(stream);
            objectWriter.WriteIndirectObject(xrefObjectNumber, 0, xrefStream);

            // Write startxref
            WriteString(stream, encoding, "\nstartxref\n");
            WriteString(stream, encoding, xrefOffset.ToString(CultureInfo.InvariantCulture) + "\n");
            WriteString(stream, encoding, "%%EOF\n");

            return xrefOffset;
        }

        /// <summary>
        /// Clears all entries.
        /// </summary>
        public void Clear()
        {
            _entries.Clear();
        }

        private List<XrefSubsection> GroupIntoSubsections()
        {
            var subsections = new List<XrefSubsection>();
            if (_entries.Count == 0)
                return subsections;

            var currentStart = _entries[0].ObjectNumber;
            var currentEntries = new List<XrefWriteEntry> { _entries[0] };

            for (var i = 1; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                var expectedNumber = currentStart + currentEntries.Count;

                if (entry.ObjectNumber == expectedNumber)
                {
                    currentEntries.Add(entry);
                }
                else
                {
                    subsections.Add(new XrefSubsection(currentStart, currentEntries.Count, currentEntries.ToArray()));
                    currentStart = entry.ObjectNumber;
                    currentEntries = new List<XrefWriteEntry> { entry };
                }
            }

            subsections.Add(new XrefSubsection(currentStart, currentEntries.Count, currentEntries.ToArray()));
            return subsections;
        }

        private static int CalculateByteWidth(long value)
        {
            if (value <= 0xFF) return 1;
            if (value <= 0xFFFF) return 2;
            if (value <= 0xFFFFFF) return 3;
            return 4;
        }

        private static void WriteIntBytes(List<byte> data, long value, int width)
        {
            for (var i = width - 1; i >= 0; i--)
            {
                data.Add((byte)((value >> (i * 8)) & 0xFF));
            }
        }

        private static void WriteString(Stream stream, Encoding encoding, string text)
        {
            var bytes = encoding.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }

        private sealed class XrefSubsection
        {
            public int Start { get; }
            public int Count { get; }
            public XrefWriteEntry[] Entries { get; }

            public XrefSubsection(int start, int count, XrefWriteEntry[] entries)
            {
                Start = start;
                Count = count;
                Entries = entries;
            }
        }
    }
}
