using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Document;
using PdfLib.Html;
using PdfLib.Page;

namespace PdfLib.Conversion
{
    /// <summary>
    /// Converts DOCX files to PDF. Text, lists, tables, text boxes and JPEG and PNG pictures are converted. The page size and
    /// margins are those of the options, not those of the document. Headers, footers, notes, comments, deleted text, charts
    /// and columns are left out. Files that exceed <see cref="OfficeLimits"/> or have a DTD are refused.
    /// </summary>
    public sealed class DocxToPdfConverter : OfficeConverter
    {
        private readonly DocxToPdfOptions _options;

        /// <summary>Creates a converter with the default options.</summary>
        public DocxToPdfConverter() : this(new DocxToPdfOptions())
        {
        }

        /// <summary>Creates a converter.</summary>
        public DocxToPdfConverter(DocxToPdfOptions options) : base("DOCX")
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        private protected override OfficeLimits Limits => _options.Limits;

        private protected override string PdfVersion => _options.PdfVersion;

        private protected override PdfDocument Convert(OfficeFileReader file, List<string> warnings)
        {
            var size = _options.PageSize ?? PageSize.A4();
            size = _options.Landscape ? size.Landscape() : size;
            var reader = new DocxReader(file, _options.Limits);
            var engine = new LayoutEngine(size, _options.MarginTop, _options.MarginRight, _options.MarginBottom, _options.MarginLeft)
            {
                DefaultFontFamily = _options.DefaultFontFamily,
                DefaultFontSize = _options.DefaultFontSize,
                Fonts = Fonts,
                MaxPages = _options.Limits.MaxPages,
                ImageLoader = reader.LoadImage,
            };

            var pages = engine.Layout(reader.Read());
            AddMissing(warnings, engine.MissingCharacters);
            if (_options.Pages != null)
            {
                pages = pages.Where(page => _options.Pages.Contains(page.Number)).ToList();
                if (pages.Count == 0)
                    throw new ArgumentException("The document has none of the selected pages");
            }

            return new LayoutRenderer(false, null).Render(pages, size);
        }
    }
}
