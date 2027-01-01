using System.Collections.Generic;

namespace PdfLib.Conversion
{
    /// <summary>Options for the conversion from PDF to XLSX.</summary>
    public sealed class PdfToXlsxOptions
    {
        /// <summary>Gets or sets the title in the properties of the workbook.</summary>
        public string? Title { get; set; }

        /// <summary>Gets or sets the author in the properties of the workbook.</summary>
        public string? Author { get; set; }

        /// <summary>Gets or sets the name of the sheet, if all pages go to the same sheet.</summary>
        public string SheetName { get; set; } = "Sheet1";

        /// <summary>Gets or sets whether each page gets a sheet of its own.</summary>
        public bool SheetPerPage { get; set; }

        /// <summary>Gets or sets whether the cells of tables go into columns. Otherwise every line is one cell.</summary>
        public bool DetectTables { get; set; } = true;

        /// <summary>
        /// Gets or sets the distance in points that separates two cells of a row. By default it is the font size.
        /// </summary>
        public double? ColumnTolerance { get; set; }

        /// <summary>
        /// Gets or sets the largest difference in height within a row in points. By default it is a part of the font size.
        /// </summary>
        public double? RowTolerance { get; set; }

        /// <summary>
        /// Gets or sets the pages to convert, starting at 1. Pages that do not exist are left out. The default is all pages.
        /// </summary>
        public IReadOnlyCollection<int>? Pages { get; set; }

        /// <summary>Gets or sets the user or the owner password of an encrypted document.</summary>
        public string? Password { get; set; }
    }
}
