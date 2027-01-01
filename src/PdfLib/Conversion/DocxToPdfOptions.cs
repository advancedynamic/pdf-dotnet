using System.Collections.Generic;
using PdfLib.Page;

namespace PdfLib.Conversion
{
    /// <summary>Options for the conversion from DOCX to PDF.</summary>
    public sealed class DocxToPdfOptions
    {
        /// <summary>Gets or sets the page size. The default is A4. The size in the document is not used.</summary>
        public PageSize? PageSize { get; set; }

        /// <summary>Gets or sets whether the pages are wider than high.</summary>
        public bool Landscape { get; set; }

        /// <summary>Gets or sets the left margin in points.</summary>
        public double MarginLeft { get; set; } = 72;

        /// <summary>Gets or sets the right margin in points.</summary>
        public double MarginRight { get; set; } = 72;

        /// <summary>Gets or sets the top margin in points.</summary>
        public double MarginTop { get; set; } = 72;

        /// <summary>Gets or sets the bottom margin in points.</summary>
        public double MarginBottom { get; set; } = 72;

        /// <summary>Gets or sets the font of text for which the document does not choose one.</summary>
        public string DefaultFontFamily { get; set; } = "Helvetica";

        /// <summary>Gets or sets the font size in points of text for which the document does not choose one.</summary>
        public double DefaultFontSize { get; set; } = 11;

        /// <summary>
        /// Gets or sets the pages of the result to keep, starting at 1. Pages that do not exist are left out. The default is
        /// all pages.
        /// </summary>
        public IReadOnlyCollection<int>? Pages { get; set; }

        /// <summary>Gets or sets the limits for the size of the file and the result.</summary>
        public OfficeLimits Limits { get; set; } = new OfficeLimits();

        /// <summary>Gets or sets the PDF version.</summary>
        public string PdfVersion { get; set; } = "1.4";
    }
}
