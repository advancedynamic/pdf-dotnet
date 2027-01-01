using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PdfLib.Extraction;

namespace PdfLib.Conversion
{
    /// <summary>
    /// Converts the tables and the text of PDF documents to XLSX. Rows and columns are found from the positions of the text.
    /// Plain numbers become numbers. All other text stays text, also if it starts with "=", so a document can not place
    /// formulas in the workbook.
    /// </summary>
    public sealed class PdfToXlsxConverter
    {
        /// <summary>
        /// Numbers that Excel shows in the same way. Leading zeros, a plus sign, an exponent and trailing zeros would be lost.
        /// </summary>
        private static readonly Regex PlainNumber = new Regex(@"^(?!-0\z)-?(0|[1-9][0-9]*)(\.[0-9]*[1-9])?\z");

        /// <summary>Amounts such as "10.50" keep their last digit through the number format.</summary>
        private static readonly Regex Amount = new Regex(@"^(?!-0\.00)-?(0|[1-9][0-9]{0,12})\.[0-9][0-9]\z");

        /// <summary>Number of digits that Excel keeps.</summary>
        private const int MaxDigits = 15;

        private readonly PdfToXlsxOptions _options;

        /// <summary>Creates a converter with the default options.</summary>
        public PdfToXlsxConverter() : this(new PdfToXlsxOptions())
        {
        }

        /// <summary>Creates a converter.</summary>
        public PdfToXlsxConverter(PdfToXlsxOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        /// <summary>Converts a document.</summary>
        /// <exception cref="Exception.PdfException">If the document is damaged, or encrypted with another password.</exception>
        public byte[] Convert(byte[] pdfBytes)
        {
            var extractor = PdfPages.Open(pdfBytes, _options.Password);
            var pages = PdfPages.Select(extractor, _options.Pages);
            var writer = new XlsxWriter();
            if (_options.SheetPerPage)
            {
                // A page can be selected twice, but sheet names are unique.
                foreach (var page in pages.Distinct())
                    AddPage(extractor, page, writer.AddSheet($"Page {page + 1}"), 1);
                return writer.ToArray(_options.Title, _options.Author);
            }

            var sheet = writer.AddSheet(_options.SheetName);
            var row = 1;
            foreach (var page in pages)
            {
                if (row > 1)
                {
                    sheet.SetText(row + 1, 1, $"--- Page {page + 1} ---", XlsxStyle.Bold);
                    row += 2;
                }
                row = AddPage(extractor, page, sheet, row);
            }

            return writer.ToArray(_options.Title, _options.Author);
        }

        /// <summary>Converts a file.</summary>
        public byte[] ConvertFile(string pdfPath) => Convert(PdfPages.ReadFile(pdfPath));

        /// <summary>Converts a document and writes the result to a file.</summary>
        public void ConvertToFile(byte[] pdfBytes, string outputPath) => File.WriteAllBytes(outputPath, Convert(pdfBytes));

        /// <summary>Converts a file and writes the result to another file.</summary>
        public void ConvertFileToFile(string pdfPath, string outputPath) => File.WriteAllBytes(outputPath, ConvertFile(pdfPath));

        /// <summary>Adds the text of a page to a sheet and returns the next free row.</summary>
        private int AddPage(TextExtractor extractor, int page, SheetWriter sheet, int row)
        {
            if (!_options.DetectTables)
            {
                foreach (var line in extractor.ExtractLines(page, _options.RowTolerance))
                    sheet.SetText(row++, 1, line.GetText());
                return row;
            }

            sheet.HasAutomaticWidths = true;
            foreach (var block in extractor.ExtractBlocks(page, _options.ColumnTolerance, _options.RowTolerance))
            {
                if (block is TextTable table)
                {
                    for (var i = 0; i < table.RowCount; i++, row++)
                    {
                        for (var column = 0; column < table.ColumnCount; column++)
                            SetCell(sheet, row, column + 1, table.GetCell(i, column));
                    }
                }
                else
                {
                    var cells = TableDetector.SplitCells((TextLine)block, _options.ColumnTolerance);
                    for (var column = 0; column < cells.Count; column++)
                        SetCell(sheet, row, column + 1, cells[column]);
                    row++;
                }
            }

            return row;
        }

        /// <summary>
        /// Writes a cell. This is the only place where text becomes a number, and nothing becomes a formula.
        /// </summary>
        private static void SetCell(SheetWriter sheet, int row, int column, IReadOnlyList<PositionedText> runs)
        {
            var text = TextLine.Join(runs).Trim();
            if (text.Length == 0)
                return;

            if (PlainNumber.IsMatch(text) && text.Count(c => c >= '0' && c <= '9') <= MaxDigits)
                sheet.SetNumber(row, column, text);
            else if (Amount.IsMatch(text))
                sheet.SetNumber(row, column, text, XlsxStyle.TwoDecimals);
            else
                sheet.SetText(
                    row, column, text,
                    runs.All(run => run.IsBold) && !SheetWriter.IsLikeFormula(text) ? XlsxStyle.Bold : XlsxStyle.Normal);
        }
    }
}
