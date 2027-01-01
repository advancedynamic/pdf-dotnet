using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PdfLib.Archive;
using PdfLib.Form;
using PdfLib.Page;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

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
        private readonly List<Attachment> _attachments = new List<Attachment>();
        private AcroForm? _form;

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
        /// Gets or sets the part of PDF/A that the document is written as, or null for an ordinary PDF.
        /// </summary>
        public PdfAConformance? PdfA { get; set; }

        /// <summary>
        /// Writes the document as PDF/A, or as an ordinary PDF if null is given.
        /// </summary>
        /// <remarks>
        /// The output gets XMP metadata with the same values as the document metadata, and an sRGB output intent. Anything
        /// that PDF/A does not allow makes rendering throw a <see cref="PdfAException"/>, most notably fonts that are not
        /// embedded: use FontFactory.FromFile() instead of the standard fonts. Form fields and CMYK colors are not supported
        /// in this mode.
        /// </remarks>
        public PdfDocument SetPdfA(PdfAConformance? conformance)
        {
            PdfA = conformance;
            return this;
        }

        /// <summary>
        /// Gets the attached files.
        /// </summary>
        public IReadOnlyList<Attachment> Attachments => _attachments.AsReadOnly();

        /// <summary>
        /// Attaches a file to the document. In PDF/A this needs <see cref="PdfAConformance.PdfA3b"/>.
        /// </summary>
        public PdfDocument AttachFile(Attachment attachment)
        {
            if (attachment == null)
                throw new ArgumentNullException(nameof(attachment));
            foreach (var existing in _attachments)
            {
                if (existing.Name == attachment.Name)
                    throw new ArgumentException("There is an attachment named " + attachment.Name + " already", nameof(attachment));
            }

            _attachments.Add(attachment);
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
        /// Gets the form of the document. Fields name their page by its number, starting with 1.
        /// </summary>
        public AcroForm Form => _form ??= new AcroForm();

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
            if (PdfA != null && _pages.Count == 0)
                throw new PdfAException("A PDF/A document needs at least one page");
            if (PdfA == PdfAConformance.PdfA2b && _attachments.Count > 0)
                throw new PdfAException("PDF/A-2 cannot have attachments; use PdfAConformance.PdfA3b");

            var writer = new PdfWriter { Version = _version };
            writer.Root = writer.ReserveObject();
            var pages = writer.ReserveObject();
            var catalog = new PdfDictionary();
            catalog.Set("Type", PdfName.Create("Catalog"));
            catalog.Set("Pages", pages);
            writer.SetObject(writer.Root, catalog);

            var kids = new PdfArray();
            var references = new List<PdfReference>();
            var resources = new Page.PageResourceWriter(writer, omitUnusedFonts: PdfA != null);
            foreach (var page in _pages)
            {
                var reference = page.WriteTo(writer, pages, resources);
                kids.Add(reference);
                references.Add(reference);
            }

            if (_form != null && _form.Fields.Count > 0)
                catalog.Set("AcroForm", FormWriter.Write(writer, _form, references));

            var tree = new PdfDictionary();
            tree.Set("Type", PdfName.Create("Pages"));
            tree.Set("Kids", kids);
            tree.Set("Count", PdfNumber.Int(kids.Count));
            writer.SetObject(pages, tree);

            if (_attachments.Count > 0)
                AttachmentWriter.Write(writer, _attachments);
            if (PdfA is { } conformance)
                PdfAOutput.Write(writer, catalog, conformance, _metadata);

            writer.Info = writer.AddObject(_metadata.ToDictionary());
            if (PdfA != null)
                new PdfAChecker(writer).Check();
            writer.Write(stream);
        }

        private static bool IsValidVersion(string version)
        {
            var validVersions = new[] { "1.0", "1.1", "1.2", "1.3", "1.4", "1.5", "1.6", "1.7", "2.0" };
            return Array.IndexOf(validVersions, version) >= 0;
        }
    }
}
