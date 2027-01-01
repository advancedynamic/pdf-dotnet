using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Content;
using PdfLib.Content.Text;
using PdfLib.Document;
using PdfLib.Page;

namespace PdfLib.Html
{
    /// <summary>Draws laid out pages.</summary>
    internal sealed class LayoutRenderer
    {
        /// <summary>Distance of the control points from a corner, for a curve close to a circle.</summary>
        private const double Curve = 1 - 0.5523;

        private readonly bool _addsLinks;
        private readonly string? _baseUrl;

        /// <param name="addsLinks">Whether links can be clicked.</param>
        /// <param name="baseUrl">URL for relative links. Without it they can not be clicked.</param>
        public LayoutRenderer(bool addsLinks, string? baseUrl)
        {
            _addsLinks = addsLinks;
            _baseUrl = baseUrl;
        }

        public PdfDocument Render(List<LayoutPage> pages, PageSize pageSize)
        {
            var pdf = PdfDocument.Create();
            foreach (var layoutPage in pages)
            {
                var page = new Page.Page(pageSize);
                foreach (var element in layoutPage.Elements)
                {
                    RenderElement(page, element);
                    if (_addsLinks && element.Href != null)
                        AddLink(page, element, element.Href);
                }
                pdf.AddPageObject(page);
            }

            return pdf;
        }

        /// <summary>Draws an element, without its link.</summary>
        public static void RenderElement(Page.Page page, LayoutElement element)
        {
            var opacity = element.Opacity;
            if (opacity >= 1 && element.Transform == null && element.Clip == null)
            {
                DrawElement(page, element);
                return;
            }

            var stream = page.Graphics;
            stream.SaveState();
            if (opacity < 1)
                stream.SetOpacity(opacity);
            if (element.Transform != null)
            {
                var matrix = element.Transform.MoveTo(element.X, element.Y);
                stream.Transform(matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F);
            }
            if (element.Clip is LayoutElement.ClipArea clip)
            {
                AddRoundedPath(stream, element.X + clip.X, element.Y + clip.Y, clip.Width, clip.Height, clip.Radii);
                stream.Clip().EndPath();
            }
            DrawElement(page, element);
            stream.RestoreState();
        }

        private static void DrawElement(Page.Page page, LayoutElement element)
        {
            switch (element.Type)
            {
                case LayoutElementType.Text:
                    DrawText(page, element, element.Run!);
                    break;
                case LayoutElementType.Image:
                    if (element.Width > 0 && element.Height > 0)
                        page.DrawImage(element.Image!, element.X, element.Y, element.Width, element.Height);
                    break;
                case LayoutElementType.Rectangle:
                    DrawRectangle(page.Graphics, element);
                    break;
            }
        }

        private static void DrawText(Page.Page page, LayoutElement element, TextRun run)
        {
            var color = run.Color.ToRgbColor();
            var style = new TextStyle(run.Font, run.FontSize, color);
            if (run.Underline)
                style = style.WithUnderline(true, color);
            if (run.Strike)
                style = style.WithStrikethrough(true, color);
            if (run.LetterSpacing != 0)
                style = style.WithCharacterSpacing(run.LetterSpacing);
            page.AddText(element.Text, element.X, element.Y, style);
        }

        private static void DrawRectangle(ContentStream stream, LayoutElement element)
        {
            if (element.Dash != null)
            {
                stream.SaveState();
                if (element.LineWidth == null)
                {
                    DrawDashes(stream, element);
                    stream.RestoreState();
                    return;
                }
                // The corners are a little shorter than the sides that they replace.
                var length = 2 * (element.Width + element.Height) - 1.72 * element.Radii.Sum() / 2;
                SetDashes(stream, element.Dash == "dotted", element.LineWidth.Value, Math.Max(0, length), true, null);
            }
            if (element.LineWidth is double lineWidth)
                stream.SetStrokeColor(element.Color.ToRgbColor()).SetLineWidth(lineWidth);
            else
                stream.SetFillColor(element.Color.ToRgbColor());

            if (element.Radii.Sum() > 0)
                AddRoundedPath(stream, element.X, element.Y, element.Width, element.Height, element.Radii);
            else
                stream.Rectangle(element.X, element.Y, element.Width, element.Height);

            if (element.LineWidth != null)
                stream.Stroke();
            else
                stream.Fill();
            if (element.Dash != null)
                stream.RestoreState();
        }

        /// <summary>Draws a side of a border as a dashed or dotted line through the middle of its area.</summary>
        private static void DrawDashes(ContentStream stream, LayoutElement element)
        {
            var (size, length) = element.IsVertical ? (element.Width, element.Height) : (element.Height, element.Width);
            if (size <= 0 || length <= 0)
                return;

            var isDotted = element.Dash == "dotted";
            // Round dots reach over the ends of their line.
            var inset = isDotted ? Math.Min(size, length) / 2 : 0;
            var start = (element.IsVertical ? element.Y : element.X) + inset;
            var end = start + length - 2 * inset;
            var middle = (element.IsVertical ? element.X : element.Y) + size / 2;
            stream.SetStrokeColor(element.Color.ToRgbColor()).SetLineWidth(size);
            SetDashes(stream, isDotted, size, end - start, false, element.AlignsDashes ? start : (double?)null);
            if (element.IsVertical)
                stream.MoveTo(middle, start).LineTo(middle, end).Stroke();
            else
                stream.MoveTo(start, middle).LineTo(end, middle).Stroke();
        }

        /// <summary>Sets a pattern that begins and ends with a dash.</summary>
        /// <param name="stream">The content of the page.</param>
        /// <param name="isDotted">Whether to draw dots.</param>
        /// <param name="width">Width of the line.</param>
        /// <param name="length">Length of the line.</param>
        /// <param name="isClosed">Whether the end of the line is its start.</param>
        /// <param name="position">Place of the start, to get the same dashes as other lines instead.</param>
        private static void SetDashes(
            ContentStream stream, bool isDotted, double width, double length, bool isClosed, double? position)
        {
            var dash = isDotted ? 0 : width * (width < 2 ? 3 : 2);
            var gap = isDotted ? 2 * width : width * (width < 2 ? 2 : 1.5);
            if (isDotted)
                stream.SetLineCap(1);
            if (position is double place)
            {
                var phase = place % (dash + gap);
                stream.SetDashPattern(new[] { dash, gap }, phase < 0 ? phase + dash + gap : phase);
                return;
            }

            var room = length - (isClosed ? 0 : dash);
            var count = Math.Round(room / (dash + gap), MidpointRounding.AwayFromZero);
            if (count > 0)
                stream.SetDashPattern(new[] { dash, room / count - dash });
        }

        /// <summary>Adds a rectangle with round corners to the current path.</summary>
        /// <param name="stream">The content of the page.</param>
        /// <param name="x">Left edge.</param>
        /// <param name="y">Bottom edge.</param>
        /// <param name="width">Width.</param>
        /// <param name="height">Height.</param>
        /// <param name="radii">Radii from the upper left corner, clockwise.</param>
        private static void AddRoundedPath(ContentStream stream, double x, double y, double width, double height, double[] radii)
        {
            var (upperLeft, upperRight, lowerRight, lowerLeft) = (radii[0], radii[1], radii[2], radii[3]);
            var right = x + width;
            var top = y + height;

            stream.MoveTo(x + upperLeft, top)
                .LineTo(right - upperRight, top)
                .CurveTo(right - Curve * upperRight, top, right, top - Curve * upperRight, right, top - upperRight)
                .LineTo(right, y + lowerRight)
                .CurveTo(right, y + Curve * lowerRight, right - Curve * lowerRight, y, right - lowerRight, y)
                .LineTo(x + lowerLeft, y)
                .CurveTo(x + Curve * lowerLeft, y, x, y + Curve * lowerLeft, x, y + lowerLeft)
                .LineTo(x, top - upperLeft)
                .CurveTo(x, top - Curve * upperLeft, x + Curve * upperLeft, top, x + upperLeft, top)
                .ClosePath();
        }

        /// <summary>Makes an element clickable, if it links to a page or an address.</summary>
        private void AddLink(Page.Page page, LayoutElement element, string uri)
        {
            if (element.Width <= 0 || element.Height <= 0)
                return;
            if (!HttpFetcher.HasScheme(uri))
            {
                if (_baseUrl == null || uri[0] == '#')
                    return;
                uri = HttpFetcher.ResolveUrl(_baseUrl, uri);
            }

            uri = HttpFetcher.EscapeUrl(uri);
            // Documents may come from anywhere, so schemes that open files or run code are left out.
            var scheme = uri.Substring(0, Math.Max(0, uri.IndexOf(':'))).ToLowerInvariant();
            if (uri.Length == scheme.Length + 1 || (scheme != "http" && scheme != "https" && scheme != "mailto" && scheme != "tel"))
                return;

            var descent = element.Type == LayoutElementType.Text ? element.Height * 0.25 : 0;
            var (x, y, width, height) = GetArea(element, descent);
            if (width > 0 && height > 0)
                page.AddLink(x, y, width, height, uri);
        }

        /// <summary>Gets the rectangle around an element after its transformations.</summary>
        private static (double X, double Y, double Width, double Height) GetArea(LayoutElement element, double descent)
        {
            var left = element.X;
            var bottom = element.Y - descent;
            var right = left + element.Width;
            var top = element.Y + element.Height;
            var corners = new (double X, double Y)[] { (left, bottom), (right, bottom), (right, top), (left, top) };
            if (element.Transform != null)
            {
                var m = element.Transform.MoveTo(element.X, element.Y);
                corners = corners.Select(corner =>
                    (m.A * corner.X + m.C * corner.Y + m.E, m.B * corner.X + m.D * corner.Y + m.F)).ToArray();
            }

            var x = corners.Min(corner => corner.X);
            var y = corners.Min(corner => corner.Y);
            return (x, y, corners.Max(corner => corner.X) - x, corners.Max(corner => corner.Y) - y);
        }
    }
}
