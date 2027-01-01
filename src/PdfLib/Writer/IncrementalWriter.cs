using System;
using System.Collections.Generic;
using System.IO;
using PdfLib.Exception;
using PdfLib.Parser;
using PdfLib.Parser.Objects;

namespace PdfLib.Writer
{
    /// <summary>
    /// Changes a file by appending to it. The original bytes stay as they are, so signatures
    /// remain valid as long as the changes are allowed by them.
    /// </summary>
    public sealed class IncrementalWriter
    {
        private const int MaxObjectNumber = 8388607;

        // Entries that belong to one cross-reference section and not to the document.
        private static readonly HashSet<string> SectionKeys = new HashSet<string>
        {
            "Type", "Size", "Prev", "XRefStm", "W", "Index",
            "Length", "Filter", "DecodeParms", "F", "FFilter", "FDecodeParms", "DL",
        };

        private readonly byte[] _original;
        private readonly SortedDictionary<int, (PdfObject? Value, int Generation)> _objects =
            new SortedDictionary<int, (PdfObject?, int)>();
        private int _nextNumber;

        /// <summary>Opens a file for changes. Files with damaged cross-reference data are refused.</summary>
        public IncrementalWriter(byte[] original)
        {
            _original = original ?? throw new ArgumentNullException(nameof(original));
            Reader = new DocumentReader(original, original.Length);
            if (Reader.IsEncrypted)
                throw new SecurityException("Encrypted documents cannot be changed.");
            Root = Reader.Trailer.GetReference("Root") ?? throw new WriterException("The trailer has no catalog");

            _nextNumber = Math.Max(1, Reader.Trailer.GetInt("Size") ?? 0);
            foreach (var number in Reader.Entries.Keys)
                _nextNumber = Math.Max(_nextNumber, number + 1);
        }

        /// <summary>Gets the reference to the document catalog.</summary>
        public PdfReference Root { get; }

        internal DocumentReader Reader { get; }

        /// <summary>Gets a number for a new object that is set later with <see cref="UpdateObject"/>.</summary>
        public PdfReference ReserveObject()
        {
            if (_nextNumber > MaxObjectNumber)
                throw new WriterException("The file uses object numbers beyond the supported limit");
            var reference = new PdfReference(_nextNumber++);
            _objects[reference.ObjectNumber] = (null, 0);
            return reference;
        }

        /// <summary>Adds a new object.</summary>
        public PdfReference AddObject(PdfObject value)
        {
            var reference = ReserveObject();
            UpdateObject(reference, value);
            return reference;
        }

        /// <summary>Replaces an object.</summary>
        public IncrementalWriter UpdateObject(PdfReference reference, PdfObject value)
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));
            int generation;
            if (_objects.TryGetValue(reference.ObjectNumber, out var known))
                generation = known.Generation;
            else if (Reader.Entries.TryGetValue(reference.ObjectNumber, out var entry) && entry.Kind != EntryKind.Free)
                generation = entry.Kind == EntryKind.Compressed ? 0 : entry.Index;
            else
                throw new WriterException("Object " + reference.ObjectNumber + " does not exist");
            if (generation != reference.Generation)
                throw new WriterException("Object " + reference.ObjectNumber + " has another generation");

            _objects[reference.ObjectNumber] = (value, generation);
            return this;
        }

        /// <summary>Gets an object with the changes so far, or null if there is none.</summary>
        public PdfObject? GetObject(PdfReference reference)
        {
            return _objects.TryGetValue(reference.ObjectNumber, out var known)
                ? known.Generation == reference.Generation ? known.Value : null
                : Reader.Detach(Reader.Resolve(reference));
        }

        /// <summary>Gets the original file followed by the changes.</summary>
        public byte[] ToArray()
        {
            if (_objects.Count == 0)
                return (byte[])_original.Clone();

            using var output = new MemoryStream(_original.Length + 65536);
            output.Write(_original, 0, _original.Length);
            if (_original[_original.Length - 1] != '\n')
                output.WriteByte((byte)'\n');

            var writer = new ObjectWriter(output);
            var xref = new XrefWriter();
            foreach (var item in _objects)
            {
                var value = item.Value.Value
                    ?? throw new WriterException("Object " + item.Key + " was reserved but never set");
                var offset = writer.WriteIndirectObject(item.Key, item.Value.Generation, value);
                xref.AddEntry(item.Key, item.Value.Generation, offset);
            }

            // An update must repeat all entries of the previous trailer, and use the same kind of section.
            var trailer = new PdfDictionary();
            foreach (var entry in Reader.Trailer)
            {
                if (!SectionKeys.Contains(entry.Key))
                    trailer.Set(entry.Key, entry.Value);
            }

            trailer.Set("Size", PdfNumber.Int(_nextNumber));
            trailer.Set("Prev", PdfNumber.Int(Reader.StartXref));
            if (Reader.Trailer is StreamSlice)
                xref.WriteXrefStream(output, trailer, _nextNumber);
            else
                xref.WriteTraditionalXref(output, trailer);
            return output.ToArray();
        }
    }
}
