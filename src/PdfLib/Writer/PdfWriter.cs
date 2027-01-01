using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using PdfLib.Parser.Objects;
using PdfLib.Security;

namespace PdfLib.Writer
{
    /// <summary>
    /// Writes new PDF files. Objects are collected first, in any order, and written together.
    /// To change a file without rewriting it, use <see cref="IncrementalWriter"/>.
    /// </summary>
    public sealed class PdfWriter
    {
        private readonly List<PdfObject?> _objects = new List<PdfObject?>();

        /// <summary>Gets or sets the PDF version in the header.</summary>
        public string Version { get; set; } = "1.7";

        /// <summary>Gets or sets whether the cross-reference data is written as a stream (PDF 1.5).</summary>
        public bool UseXrefStream { get; set; }

        /// <summary>Gets or sets the reference to the document catalog.</summary>
        public PdfReference? Root { get; set; }

        /// <summary>Gets or sets the reference to the document information.</summary>
        public PdfReference? Info { get; set; }

        /// <summary>First part of the file identifier, which stays the same in all versions of a file.</summary>
        internal byte[]? FirstId { get; set; }

        internal StandardEncryption? Encryption { get; set; }

        /// <summary>Gets the number of objects.</summary>
        public int ObjectCount => _objects.Count;

        /// <summary>Gets a number for an object that is set later with <see cref="SetObject"/>.</summary>
        public PdfReference ReserveObject()
        {
            _objects.Add(null);
            return new PdfReference(_objects.Count);
        }

        /// <summary>Sets the object of a reference from this writer.</summary>
        public PdfWriter SetObject(PdfReference reference, PdfObject value)
        {
            if (reference.ObjectNumber > _objects.Count || reference.Generation != 0)
                throw new ArgumentException("The reference does not belong to this writer", nameof(reference));
            _objects[reference.ObjectNumber - 1] = value ?? throw new ArgumentNullException(nameof(value));
            return this;
        }

        /// <summary>Gets an object, or null if it was not set yet.</summary>
        public PdfObject? GetObject(PdfReference reference)
        {
            return reference.ObjectNumber >= 1 && reference.ObjectNumber <= _objects.Count && reference.Generation == 0
                ? _objects[reference.ObjectNumber - 1]
                : null;
        }

        /// <summary>Adds an object.</summary>
        public PdfReference AddObject(PdfObject value)
        {
            var reference = ReserveObject();
            SetObject(reference, value);
            return reference;
        }

        /// <summary>Gets the file.</summary>
        public byte[] ToArray()
        {
            using var output = new MemoryStream();
            WriteFile(output);
            return output.ToArray();
        }

        /// <summary>Writes the file.</summary>
        public void Write(Stream stream)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));

            // Offsets count from the start of the file, not of the stream.
            using var output = new MemoryStream();
            WriteFile(output);
            output.Position = 0;
            output.CopyTo(stream);
        }

        private void WriteFile(Stream stream)
        {
            if (Root == null)
                throw new Exception.WriterException("The document has no catalog");
            var version = UseXrefStream && string.CompareOrdinal(Version, "1.5") < 0 ? "1.5" : Version;
            var writer = new ObjectWriter(stream);
            writer.Write("%PDF-" + version + "\n%\u00E2\u00E3\u00CF\u00D3\n");

            var xref = new XrefWriter();
            xref.AddFreeEntry();
            for (var i = 0; i < _objects.Count; i++)
            {
                var value = _objects[i]
                    ?? throw new Exception.WriterException("Object " + (i + 1) + " was reserved but never set");
                if (Encryption != null)
                    value = Encryption.Encrypt(value, i + 1);
                xref.AddEntry(i + 1, 0, writer.WriteIndirectObject(i + 1, 0, value));
            }

            var count = _objects.Count;
            if (Encryption != null)
                xref.AddEntry(++count, 0, writer.WriteIndirectObject(count, 0, Encryption.Dictionary));

            var id = new byte[16];
            using (var random = RandomNumberGenerator.Create())
                random.GetBytes(id);
            var trailer = new PdfDictionary();
            trailer.Set("Size", PdfNumber.Int(count + 1));
            if (Encryption != null)
                trailer.Set("Encrypt", new PdfReference(count));
            trailer.Set("Root", Root);
            if (Info != null)
                trailer.Set("Info", Info);
            trailer.Set("ID", new PdfArray(
                PdfString.HexFromBytes(FirstId is { Length: > 0 } first ? first : id), PdfString.HexFromBytes(id)));
            if (UseXrefStream)
                xref.WriteXrefStream(stream, trailer, count + 1);
            else
                xref.WriteTraditionalXref(stream, trailer);
        }
    }
}
