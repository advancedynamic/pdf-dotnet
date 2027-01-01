using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PdfLib.Color;
using PdfLib.Content;
using PdfLib.Content.Text;
using PdfLib.Document;
using PdfLib.Exception;
using PdfLib.Html;
using PdfLib.Page;

namespace PdfLib.Conversion
{
    /// <summary>
    /// Converts PPTX files to PDF. Each slide is fitted into the page. Text, tables, JPEG and PNG pictures and the colors of
    /// simple shapes are converted. Rotation, effects, charts, SmartArt and the outline of other than rectangular and elliptic
    /// shapes are not. Files that exceed <see cref="OfficeLimits"/> or have a DTD are refused.
    /// </summary>
    public sealed class PptxToPdfConverter : OfficeConverter
    {
        /// <summary>Largest side of a page in PDF.</summary>
        private const double MaxPageSize = 14400;

        /// <summary>Space between slides on the same page.</summary>
        private const double Gap = 18;

        private static readonly RgbColor FrameColor = new RgbColor(0.78, 0.78, 0.78);

        private readonly PptxToPdfOptions _options;

        /// <summary>Creates a converter with the default options.</summary>
        public PptxToPdfConverter() : this(new PptxToPdfOptions())
        {
        }

        /// <summary>Creates a converter.</summary>
        public PptxToPdfConverter(PptxToPdfOptions options) : base("PPTX")
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        private protected override OfficeLimits Limits => _options.Limits;

        private protected override string PdfVersion => _options.PdfVersion;

        private protected override PdfDocument Convert(OfficeFileReader file, List<string> warnings)
        {
            var reader = new PptxReader(file, _options, Fonts);
            var (slideWidth, slideHeight) = reader.SlideSize;
            var isWholePage = _options.UseSlideSize && _options.SlidesPerPage == 1;
            PageSize size;
            double left = 0, top = 0, right = 0, bottom = 0;
            if (isWholePage)
            {
                var factor = Math.Min(1, MaxPageSize / Math.Max(slideWidth, slideHeight));
                size = new PageSize(slideWidth * factor, slideHeight * factor);
            }
            else
            {
                size = _options.PageSize ?? PageSize.A4();
                size = _options.Landscape ? size.Landscape() : size;
                (left, top, right, bottom) = (_options.MarginLeft, _options.MarginTop, _options.MarginRight, _options.MarginBottom);
                if (!(size.Width - left - right >= 10 && size.Height - top - bottom >= 10))
                    throw new ArgumentException("The margins leave no space for content");
            }

            var (columns, rows) = GetGrid(size);
            var cellWidth = (size.Width - left - right - (columns - 1) * Gap) / columns;
            var cellHeight = (size.Height - top - bottom - (rows - 1) * Gap) / rows;
            if (cellWidth <= 0 || cellHeight <= 0)
                throw new ArgumentException("The margins leave no space for content");
            var scale = Math.Min(cellWidth / slideWidth, cellHeight / slideHeight);

            var pdf = PdfDocument.Create();
            var breaker = new LineBreaker();
            Page.Page? page = null;
            var (index, pages) = (0, 0);
            foreach (var slide in reader.Read(_options.Slides))
            {
                var position = index++ % (columns * rows);
                if (page == null || position == 0)
                {
                    if (++pages > _options.Limits.MaxPages)
                        throw new ConversionException("The document has more than " + _options.Limits.MaxPages + " pages");
                    page = new Page.Page(size);
                    pdf.AddPageObject(page);
                }

                // The slide is in the middle of its part of the page.
                var x = left + position % columns * (cellWidth + Gap) + (cellWidth - slideWidth * scale) / 2;
                var y = size.Height - top - position / columns * (cellHeight + Gap) - cellHeight + (cellHeight - slideHeight * scale) / 2;
                var stream = page.Graphics;
                stream.SaveState().Transform(scale, 0, 0, scale, x, y);
                stream.Rectangle(0, 0, slideWidth, slideHeight).Clip().EndPath();
                stream.SetFillColor((slide.Background ?? new Rgba(1, 1, 1, 1)).ToRgbColor()).Rectangle(0, 0, slideWidth, slideHeight).Fill();
                foreach (var shape in slide.Shapes)
                    DrawShape(page, shape, breaker, slideWidth, slideHeight);
                stream.RestoreState();
                if (isWholePage)
                    continue;

                stream.SaveState().SetLineWidth(1).SetStrokeColor(FrameColor);
                stream.Rectangle(x, y, slideWidth * scale, slideHeight * scale).Stroke().RestoreState();
                if (_options.ShowSlideNumbers)
                {
                    page.AddText(
                        slide.Number.ToString(CultureInfo.InvariantCulture),
                        columns * rows > 1 ? x : size.Width - right - 20, columns * rows > 1 ? y - 11 : bottom - 15,
                        new TextStyle(Fonts.Resolve(_options.DefaultFontFamily), 10, new RgbColor(0.5, 0.5, 0.5)));
                }
            }

            if (page == null)
            {
                if (_options.Slides != null)
                    throw new ArgumentException("The presentation has none of the selected slides");
                pdf.AddPageObject(new Page.Page(size));
            }
            AddMissing(warnings, breaker.MissingCharacters);

            return pdf;
        }

        /// <summary>Gets the number of columns and rows of slides on a page.</summary>
        private (int Columns, int Rows) GetGrid(PageSize size)
        {
            var isLandscape = size.Width > size.Height;
            switch (_options.SlidesPerPage)
            {
                case 1: return (1, 1);
                case 2: return isLandscape ? (2, 1) : (1, 2);
                case 4: return (2, 2);
                case 6: return isLandscape ? (3, 2) : (2, 3);
                case 9: return (3, 3);
                default: throw new ArgumentException("The number of slides on a page must be 1, 2, 4, 6 or 9");
            }
        }

        private static void DrawShape(Page.Page page, PptxShape shape, LineBreaker breaker, double slideWidth, double slideHeight)
        {
            var stream = page.Graphics;
            var bottom = slideHeight - shape.Y - shape.Height;
            if (shape.Geometry == PptxGeometry.Line)
            {
                if (shape.Stroke is Rgba color)
                {
                    var (start, end) = shape.IsRising ? (bottom, bottom + shape.Height) : (bottom + shape.Height, bottom);
                    stream.SaveState().SetLineWidth(shape.StrokeWidth).SetStrokeColor(color.ToRgbColor());
                    stream.MoveTo(shape.X, start).LineTo(shape.X + shape.Width, end).Stroke().RestoreState();
                }
            }
            else if ((shape.Fill != null || shape.Stroke != null) && shape.Width > 0 && shape.Height > 0)
            {
                DrawOutline(stream, shape, bottom);
            }

            if (shape.Image != null && shape.Width > 0 && shape.Height > 0)
                page.DrawImage(shape.Image, shape.X, bottom, shape.Width, shape.Height);
            if (shape.Paragraphs.Count > 0)
                DrawText(page, shape, breaker, slideWidth, slideHeight);
        }

        private static void DrawOutline(ContentStream stream, PptxShape shape, double bottom)
        {
            stream.SaveState();
            if (shape.Fill is Rgba fill)
                stream.SetFillColor(fill.ToRgbColor());
            if (shape.Stroke is Rgba stroke)
                stream.SetStrokeColor(stroke.ToRgbColor()).SetLineWidth(shape.StrokeWidth);

            if (shape.Geometry == PptxGeometry.Ellipse)
                stream.Ellipse(shape.X + shape.Width / 2, bottom + shape.Height / 2, shape.Width / 2, shape.Height / 2).ClosePath();
            else
                stream.Rectangle(shape.X, bottom, shape.Width, shape.Height);

            if (shape.Stroke == null)
                stream.Fill();
            else if (shape.Fill == null)
                stream.Stroke();
            else
                stream.FillAndStroke();
            stream.RestoreState();
        }

        private static void DrawText(Page.Page page, PptxShape shape, LineBreaker breaker, double slideWidth, double slideHeight)
        {
            // Text is placed in the largest rectangle inside an ellipse.
            var side = shape.Geometry == PptxGeometry.Ellipse ? (1 - Math.Sqrt(0.5)) / 2 : 0;
            var left = shape.Insets[0] + shape.Width * side;
            var top = shape.Insets[1] + shape.Height * side;
            var right = shape.Insets[2] + shape.Width * side;
            var bottom = shape.Insets[3] + shape.Height * side;
            var width = shape.Width - left - right;
            // Without a usable size the text gets the space up to the edge of the slide.
            if (width < 10)
                width = Math.Max(10, slideWidth - shape.X - left - right);

            var (markers, lines, height) = BreakText(shape, breaker, width);
            if (shape.IsCentered && lines.Count > 0)
            {
                var start = lines.Min(line => line.X);
                var end = lines.Max(line => line.X + line.Line.Width);
                left += (width - end + start) / 2 - start;
            }

            var y = shape.Y + top;
            if (shape.Height > 0 && (shape.Anchor == "ctr" || shape.Anchor == "b"))
                y += (shape.Height - top - bottom - height) / (shape.Anchor == "b" ? 1 : 2);

            var elements = new List<LayoutElement>();
            foreach (var (line, x, distance) in markers.Concat(lines))
            {
                elements.Clear();
                foreach (var segment in line.Segments)
                    LayoutEngine.AddSegment(elements, segment, shape.X + left + x, 0);
                foreach (var element in elements)
                {
                    element.Y = slideHeight - y - distance - line.Ascent - element.Y;
                    LayoutRenderer.RenderElement(page, element);
                }
            }
        }

        /// <summary>Breaks the paragraphs of a shape into lines. Y is the distance from the top of the text.</summary>
        private static (List<(TextLine Line, double X, double Y)> Markers, List<(TextLine Line, double X, double Y)> Lines, double Height) BreakText(
            PptxShape shape, LineBreaker breaker, double width)
        {
            const double unlimited = 1e6;
            var lines = new List<(TextLine, double, double)>();
            var markers = new List<(TextLine, double, double)>();
            var y = 0.0;
            foreach (var paragraph in shape.Paragraphs)
            {
                var margin = Math.Min(paragraph.MarginLeft, width - 10);
                var available = width - margin;
                if (paragraph != shape.Paragraphs[0])
                    y += paragraph.SpaceBefore;

                var marker = paragraph.Marker;
                var indent = marker == null ? Math.Max(0, paragraph.Indent) : 0;
                foreach (var line in breaker.Break(paragraph.Runs, shape.Wraps ? available : unlimited, indent))
                {
                    var offset = paragraph.Align == "center" ? (available - line.Width) / 2
                        : paragraph.Align == "right" ? available - line.Width : 0;
                    offset = margin + (shape.Wraps ? Math.Max(0, offset) : offset);
                    if (marker != null)
                    {
                        var text = breaker.Break(new List<TextRun> { marker }, unlimited)[0];
                        var distance = paragraph.Indent < 0 ? -paragraph.Indent : text.Width + 4;
                        markers.Add((text, offset - distance, y + line.Ascent - text.Ascent));
                        marker = null;
                    }
                    lines.Add((line, offset, y));
                    y += line.Height;
                }
                y += paragraph.SpaceAfter;
            }

            return (markers, lines, y);
        }
    }
}
