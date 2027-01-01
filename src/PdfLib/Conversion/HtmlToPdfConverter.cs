#nullable enable
using System;
using System.Globalization;
using System.IO;
using PdfLib.Document;
using PdfLib.Html;
using PdfLib.Page;

namespace PdfLib.Conversion
{
    /// <summary>
    /// Converts HTML to the bytes of a PDF file. This is a short form of <see cref="HtmlConverter"/>, which has more options,
    /// for example for images, fonts and web pages.
    /// </summary>
    public sealed class HtmlToPdfConverter
    {
        private readonly HtmlToPdfOptions _options;

        /// <summary>
        /// Creates a new HTML to PDF converter with default options.
        /// </summary>
        public HtmlToPdfConverter() : this(new HtmlToPdfOptions())
        {
        }

        /// <summary>
        /// Creates a new HTML to PDF converter with specified options.
        /// </summary>
        public HtmlToPdfConverter(HtmlToPdfOptions? options)
        {
            _options = options ?? new HtmlToPdfOptions();
        }

        /// <summary>
        /// Convert HTML string to PDF.
        /// </summary>
        /// <exception cref="ArgumentException">The HTML is empty.</exception>
        /// <exception cref="PdfLib.Exception.ConversionException">The HTML exceeds a limit.</exception>
        public byte[] Convert(string html)
        {
            if (string.IsNullOrEmpty(html))
                throw new ArgumentException("HTML content cannot be empty", nameof(html));
            return Render(CreateConverter().Convert(html));
        }

        /// <summary>
        /// Convert HTML file to PDF. The encoding is taken from the file, or else it is UTF-8.
        /// </summary>
        /// <exception cref="FileNotFoundException">The file does not exist.</exception>
        /// <exception cref="PdfLib.Exception.ConversionException">The HTML exceeds a limit.</exception>
        public byte[] ConvertFile(string htmlPath) => Render(CreateConverter().ConvertFile(htmlPath));

        /// <summary>
        /// Convert HTML string and save to file.
        /// </summary>
        public void ConvertToFile(string html, string outputPath) => File.WriteAllBytes(outputPath, Convert(html));

        /// <summary>
        /// Convert HTML file and save to PDF file.
        /// </summary>
        public void ConvertFileToFile(string htmlPath, string outputPath) => File.WriteAllBytes(outputPath, ConvertFile(htmlPath));

        private HtmlConverter CreateConverter()
        {
            var converter = new HtmlConverter()
                .SetPageSize(_options.PageSize ?? PageSize.A4())
                .SetMargins(_options.MarginTop, _options.MarginRight, _options.MarginBottom, _options.MarginLeft)
                .SetDefaultFont("Helvetica", _options.DefaultFontSize)
                .SetDefaultStyle("body", "line-height: " + _options.LineHeight.ToString("0.######", CultureInfo.InvariantCulture));
            return _options.Landscape ? converter.SetLandscape() : converter;
        }

        private byte[] Render(PdfDocument document) => document.SetVersion(_options.PdfVersion).Render();
    }

    /// <summary>
    /// Options for HTML to PDF conversion.
    /// </summary>
    public sealed class HtmlToPdfOptions
    {
        /// <summary>Page size (default: A4).</summary>
        public PageSize? PageSize { get; set; }

        /// <summary>Use landscape orientation.</summary>
        public bool Landscape { get; set; }

        /// <summary>Left margin in points (default: 72 = 1 inch).</summary>
        public double MarginLeft { get; set; } = 72;

        /// <summary>Right margin in points (default: 72 = 1 inch).</summary>
        public double MarginRight { get; set; } = 72;

        /// <summary>Top margin in points (default: 72 = 1 inch).</summary>
        public double MarginTop { get; set; } = 72;

        /// <summary>Bottom margin in points (default: 72 = 1 inch).</summary>
        public double MarginBottom { get; set; } = 72;

        /// <summary>Default font size in points (default: 12).</summary>
        public double DefaultFontSize { get; set; } = 12;

        /// <summary>Line height multiplier (default: 1.5).</summary>
        public double LineHeight { get; set; } = 1.5;

        /// <summary>PDF version (default: 1.7).</summary>
        public string PdfVersion { get; set; } = "1.7";
    }
}
