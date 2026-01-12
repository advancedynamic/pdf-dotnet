using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using PdfLib.Content;
using PdfLib.Content.QrCode;
using PdfLib.Parser.Objects;

namespace PdfLib.Page
{
    /// <summary>
    /// Represents a single PDF page.
    /// </summary>
    public sealed class Page
    {
        private readonly StringBuilder _contentStream;
        private readonly Dictionary<string, PdfReference> _resources;
        private readonly Dictionary<string, PdfReference> _fonts;
        private readonly Dictionary<string, PdfReference> _xObjects;

        /// <summary>
        /// Gets or sets the page size.
        /// </summary>
        public PageSize Size { get; set; }

        /// <summary>
        /// Gets or sets the MediaBox.
        /// </summary>
        public PageBox MediaBox { get; set; }

        /// <summary>
        /// Gets or sets the CropBox.
        /// </summary>
        public PageBox? CropBox { get; set; }

        /// <summary>
        /// Gets or sets the BleedBox.
        /// </summary>
        public PageBox? BleedBox { get; set; }

        /// <summary>
        /// Gets or sets the TrimBox.
        /// </summary>
        public PageBox? TrimBox { get; set; }

        /// <summary>
        /// Gets or sets the ArtBox.
        /// </summary>
        public PageBox? ArtBox { get; set; }

        /// <summary>
        /// Gets or sets the page rotation (0, 90, 180, or 270).
        /// </summary>
        public int Rotation { get; set; }

        /// <summary>
        /// Gets the page width in points.
        /// </summary>
        public double Width => Size.Width;

        /// <summary>
        /// Gets the page height in points.
        /// </summary>
        public double Height => Size.Height;

        /// <summary>
        /// Creates a new page with the specified size.
        /// </summary>
        public Page(PageSize size)
        {
            Size = size;
            MediaBox = PageBox.FromPageSize(size);
            _contentStream = new StringBuilder();
            _resources = new Dictionary<string, PdfReference>();
            _fonts = new Dictionary<string, PdfReference>();
            _xObjects = new Dictionary<string, PdfReference>();
            Rotation = 0;
        }

        /// <summary>
        /// Creates a page with default A4 size.
        /// </summary>
        public Page() : this(PageSize.A4())
        {
        }

        /// <summary>
        /// Sets the page rotation.
        /// </summary>
        public Page SetRotation(int degrees)
        {
            if (degrees % 90 != 0)
                throw new ArgumentException("Rotation must be a multiple of 90 degrees.");

            Rotation = ((degrees % 360) + 360) % 360;
            return this;
        }

        /// <summary>
        /// Sets the CropBox.
        /// </summary>
        public Page SetCropBox(PageBox box)
        {
            CropBox = box;
            return this;
        }

        /// <summary>
        /// Sets the BleedBox.
        /// </summary>
        public Page SetBleedBox(PageBox box)
        {
            BleedBox = box;
            return this;
        }

        /// <summary>
        /// Sets the TrimBox.
        /// </summary>
        public Page SetTrimBox(PageBox box)
        {
            TrimBox = box;
            return this;
        }

        /// <summary>
        /// Sets the ArtBox.
        /// </summary>
        public Page SetArtBox(PageBox box)
        {
            ArtBox = box;
            return this;
        }

        /// <summary>
        /// Adds raw content operators to the page.
        /// </summary>
        public Page AddContent(string operators)
        {
            _contentStream.AppendLine(operators);
            return this;
        }

        /// <summary>
        /// Adds text to the page.
        /// </summary>
        public Page AddText(string text, double x, double y, TextOptions? options = null)
        {
            options ??= new TextOptions();

            var sb = new StringBuilder();
            sb.AppendLine("BT");

            // Set font - use F1 which is defined in page Resources
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "/F1 {0} Tf", options.FontSize));

            // Set color (grayscale for now)
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} rg", options.ColorR, options.ColorG, options.ColorB));

            // Position text
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:F2} {1:F2} Td", x, y));

            // Draw text (escape special characters)
            var escapedText = EscapePdfString(text);
            sb.AppendLine($"({escapedText}) Tj");

            sb.AppendLine("ET");

            _contentStream.Append(sb);
            return this;
        }

        /// <summary>
        /// Draws a line.
        /// </summary>
        public Page DrawLine(double x1, double y1, double x2, double y2, double lineWidth = 1)
        {
            _contentStream.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:F2} w", lineWidth));
            _contentStream.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:F2} {1:F2} m", x1, y1));
            _contentStream.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:F2} {1:F2} l", x2, y2));
            _contentStream.AppendLine("S");
            return this;
        }

        /// <summary>
        /// Draws a rectangle.
        /// </summary>
        public Page DrawRectangle(double x, double y, double width, double height, bool fill = false, double lineWidth = 1)
        {
            _contentStream.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:F2} w", lineWidth));
            _contentStream.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:F2} {1:F2} {2:F2} {3:F2} re", x, y, width, height));
            _contentStream.AppendLine(fill ? "f" : "S");
            return this;
        }

        /// <summary>
        /// Draws a QR code at the specified position.
        /// </summary>
        /// <param name="content">The content to encode in the QR code.</param>
        /// <param name="x">X coordinate of bottom-left corner.</param>
        /// <param name="y">Y coordinate of bottom-left corner.</param>
        /// <param name="options">Optional QR code options.</param>
        /// <returns>This page for method chaining.</returns>
        public Page DrawQrCode(string content, double x, double y, QrCodeOptions? options = null)
        {
            var qrCode = QrCode.Create(content, options);
            var stream = new ContentStream();
            qrCode.Render(stream, x, y);
            AddContent(stream.GetString());
            return this;
        }

        /// <summary>
        /// Draws an existing QR code object at the specified position.
        /// </summary>
        /// <param name="qrCode">The QR code to draw.</param>
        /// <param name="x">X coordinate of bottom-left corner.</param>
        /// <param name="y">Y coordinate of bottom-left corner.</param>
        /// <returns>This page for method chaining.</returns>
        public Page DrawQrCode(QrCode qrCode, double x, double y)
        {
            var stream = new ContentStream();
            qrCode.Render(stream, x, y);
            AddContent(stream.GetString());
            return this;
        }

        /// <summary>
        /// Sets the stroke color.
        /// </summary>
        public Page SetStrokeColor(double r, double g, double b)
        {
            _contentStream.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:F3} {1:F3} {2:F3} RG", r, g, b));
            return this;
        }

        /// <summary>
        /// Sets the fill color.
        /// </summary>
        public Page SetFillColor(double r, double g, double b)
        {
            _contentStream.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:F3} {1:F3} {2:F3} rg", r, g, b));
            return this;
        }

        /// <summary>
        /// Gets the content stream as a string.
        /// </summary>
        public string GetContentStream()
        {
            return _contentStream.ToString();
        }

        /// <summary>
        /// Gets the content stream as a string (alias for GetContentStream).
        /// </summary>
        public string GetContent()
        {
            return GetContentStream();
        }

        /// <summary>
        /// Builds the page dictionary.
        /// </summary>
        internal PdfDictionary BuildPageDictionary(PdfReference parentRef, PdfReference? contentsRef)
        {
            var dict = new PdfDictionary();
            dict.Set("Type", PdfName.Page);
            dict.Set("Parent", parentRef);
            dict.Set("MediaBox", MediaBox.ToArray());

            if (CropBox != null)
                dict.Set("CropBox", CropBox.ToArray());

            if (BleedBox != null)
                dict.Set("BleedBox", BleedBox.ToArray());

            if (TrimBox != null)
                dict.Set("TrimBox", TrimBox.ToArray());

            if (ArtBox != null)
                dict.Set("ArtBox", ArtBox.ToArray());

            if (Rotation != 0)
                dict.Set("Rotate", PdfNumber.Int(Rotation));

            if (contentsRef != null)
                dict.Set("Contents", contentsRef);

            // Build resources
            var resources = new PdfDictionary();

            // Add fonts
            if (_fonts.Count > 0)
            {
                var fontDict = new PdfDictionary();
                foreach (var font in _fonts)
                {
                    fontDict.Set(font.Key, font.Value);
                }
                resources.Set("Font", fontDict);
            }

            // Add XObjects
            if (_xObjects.Count > 0)
            {
                var xObjectDict = new PdfDictionary();
                foreach (var xObj in _xObjects)
                {
                    xObjectDict.Set(xObj.Key, xObj.Value);
                }
                resources.Set("XObject", xObjectDict);
            }

            if (resources.Count > 0)
                dict.Set("Resources", resources);

            return dict;
        }

        private static string EscapePdfString(string text)
        {
            var sb = new StringBuilder();
            foreach (var c in text)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '(': sb.Append("\\("); break;
                    case ')': sb.Append("\\)"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Options for text rendering.
    /// </summary>
    public sealed class TextOptions
    {
        /// <summary>
        /// Gets or sets the font name.
        /// </summary>
        public string FontName { get; set; } = "Helvetica";

        /// <summary>
        /// Gets or sets the font size in points.
        /// </summary>
        public double FontSize { get; set; } = 12;

        /// <summary>
        /// Gets or sets the red color component (0-1).
        /// </summary>
        public double ColorR { get; set; } = 0;

        /// <summary>
        /// Gets or sets the green color component (0-1).
        /// </summary>
        public double ColorG { get; set; } = 0;

        /// <summary>
        /// Gets or sets the blue color component (0-1).
        /// </summary>
        public double ColorB { get; set; } = 0;
    }
}
