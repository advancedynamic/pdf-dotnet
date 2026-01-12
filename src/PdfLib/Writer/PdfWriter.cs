using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PdfLib.Document;
using PdfLib.Page;
using PdfLib.Parser.Objects;

namespace PdfLib.Writer
{
    /// <summary>
    /// Main PDF writer facade for creating PDF files.
    /// </summary>
    public sealed class PdfWriter
    {
        private readonly Stream _stream;
        private readonly ObjectWriter _objectWriter;
        private readonly XrefWriter _xrefWriter;
        private readonly Dictionary<int, long> _objectOffsets;
        private int _nextObjectNumber;
        private bool _useXrefStream;
        private string _version;

        /// <summary>
        /// Gets or sets whether to use xref streams (PDF 1.5+).
        /// </summary>
        public bool UseXrefStream
        {
            get => _useXrefStream;
            set => _useXrefStream = value;
        }

        /// <summary>
        /// Gets or sets the PDF version.
        /// </summary>
        public string Version
        {
            get => _version;
            set => _version = value;
        }

        /// <summary>
        /// Creates a PDF writer for the given stream.
        /// </summary>
        public PdfWriter(Stream stream)
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
            _objectWriter = new ObjectWriter(stream);
            _xrefWriter = new XrefWriter();
            _objectOffsets = new Dictionary<int, long>();
            _nextObjectNumber = 1;
            _useXrefStream = false;
            _version = "1.4";
        }

        /// <summary>
        /// Creates a PDF file from a document.
        /// </summary>
        public static void WriteToFile(string path, PdfDocument document)
        {
            using (var stream = File.Create(path))
            {
                var writer = new PdfWriter(stream);
                writer.Write(document);
            }
        }

        /// <summary>
        /// Creates PDF bytes from a document.
        /// </summary>
        public static byte[] WriteToBytes(PdfDocument document)
        {
            using (var stream = new MemoryStream())
            {
                var writer = new PdfWriter(stream);
                writer.Write(document);
                return stream.ToArray();
            }
        }

        /// <summary>
        /// Writes a complete PDF document.
        /// </summary>
        public void Write(PdfDocument document)
        {
            // Determine version based on features used
            if (_useXrefStream && CompareVersions(_version, "1.5") < 0)
            {
                _version = "1.5";
            }

            // Write header
            WriteHeader();

            // Add free entry for object 0
            _xrefWriter.AddFreeEntry();

            // Build document structure
            var catalogRef = AllocateObject();
            var pagesRef = AllocateObject();
            PdfReference? infoRef = null;

            // Write Info dictionary if metadata exists
            var metadata = document.GetMetadata();
            if (metadata != null && !metadata.IsEmpty)
            {
                infoRef = AllocateObject();
                WriteObject(infoRef.ObjectNumber, metadata.ToDictionary());
            }

            // Write pages
            var pageRefs = new List<PdfReference>();
            foreach (var page in document.Pages)
            {
                var pageRef = WritePageObject(page, pagesRef);
                pageRefs.Add(pageRef);
            }

            // Write Pages dictionary
            var pagesDict = new PdfDictionary();
            pagesDict.Set("Type", PdfName.Create("Pages"));
            var kidsArray = new PdfArray();
            foreach (var pageRef in pageRefs)
            {
                kidsArray.Add(pageRef);
            }
            pagesDict.Set("Kids", kidsArray);
            pagesDict.Set("Count", PdfNumber.Int(pageRefs.Count));
            WriteObject(pagesRef.ObjectNumber, pagesDict);

            // Write Catalog
            var catalogDict = new PdfDictionary();
            catalogDict.Set("Type", PdfName.Create("Catalog"));
            catalogDict.Set("Pages", pagesRef);
            WriteObject(catalogRef.ObjectNumber, catalogDict);

            // Build trailer dictionary
            var trailer = new PdfDictionary();
            trailer.Set("Size", PdfNumber.Int(_nextObjectNumber));
            trailer.Set("Root", catalogRef);
            if (infoRef != null)
            {
                trailer.Set("Info", infoRef);
            }

            // Generate document ID
            var id = GenerateDocumentId();
            trailer.Set("ID", new PdfArray(new PdfObject[] { id, id }));

            // Write xref and trailer
            if (_useXrefStream)
            {
                var xrefObjNum = _nextObjectNumber++;
                _xrefWriter.AddEntry(xrefObjNum, 0, _stream.Position);
                _xrefWriter.WriteXrefStream(_stream, trailer, xrefObjNum);
            }
            else
            {
                _xrefWriter.WriteTraditionalXref(_stream, trailer);
            }
        }

        /// <summary>
        /// Writes raw PDF objects for incremental updates.
        /// </summary>
        public void WriteIncremental(byte[] originalPdf, PdfDictionary originalTrailer,
            Dictionary<int, PdfObject> modifiedObjects)
        {
            // Copy original PDF
            _stream.Write(originalPdf, 0, originalPdf.Length);
            var appendOffset = _stream.Position;

            // Write modified objects
            foreach (var kvp in modifiedObjects)
            {
                _xrefWriter.AddEntry(kvp.Key, 0, _stream.Position);
                _objectWriter.WriteIndirectObject(kvp.Key, 0, kvp.Value);
                _objectWriter.WriteLine();
            }

            // Build new trailer
            var trailer = new PdfDictionary();
            foreach (var entry in originalTrailer)
            {
                trailer.Set(entry.Key, entry.Value);
            }

            // Find the startxref position in original
            var prevXref = FindStartXref(originalPdf);
            trailer.Set("Prev", PdfNumber.Int(prevXref));

            // Update Size if we added new objects
            var maxObjNum = 0;
            foreach (var objNum in modifiedObjects.Keys)
            {
                if (objNum > maxObjNum) maxObjNum = objNum;
            }
            var currentSize = originalTrailer.GetInt("Size") ?? 0;
            if (maxObjNum >= currentSize)
            {
                trailer.Set("Size", PdfNumber.Int(maxObjNum + 1));
            }

            // Write xref
            _xrefWriter.WriteTraditionalXref(_stream, trailer);
        }

        /// <summary>
        /// Allocates a new object number.
        /// </summary>
        public PdfReference AllocateObject()
        {
            return new PdfReference(_nextObjectNumber++, 0);
        }

        /// <summary>
        /// Writes an indirect object.
        /// </summary>
        public void WriteObject(int objectNumber, PdfObject obj)
        {
            var offset = _stream.Position;
            _objectOffsets[objectNumber] = offset;
            _xrefWriter.AddEntry(objectNumber, 0, offset);
            _objectWriter.WriteIndirectObject(objectNumber, 0, obj);
            _objectWriter.WriteLine();
        }

        private void WriteHeader()
        {
            var header = $"%PDF-{_version}\n";
            var bytes = Encoding.GetEncoding("ISO-8859-1").GetBytes(header);
            _stream.Write(bytes, 0, bytes.Length);

            // Binary marker (helps identify as binary file)
            var binaryMarker = new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' };
            _stream.Write(binaryMarker, 0, binaryMarker.Length);
        }

        private PdfReference WritePageObject(Page.Page page, PdfReference parentRef)
        {
            var pageRef = AllocateObject();
            var pageDict = new PdfDictionary();

            pageDict.Set("Type", PdfName.Create("Page"));
            pageDict.Set("Parent", parentRef);
            pageDict.Set("MediaBox", page.MediaBox.ToArray());

            if (page.CropBox != null)
            {
                pageDict.Set("CropBox", page.CropBox.ToArray());
            }

            if (page.BleedBox != null)
            {
                pageDict.Set("BleedBox", page.BleedBox.ToArray());
            }

            if (page.TrimBox != null)
            {
                pageDict.Set("TrimBox", page.TrimBox.ToArray());
            }

            if (page.ArtBox != null)
            {
                pageDict.Set("ArtBox", page.ArtBox.ToArray());
            }

            if (page.Rotation != 0)
            {
                pageDict.Set("Rotate", PdfNumber.Int(page.Rotation));
            }

            // Write page content if any
            var content = page.GetContent();
            if (!string.IsNullOrEmpty(content))
            {
                var contentRef = WriteContentStream(content);
                pageDict.Set("Contents", contentRef);
            }

            // Resources dictionary
            var resources = new PdfDictionary();
            pageDict.Set("Resources", resources);

            WriteObject(pageRef.ObjectNumber, pageDict);
            return pageRef;
        }

        private PdfReference WriteContentStream(string content)
        {
            var contentRef = AllocateObject();
            var data = Encoding.GetEncoding("ISO-8859-1").GetBytes(content);

            PdfStream stream;
            if (data.Length > 100)
            {
                // Compress larger content
                var compressed = StreamWriter.FlateEncode(data);
                stream = new PdfStream(new PdfDictionary(), compressed, true);
                stream.Set("Filter", PdfName.Create("FlateDecode"));
            }
            else
            {
                stream = new PdfStream(new PdfDictionary(), data, true);
            }

            WriteObject(contentRef.ObjectNumber, stream);
            return contentRef;
        }

        private PdfString GenerateDocumentId()
        {
            var random = new byte[16];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                rng.GetBytes(random);
            }
            return PdfString.FromBytes(random, true);
        }

        private static long FindStartXref(byte[] data)
        {
            var pattern = Encoding.ASCII.GetBytes("startxref");
            for (var i = data.Length - pattern.Length - 20; i >= Math.Max(0, data.Length - 1024); i--)
            {
                var match = true;
                for (var j = 0; j < pattern.Length && match; j++)
                {
                    if (data[i + j] != pattern[j])
                        match = false;
                }

                if (match)
                {
                    // Find the offset number after startxref
                    var start = i + pattern.Length;
                    while (start < data.Length && (data[start] == '\r' || data[start] == '\n' || data[start] == ' '))
                        start++;

                    var sb = new StringBuilder();
                    while (start < data.Length && data[start] >= '0' && data[start] <= '9')
                    {
                        sb.Append((char)data[start++]);
                    }

                    if (sb.Length > 0)
                    {
                        return long.Parse(sb.ToString());
                    }
                }
            }

            return 0;
        }

        private static int CompareVersions(string v1, string v2)
        {
            var parts1 = v1.Split('.');
            var parts2 = v2.Split('.');

            var major1 = int.Parse(parts1[0]);
            var major2 = int.Parse(parts2[0]);
            if (major1 != major2) return major1.CompareTo(major2);

            var minor1 = parts1.Length > 1 ? int.Parse(parts1[1]) : 0;
            var minor2 = parts2.Length > 1 ? int.Parse(parts2[1]) : 0;
            return minor1.CompareTo(minor2);
        }
    }
}
