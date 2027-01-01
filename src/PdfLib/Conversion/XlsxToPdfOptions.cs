using System.Collections.Generic;
using PdfLib.Page;

namespace PdfLib.Conversion
{
    /// <summary>Options for the conversion from XLSX to PDF.</summary>
    public sealed class XlsxToPdfOptions
    {
        /// <summary>Gets or sets the page size. The default is A4.</summary>
        public PageSize? PageSize { get; set; }

        /// <summary>Gets or sets whether the pages are wider than high.</summary>
        public bool Landscape { get; set; } = true;

        /// <summary>Gets or sets the left margin in points.</summary>
        public double MarginLeft { get; set; } = 50;

        /// <summary>Gets or sets the right margin in points.</summary>
        public double MarginRight { get; set; } = 50;

        /// <summary>Gets or sets the top margin in points.</summary>
        public double MarginTop { get; set; } = 50;

        /// <summary>Gets or sets the bottom margin in points.</summary>
        public double MarginBottom { get; set; } = 50;

        /// <summary>Gets or sets the font.</summary>
        public string DefaultFontFamily { get; set; } = "Helvetica";

        /// <summary>Gets or sets the font size in points.</summary>
        public double DefaultFontSize { get; set; } = 9;

        /// <summary>Gets or sets whether the cells have borders.</summary>
        public bool DrawGridLines { get; set; } = true;

        /// <summary>Gets or sets whether the letters of the columns and the numbers of the rows are shown.</summary>
        public bool ShowHeaders { get; set; }

        /// <summary>
        /// Gets or sets whether each sheet starts on a new page. Otherwise a sheet follows the one before on the same page if
        /// there is space for its name and first rows.
        /// </summary>
        public bool SheetPerPage { get; set; } = true;

        /// <summary>
        /// Gets or sets the sheets to convert, starting at 1. Sheets that do not exist are left out. The default is all sheets.
        /// </summary>
        public IReadOnlyCollection<int>? Sheets { get; set; }

        /// <summary>Gets or sets the limits for the size of the file and the result.</summary>
        public OfficeLimits Limits { get; set; } = new OfficeLimits();

        /// <summary>Gets or sets the PDF version.</summary>
        public string PdfVersion { get; set; } = "1.4";
    }
}
