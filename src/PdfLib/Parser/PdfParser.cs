using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PdfLib.Document;
using PdfLib.Parser.Objects;

namespace PdfLib.Parser
{
    /// <summary>
    /// Main PDF parser facade for loading and parsing PDF documents.
    /// </summary>
    public sealed class PdfParser
    {
        private readonly byte[] _data;
        private readonly Lexer _lexer;
        private readonly XrefTable _xref;
        private readonly Dictionary<(int, int), PdfObject> _objectCache;

        /// <summary>
        /// Gets the PDF version.
        /// </summary>
        public string Version { get; }

        /// <summary>
        /// Gets the xref table.
        /// </summary>
        public XrefTable Xref => _xref;

        /// <summary>
        /// Gets the trailer dictionary.
        /// </summary>
        public PdfDictionary Trailer => _xref.Trailer;

        /// <summary>
        /// Gets the root catalog reference.
        /// </summary>
        public PdfReference? RootRef => _xref.Root;

        /// <summary>
        /// Gets whether the document is encrypted.
        /// </summary>
        public bool IsEncrypted => _xref.Encrypt != null;

        private PdfParser(byte[] data)
        {
            _data = data;
            _lexer = new Lexer(data);
            _objectCache = new Dictionary<(int, int), PdfObject>();

            // Parse header
            Version = ParseHeader();

            // Parse xref
            var xrefParser = new XrefParser(data);
            _xref = xrefParser.Parse();
        }

        /// <summary>
        /// Loads a PDF from a file.
        /// </summary>
        public static PdfParser FromFile(string path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentNullException(nameof(path));

            return new PdfParser(File.ReadAllBytes(path));
        }

        /// <summary>
        /// Loads a PDF from a byte array.
        /// </summary>
        public static PdfParser FromBytes(byte[] data)
        {
            if (data == null || data.Length == 0)
                throw new ArgumentNullException(nameof(data));

            return new PdfParser(data);
        }

        /// <summary>
        /// Loads a PDF from a stream.
        /// </summary>
        public static PdfParser FromStream(Stream stream)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));

            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return new PdfParser(ms.ToArray());
        }

        /// <summary>
        /// Resolves an indirect reference to its object.
        /// </summary>
        public PdfObject ResolveReference(PdfReference reference)
        {
            return GetObject(reference.ObjectNumber, reference.Generation);
        }

        /// <summary>
        /// Gets an object by number and generation.
        /// </summary>
        public PdfObject GetObject(int objectNumber, int generation = 0)
        {
            var key = (objectNumber, generation);

            if (_objectCache.TryGetValue(key, out var cached))
                return cached;

            var entry = _xref.GetEntry(objectNumber);
            if (entry == null)
                throw new Exception.ParserException($"Object {objectNumber} {generation} not found");

            if (!entry.InUse)
                return PdfNull.Instance;

            PdfObject obj;

            if (entry.IsCompressed)
            {
                obj = GetObjectFromStream(entry.ObjectStreamNumber!.Value, entry.ObjectStreamIndex!.Value);
            }
            else
            {
                obj = ParseObjectAt(entry.Offset);
            }

            _objectCache[key] = obj;
            return obj;
        }

        /// <summary>
        /// Gets the root catalog dictionary.
        /// </summary>
        public PdfDictionary GetCatalog()
        {
            if (RootRef == null)
                throw new Exception.ParserException("Document has no root catalog");

            var catalog = ResolveReference(RootRef) as PdfDictionary;
            if (catalog == null)
                throw new Exception.ParserException("Root catalog is not a dictionary");

            return catalog;
        }

        /// <summary>
        /// Gets the pages dictionary.
        /// </summary>
        public PdfDictionary GetPages()
        {
            var catalog = GetCatalog();
            var pagesRef = catalog.GetReference("Pages");

            if (pagesRef == null)
                throw new Exception.ParserException("Catalog has no Pages entry");

            var pages = ResolveReference(pagesRef) as PdfDictionary;
            if (pages == null)
                throw new Exception.ParserException("Pages is not a dictionary");

            return pages;
        }

        /// <summary>
        /// Gets the total page count.
        /// </summary>
        public int GetPageCount()
        {
            var pages = GetPages();
            return pages.GetInt("Count") ?? 0;
        }

        /// <summary>
        /// Gets a page dictionary by index (0-based).
        /// </summary>
        public PdfDictionary GetPage(int index)
        {
            var pages = GetPages();
            var kids = pages.GetArray("Kids");

            if (kids == null)
                throw new Exception.ParserException("Pages has no Kids array");

            var pageDict = GetPageRecursive(kids, index);
            if (pageDict == null)
                throw new Exception.ParserException($"Page {index} not found");

            return pageDict;
        }

        private PdfDictionary? GetPageRecursive(PdfArray kids, int index)
        {
            var currentIndex = 0;

            foreach (var kid in kids)
            {
                PdfDictionary? kidDict = null;

                if (kid is PdfReference kidRef)
                {
                    kidDict = ResolveReference(kidRef) as PdfDictionary;
                }
                else if (kid is PdfDictionary dict)
                {
                    kidDict = dict;
                }

                if (kidDict == null)
                    continue;

                var type = kidDict.GetName("Type");

                if (type == "Page")
                {
                    if (currentIndex == index)
                        return kidDict;
                    currentIndex++;
                }
                else if (type == "Pages")
                {
                    var count = kidDict.GetInt("Count") ?? 0;
                    if (index < currentIndex + count)
                    {
                        var subKids = kidDict.GetArray("Kids");
                        if (subKids != null)
                            return GetPageRecursive(subKids, index - currentIndex);
                    }
                    currentIndex += count;
                }
            }

            return null;
        }

        /// <summary>
        /// Gets the Info dictionary.
        /// </summary>
        public Metadata? GetMetadata()
        {
            var infoRef = _xref.Info;
            if (infoRef == null)
                return null;

            var info = ResolveReference(infoRef) as PdfDictionary;
            if (info == null)
                return null;

            return Metadata.FromDictionary(info);
        }

        /// <summary>
        /// Gets a resolved value, following references if needed.
        /// </summary>
        public PdfObject Resolve(PdfObject obj)
        {
            while (obj is PdfReference reference)
            {
                obj = ResolveReference(reference);
            }
            return obj;
        }

        /// <summary>
        /// Checks if the document has an AcroForm.
        /// </summary>
        public bool HasForm()
        {
            var catalog = GetCatalog();
            return catalog.Has("AcroForm");
        }

        /// <summary>
        /// Gets the AcroForm dictionary.
        /// </summary>
        public PdfDictionary? GetAcroForm()
        {
            var catalog = GetCatalog();
            var acroFormObj = catalog.Get("AcroForm");

            if (acroFormObj == null)
                return null;

            return Resolve(acroFormObj) as PdfDictionary;
        }

        private string ParseHeader()
        {
            // PDF header is %PDF-X.Y
            if (_data.Length < 8)
                throw new Exception.ParserException("File too small to be a valid PDF");

            if (_data[0] != '%' || _data[1] != 'P' || _data[2] != 'D' || _data[3] != 'F' || _data[4] != '-')
                throw new Exception.ParserException("Invalid PDF header");

            var sb = new StringBuilder();
            for (var i = 5; i < Math.Min(_data.Length, 10); i++)
            {
                var b = _data[i];
                if (b == '\r' || b == '\n' || b == ' ')
                    break;
                sb.Append((char)b);
            }

            var version = sb.ToString();
            if (version.Length < 3 || version[1] != '.')
                throw new Exception.ParserException($"Invalid PDF version: {version}");

            return version;
        }

        private PdfObject ParseObjectAt(long offset)
        {
            _lexer.Seek((int)offset);
            var parser = new ObjectParser(_lexer);
            var (objNum, gen, obj) = parser.ParseIndirectObject();
            return obj;
        }

        private PdfObject GetObjectFromStream(int streamObjNum, int streamIndex)
        {
            // Get the object stream
            var streamObj = GetObject(streamObjNum) as PdfStream;
            if (streamObj == null)
                throw new Exception.ParserException($"Object stream {streamObjNum} not found or invalid");

            var n = streamObj.GetInt("N") ?? 0; // Number of objects
            var first = streamObj.GetInt("First") ?? 0; // Offset of first object

            // Decode stream
            var data = streamObj.GetDecodedData();

            // Parse the index (pairs of objNum, offset)
            var indexLexer = new Lexer(data);
            var offsets = new List<(int objNum, int offset)>();

            for (var i = 0; i < n; i++)
            {
                var numToken = indexLexer.NextToken();
                var offsetToken = indexLexer.NextToken();

                if (numToken.Type != TokenType.Integer || offsetToken.Type != TokenType.Integer)
                    throw new Exception.ParserException("Invalid object stream index");

                offsets.Add(((int)(long)numToken.Value!, (int)(long)offsetToken.Value!));
            }

            // Get the object at the specified index
            var (_, objOffset) = offsets[streamIndex];
            var objectData = new byte[data.Length - first];
            Array.Copy(data, first, objectData, 0, objectData.Length);

            var objLexer = new Lexer(objectData);
            objLexer.Seek(objOffset);
            var objParser = new ObjectParser(objLexer);

            return objParser.Parse();
        }
    }
}
