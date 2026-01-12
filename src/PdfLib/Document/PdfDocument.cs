using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using PdfLib.Page;
using PdfLib.Parser.Objects;

namespace PdfLib.Document
{
    /// <summary>
    /// Represents a PDF document.
    /// This is the main entry point for creating and manipulating PDFs.
    /// </summary>
    public sealed class PdfDocument
    {
        private readonly List<Page.Page> _pages;
        private readonly Metadata _metadata;
        private string _version;

        /// <summary>
        /// Gets the document metadata.
        /// </summary>
        public Metadata Metadata => _metadata;

        /// <summary>
        /// Gets the document metadata (method form).
        /// </summary>
        public Metadata GetMetadata() => _metadata;

        /// <summary>
        /// Gets or sets the PDF version.
        /// </summary>
        public string Version
        {
            get => _version;
            set
            {
                if (!IsValidVersion(value))
                    throw new ArgumentException($"Invalid PDF version: {value}");
                _version = value;
            }
        }

        /// <summary>
        /// Gets the number of pages.
        /// </summary>
        public int PageCount => _pages.Count;

        /// <summary>
        /// Gets a page by index (0-based).
        /// </summary>
        public Page.Page this[int index] => _pages[index];

        /// <summary>
        /// Creates a new PDF document.
        /// </summary>
        public PdfDocument()
        {
            _pages = new List<Page.Page>();
            _metadata = new Metadata();
            _version = "1.4";
        }

        /// <summary>
        /// Creates a new PDF document (factory method).
        /// </summary>
        public static PdfDocument Create() => new PdfDocument();

        /// <summary>
        /// Sets the document title.
        /// </summary>
        public PdfDocument SetTitle(string title)
        {
            _metadata.Title = title;
            return this;
        }

        /// <summary>
        /// Sets the document author.
        /// </summary>
        public PdfDocument SetAuthor(string author)
        {
            _metadata.Author = author;
            return this;
        }

        /// <summary>
        /// Sets the document subject.
        /// </summary>
        public PdfDocument SetSubject(string subject)
        {
            _metadata.Subject = subject;
            return this;
        }

        /// <summary>
        /// Sets the document keywords.
        /// </summary>
        public PdfDocument SetKeywords(string keywords)
        {
            _metadata.Keywords = keywords;
            return this;
        }

        /// <summary>
        /// Sets the document creator.
        /// </summary>
        public PdfDocument SetCreator(string creator)
        {
            _metadata.Creator = creator;
            return this;
        }

        /// <summary>
        /// Sets the PDF version.
        /// </summary>
        public PdfDocument SetVersion(string version)
        {
            Version = version;
            return this;
        }

        /// <summary>
        /// Adds a new page with the specified size.
        /// </summary>
        public PdfDocument AddPage(PageSize size)
        {
            _pages.Add(new Page.Page(size));
            return this;
        }

        /// <summary>
        /// Adds a new A4 page.
        /// </summary>
        public PdfDocument AddPage()
        {
            return AddPage(PageSize.A4());
        }

        /// <summary>
        /// Adds an existing page object.
        /// </summary>
        public PdfDocument AddPageObject(Page.Page page)
        {
            _pages.Add(page);
            return this;
        }

        /// <summary>
        /// Gets the current (last) page.
        /// </summary>
        public Page.Page CurrentPage
        {
            get
            {
                if (_pages.Count == 0)
                    throw new InvalidOperationException("No pages in document.");
                return _pages[_pages.Count - 1];
            }
        }

        /// <summary>
        /// Gets a page by index (1-based for PDF compatibility).
        /// </summary>
        public Page.Page GetPage(int pageNumber)
        {
            if (pageNumber < 1 || pageNumber > _pages.Count)
                throw new ArgumentOutOfRangeException(nameof(pageNumber));
            return _pages[pageNumber - 1];
        }

        /// <summary>
        /// Gets all pages.
        /// </summary>
        public IReadOnlyList<Page.Page> Pages => _pages.AsReadOnly();

        /// <summary>
        /// Renders the document to a byte array.
        /// </summary>
        public byte[] Render()
        {
            using (var stream = new MemoryStream())
            {
                WriteTo(stream);
                return stream.ToArray();
            }
        }

        /// <summary>
        /// Saves the document to a file.
        /// </summary>
        public void Save(string path)
        {
            File.WriteAllBytes(path, Render());
        }

        /// <summary>
        /// Writes the document to a stream.
        /// </summary>
        public void WriteTo(Stream stream)
        {
            using (var writer = new StreamWriter(stream, Encoding.GetEncoding("ISO-8859-1"), 4096, true))
            {
                // Use dictionary to track offsets by object number, not write order
                var objectOffsets = new Dictionary<int, long>();
                var nextObjNum = 1;

                // Write header
                writer.Write($"%PDF-{_version}\n");
                writer.Write("%\xE2\xE3\xCF\xD3\n"); // Binary marker
                writer.Flush();

                // Object 1: Catalog
                var catalogObjNum = nextObjNum++;
                objectOffsets[catalogObjNum] = stream.Position;
                var pagesObjNum = nextObjNum; // Will be written next
                writer.Write($"{catalogObjNum} 0 obj\n");
                writer.Write($"<</Type /Catalog /Pages {pagesObjNum} 0 R>>\n");
                writer.Write("endobj\n");
                writer.Flush();

                // Object 2: Pages
                var pagesStartObjNum = nextObjNum++;
                objectOffsets[pagesStartObjNum] = stream.Position;
                var pageObjNums = new List<int>();

                // Reserve object numbers for pages and their content streams
                for (int i = 0; i < _pages.Count; i++)
                {
                    pageObjNums.Add(nextObjNum);
                    nextObjNum += 2; // One for page, one for content stream
                }

                // Write Pages object
                var kidsArray = new StringBuilder();
                foreach (var pageObjNum in pageObjNums)
                {
                    if (kidsArray.Length > 0) kidsArray.Append(" ");
                    kidsArray.Append($"{pageObjNum} 0 R");
                }

                writer.Write($"{pagesStartObjNum} 0 obj\n");
                writer.Write($"<</Type /Pages /Kids [{kidsArray}] /Count {_pages.Count}>>\n");
                writer.Write("endobj\n");
                writer.Flush();

                // Write font resources (shared)
                var fontObjNum = nextObjNum++;
                objectOffsets[fontObjNum] = stream.Position;
                writer.Write($"{fontObjNum} 0 obj\n");
                writer.Write("<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>\n");
                writer.Write("endobj\n");
                writer.Flush();

                // Write each page and its content stream
                for (int i = 0; i < _pages.Count; i++)
                {
                    var page = _pages[i];
                    var pageObjNum = pageObjNums[i];
                    var contentObjNum = pageObjNum + 1;

                    // Write content stream first
                    var content = page.GetContentStream();
                    var contentBytes = Encoding.GetEncoding("ISO-8859-1").GetBytes(content);

                    objectOffsets[contentObjNum] = stream.Position;
                    writer.Write($"{contentObjNum} 0 obj\n");
                    writer.Write($"<</Length {contentBytes.Length}>>\n");
                    writer.Write("stream\n");
                    writer.Flush();
                    stream.Write(contentBytes, 0, contentBytes.Length);
                    writer.Write("\nendstream\n");
                    writer.Write("endobj\n");
                    writer.Flush();

                    // Write page object
                    objectOffsets[pageObjNum] = stream.Position;
                    var mediaBox = string.Format(CultureInfo.InvariantCulture, "[0 0 {0:F2} {1:F2}]", page.Width, page.Height);
                    writer.Write($"{pageObjNum} 0 obj\n");
                    writer.Write($"<</Type /Page /Parent {pagesStartObjNum} 0 R /MediaBox {mediaBox} ");
                    writer.Write($"/Contents {contentObjNum} 0 R ");
                    writer.Write($"/Resources <</Font <</F1 {fontObjNum} 0 R>>>>");

                    if (page.Rotation != 0)
                        writer.Write($" /Rotate {page.Rotation}");

                    writer.Write(">>\n");
                    writer.Write("endobj\n");
                    writer.Flush();
                }

                // Write Info dictionary
                var infoObjNum = nextObjNum++;
                objectOffsets[infoObjNum] = stream.Position;
                writer.Write($"{infoObjNum} 0 obj\n");
                writer.Write(_metadata.ToDictionary().ToPdfString() + "\n");
                writer.Write("endobj\n");
                writer.Flush();

                // Write xref table
                var xrefOffset = stream.Position;
                var totalObjects = nextObjNum;
                writer.Write("xref\n");
                writer.Write($"0 {totalObjects}\n");
                writer.Write("0000000000 65535 f \n"); // Free entry

                // Write xref entries in object number order (1, 2, 3, ...)
                for (int objNum = 1; objNum < totalObjects; objNum++)
                {
                    if (objectOffsets.TryGetValue(objNum, out var offset))
                    {
                        writer.Write($"{offset:D10} 00000 n \n");
                    }
                    else
                    {
                        // Should not happen, but handle gracefully
                        writer.Write("0000000000 65535 f \n");
                    }
                }

                // Write trailer
                writer.Write("trailer\n");
                writer.Write($"<</Size {totalObjects} /Root {catalogObjNum} 0 R /Info {infoObjNum} 0 R>>\n");
                writer.Write("startxref\n");
                writer.Write($"{xrefOffset}\n");
                writer.Write("%%EOF\n");
            }
        }

        private static bool IsValidVersion(string version)
        {
            var validVersions = new[] { "1.0", "1.1", "1.2", "1.3", "1.4", "1.5", "1.6", "1.7", "2.0" };
            return Array.IndexOf(validVersions, version) >= 0;
        }
    }
}
