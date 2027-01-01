using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Exception;

namespace PdfLib.Html
{
    /// <summary>
    /// One endless page. Content is placed here first and then cut into pages. Distances are measured from the top,
    /// downwards. The Y of an element is its baseline (text) or its bottom edge (images and rectangles).
    /// </summary>
    internal sealed class Canvas
    {
        private const double Epsilon = 0.001;
        private const int MaxRepeated = 500_000;

        private static readonly Side[] Sides = { Side.Top, Side.Right, Side.Bottom, Side.Left };

        /// <summary>Parts that are never cut.</summary>
        private readonly List<Atom> _atoms = new List<Atom>();

        private readonly List<BoxDecoration> _decorations = new List<BoxDecoration>();

        /// <summary>Areas that stay on one page if they fit.</summary>
        private readonly List<Area> _keeps = new List<Area>();

        private readonly List<Header> _headers = new List<Header>();

        /// <summary>Positions of forced page breaks.</summary>
        private readonly List<double> _breaks = new List<double>();

        /// <summary>Gets the current end of the content.</summary>
        public Mark End => new Mark(_atoms.Count, _decorations.Count, _keeps.Count, _headers.Count);

        public void AddAtom(double top, double bottom, List<LayoutElement> elements) =>
            _atoms.Add(new Atom(top, bottom, elements));

        /// <summary>Adds a box behind everything that follows. Set its bottom when it is known.</summary>
        public void AddDecoration(BoxDecoration decoration) => _decorations.Add(decoration);

        public void KeepTogether(double top, double bottom) => _keeps.Add(new Area(top, bottom));

        public void AddPageBreak(double top) => _breaks.Add(top);

        /// <summary>
        /// Repeats the content between two marks on each page on which a table continues.
        /// </summary>
        /// <param name="from">Start of the content.</param>
        /// <param name="to">End of the content.</param>
        /// <param name="top">Upper edge.</param>
        /// <param name="bottom">Lower edge.</param>
        /// <param name="end">End of the last row of the table.</param>
        public void RepeatHeader(Mark from, Mark to, double top, double bottom, double end) =>
            _headers.Add(new Header(from, to, top, bottom, end));

        /// <summary>
        /// Makes the content between two marks transparent, or transforms it around a point.
        /// </summary>
        public void AddEffect(Mark from, Mark to, double opacity, Matrix? matrix, double x, double y)
        {
            for (var i = from.Atoms; i < to.Atoms; i++)
            {
                foreach (var element in _atoms[i].Elements)
                    element.AddEffect(opacity, matrix, x - element.X, element.Y - y);
            }
            for (var i = from.Decorations; i < to.Decorations; i++)
            {
                var box = _decorations[i];
                box.Opacity *= opacity;
                if (matrix != null)
                    box.Transform = Matrix.Append(box.Transform, matrix, x - box.X, box.Top - y);
            }
        }

        /// <summary>Adds the content of another canvas, which must not be used afterwards.</summary>
        public void Merge(Canvas other, double x, double y)
        {
            other.Shift(default, other.End, y);
            var mark = End;
            foreach (var header in other._headers)
                _headers.Add(new Header(mark.Add(header.From), mark.Add(header.To), header.Top, header.Bottom, header.End));
            foreach (var atom in other._atoms)
            {
                foreach (var element in atom.Elements)
                    element.X += x;
                _atoms.Add(atom);
            }
            foreach (var decoration in other._decorations)
            {
                decoration.X += x;
                _decorations.Add(decoration);
            }
            _keeps.AddRange(other._keeps);
        }

        /// <summary>Moves the content between two marks down.</summary>
        public void Shift(Mark from, Mark to, double distance)
        {
            for (var i = from.Atoms; i < to.Atoms; i++)
            {
                _atoms[i].Shift(distance);
                foreach (var element in _atoms[i].Elements)
                    element.Y += distance;
            }
            for (var i = from.Decorations; i < to.Decorations; i++)
            {
                _decorations[i].Top += distance;
                _decorations[i].Bottom += distance;
            }
            for (var i = from.Keeps; i < to.Keeps; i++)
                _keeps[i].Shift(distance);
            for (var i = from.Headers; i < to.Headers; i++)
            {
                _headers[i].Shift(distance);
                _headers[i].End += distance;
            }
        }

        /// <summary>
        /// Gets everything as if the page had no end. The canvas must not be used afterwards.
        /// </summary>
        /// <param name="left">Distance from the left.</param>
        /// <param name="top">PDF coordinate of the upper end.</param>
        public List<LayoutElement> GetElements(double left, double top)
        {
            var page = new LayoutPage(1);
            foreach (var box in _decorations)
            {
                if (box.Bottom - box.Top > Epsilon)
                {
                    box.X += left;
                    DrawBox(page, box, 0, double.MaxValue, top);
                }
            }
            foreach (var atom in _atoms)
            {
                foreach (var element in atom.Elements)
                {
                    element.X += left;
                    element.Y = top - element.Y;
                    page.Elements.Add(element);
                }
            }

            return page.Elements;
        }

        /// <summary>Cuts the canvas into pages.</summary>
        /// <param name="contentLeft">Distance of the content area from the left.</param>
        /// <param name="contentTop">PDF coordinate of the upper end of the content area.</param>
        /// <param name="contentHeight">Height of the content area.</param>
        /// <param name="maxPages">Number of pages after which an exception is thrown.</param>
        public List<LayoutPage> Paginate(double contentLeft, double contentTop, double contentHeight, int maxPages)
        {
            foreach (var box in _decorations)
                box.X += contentLeft;

            // Elements are moved when they are placed, so headers need a copy.
            foreach (var header in _headers)
            {
                for (var i = header.From.Atoms; i < header.To.Atoms; i++)
                    header.Elements.AddRange(_atoms[i].Elements.Select(element => element.Clone()));
            }
            var headers = _headers.OrderBy(header => header.Bottom).ToList();
            var atoms = _atoms.OrderBy(atom => atom.Top).ToList();
            var ranges = atoms.Concat(_keeps.Where(keep => keep.Bottom - keep.Top <= contentHeight))
                .OrderBy(range => range.Top).ToList();
            var boxes = Enumerable.Range(0, _decorations.Count)
                .Where(index => _decorations[index].Bottom - _decorations[index].Top > Epsilon)
                .OrderBy(index => _decorations[index].Top).ToList();
            _breaks.Sort();

            var pages = new List<LayoutPage>();
            int atomIndex = 0, rangeIndex = 0, boxIndex = 0, breakIndex = 0, headerIndex = 0, repeated = 0;
            var openHeaders = new List<Header>();
            var active = new SortedSet<int>();
            double start = 0;
            bool isOpen;

            do
            {
                if (pages.Count >= maxPages)
                    throw new ConversionException("The document has more than " + maxPages + " pages");
                var page = new LayoutPage(pages.Count + 1);
                pages.Add(page);

                // Headers of the tables that continue here take up the top of the page.
                for (; headerIndex < headers.Count && headers[headerIndex].Bottom <= start + Epsilon; headerIndex++)
                    openHeaders.Add(headers[headerIndex]);
                openHeaders.RemoveAll(header => header.End <= start + Epsilon);
                var pageHeaders = new List<(Header Header, double Offset)>();
                double reserved = 0;
                foreach (var header in openHeaders)
                {
                    if (reserved + header.Bottom - header.Top <= contentHeight / 2)
                    {
                        pageHeaders.Add((header, reserved));
                        reserved += header.Bottom - header.Top;
                    }
                }
                var pageTop = contentTop - reserved;
                var end = start + contentHeight - reserved;

                while (breakIndex < _breaks.Count && _breaks[breakIndex] <= start + Epsilon)
                    breakIndex++;
                if (breakIndex < _breaks.Count && _breaks[breakIndex] < end)
                    end = _breaks[breakIndex];

                // Move the end up until it cuts nothing that has to stay whole
                var candidates = new List<Area>();
                for (; rangeIndex < ranges.Count && ranges[rangeIndex].Top < end - Epsilon; rangeIndex++)
                    candidates.Add(ranges[rangeIndex]);
                foreach (var candidate in candidates.OrderByDescending(candidate => candidate.Bottom))
                {
                    if (candidate.Bottom > end + Epsilon && candidate.Top < end - Epsilon && candidate.Top > start + Epsilon)
                        end = candidate.Top;
                }
                while (rangeIndex > 0 && ranges[rangeIndex - 1].Top >= end - Epsilon)
                    rangeIndex--;

                for (; boxIndex < boxes.Count && _decorations[boxes[boxIndex]].Top < end - Epsilon; boxIndex++)
                    active.Add(boxes[boxIndex]);
                foreach (var index in active)
                {
                    var box = _decorations[index];
                    double extra = 0;
                    if (box.Top < start - Epsilon)
                    {
                        // A box around the whole table is also around its header.
                        foreach (var (header, _) in pageHeaders)
                        {
                            if (index < header.From.Decorations && box.Top <= header.Top + Epsilon && box.Bottom >= header.Bottom - Epsilon)
                                extra += header.Bottom - header.Top;
                        }
                    }
                    DrawBox(page, box, start, end, pageTop, extra);
                }
                active.RemoveWhere(index => _decorations[index].Bottom <= end + Epsilon);

                foreach (var (header, offset) in pageHeaders)
                {
                    repeated += header.To.Decorations - header.From.Decorations + header.Elements.Count;
                    if (repeated > MaxRepeated)
                        throw new ConversionException("The headers of the tables are repeated too often");
                    for (var i = header.From.Decorations; i < header.To.Decorations; i++)
                    {
                        if (_decorations[i].Bottom - _decorations[i].Top > Epsilon)
                            DrawBox(page, _decorations[i], header.Top, double.MaxValue, contentTop - offset);
                    }
                    foreach (var original in header.Elements)
                    {
                        var element = original.Clone();
                        element.X += contentLeft;
                        element.Y = contentTop - offset - (element.Y - header.Top);
                        page.Elements.Add(element);
                    }
                }

                for (; atomIndex < atoms.Count && atoms[atomIndex].Top < end - Epsilon; atomIndex++)
                {
                    foreach (var element in atoms[atomIndex].Elements)
                    {
                        element.X += contentLeft;
                        element.Y = pageTop - (element.Y - start);
                        page.Elements.Add(element);
                    }
                }

                // Skip empty space at the top of the next page
                var next = double.MaxValue;
                if (atomIndex < atoms.Count)
                    next = atoms[atomIndex].Top;
                if (boxIndex < boxes.Count)
                    next = Math.Min(next, _decorations[boxes[boxIndex]].Top);
                isOpen = active.Count > 0 || next < double.MaxValue;
                start = active.Count > 0 || !isOpen ? end : Math.Max(end, next);
            }
            while (isOpen);

            return pages;
        }

        /// <param name="page">The page to draw on.</param>
        /// <param name="box">The box.</param>
        /// <param name="start">Start of the page on the canvas.</param>
        /// <param name="end">End of the page on the canvas.</param>
        /// <param name="contentTop">PDF coordinate of the start.</param>
        /// <param name="extra">Height to add above a box that continues from the page before.</param>
        private static void DrawBox(LayoutPage page, BoxDecoration box, double start, double end, double contentTop, double extra = 0)
        {
            var top = Math.Max(box.Top, start);
            var bottom = Math.Min(box.Bottom, end);
            var y = contentTop - (bottom - start);
            var height = bottom - top + extra;

            var radii = box.GetRadii(box.Bottom - box.Top);
            var borders = box.Borders;
            var isFirst = box.Top >= start - Epsilon;
            var isLast = box.Bottom <= end + Epsilon;
            if (radii.Length > 0)
            {
                // Only the real ends of a box are round, not where a page cuts it.
                if (!isFirst)
                    radii[0] = radii[1] = 0;
                if (!isLast)
                    radii[2] = radii[3] = 0;
            }

            var elements = new List<LayoutElement>();
            if (box.Background is Rgba background)
            {
                var area = LayoutElement.Fill(background, box.X, y, box.Width, height);
                area.Radii = radii;
                elements.Add(area);
            }

            if (isFirst && isLast && borders.Count == 4 && borders.Values.Distinct().Count() == 1)
            {
                var outline = LayoutElement.Outline(borders[Side.Top].Color, borders[Side.Top].Width, box.X, y, box.Width, height);
                outline.Radii = radii;
                elements.Add(outline);
            }
            else if (borders.Count > 0)
            {
                DrawBorders(elements, box, y, height, isFirst, isLast, radii);
            }

            foreach (var element in elements)
            {
                element.AddEffect(box.Opacity, box.Transform, box.X - element.X, contentTop - (box.Top - start) - element.Y);
                page.Elements.Add(element);
            }
        }

        private static void DrawBorders(
            List<LayoutElement> elements, BoxDecoration box, double y, double height, bool isFirst, bool isLast, double[] radii)
        {
            var borders = box.Borders;
            double GetWidth(Side side, double other) => borders.TryGetValue(side, out var border) ? border.Width : other;

            var widest = borders.Values.Max(border => border.Width) / 2;
            var clipRadii = radii.Select(radius => radius > 0 ? radius + widest : 0).ToArray();
            var above = isFirst ? GetWidth(Side.Top, 0) / 2 : 0;
            var below = isLast ? GetWidth(Side.Bottom, box.Shared.TryGetValue(Side.Bottom, out var shared) ? shared : 0) / 2 : 0;

            foreach (var side in Sides)
            {
                if (!borders.TryGetValue(side, out var border) || (side == Side.Top && !isFirst) || (side == Side.Bottom && !isLast))
                    continue;
                var (width, color) = border;
                var half = width / 2;
                var lower = y;
                var length = height;
                var before = half;
                var after = half;
                if (color.Alpha < 1)
                {
                    // The corners belong to the upper and lower border. Drawn twice, they would be darker.
                    lower = y + below;
                    length = Math.Max(0, height - above - below);
                    before = GetWidth(Side.Left, width) / 2;
                    after = box.Shared.TryGetValue(Side.Right, out var right) ? -right / 2 : GetWidth(Side.Right, width) / 2;
                }

                LayoutElement line;
                if (side == Side.Top || side == Side.Bottom)
                {
                    line = LayoutElement.Fill(color, box.X - before, (side == Side.Top ? y + height : y) - half,
                        Math.Max(0, box.Width + before + after), width);
                }
                else
                {
                    line = LayoutElement.Fill(color, (side == Side.Left ? box.X : box.X + box.Width) - half, lower, width, length);
                }
                if (radii.Length > 0)
                {
                    line.Clip = new LayoutElement.ClipArea(box.X - widest - line.X, y - widest - line.Y,
                        box.Width + 2 * widest, height + 2 * widest, clipRadii);
                }
                elements.Add(line);
            }
        }

        /// <summary>A place in the order of the content.</summary>
        internal readonly struct Mark
        {
            public Mark(int atoms, int decorations, int keeps, int headers)
            {
                Atoms = atoms;
                Decorations = decorations;
                Keeps = keeps;
                Headers = headers;
            }

            public int Atoms { get; }

            public int Decorations { get; }

            public int Keeps { get; }

            public int Headers { get; }

            public Mark Add(Mark other) => new Mark(
                Atoms + other.Atoms, Decorations + other.Decorations, Keeps + other.Keeps, Headers + other.Headers);
        }

        private class Area
        {
            public Area(double top, double bottom)
            {
                Top = top;
                Bottom = bottom;
            }

            public double Top { get; private set; }

            public double Bottom { get; private set; }

            public void Shift(double distance)
            {
                Top += distance;
                Bottom += distance;
            }
        }

        private sealed class Atom : Area
        {
            public Atom(double top, double bottom, List<LayoutElement> elements)
                : base(top, bottom)
            {
                Elements = elements;
            }

            public List<LayoutElement> Elements { get; }
        }

        /// <summary>The header of a table, to repeat on the following pages.</summary>
        private sealed class Header : Area
        {
            public Header(Mark from, Mark to, double top, double bottom, double end)
                : base(top, bottom)
            {
                From = from;
                To = to;
                End = end;
            }

            public Mark From { get; }

            public Mark To { get; }

            public double End { get; set; }

            public List<LayoutElement> Elements { get; } = new List<LayoutElement>();
        }
    }
}
