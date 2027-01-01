namespace PdfLib.Conversion
{
    /// <summary>
    /// Limits for Office files, which can be far larger than their ZIP archive. A file that exceeds a limit is refused with a
    /// <see cref="Exception.ConversionException"/>. Raise a limit only for files from a trusted source. Files close to the
    /// limits need several hundred MB of memory.
    /// </summary>
    public sealed class OfficeLimits
    {
        /// <summary>Gets or sets the number of files in the archive.</summary>
        public int MaxEntries { get; set; } = 10_000;

        /// <summary>Gets or sets the uncompressed size of one file in bytes.</summary>
        public int MaxEntryBytes { get; set; } = 50_000_000;

        /// <summary>Gets or sets the uncompressed size of all files that are read, in bytes.</summary>
        public int MaxTotalBytes { get; set; } = 150_000_000;

        /// <summary>Gets or sets the number of elements, attributes and texts in one XML file.</summary>
        public int MaxXmlNodes { get; set; } = 500_000;

        /// <summary>Gets or sets the number of cells with content in a workbook.</summary>
        public int MaxCells { get; set; } = 100_000;

        /// <summary>
        /// Gets or sets the number of characters in all cells, slides or paragraphs. Repeated text counts each time.
        /// </summary>
        public int MaxTextLength { get; set; } = 10_000_000;

        /// <summary>Gets or sets the number of pages of the PDF file.</summary>
        public int MaxPages { get; set; } = 2000;
    }
}
