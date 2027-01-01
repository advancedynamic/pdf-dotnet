using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PdfLib.Document;
using PdfLib.Exception;
using PdfLib.Html;
using PdfLib.Page;

namespace PdfLib.Conversion
{
    /// <summary>
    /// Converts XLSX files to PDF. Values are converted, not the formatting. Dates, times and percentages are recognized. Text
    /// wraps in its column, and sheets that are too wide continue on further pages. Longer runs of empty rows and columns are
    /// left out. Merged cells, charts and pictures are not supported. Files that exceed <see cref="OfficeLimits"/> or have a
    /// DTD are refused.
    /// </summary>
    public sealed class XlsxToPdfConverter : OfficeConverter
    {
        private readonly XlsxToPdfOptions _options;

        /// <summary>Creates a converter with the default options.</summary>
        public XlsxToPdfConverter() : this(new XlsxToPdfOptions())
        {
        }

        /// <summary>Creates a converter.</summary>
        public XlsxToPdfConverter(XlsxToPdfOptions options) : base("XLSX")
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        private protected override OfficeLimits Limits => _options.Limits;

        private protected override string PdfVersion => _options.PdfVersion;

        private protected override PdfDocument Convert(OfficeFileReader file, List<string> warnings)
        {
            var sheets = new XlsxReader(file, _options.Limits).Read(_options.Sheets);
            if (sheets.Count == 0 && _options.Sheets != null)
                throw new ArgumentException("The workbook has none of the selected sheets");

            var layout = new SheetLayout(_options, Fonts);
            foreach (var sheet in sheets)
                layout.Add(sheet);
            AddMissing(warnings, layout.MissingCharacters);

            return new LayoutRenderer(false, null).Render(layout.GetPages(), layout.PageSize);
        }

        /// <summary>Places the cells of sheets on pages.</summary>
        private sealed class SheetLayout
        {
            private const int MaxEmptyRows = 20;
            private const int MaxEmptyColumns = 3;
            private const double MaxColumnWidth = 200;
            private const double Padding = 3;

            private static readonly Rgba Gray = new Rgba(0.5, 0.5, 0.5, 1);
            private static readonly Rgba GridColor = new Rgba(0.78, 0.78, 0.78, 1);

            private readonly XlsxToPdfOptions _options;
            private readonly FontResolver _fonts;
            private readonly LineBreaker _breaker = new LineBreaker();
            private readonly List<LayoutPage> _pages = new List<LayoutPage>();
            private readonly double _width;
            private readonly double _lineHeight;
            private readonly double _rowPadding;
            private readonly double _headerWidth;

            /// <summary>Height of the letters above the columns.</summary>
            private readonly double _headerHeight;

            /// <summary>Upper end of the free space on the page.</summary>
            private double _y;

            public SheetLayout(XlsxToPdfOptions options, FontResolver fonts)
            {
                _options = options;
                _fonts = fonts;
                var size = options.PageSize ?? PageSize.A4();
                PageSize = options.Landscape ? size.Landscape() : size;
                _width = PageSize.Width - options.MarginLeft - options.MarginRight;
                _lineHeight = options.DefaultFontSize * 1.3;
                _rowPadding = options.DefaultFontSize * 0.4;
                _headerWidth = options.ShowHeaders ? 30 : 0;
                _headerHeight = options.ShowHeaders ? _lineHeight + _rowPadding : 0;
                var height = PageSize.Height - options.MarginTop - options.MarginBottom;
                if (!(_width - _headerWidth >= 40 && height >= 5 * (_lineHeight + _rowPadding) && options.DefaultFontSize > 0))
                    throw new ArgumentException("The margins leave no space for content");
            }

            public PageSize PageSize { get; }

            public IReadOnlyList<int> MissingCharacters => _breaker.MissingCharacters;

            public List<LayoutPage> GetPages()
            {
                // All sheets can be empty.
                if (_pages.Count == 0)
                    AddPage();
                return _pages;
            }

            public void Add(XlsxReader.Sheet sheet)
            {
                if (sheet.Rows.Count == 0)
                    return;

                var (widths, cells) = BreakCells(sheet);
                var titleHeight = (_options.DefaultFontSize + 2) * 2;
                var isFirst = true;
                foreach (var columns in SplitColumns(widths))
                {
                    var needed = titleHeight + 4 * (_lineHeight + _rowPadding);
                    if (_pages.Count == 0 || !isFirst || _options.SheetPerPage || _y - needed < _options.MarginBottom)
                        AddPage();
                    else
                        _y -= _lineHeight;
                    isFirst = false;

                    var title = _breaker.Break(new List<TextRun> { CreateRun(sheet.Name, _options.DefaultFontSize + 2, Rgba.Black, true) }, _width);
                    if (title.Count > 0)
                        Draw(title[0], _options.MarginLeft, _y);
                    _y -= titleHeight;
                    DrawColumnNames(columns);
                    foreach (var row in AddGaps(sheet.Rows.Keys))
                        DrawRow(sheet, row, columns, cells.TryGetValue(row, out var lines) ? lines : null);
                }
            }

            private void AddPage()
            {
                if (_pages.Count >= _options.Limits.MaxPages)
                    throw new ConversionException("The document has more than " + _options.Limits.MaxPages + " pages");
                _pages.Add(new LayoutPage(_pages.Count + 1));
                _y = PageSize.Height - _options.MarginTop;
            }

            /// <summary>Draws a row. It stays on one page if it fits, otherwise its lines are spread.</summary>
            private void DrawRow(
                XlsxReader.Sheet sheet, int row, List<(int Column, double Width)> columns, Dictionary<int, List<TextLine>>? cells)
            {
                var total = cells == null ? 1 : Math.Max(1, cells.Values.Max(lines => lines.Count));
                var fitsOnNext = total * _lineHeight + _rowPadding <=
                    PageSize.Height - _options.MarginTop - _headerHeight - _options.MarginBottom;

                for (int first = 0, count; first < total; first += count)
                {
                    count = GetFreeLines();
                    if (count < 1 || (first == 0 && count < total && fitsOnNext))
                    {
                        AddPage();
                        DrawColumnNames(columns);
                        count = GetFreeLines();
                    }
                    count = Math.Max(1, Math.Min(count, total - first));
                    var height = count * _lineHeight + _rowPadding;

                    if (_options.ShowHeaders && first == 0)
                    {
                        var number = CreateRun(row.ToString(CultureInfo.InvariantCulture), _options.DefaultFontSize * 0.8, Gray);
                        foreach (var line in _breaker.Break(new List<TextRun> { number }, 100))
                            Draw(line, _options.MarginLeft, _y - _rowPadding / 2);
                    }

                    var x = _options.MarginLeft + _headerWidth;
                    foreach (var (column, width) in columns)
                    {
                        if (_options.DrawGridLines)
                            _pages[_pages.Count - 1].Elements.Add(LayoutElement.Outline(GridColor, 0.5, x, _y - height, width, height));
                        if (cells != null && cells.TryGetValue(column, out var lines))
                        {
                            var align = sheet.Rows[row][column].IsNumber ? "right" : "left";
                            for (var i = first; i < Math.Min(first + count, lines.Count); i++)
                            {
                                var offset = lines[i].GetOffset(width - 2 * Padding, align);
                                Draw(lines[i], x + Padding + offset, _y - _rowPadding / 2 - (i - first) * _lineHeight);
                            }
                        }
                        x += width;
                    }
                    _y -= height;
                }
            }

            /// <summary>Gets the number of lines of a row that fit on the page.</summary>
            private int GetFreeLines() => (int)Math.Floor((_y - _options.MarginBottom - _rowPadding + 0.001) / _lineHeight);

            private void DrawColumnNames(List<(int Column, double Width)> columns)
            {
                if (!_options.ShowHeaders)
                    return;

                var x = _options.MarginLeft + _headerWidth;
                foreach (var (column, width) in columns)
                {
                    var name = CreateRun(SheetWriter.GetColumnName(column), _options.DefaultFontSize * 0.8, Gray);
                    foreach (var line in _breaker.Break(new List<TextRun> { name }, width))
                        Draw(line, x + Padding, _y - (_lineHeight - line.Height));
                    x += width;
                }
                _y -= _headerHeight;
            }

            /// <param name="line">The line.</param>
            /// <param name="x">Left edge.</param>
            /// <param name="top">Upper edge.</param>
            private void Draw(TextLine line, double x, double top)
            {
                var elements = new List<LayoutElement>();
                foreach (var segment in line.Segments)
                    LayoutEngine.AddSegment(elements, segment, x, 0);
                foreach (var element in elements)
                    element.Y = top - line.Ascent - element.Y;
                _pages[_pages.Count - 1].Elements.AddRange(elements);
            }

            private TextRun CreateRun(string text, double size, Rgba color, bool isBold = false) => new TextRun(
                text, _fonts.Resolve(_options.DefaultFontFamily, isBold),
                new ComputedStyle
                {
                    FontFamily = _options.DefaultFontFamily, FontSize = size, Bold = isBold, Color = color, LineHeight = 1.3,
                })
            {
                Preserve = true
            };

            /// <summary>Gets the width of each column and the lines of each cell.</summary>
            private (SortedDictionary<int, double> Widths, Dictionary<int, Dictionary<int, List<TextLine>>> Cells) BreakCells(
                XlsxReader.Sheet sheet)
            {
                var widths = new SortedDictionary<int, double>();
                var available = _width - _headerWidth;
                var runs = new List<(int Row, int Column, List<TextRun> Runs)>();
                foreach (var row in sheet.Rows)
                {
                    foreach (var cell in row.Value)
                    {
                        var run = new List<TextRun> { CreateRun(cell.Value.Text, _options.DefaultFontSize, Rgba.Black) };
                        runs.Add((row.Key, cell.Key, run));
                        // Numbers are not broken.
                        var limit = cell.Value.IsNumber ? available : Math.Min(MaxColumnWidth, available);
                        var width = Math.Min(_breaker.Measure(run).Maximum + 2 * Padding + 0.01, limit);
                        widths[cell.Key] = Math.Max(widths.TryGetValue(cell.Key, out var other) ? other : 24, width);
                    }
                }

                var cells = new Dictionary<int, Dictionary<int, List<TextLine>>>();
                foreach (var (row, column, run) in runs)
                {
                    if (!cells.TryGetValue(row, out var lines))
                        cells[row] = lines = new Dictionary<int, List<TextLine>>();
                    lines[column] = _breaker.Break(run, widths[column] - 2 * Padding);
                }

                var previous = 0;
                foreach (var column in widths.Keys.ToList())
                {
                    for (var empty = previous + 1; column - previous - 1 <= MaxEmptyColumns && empty < column; empty++)
                        widths[empty] = Math.Min(50, available);
                    previous = column;
                }

                return (widths, cells);
            }

            /// <summary>Splits columns into groups that fit on a page.</summary>
            private List<List<(int Column, double Width)>> SplitColumns(SortedDictionary<int, double> widths)
            {
                var groups = new List<List<(int, double)>>();
                var used = 0.0;
                foreach (var column in widths)
                {
                    if (groups.Count == 0 || used + column.Value > _width - _headerWidth)
                    {
                        groups.Add(new List<(int, double)>());
                        used = 0;
                    }
                    groups[groups.Count - 1].Add((column.Key, column.Value));
                    used += column.Value;
                }
                return groups;
            }

            /// <summary>Gets the numbers of the rows to draw, with short gaps.</summary>
            private static IEnumerable<int> AddGaps(IEnumerable<int> rows)
            {
                var previous = 0;
                foreach (var row in rows)
                {
                    for (var empty = previous + 1; row - previous - 1 <= MaxEmptyRows && empty < row; empty++)
                        yield return empty;
                    yield return row;
                    previous = row;
                }
            }
        }
    }
}
