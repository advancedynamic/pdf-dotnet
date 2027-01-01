using System.Collections.Generic;
using PdfLib.Page;

namespace PdfLib.Conversion
{
    /// <summary>Options for the conversion from PDF to DOCX.</summary>
    public sealed class PdfToDocxOptions
    {
        /// <summary>Gets or sets the title in the properties of the document.</summary>
        public string? Title { get; set; }

        /// <summary>Gets or sets the author in the properties of the document.</summary>
        public string? Author { get; set; }

        /// <summary>Gets or sets the page size. The default is A4.</summary>
        public PageSize PageSize { get; set; } = PageSize.A4();

        /// <summary>Gets or sets the font of the whole text.</summary>
        public string FontName { get; set; } = "Arial";

        /// <summary>Gets or sets the default font size in points. The text itself keeps its size.</summary>
        public double FontSize { get; set; } = 12;

        /// <summary>
        /// Gets or sets whether the line breaks, indentation and gaps of the PDF are kept, instead of joining lines to
        /// paragraphs.
        /// </summary>
        public bool PreserveLayout { get; set; }

        /// <summary>Gets or sets whether text in common columns becomes a table.</summary>
        public bool DetectTables { get; set; } = true;

        /// <summary>
        /// Gets or sets the pages to convert, starting at 1. Pages that do not exist are left out. The default is all pages.
        /// </summary>
        public IReadOnlyCollection<int>? Pages { get; set; }

        /// <summary>Gets or sets the user or the owner password of an encrypted document.</summary>
        public string? Password { get; set; }
    }
}
