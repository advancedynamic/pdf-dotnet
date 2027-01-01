using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PdfLib.Exception;
using PdfLib.Extraction;

namespace PdfLib.Conversion
{
    /// <summary>The input of the converters that read PDF files.</summary>
    internal static class PdfPages
    {
        public static byte[] ReadFile(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("PDF file not found", path);

            return File.ReadAllBytes(path);
        }

        public static TextExtractor Open(byte[] pdf, string? password)
        {
            if (pdf == null || pdf.Length == 0)
                throw new ArgumentException("PDF content cannot be empty", nameof(pdf));

            return TextExtractor.FromBytes(pdf, password);
        }

        /// <summary>Gets the 0-based indexes of the pages to convert.</summary>
        /// <param name="extractor">The document.</param>
        /// <param name="pages">Numbers that start at 1, or null for all pages.</param>
        public static IEnumerable<int> Select(TextExtractor extractor, IReadOnlyCollection<int>? pages)
        {
            var count = extractor.GetPageCount();
            if (count < 1)
                throw ParserException.CorruptedFile("The document has no pages");

            return pages == null
                ? Enumerable.Range(0, count)
                : pages.Where(page => page >= 1 && page <= count).Select(page => page - 1);
        }
    }
}
