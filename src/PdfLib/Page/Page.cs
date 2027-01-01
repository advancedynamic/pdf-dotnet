using System;
using System.Collections.Generic;
using System.Globalization;
using PdfLib.Color;
using PdfLib.Content;
using PdfLib.Content.Image;
using PdfLib.Content.QrCode;
using PdfLib.Content.Text;
using PdfLib.Font;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Page
{
    /// <summary>
    /// Represents a single PDF page.
    /// </summary>
    public sealed class Page
    {
        private static readonly Type1Font DefaultFont = Type1Font.Helvetica();

        private readonly List<(double X, double Y, double Width, double Height, string Uri)> _links =
            new List<(double, double, double, double, string)>();

        private PageSize _size;

        /// <summary>
        /// Gets or sets the page size. Setting it also sets the MediaBox.
        /// </summary>
        public PageSize Size
        {
            get => _size;
            set
            {
                _size = value;
                MediaBox = PageBox.FromPageSize(value);
            }
        }

        /// <summary>
        /// Gets the content of the page, for drawing with any font, image or opacity. The font F1 is Helvetica.
        /// </summary>
        public ContentStream Graphics { get; } = new ContentStream();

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
            _size = size;
            MediaBox = PageBox.FromPageSize(size);
            Graphics.RegisterFont(DefaultFont);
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
            Graphics.Raw(operators);
            return this;
        }

        /// <summary>
        /// Adds text to the page.
        /// </summary>
        public Page AddText(string text, double x, double y, TextOptions? options = null)
        {
            options ??= new TextOptions();

            return AddText(text, x, y, new TextStyle(FontFactory.Create(options.FontName), options.FontSize,
                new RgbColor(options.ColorR, options.ColorG, options.ColorB)));
        }

        /// <summary>
        /// Adds text with any font to the page.
        /// </summary>
        /// <param name="text">The text. Characters that the font does not have are replaced.</param>
        /// <param name="x">X coordinate of the left edge.</param>
        /// <param name="y">Y coordinate of the baseline.</param>
        /// <param name="style">Font, size, color and decoration.</param>
        /// <param name="rotation">Angle in degrees, counterclockwise.</param>
        public Page AddText(string text, double x, double y, TextStyle style, double rotation = 0)
        {
            new TextBlock(text, style).SetPosition(x, y).SetAngle(rotation).Render(Graphics);
            return this;
        }

        /// <summary>
        /// Draws an image. If only one of width and height is given, the image keeps its proportions.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="x">X coordinate of the left edge.</param>
        /// <param name="y">Y coordinate of the bottom edge.</param>
        /// <param name="width">Width in points. Without width and height, a pixel has the size of a point.</param>
        /// <param name="height">Height in points.</param>
        public Page DrawImage(Image image, double x, double y, double? width = null, double? height = null)
        {
            var drawnWidth = width ?? (height is double h ? h * image.Width / image.Height : image.Width);
            var drawnHeight = height ?? drawnWidth * image.Height / image.Width;
            Graphics.DrawImage(Graphics.RegisterImage(image), x, y, drawnWidth, drawnHeight);
            return this;
        }

        /// <summary>
        /// Makes an area of the page a link to a web address.
        /// </summary>
        /// <param name="x">X coordinate of the left edge.</param>
        /// <param name="y">Y coordinate of the bottom edge.</param>
        /// <param name="width">Width in points.</param>
        /// <param name="height">Height in points.</param>
        /// <param name="uri">Absolute URI in ASCII, such as https://example.com or mailto:name@example.com.</param>
        /// <exception cref="ArgumentException">The URI is not absolute or the area is empty.</exception>
        public Page AddLink(double x, double y, double width, double height, string uri)
        {
            if (!IsAbsoluteUri(uri))
                throw new ArgumentException("A link needs an absolute URI in ASCII", nameof(uri));
            var sum = x + y + width + height;
            if (!(width > 0 && height > 0) || double.IsNaN(sum) || double.IsInfinity(sum))
                throw new ArgumentException("The area of a link must not be empty");

            _links.Add((x, y, width, height, uri));
            return this;
        }

        /// <summary>
        /// Draws a line.
        /// </summary>
        public Page DrawLine(double x1, double y1, double x2, double y2, double lineWidth = 1)
        {
            Graphics.Raw(Format("{0:F2} w", lineWidth));
            Graphics.Raw(Format("{0:F2} {1:F2} m", x1, y1));
            Graphics.Raw(Format("{0:F2} {1:F2} l", x2, y2));
            Graphics.Raw("S");
            return this;
        }

        /// <summary>
        /// Draws a rectangle.
        /// </summary>
        public Page DrawRectangle(double x, double y, double width, double height, bool fill = false, double lineWidth = 1)
        {
            Graphics.Raw(Format("{0:F2} w", lineWidth));
            Graphics.Raw(Format("{0:F2} {1:F2} {2:F2} {3:F2} re", x, y, width, height));
            Graphics.Raw(fill ? "f" : "S");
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
            Graphics.Raw(Format("{0:F3} {1:F3} {2:F3} RG", r, g, b));
            return this;
        }

        /// <summary>
        /// Sets the fill color.
        /// </summary>
        public Page SetFillColor(double r, double g, double b)
        {
            Graphics.Raw(Format("{0:F3} {1:F3} {2:F3} rg", r, g, b));
            return this;
        }

        /// <summary>
        /// Gets the content stream as a string.
        /// </summary>
        public string GetContentStream()
        {
            return Graphics.GetString();
        }

        /// <summary>
        /// Gets the content stream as a string (alias for GetContentStream).
        /// </summary>
        public string GetContent()
        {
            return GetContentStream();
        }

        /// <summary>
        /// Writes the page and returns its reference.
        /// </summary>
        internal PdfReference WriteTo(PdfWriter writer, PdfReference parent, PageResourceWriter resources)
        {
            var dict = new PdfDictionary();
            dict.Set("Type", PdfName.Page);
            dict.Set("Parent", parent);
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

            dict.Set("Contents", writer.AddObject(StreamWriter.CreateCompressedStream(Graphics.GetBytes())));
            dict.Set("Resources", resources.Write(Graphics));

            if (_links.Count > 0)
            {
                var annotations = new PdfArray();
                foreach (var link in _links)
                    annotations.Add(writer.AddObject(CreateAnnotation(link)));
                dict.Set("Annots", annotations);
            }

            return writer.AddObject(dict);
        }

        private static PdfDictionary CreateAnnotation(
            (double X, double Y, double Width, double Height, string Uri) link)
        {
            var action = new PdfDictionary();
            action.Set("S", PdfName.Create("URI"));
            action.Set("URI", PdfString.Literal(link.Uri));

            var annotation = new PdfDictionary();
            annotation.Set("Type", PdfName.Create("Annot"));
            annotation.Set("Subtype", PdfName.Create("Link"));
            annotation.Set("Rect", PdfArray.Rectangle(link.X, link.Y, link.X + link.Width, link.Y + link.Height));
            annotation.Set("Border", new PdfArray(PdfNumber.Int(0), PdfNumber.Int(0), PdfNumber.Int(0)));
            annotation.Set("F", PdfNumber.Int(4)); // Print, which PDF/A requires
            annotation.Set("A", action);
            return annotation;
        }

        /// <summary>
        /// Checks if an address has a scheme and only printable ASCII characters.
        /// </summary>
        internal static bool IsAbsoluteUri(string uri)
        {
            var colon = uri.IndexOf(':');
            if (colon < 1 || colon == uri.Length - 1)
                return false;
            for (var i = 0; i < uri.Length; i++)
            {
                var c = uri[i];
                var isLetter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                if (c < '!' || c > '~' || (i == 0 && !isLetter))
                    return false;
                if (i < colon && !isLetter && !(c >= '0' && c <= '9') && c != '+' && c != '.' && c != '-')
                    return false;
            }
            return true;
        }

        private static string Format(string format, params object[] values) =>
            string.Format(CultureInfo.InvariantCulture, format, values);
    }

    /// <summary>
    /// Options for text rendering.
    /// </summary>
    public sealed class TextOptions
    {
        /// <summary>
        /// Gets or sets the name of a standard font. Use a TextStyle for other fonts.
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
