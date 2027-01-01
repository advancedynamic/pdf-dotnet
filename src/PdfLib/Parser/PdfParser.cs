using System;
using System.Collections.Generic;
using System.IO;
using PdfLib.Document;
using PdfLib.Parser.Objects;

namespace PdfLib.Parser
{
    /// <summary>
    /// Reads PDF files. Damaged files are repaired as far as possible; see <see cref="WasRepaired"/>.
    /// Strings and streams of encrypted files are returned as they are in the file.
    /// </summary>
    public sealed class PdfParser
    {
        private readonly Dictionary<int, PdfStream> _streams = new Dictionary<int, PdfStream>();
        private List<PageNode>? _pages;

        private PdfParser(byte[] data)
        {
            Reader = DocumentReader.Open(data);
        }

        internal DocumentReader Reader { get; }

        /// <summary>Gets the PDF version in the header.</summary>
        public string Version => Reader.Version;

        /// <summary>Gets the trailer dictionary.</summary>
        public PdfDictionary Trailer => Reader.Trailer;

        /// <summary>Gets the reference to the document catalog.</summary>
        public PdfReference? RootRef => Trailer.GetReference("Root");

        /// <summary>Gets whether the document is encrypted.</summary>
        public bool IsEncrypted => Reader.IsEncrypted;

        /// <summary>Gets whether the cross-reference data was wrong, so that objects had to be searched for.</summary>
        public bool WasRepaired => Reader.WasRepaired;

        /// <summary>Opens a file.</summary>
        public static PdfParser FromFile(string path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentNullException(nameof(path));

            return new PdfParser(File.ReadAllBytes(path));
        }

        /// <summary>Opens a document in memory. The array must not be changed afterwards.</summary>
        public static PdfParser FromBytes(byte[] data)
        {
            if (data == null || data.Length == 0)
                throw new ArgumentNullException(nameof(data));

            return new PdfParser(data);
        }

        /// <summary>Opens a document from a stream.</summary>
        public static PdfParser FromStream(Stream stream)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));

            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return new PdfParser(copy.ToArray());
        }

        /// <summary>Gets the object behind a reference, or the null object if there is none.</summary>
        public PdfObject ResolveReference(PdfReference reference) => Resolve(reference);

        /// <summary>Gets an object by its number, or the null object if there is none.</summary>
        public PdfObject GetObject(int objectNumber, int generation = 0) =>
            Resolve(new PdfReference(objectNumber, generation));

        /// <summary>Gets the object behind a reference. Other values are returned as they are.</summary>
        public PdfObject Resolve(PdfObject? value)
        {
            // Streams get a copy of their data, which is made only once.
            var number = 0;
            for (var i = 0; value is PdfReference reference && i < 32; i++)
            {
                number = reference.ObjectNumber;
                value = Reader.ResolveOnce(reference);
            }

            if (!(value is StreamSlice))
                return value == null || value is PdfReference ? PdfNull.Instance : value;
            if (!_streams.TryGetValue(number, out var stream))
                _streams[number] = stream = (PdfStream)Reader.Detach(value)!;
            return stream;
        }

        /// <summary>Gets the document catalog.</summary>
        public PdfDictionary GetCatalog() => Reader.GetCatalog();

        /// <summary>Gets the number of pages.</summary>
        public int GetPageCount() => Pages.Count;

        /// <summary>Gets a page by its 0-based index, including the attributes that it inherits.</summary>
        public PdfDictionary GetPage(int index)
        {
            var page = GetNode(index);
            var result = new PdfDictionary();
            foreach (var entry in page.Dictionary)
                result.Set(entry.Key, entry.Value);
            foreach (var entry in page.Inherited)
                result.Set(entry.Key, entry.Value);
            return result;
        }

        /// <summary>Gets the reference to a page by its 0-based index.</summary>
        public PdfReference? GetPageReference(int index) => GetNode(index).Reference;

        /// <summary>Gets the data of a stream without its filters.</summary>
        public byte[] DecodeStream(PdfStream stream)
        {
            return stream.IsEncoded
                ? new StreamDecoder(value => value is PdfReference ? Resolve(value) : value).Decode(stream, stream.RawData)
                : stream.RawData;
        }

        /// <summary>Gets the document metadata.</summary>
        public Metadata? GetMetadata()
        {
            return Reader.GetDictionary(Trailer.Get("Info")) is { } info ? Metadata.FromDictionary(info) : null;
        }

        /// <summary>Checks if the document has a form.</summary>
        public bool HasForm() => GetAcroForm() != null;

        /// <summary>Gets the AcroForm dictionary.</summary>
        public PdfDictionary? GetAcroForm() => Reader.GetDictionary(GetCatalog().Get("AcroForm"));

        private List<PageNode> Pages => _pages ??= PageTree.Collect(Reader);

        private PageNode GetNode(int index)
        {
            return index >= 0 && index < Pages.Count
                ? Pages[index]
                : throw new Exception.ParserException($"Page {index} not found");
        }
    }
}
