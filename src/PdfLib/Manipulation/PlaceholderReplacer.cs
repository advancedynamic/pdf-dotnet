using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PdfLib.Content;
using PdfLib.Content.QrCode;
using PdfLib.Font;
using PdfLib.Parser;
using PdfLib.Parser.Objects;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// Replaces placeholders in PDF documents with QR codes or other content.
    /// A placeholder is found if it was written as one text of its own, with a font in a Latin encoding.
    /// </summary>
    /// <example>
    /// <code>
    /// var replacer = new PlaceholderReplacer("template.pdf");
    /// replacer.ReplaceWithQrCode("{{QR_CODE}}", "https://example.com")
    ///         .ReplaceWithQrCode("{{QR_LINK}}", "https://other.com", QrCodeOptions.Large())
    ///         .Save("output.pdf");
    /// </code>
    /// </example>
    public sealed class PlaceholderReplacer
    {
        private LoadedDocument? _document;
        private readonly List<PlaceholderReplacement> _replacements = new();

        private sealed class PlaceholderReplacement
        {
            public byte[] Codes { get; set; } = new byte[0];
            public string QrContent { get; set; } = "";
            public QrCodeOptions? QrOptions { get; set; }
            public double OffsetX { get; set; }
            public double OffsetY { get; set; }
        }

        /// <summary>
        /// Creates a new PlaceholderReplacer instance.
        /// </summary>
        public PlaceholderReplacer()
        {
        }

        /// <summary>
        /// Creates a new PlaceholderReplacer instance with a file.
        /// </summary>
        public PlaceholderReplacer(string filePath)
        {
            LoadFile(filePath);
        }

        /// <summary>
        /// Load PDF from file.
        /// </summary>
        public PlaceholderReplacer LoadFile(string filePath)
        {
            return Use(LoadedDocument.FromFile(filePath));
        }

        /// <summary>
        /// Load PDF from byte array. The array must not be changed afterwards.
        /// </summary>
        public PlaceholderReplacer LoadContent(byte[] content)
        {
            return Use(LoadedDocument.FromBytes(content));
        }

        /// <summary>
        /// Replace a placeholder with a QR code.
        /// </summary>
        /// <param name="placeholder">The placeholder text to find (e.g., "{{QR_CODE}}")</param>
        /// <param name="qrContent">The content to encode in the QR code</param>
        /// <param name="options">Optional QR code options</param>
        /// <param name="offsetX">X offset from placeholder position</param>
        /// <param name="offsetY">Y offset from placeholder position</param>
        public PlaceholderReplacer ReplaceWithQrCode(string placeholder, string qrContent, QrCodeOptions? options = null, double offsetX = 0, double offsetY = 0)
        {
            var codes = WinAnsi.Encode(placeholder ?? throw new ArgumentNullException(nameof(placeholder)));
            if (codes == null || codes.Length == 0)
                throw new ArgumentException("The placeholder must be a text of Latin characters");
            _replacements.Add(new PlaceholderReplacement
            {
                Codes = codes,
                QrContent = qrContent,
                QrOptions = options,
                OffsetX = offsetX,
                OffsetY = offsetY
            });
            return this;
        }

        /// <summary>
        /// Apply all replacements and return the result.
        /// </summary>
        public SplitResult Apply()
        {
            var document = Document;
            return document.Rewrite((writer, pages) =>
            {
                for (var number = 1; number <= document.PageCount; number++)
                {
                    var content = document.GetContent(number);
                    if (content == null)
                        continue;
                    var found = Find(content, document.GetPage(number), document.Reader);
                    if (found.Count == 0)
                        continue;

                    var drawing = new ContentStream();
                    foreach (var item in found)
                    {
                        QrCode.Create(item.Replacement.QrContent, item.Replacement.QrOptions ?? QrCodeOptions.Default())
                            .Render(drawing, item.X + item.Replacement.OffsetX, item.Y + item.Replacement.OffsetY);
                    }

                    var page = pages[number - 1];
                    page.Set("Contents", writer.AddObject(new PdfStream().SetData(RemoveTexts(content, found))));
                    new PageOverlay(writer, new (string, string, PdfReference)[0])
                        .AddContent(page, ContentScanner.GetIsolation(content), "", drawing.GetString() + "\n");
                }
            });
        }

        /// <summary>
        /// Apply replacements and save to file.
        /// </summary>
        public bool Save(string outputPath)
        {
            return Apply().Save(outputPath);
        }

        private LoadedDocument Document => LoadedDocument.Require(_document);

        private PlaceholderReplacer Use(LoadedDocument document)
        {
            _document = document;
            return this;
        }

        private sealed class Match
        {
            public Match(PlaceholderReplacement replacement, double x, double y, int start, int end, string empty)
            {
                Replacement = replacement;
                X = x;
                Y = y;
                Start = start;
                End = end;
                Empty = empty;
            }

            public PlaceholderReplacement Replacement { get; }
            public double X { get; }
            public double Y { get; }
            public int Start { get; }
            public int End { get; }
            public string Empty { get; }
        }

        private static byte[] RemoveTexts(byte[] content, List<Match> found)
        {
            using var result = new MemoryStream();
            var position = 0;
            foreach (var item in found)
            {
                result.Write(content, position, item.Start - position);
                result.Write(Encoding.ASCII.GetBytes(item.Empty), 0, item.Empty.Length);
                position = item.End;
            }

            result.Write(content, position, content.Length - position);
            return result.ToArray();
        }

        /// <summary>Finds the placeholders in the content of a page, and where their text starts on it.</summary>
        private List<Match> Find(byte[] content, PageNode page, DocumentReader reader)
        {
            var found = new List<Match>();
            var state = new TextState(page, reader);
            foreach (var operation in ContentScanner.Read(content))
            {
                state.Apply(operation);
                var isArray = operation.Name == "TJ";
                if ((!isArray && operation.Name != "Tj" && operation.Name != "'" && operation.Name != "\"") || operation.Operands.Count == 0)
                    continue;

                var (value, start, end) = operation.Operands[operation.Operands.Count - 1];
                var items = value is PdfArray array ? array.ToList() : new List<PdfObject> { value };
                var text = items.OfType<PdfString>().SelectMany(item => item.Bytes).ToArray();
                var replacement = _replacements.FirstOrDefault(item => item.Codes.SequenceEqual(text));
                if (replacement != null)
                {
                    var (x, y) = state.Position;
                    found.Add(new Match(replacement, x, y, start, end, isArray ? "[]" : "()"));
                }

                state.Show(items);
            }

            return found;
        }

        /// <summary>Follows the position of the text.</summary>
        private sealed class TextState
        {
            private const int MaxSaves = 1000;
            private static readonly double[] Identity = { 1, 0, 0, 1, 0, 0 };

            private readonly DocumentReader _reader;
            private readonly PdfDictionary? _fonts;
            private readonly Stack<(double[] Matrix, double Leading, double Size, double CharSpace, double WordSpace, Func<byte, double> Width)> _saved =
                new Stack<(double[], double, double, double, double, Func<byte, double>)>();

            private double[] _matrix = Identity;
            private double[] _text = Identity;
            private double[] _line = Identity;
            private double _leading;
            private double _size;
            private double _charSpace;
            private double _wordSpace;
            private Func<byte, double> _width = code => 0.5;

            public TextState(PageNode page, DocumentReader reader)
            {
                _reader = reader;
                var resources = page.Dictionary.Get("Resources") ??
                    (page.Inherited.TryGetValue("Resources", out var inherited) ? inherited : null);
                _fonts = reader.GetDictionary(reader.GetDictionary(resources)?.Get("Font"));
            }

            public (double X, double Y) Position
            {
                get
                {
                    var matrix = Multiply(_text, _matrix);
                    return (matrix[4], matrix[5]);
                }
            }

            public void Apply(ContentOperation operation)
            {
                switch (operation.Name)
                {
                    case "q" when _saved.Count < MaxSaves:
                        _saved.Push((_matrix, _leading, _size, _charSpace, _wordSpace, _width));
                        break;
                    case "Q" when _saved.Count > 0:
                        (_matrix, _leading, _size, _charSpace, _wordSpace, _width) = _saved.Pop();
                        break;
                    case "cm":
                        _matrix = Multiply(GetMatrix(operation), _matrix);
                        break;
                    case "BT":
                        _text = _line = Identity;
                        break;
                    case "Tm":
                        _text = _line = GetMatrix(operation);
                        break;
                    case "Td":
                        Move(operation.Number(0), operation.Number(1));
                        break;
                    case "TD":
                        _leading = -operation.Number(1);
                        Move(operation.Number(0), operation.Number(1));
                        break;
                    case "TL":
                        _leading = operation.Number(0);
                        break;
                    case "Tc":
                        _charSpace = operation.Number(0);
                        break;
                    case "Tw":
                        _wordSpace = operation.Number(0);
                        break;
                    case "\"":
                        _wordSpace = operation.Number(0);
                        _charSpace = operation.Number(1);
                        Move(0, -_leading);
                        break;
                    case "T*":
                    case "'":
                        Move(0, -_leading);
                        break;
                    case "Tf":
                        _size = operation.Number(1);
                        _width = GetWidths(operation.Operands.Count > 0 ? (operation.Operands[0].Value as PdfName)?.Value : null);
                        break;
                }
            }

            /// <summary>Moves on by the width of a text.</summary>
            public void Show(IEnumerable<PdfObject> items)
            {
                double width = 0;
                foreach (var item in items)
                {
                    if (item is PdfNumber number)
                        width -= number.Value / 1000 * _size;
                    else if (item is PdfString text)
                        width += text.Bytes.Sum(code => _width(code) * _size + _charSpace + (code == 32 ? _wordSpace : 0));
                }

                _text = Multiply(new[] { 1, 0, 0, 1, width, 0 }, _text);
            }

            private void Move(double x, double y) => _text = _line = Multiply(new[] { 1, 0, 0, 1, x, y }, _line);

            private Func<byte, double> GetWidths(string? name)
            {
                var font = name == null ? null : _reader.GetDictionary(_fonts?.Get(name));
                if (font == null)
                    return code => 0.5;
                var widths = _reader.GetItems(font.Get("Widths"))
                    .Select(item => _reader.Resolve(item) is PdfNumber width ? width.Value / 1000 : 0).ToArray();
                if (widths.Length > 0)
                {
                    var first = _reader.Resolve(font.Get("FirstChar")) is PdfNumber number ? number.IntValue : 0;
                    return code => code >= first && code - first < widths.Length ? widths[code - first] : 0.5;
                }

                var baseFont = _reader.GetName(font.Get("BaseFont"));
                if (baseFont == null || !Type1Font.IsStandard(baseFont))
                    return code => 0.5;
                var metrics = Type1Font.Create(baseFont).Metrics;
                return code => metrics.GetWidth(code) / 1000.0;
            }

            private static double[] GetMatrix(ContentOperation operation) =>
                Enumerable.Range(0, 6).Select(operation.Number).ToArray();

            private static double[] Multiply(double[] a, double[] b) => new[]
            {
                a[0] * b[0] + a[1] * b[2], a[0] * b[1] + a[1] * b[3],
                a[2] * b[0] + a[3] * b[2], a[2] * b[1] + a[3] * b[3],
                a[4] * b[0] + a[5] * b[2] + b[4], a[4] * b[1] + a[5] * b[3] + b[5],
            };
        }
    }
}
