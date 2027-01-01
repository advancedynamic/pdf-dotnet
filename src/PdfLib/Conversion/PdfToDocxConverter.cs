using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PdfLib.Extraction;

namespace PdfLib.Conversion
{
    /// <summary>
    /// Converts the text of PDF documents to DOCX. Wrapped lines are joined to paragraphs, and text in common columns becomes
    /// a table. Images and drawings are not converted.
    /// </summary>
    public sealed class PdfToDocxConverter
    {
        /// <summary>Word allows positions up to this distance from the margin in points.</summary>
        private const double MaxIndent = 1000;

        private static readonly Regex ListItem = new Regex(@"^(?:[\u2022\u25E6\u25AA\u2023\u25CF\u25CB*\u2013-]|\d{1,3}[.)])\s");

        private readonly PdfToDocxOptions _options;

        /// <summary>Creates a converter with the default options.</summary>
        public PdfToDocxConverter() : this(new PdfToDocxOptions())
        {
        }

        /// <summary>Creates a converter.</summary>
        public PdfToDocxConverter(PdfToDocxOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        /// <summary>Converts a document.</summary>
        /// <exception cref="Exception.PdfException">If the document is damaged, or encrypted with another password.</exception>
        public byte[] Convert(byte[] pdfBytes)
        {
            var extractor = PdfPages.Open(pdfBytes, _options.Password);
            var writer = new DocxWriter();
            var isFirst = true;
            foreach (var page in PdfPages.Select(extractor, _options.Pages))
            {
                if (!isFirst)
                    writer.AddPageBreak();
                isFirst = false;
                AddPage(writer, _options.DetectTables ? extractor.ExtractBlocks(page) : extractor.ExtractLines(page));
            }

            return writer.ToArray(_options);
        }

        /// <summary>Converts a file.</summary>
        public byte[] ConvertFile(string pdfPath) => Convert(PdfPages.ReadFile(pdfPath));

        /// <summary>Converts a document and writes the result to a file.</summary>
        public void ConvertToFile(byte[] pdfBytes, string outputPath) => File.WriteAllBytes(outputPath, Convert(pdfBytes));

        /// <summary>Converts a file and writes the result to another file.</summary>
        public void ConvertFileToFile(string pdfPath, string outputPath) => File.WriteAllBytes(outputPath, ConvertFile(pdfPath));

        private void AddPage(DocxWriter writer, IReadOnlyList<TextBlock> blocks)
        {
            var margin = blocks.OfType<TextLine>().Select(line => line.X).DefaultIfEmpty(0).Min();
            var group = new List<TextLine>();
            foreach (var block in blocks)
            {
                var line = block as TextLine;
                if (line != null && !_options.PreserveLayout && (group.Count == 0 || IsContinued(group, line)))
                {
                    group.Add(line);
                    continue;
                }

                AddGroup(writer, group);
                group.Clear();
                if (block is TextTable table)
                    writer.AddTable(CreateTable(table));
                else if (_options.PreserveLayout)
                    writer.AddParagraph(CreateLayoutParagraph(line!, margin));
                else
                    group.Add(line!);
            }
            AddGroup(writer, group);
        }

        /// <summary>Checks if a line follows a group of lines in the same column and size.</summary>
        private static bool IsContinued(List<TextLine> group, TextLine line)
        {
            var previous = group[group.Count - 1];
            var size = previous.FontSize;
            var distance = previous.Y - line.Y;
            // The first line of a paragraph may be indented.
            var indent = group.Count == 1 ? 4.0 : 0.5;
            return line.BlockNumber == previous.BlockNumber && line.Angle == 0 && previous.Angle == 0 &&
                Math.Abs(line.FontSize - size) < 0.05 * size &&
                distance > 0 && distance <= 1.7 * size &&
                previous.X - line.X <= indent * size && previous.X - line.X >= -0.5 * size;
        }

        /// <summary>
        /// Turns lines of the same column into paragraphs. Two lines belong together if the first word of the second would not
        /// have fitted on the first.
        /// </summary>
        private static void AddGroup(DocxWriter writer, List<TextLine> lines)
        {
            if (lines.Count == 0)
                return;

            var right = lines.Max(line => line.X + line.Width);
            var isText = IsRunningText(lines, right);
            var paragraph = new DocxParagraph();
            writer.AddParagraph(paragraph);
            AddRuns(paragraph, lines[0].Runs, "");
            for (var i = 1; i < lines.Count; i++)
            {
                if (isText && IsFull(lines[i - 1], lines[i], right) && !ListItem.IsMatch(lines[i].GetText()))
                {
                    AddRuns(paragraph, lines[i].Runs, EndsWithHyphen(lines[i - 1].GetText()) ? "" : " ");
                    continue;
                }

                // Lines that were close to each other stay close.
                paragraph.HasSpaceAfter = false;
                paragraph = new DocxParagraph();
                writer.AddParagraph(paragraph);
                AddRuns(paragraph, lines[i].Runs, "");
            }
        }

        /// <summary>Checks if lines are running text and not, for example, an address or a list.</summary>
        private static bool IsRunningText(List<TextLine> lines, double right)
        {
            var width = (right - lines[lines.Count - 1].X) / Math.Max(lines[0].FontSize, 0.001);
            if (width > 18)
                return true;
            if (width <= 12 || lines.Count < 4)
                return false;

            // In a narrow column nearly all lines have to reach the right margin.
            var fullCount = Enumerable.Range(1, lines.Count - 1).Count(i => IsFull(lines[i - 1], lines[i], right));
            return fullCount >= 0.75 * (lines.Count - 1);
        }

        /// <summary>Checks if the first word of the next line would not have fitted on a line.</summary>
        private static bool IsFull(TextLine line, TextLine next, double right)
        {
            var run = next.Runs[0];
            var space = run.Text.IndexOf(' ');
            var wordWidth = space < 0 ? run.Width : run.Width * space / run.Text.Length;
            return line.X + line.Width + wordWidth + 0.25 * line.FontSize > right;
        }

        private static bool EndsWithHyphen(string text) =>
            text.Length > 1 && text[text.Length - 1] == '-' && char.IsLetter(text, text.Length - 2);

        /// <summary>Keeps the indentation and the wide gaps of a line.</summary>
        private static DocxParagraph CreateLayoutParagraph(TextLine line, double margin)
        {
            double GetPosition(double x) => Math.Min(Math.Max(0, x - margin), MaxIndent);

            var paragraph = new DocxParagraph { HasSpaceAfter = false };
            var indent = line.Angle == 0 ? GetPosition(line.X) : 0;
            if (indent > 1)
                paragraph.IndentLeft = indent;
            var cells = TableDetector.SplitCells(line, null);
            AddRuns(paragraph, cells[0], "");
            foreach (var cell in cells.Skip(1))
            {
                paragraph.TabStops.Add(GetPosition(cell[0].X));
                AddRuns(paragraph, cell, "\t");
            }

            return paragraph;
        }

        private static List<List<DocxParagraph>> CreateTable(TextTable table)
        {
            return Enumerable.Range(0, table.RowCount).Select(row => Enumerable.Range(0, table.ColumnCount).Select(column =>
            {
                var paragraph = new DocxParagraph { HasSpaceAfter = false };
                AddRuns(paragraph, table.GetCell(row, column), "");
                return paragraph;
            }).ToList()).ToList();
        }

        /// <param name="paragraph">The paragraph.</param>
        /// <param name="runs">The text to add.</param>
        /// <param name="prefix">Text before the first run.</param>
        private static void AddRuns(DocxParagraph paragraph, IReadOnlyList<PositionedText> runs, string prefix)
        {
            for (var i = 0; i < runs.Count; i++)
            {
                var separator = i == 0 ? prefix : runs[i].HasSpaceBefore ? " " : "";
                paragraph.Runs.Add(new DocxRun(separator + runs[i].Text, runs[i].FontSize, runs[i].IsBold, runs[i].IsItalic));
            }
        }
    }
}
