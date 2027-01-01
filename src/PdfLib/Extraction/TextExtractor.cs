using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PdfLib.Exception;
using PdfLib.Parser;
using PdfLib.Parser.Objects;

namespace PdfLib.Extraction
{
    /// <summary>
    /// Gets the text of a document: as plain text, with positions and fonts, or as lines and tables. Text in images is not
    /// recognized. Pages have a 0-based index.
    /// </summary>
    public sealed class TextExtractor
    {
        private readonly PdfParser _parser;
        private readonly ObjectResolver _resolver;
        private readonly Dictionary<PdfDictionary, TextFont> _fonts = new Dictionary<PdfDictionary, TextFont>();

        /// <summary>Creates an extractor for a document that is open.</summary>
        public TextExtractor(PdfParser parser)
        {
            _parser = parser ?? throw new ArgumentNullException(nameof(parser));
            _resolver = new ObjectResolver(parser);
        }

        /// <summary>Opens a file.</summary>
        public static TextExtractor FromFile(string path, string? password = null) =>
            new TextExtractor(PdfParser.FromFile(path, password));

        /// <summary>Opens a document in memory. The array must not be changed afterwards.</summary>
        public static TextExtractor FromBytes(byte[] data, string? password = null) =>
            new TextExtractor(PdfParser.FromBytes(data, password));

        /// <summary>Gets the number of pages.</summary>
        public int GetPageCount() => _parser.GetPageCount();

        /// <summary>Gets the text of a page in reading order, one line of text per line.</summary>
        /// <param name="page">The 0-based index of the page.</param>
        /// <exception cref="ArgumentOutOfRangeException">If the page does not exist.</exception>
        /// <exception cref="ParserException">If the content is damaged or uses an unsupported feature.</exception>
        public string ExtractText(int page) => string.Join("\n", ExtractLines(page).Select(line => line.GetText()));

        /// <summary>
        /// Gets the stretches of text of a page with position, width and font, in reading order. A stretch ends where the
        /// font or size changes and at wide gaps, for example between the cells of a table.
        /// </summary>
        /// <param name="page">The 0-based index of the page.</param>
        /// <exception cref="ArgumentOutOfRangeException">If the page does not exist.</exception>
        /// <exception cref="ParserException">If the content is damaged or uses an unsupported feature.</exception>
        public IReadOnlyList<PositionedText> ExtractPositionedText(int page) =>
            ExtractLines(page).SelectMany(line => line.Runs).ToList();

        /// <summary>Gets the lines of a page in reading order.</summary>
        /// <param name="page">The 0-based index of the page.</param>
        /// <param name="rowTolerance">
        /// Largest difference in height within a line in points. By default it is a part of the font size.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">If the page does not exist.</exception>
        /// <exception cref="ParserException">If the content is damaged or uses an unsupported feature.</exception>
        public IReadOnlyList<TextLine> ExtractLines(int page, double? rowTolerance = null) =>
            TextLayout.Arrange(ExtractPieces(page), rowTolerance).SelectMany(lines => lines).ToList();

        /// <summary>
        /// Gets the lines of a page in reading order, with tables recognized from common columns. Each item is a
        /// <see cref="TextLine"/> or a <see cref="TextTable"/>.
        /// </summary>
        /// <param name="page">The 0-based index of the page.</param>
        /// <param name="cellGap">Distance in points that separates two cells of a row. By default it is the font size.</param>
        /// <param name="rowTolerance">
        /// Largest difference in height within a row in points. By default it is a part of the font size.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">If the page does not exist.</exception>
        /// <exception cref="ParserException">If the content is damaged or uses an unsupported feature.</exception>
        public IReadOnlyList<TextBlock> ExtractBlocks(int page, double? cellGap = null, double? rowTolerance = null)
        {
            return TextLayout.Arrange(ExtractPieces(page), rowTolerance)
                .SelectMany(lines => TableDetector.Detect(lines, cellGap))
                .ToList();
        }

        private List<TextPiece> ExtractPieces(int index)
        {
            if (index < 0 || index >= GetPageCount())
                throw new ArgumentOutOfRangeException(nameof(index), $"Page index {index} does not exist");

            var page = _parser.GetPage(index);
            return new ContentInterpreter(_resolver, LoadFont, GetPageMatrix(page))
                .Run(GetContent(page), _resolver.GetDictionary(page, "Resources"));
        }

        private byte[] GetContent(PdfDictionary page)
        {
            var contents = _resolver.Resolve(page.Get("Contents"));
            if (contents is PdfStream single)
                return _resolver.Decode(single);

            using var result = new MemoryStream();
            foreach (var item in _resolver.GetItems(contents) ?? new List<PdfObject>())
            {
                if (!(item is PdfStream stream))
                    continue;
                var data = _resolver.Decode(stream);
                // The same stream can be listed any number of times.
                if (result.Length + data.Length > ContentInterpreter.MaxBytes)
                    throw ParserException.CorruptedFile("The content of a page is too large");
                result.Write(data, 0, data.Length);
                result.WriteByte((byte)'\n');
            }

            return result.ToArray();
        }

        private TextFont LoadFont(PdfDictionary dictionary)
        {
            if (!_fonts.TryGetValue(dictionary, out var font))
                _fonts[dictionary] = font = TextFont.FromDictionary(_resolver, dictionary);
            return font;
        }

        /// <summary>Gets the transformation that turns a page as /Rotate asks.</summary>
        private Matrix GetPageMatrix(PdfDictionary page)
        {
            var rotation = ((int)((_resolver.GetNumber(page, "Rotate") ?? 0) % 360) + 360) % 360;
            var box = _resolver.GetNumbers(page, "CropBox", 4) ?? _resolver.GetNumbers(page, "MediaBox", 4) ??
                new double[] { 0, 0, 612, 792 };
            var (left, right) = (Math.Min(box[0], box[2]), Math.Max(box[0], box[2]));
            var (bottom, top) = (Math.Min(box[1], box[3]), Math.Max(box[1], box[3]));
            switch (rotation)
            {
                case 90: return new Matrix(0, -1, 1, 0, -bottom, right);
                case 180: return new Matrix(-1, 0, 0, -1, right, top);
                case 270: return new Matrix(0, 1, -1, 0, top, -left);
                default: return Matrix.Identity;
            }
        }
    }
}
