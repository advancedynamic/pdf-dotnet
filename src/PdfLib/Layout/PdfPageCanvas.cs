using System;
using System.Globalization;
using System.Text;

namespace PdfLib.Layout
{
    /// <summary>
    /// Drawing surface of one page. Coordinates are points with the origin at the TOP left.
    /// </summary>
    public sealed class PdfPageCanvas
    {
        private readonly PdfDocumentStream _document;
        internal readonly StringBuilder Content = new StringBuilder();
        internal bool Closed;

        internal PdfPageCanvas(PdfDocumentStream document, double width, double height)
        {
            _document = document;
            Width = width;
            Height = height;
        }

        /// <summary>Page width in points.</summary>
        public double Width { get; }

        /// <summary>Page height in points.</summary>
        public double Height { get; }

        /// <summary>Saves the graphics state and limits drawing to a rectangle.</summary>
        public void BeginClip(double x, double y, double width, double height)
        {
            Check();
            Content.Append("q ").Append(Rect(x, y, width, height)).Append(" re W n\n");
        }

        /// <summary>Ends the last <see cref="BeginClip"/>.</summary>
        public void EndClip() => Content.Append("Q\n");

        /// <summary>Scales everything drawn afterwards around the top left corner, until <see cref="EndClip"/>.</summary>
        public void BeginScale(double scale)
        {
            Check();
            Content.Append("q ").Append(N(scale)).Append(" 0 0 ").Append(N(scale)).Append(" 0 ")
                .Append(N(Height * (1 - scale))).Append(" cm\n");
        }

        /// <summary>Fills a rectangle.</summary>
        public void FillRectangle(double x, double y, double width, double height, PdfColor color)
        {
            Check();
            Content.Append(color.Operands).Append(" rg ").Append(Rect(x, y, width, height)).Append(" re f\n");
        }

        /// <summary>Draws a straight line.</summary>
        public void DrawLine(double x1, double y1, double x2, double y2, PdfPen pen)
        {
            Check();
            if (pen.Style == PdfLineStyle.Double && pen.Width >= 1.5)
            {
                var thin = new PdfPen(pen.Color, pen.Width / 3);
                double length = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
                if (length == 0) return;
                double dx = -(y2 - y1) / length * pen.Width / 3, dy = (x2 - x1) / length * pen.Width / 3;
                DrawLine(x1 + dx, y1 + dy, x2 + dx, y2 + dy, thin);
                DrawLine(x1 - dx, y1 - dy, x2 - dx, y2 - dy, thin);
                return;
            }

            Content.Append("q ").Append(pen.Color.Operands).Append(" RG ").Append(N(pen.Width)).Append(" w ");
            if (pen.Style == PdfLineStyle.Dashed) Content.Append('[').Append(N(pen.Width * 4)).Append("] 0 d ");
            if (pen.Style == PdfLineStyle.Dotted) Content.Append('[').Append(N(pen.Width)).Append("] 0 d ");
            Content.Append(N(x1)).Append(' ').Append(N(Height - y1)).Append(" m ")
                .Append(N(x2)).Append(' ').Append(N(Height - y2)).Append(" l S Q\n");
        }

        /// <summary>Draws wrapped text inside a box whose width the block was wrapped to.</summary>
        public void DrawText(PdfTextBlock block, double x, double y, double width)
        {
            Check();
            double top = y;
            foreach (var line in block.Lines)
            {
                double baseline = top + line.SpaceBefore + line.Ascent;
                double start = x + line.Indent;
                double free = width - line.Indent - line.Width;
                if (line.Align == PdfAlign.Center) start += free / 2;
                else if (line.Align == PdfAlign.Right) start += free;

                for (int i = 0; i < line.Atoms.Count;)
                {
                    var first = line.Atoms[i];
                    if (first.Missing)
                    {
                        double size = first.Style.Size;
                        Content.Append("q ").Append(first.Style.Color.Operands).Append(" RG ").Append(N(size / 18)).Append(" w ")
                            .Append(Rect(start + size * 0.05, baseline - size * 0.7, size * 0.5, size * 0.7)).Append(" re S Q\n");
                        start += first.Width;
                        i++;
                        continue;
                    }

                    var font = _document.Use(first.Font);
                    var glyphs = new StringBuilder();
                    double runWidth = 0;
                    for (; i < line.Atoms.Count && line.Atoms[i].Font == first.Font && line.Atoms[i].Style == first.Style && !line.Atoms[i].Missing; i++)
                    {
                        var atom = line.Atoms[i];
                        glyphs.Append(atom.Glyph.ToString("X4", CultureInfo.InvariantCulture));
                        if (!font.Glyphs.ContainsKey(atom.Glyph)) font.Glyphs[atom.Glyph] = atom.CodePoint;
                        runWidth += atom.Width;
                    }

                    var style = first.Style;
                    Content.Append("BT /").Append(font.Name).Append(' ').Append(N(style.Size)).Append(" Tf ")
                        .Append(style.Color.Operands).Append(" rg ").Append(N(start)).Append(' ')
                        .Append(N(Height - baseline)).Append(" Td <").Append(glyphs).Append("> Tj ET\n");
                    if (style.Underline)
                        DrawLine(start, baseline + style.Size * 0.12, start + runWidth, baseline + style.Size * 0.12,
                            new PdfPen(style.Color, style.Size / 18));
                    start += runWidth;
                }

                top += line.Height;
            }
        }

        /// <summary>Draws an image stretched to a rectangle.</summary>
        public void DrawImage(PngImage image, double x, double y, double width, double height)
        {
            Check();
            var name = _document.Use(image);
            Content.Append("q ").Append(N(width)).Append(" 0 0 ").Append(N(height)).Append(' ').Append(N(x)).Append(' ')
                .Append(N(Height - y - height)).Append(" cm /").Append(name).Append(" Do Q\n");
        }

        /// <summary>Draws an image as large as fits in the rectangle without distorting it.</summary>
        public void DrawImageProportional(PngImage image, double x, double y, double width, double height)
        {
            double scale = Math.Min(width / image.Width, height / image.Height);
            DrawImage(image, x, y, image.Width * scale, image.Height * scale);
        }

        private string Rect(double x, double y, double width, double height) =>
            N(x) + " " + N(Height - y - height) + " " + N(width) + " " + N(height);

        private void Check()
        {
            if (Closed) throw new InvalidOperationException("This page has already been written; draw before starting the next one.");
        }

        internal static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
