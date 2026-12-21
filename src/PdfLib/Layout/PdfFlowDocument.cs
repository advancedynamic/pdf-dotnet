using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PdfLib.Layout
{
    /// <summary>What a page header or footer needs to know.</summary>
    public sealed class PdfPageInfo
    {
        internal PdfPageInfo(int number, int total, double x, double y, double width, double height)
        {
            PageNumber = number;
            TotalPages = total;
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        /// <summary>Number of this page, from 1.</summary>
        public int PageNumber { get; }

        /// <summary>Number of pages in the document.</summary>
        public int TotalPages { get; }

        /// <summary>Left edge of the header or footer area.</summary>
        public double X { get; }

        /// <summary>Top edge of the area.</summary>
        public double Y { get; }

        /// <summary>Width of the area.</summary>
        public double Width { get; }

        /// <summary>Height of the area.</summary>
        public double Height { get; }
    }

    /// <summary>
    /// Flows paragraphs, tables and images over as many pages as needed, with a header and footer on each.
    /// </summary>
    public sealed class PdfFlowDocument
    {
        private readonly FontLibrary _fonts;
        private readonly List<object> _content = new List<object>();
        private static readonly object Break = new object();

        /// <summary>Creates a document of pages with the given size and margins, in points.</summary>
        public PdfFlowDocument(FontLibrary fonts, double pageWidth, double pageHeight, double margin = 36)
        {
            _fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));
            PageWidth = pageWidth;
            PageHeight = pageHeight;
            MarginLeft = MarginTop = MarginRight = MarginBottom = margin;
        }

        /// <summary>Page width.</summary>
        public double PageWidth { get; }

        /// <summary>Page height.</summary>
        public double PageHeight { get; }

        /// <summary>Left margin.</summary>
        public double MarginLeft { get; set; }

        /// <summary>Top margin.</summary>
        public double MarginTop { get; set; }

        /// <summary>Right margin.</summary>
        public double MarginRight { get; set; }

        /// <summary>Bottom margin.</summary>
        public double MarginBottom { get; set; }

        /// <summary>Height reserved for the header.</summary>
        public double HeaderHeight { get; set; }

        /// <summary>Height reserved for the footer.</summary>
        public double FooterHeight { get; set; }

        /// <summary>Draws the header of each page.</summary>
        public Action<PdfPageCanvas, PdfPageInfo>? Header { get; set; }

        /// <summary>Draws the footer of each page.</summary>
        public Action<PdfPageCanvas, PdfPageInfo>? Footer { get; set; }

        /// <summary>Document title.</summary>
        public string? Title { get; set; }

        /// <summary>Appends a paragraph.</summary>
        public PdfFlowDocument Add(PdfParagraph paragraph) => Append(paragraph ?? throw new ArgumentNullException(nameof(paragraph)));

        /// <summary>Appends a table.</summary>
        public PdfFlowDocument Add(PdfTable table) => Append(table ?? throw new ArgumentNullException(nameof(table)));

        /// <summary>Appends an image in a box of the given size, keeping its proportions.</summary>
        public PdfFlowDocument Add(PngImage image, double width, double height) =>
            Append((image ?? throw new ArgumentNullException(nameof(image)), width, height));

        /// <summary>Continues on a new page.</summary>
        public PdfFlowDocument AddPageBreak() => Append(Break);

        private PdfFlowDocument Append(object item)
        {
            _content.Add(item);
            return this;
        }

        /// <summary>Writes the PDF and returns the number of pages.</summary>
        public int Save(Stream output)
        {
            double width = PageWidth - MarginLeft - MarginRight;
            double room = PageHeight - MarginTop - MarginBottom - HeaderHeight - FooterHeight;
            if (!(width > 0) || !(room > 1)) throw new InvalidOperationException("Margins, header and footer leave no room.");

            var pages = Paginate(width, room);
            using (var document = new PdfDocumentStream(output, _fonts) { Title = Title })
            {
                for (int i = 0; i < pages.Count; i++)
                {
                    var page = document.NewPage(PageWidth, PageHeight);
                    Header?.Invoke(page, new PdfPageInfo(i + 1, pages.Count, MarginLeft, MarginTop, width, HeaderHeight));
                    double y = MarginTop + HeaderHeight;
                    foreach (var piece in pages[i])
                    {
                        page.BeginClip(MarginLeft - 1, y - 1, PageWidth - MarginLeft + 1, piece.To - piece.From + 2);
                        piece.Block.Draw(page, MarginLeft, y - piece.From);
                        page.EndClip();
                        y += piece.To - piece.From;
                    }

                    Footer?.Invoke(page, new PdfPageInfo(i + 1, pages.Count, MarginLeft,
                        PageHeight - MarginBottom - FooterHeight, width, FooterHeight));
                }
            }

            return pages.Count;
        }

        private List<List<(Block Block, double From, double To)>> Paginate(double width, double room)
        {
            var pages = new List<List<(Block, double, double)>>();
            var page = new List<(Block, double, double)>();
            double used = 0;

            void NewPage()
            {
                pages.Add(page);
                page = new List<(Block, double, double)>();
                used = 0;
            }

            void Place(Block block, IReadOnlyList<Block>? header)
            {
                double headerHeight = header?.Sum(h => h.Height) ?? 0;
                // A header that leaves no useful room is not repeated.
                if (headerHeight > room / 2) headerHeight = 0;

                void Continue()
                {
                    NewPage();
                    if (headerHeight == 0) return;
                    foreach (var h in header!)
                        page.Add((h, 0, h.Height));
                    used = headerHeight;
                }

                if (used + block.Height > room + 0.01 && block.Height <= room - headerHeight && page.Count > 0) Continue();

                double from = 0;
                while (block.Height - from > room - used + 0.01)
                {
                    // Taller than a page: cut between text lines.
                    double limit = from + room - used;
                    double cut = block.Cuts().Where(c => c > from + 0.5 && c <= limit + 0.01).DefaultIfEmpty(0).Max();
                    if (cut == 0)
                    {
                        if (page.Count > 0 && used > headerHeight)
                        {
                            Continue();
                            continue;
                        }

                        cut = limit;
                    }

                    page.Add((block, from, cut));
                    from = cut;
                    Continue();
                }

                page.Add((block, from, block.Height));
                used += block.Height - from;
            }

            foreach (var item in _content)
            {
                switch (item)
                {
                    case PdfParagraph paragraph:
                        Place(new TextBlockStrip(_fonts, paragraph, width), null);
                        break;
                    case PdfTable table:
                    {
                        var (header, body) = Rows(table);
                        double headerHeight = header.Sum(h => h.Height);
                        // Keep the header together with the first row.
                        double first = headerHeight + (body.Count > 0 ? body[0].Height : 0);
                        if (page.Count > 0 && used + first > room + 0.01 && first <= room) NewPage();
                        foreach (var block in header)
                            Place(block, null);
                        foreach (var block in body)
                            Place(block, header);
                        break;
                    }
                    case ValueTuple<PngImage, double, double> image:
                        Place(new ImageStrip(image.Item1, image.Item2, image.Item3), null);
                        break;
                    default:
                        if (page.Count > 0) NewPage();
                        break;
                }
            }

            if (page.Count > 0 || pages.Count == 0) pages.Add(page);
            return pages;
        }

        /// <summary>Lays out a table as blocks of rows that row spans tie together.</summary>
        private (List<Block> Header, List<Block> Body) Rows(PdfTable table)
        {
            int columns = table.ColumnWidths.Count, count = table.Rows.Count;
            var x = new double[columns + 1];
            for (int i = 0; i < columns; i++) x[i + 1] = x[i] + table.ColumnWidths[i];

            var taken = new HashSet<(int, int)>();
            var cells = new List<PlacedCell>();
            for (int r = 0; r < count; r++)
            {
                int c = 0;
                foreach (var cell in table.Rows[r].Cells)
                {
                    while (taken.Contains((r, c))) c++;
                    int across = Math.Max(1, cell.ColSpan), down = Math.Min(Math.Max(1, cell.RowSpan), count - r);
                    if (c + across > columns)
                        throw new InvalidOperationException("Row " + (r + 1) + " has more cells than the table has columns.");
                    for (int i = 0; i < down; i++)
                        for (int k = 0; k < across; k++)
                            taken.Add((r + i, c + k));
                    cells.Add(new PlacedCell(cell, r, down, x[c], x[c + across] - x[c]));
                    c += across;
                }
            }

            var heights = table.Rows.Select(r => r.MinHeight).ToArray();
            foreach (var cell in cells.OrderBy(c => c.RowSpan))
            {
                var text = PdfTextBlock.Create(_fonts, cell.Cell.Paragraphs, cell.Width - cell.Cell.Padding * 2);
                cell.TextHeight = text.Height;
                double needed = text.Height + cell.Cell.Padding * 2, have = 0;
                for (int i = 0; i < cell.RowSpan; i++) have += heights[cell.Row + i];
                if (needed > have) heights[cell.Row + cell.RowSpan - 1] += needed - have;
            }

            var header = new List<Block>();
            var body = new List<Block>();
            for (int start = 0; start < count;)
            {
                int end = start + 1;
                for (bool grew = true; grew;)
                {
                    grew = false;
                    foreach (var cell in cells)
                    {
                        if (cell.Row < end && cell.Row >= start && cell.Row + cell.RowSpan > end)
                        {
                            end = cell.Row + cell.RowSpan;
                            grew = true;
                        }
                    }
                }

                var block = new RowStrip(_fonts);
                var top = new double[end - start + 1];
                for (int i = start; i < end; i++) top[i - start + 1] = top[i - start] + heights[i];
                block.Height = top[end - start];
                block.Boundaries.AddRange(top);
                foreach (var cell in cells.Where(c => c.Row >= start && c.Row < end))
                {
                    cell.Y = top[cell.Row - start];
                    cell.Height = top[cell.Row - start + cell.RowSpan] - cell.Y;
                    block.Cells.Add(cell);
                }

                (start < table.HeaderRows ? header : body).Add(block);
                start = end;
            }

            return (header, body);
        }

        private abstract class Block
        {
            public double Height;
            public abstract void Draw(PdfPageCanvas canvas, double x, double y);

            /// <summary>Offsets at which the block can be split.</summary>
            public abstract IEnumerable<double> Cuts();
        }

        private sealed class TextBlockStrip : Block
        {
            private readonly PdfTextBlock _text;
            private readonly double _width;

            public TextBlockStrip(FontLibrary fonts, PdfParagraph paragraph, double width)
            {
                _width = width;
                _text = PdfTextBlock.Create(fonts, new[] { paragraph }, width);
                Height = _text.Height;
            }

            public override void Draw(PdfPageCanvas canvas, double x, double y) => canvas.DrawText(_text, x, y, _width);

            public override IEnumerable<double> Cuts() => _text.LineBoundaries();
        }

        private sealed class ImageStrip : Block
        {
            private readonly PngImage _image;
            private readonly double _width;

            public ImageStrip(PngImage image, double width, double height)
            {
                _image = image;
                _width = width;
                Height = height;
            }

            public override void Draw(PdfPageCanvas canvas, double x, double y) =>
                canvas.DrawImageProportional(_image, x, y, _width, Height);

            public override IEnumerable<double> Cuts() => Enumerable.Empty<double>();
        }

        private sealed class PlacedCell
        {
            public PlacedCell(PdfTableCell cell, int row, int rowSpan, double x, double width)
            {
                Cell = cell;
                Row = row;
                RowSpan = rowSpan;
                X = x;
                Width = width;
            }

            public PdfTableCell Cell { get; }
            public int Row { get; }
            public int RowSpan { get; }
            public double X { get; }
            public double Width { get; }
            public double Y, Height, TextHeight;

            public double TextTop
            {
                get
                {
                    double free = Math.Max(0, Height - Cell.Padding * 2 - TextHeight);
                    return Y + Cell.Padding + (Cell.VerticalAlign == PdfVerticalAlign.Middle ? free / 2
                        : Cell.VerticalAlign == PdfVerticalAlign.Bottom ? free : 0);
                }
            }
        }

        private sealed class RowStrip : Block
        {
            private readonly FontLibrary _fonts;

            public RowStrip(FontLibrary fonts) => _fonts = fonts;

            public readonly List<PlacedCell> Cells = new List<PlacedCell>();
            public readonly List<double> Boundaries = new List<double>();

            // Wrapped again when drawn, so that large tables do not keep every glyph in memory.
            private PdfTextBlock Wrap(PlacedCell cell) =>
                PdfTextBlock.Create(_fonts, cell.Cell.Paragraphs, cell.Width - cell.Cell.Padding * 2);

            public override void Draw(PdfPageCanvas canvas, double x, double y)
            {
                foreach (var cell in Cells)
                {
                    if (cell.Cell.Background is { } background)
                        canvas.FillRectangle(x + cell.X, y + cell.Y, cell.Width, cell.Height, background);
                }

                foreach (var cell in Cells)
                {
                    canvas.DrawText(Wrap(cell), x + cell.X + cell.Cell.Padding, y + cell.TextTop, cell.Width - cell.Cell.Padding * 2);
                    double left = x + cell.X, right = left + cell.Width, top = y + cell.Y, bottom = top + cell.Height;
                    if (cell.Cell.LeftBorder is { } l) canvas.DrawLine(left, top, left, bottom, l);
                    if (cell.Cell.RightBorder is { } r) canvas.DrawLine(right, top, right, bottom, r);
                    if (cell.Cell.TopBorder is { } t) canvas.DrawLine(left, top, right, top, t);
                    if (cell.Cell.BottomBorder is { } b) canvas.DrawLine(left, bottom, right, bottom, b);
                }
            }

            public override IEnumerable<double> Cuts()
            {
                // A cut is usable when it does not run through a line of text in any cell.
                var lines = new List<(double Top, double Bottom)>();
                var candidates = new List<double>(Boundaries);
                foreach (var cell in Cells)
                {
                    double top = cell.TextTop, previous = -1;
                    foreach (var boundary in Wrap(cell).LineBoundaries())
                    {
                        double at = top + boundary;
                        if (previous >= 0) lines.Add((previous, at));
                        candidates.Add(at);
                        previous = at;
                    }
                }

                return candidates.Where(c => !lines.Any(line => c > line.Top + 0.01 && c < line.Bottom - 0.01));
            }
        }
    }
}
