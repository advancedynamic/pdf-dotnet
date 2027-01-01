using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PdfLib.Document;
using PdfLib.Exception;
using PdfLib.Font;
using PdfLib.Page;

namespace PdfLib.Html
{
    /// <summary>
    /// Converts HTML with CSS to PDF documents. Floats, absolute positioning, flexbox and grid are not supported, their
    /// content is laid out as normal blocks.
    /// </summary>
    /// <remarks>
    /// Safe for untrusted HTML: it can not read local files or reach the network unless
    /// <see cref="SetImageDirectory"/> or <see cref="AllowRemoteImages"/> permits it. Images in data URIs always work. JPEG
    /// and PNG are supported. An image that can not be loaded is replaced by its alternative text, and
    /// <see cref="Warnings"/> tells why. HTML above 10 million characters, 5 million characters of text or 100,000
    /// elements, nested too deeply or with more pages than <see cref="SetMaxPages"/> allows is refused with a
    /// <see cref="ConversionException"/>. An instance can convert one document at a time.
    /// </remarks>
    /// <example>
    /// <code>
    /// var pdf = new HtmlConverter()
    ///     .SetPageSize(PageSize.A4())
    ///     .SetMargins(50, 50, 50, 50)
    ///     .Convert("&lt;h1&gt;Hello World&lt;/h1&gt;&lt;p&gt;This is a paragraph.&lt;/p&gt;");
    /// pdf.Save("output.pdf");
    /// </code>
    /// </example>
    public sealed class HtmlConverter
    {
        private readonly Dictionary<string, Dictionary<string, string>> _defaultStyles = CreateDefaultStyles();
        private readonly FontResolver _fonts = new FontResolver();

        private PageSize _pageSize = PageSize.A4();
        private double _marginTop = 50;
        private double _marginRight = 50;
        private double _marginBottom = 50;
        private double _marginLeft = 50;
        private string _defaultFontFamily = "Helvetica";
        private double _defaultFontSize = 12;
        private string _encoding = "utf-8";
        private string _mediaType = "print";
        private int _maxPages = 2000;
        private HttpFetcher _fetcher = new HttpFetcher();
        private string? _baseUrl;
        private string[] _imageDirectories = Array.Empty<string>();
        private bool _allowRemoteImages;
        private bool _enableImages = true;
        private bool _enableLinks = true;
        private List<string> _warnings = new List<string>();

        /// <summary>
        /// Gets messages about missing images and characters, and about CSS without effect, in the last document.
        /// </summary>
        public IReadOnlyList<string> Warnings => _warnings;

        /// <summary>Converts HTML to a document, which can be changed before it is saved.</summary>
        /// <param name="html">A document, or a part of one.</param>
        /// <exception cref="ConversionException">The HTML exceeds a limit.</exception>
        public PdfDocument Convert(string html)
        {
            if (html == null)
                throw new ArgumentNullException(nameof(html));
            return Convert(html, _baseUrl, _imageDirectories);
        }

        /// <summary>
        /// Converts the bytes of a HTML file. The encoding is taken from a byte order mark or charset declaration, or else
        /// from <see cref="SetEncoding"/>.
        /// </summary>
        /// <exception cref="ConversionException">The HTML exceeds a limit.</exception>
        public PdfDocument Convert(byte[] html)
        {
            if (html == null)
                throw new ArgumentNullException(nameof(html));
            return Convert(HtmlEncoding.Read(html, _encoding));
        }

        /// <summary>
        /// Converts a HTML file. Images next to the file are only loaded if <see cref="SetImageDirectory"/> allows it.
        /// </summary>
        /// <exception cref="FileNotFoundException">The file does not exist.</exception>
        /// <exception cref="ConversionException">The HTML exceeds a limit.</exception>
        public PdfDocument ConvertFile(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("HTML file not found", path);
            return Convert(File.ReadAllBytes(path));
        }

        /// <summary>
        /// Converts a web page. Only public http and https servers are allowed, also after redirects, see
        /// <see cref="HttpFetcher"/>. Images of the page are only downloaded after <see cref="AllowRemoteImages"/>. Local
        /// images are never loaded for such a page.
        /// </summary>
        /// <exception cref="ConversionException">The download is refused, fails or exceeds a limit.</exception>
        public PdfDocument ConvertUrl(string url)
        {
            var (address, contentType, body) = _fetcher.Fetch(url);
            var match = Regex.Match(contentType, @";\s*charset\s*=\s*""?([\w.:-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var html = (match.Success ? HtmlEncoding.Decode(body, match.Groups[1].Value) : null) ?? HtmlEncoding.Read(body, _encoding);
            return Convert(html, address, Array.Empty<string>());
        }

        /// <summary>Sets the page size. A document can replace it with "@page".</summary>
        public HtmlConverter SetPageSize(PageSize size)
        {
            _pageSize = size ?? throw new ArgumentNullException(nameof(size));
            return this;
        }

        /// <summary>Turns the page to landscape, after the size is set.</summary>
        public HtmlConverter SetLandscape()
        {
            _pageSize = _pageSize.Landscape();
            return this;
        }

        /// <summary>Sets the margins in points. A document can replace them with "@page".</summary>
        public HtmlConverter SetMargins(double top, double right, double bottom, double left)
        {
            _marginTop = top;
            _marginRight = right;
            _marginBottom = bottom;
            _marginLeft = left;
            return this;
        }

        /// <summary>Sets all margins to the same size in points.</summary>
        public HtmlConverter SetMargin(double margin) => SetMargins(margin, margin, margin, margin);

        /// <summary>Sets the font of text for which the document does not choose one.</summary>
        public HtmlConverter SetDefaultFont(string family, double size = 12)
        {
            if (!(size > 0 && size <= 1000))
                throw new ArgumentOutOfRangeException(nameof(size));
            _defaultFontFamily = family ?? throw new ArgumentNullException(nameof(family));
            _defaultFontSize = size;
            return this;
        }

        /// <summary>
        /// Registers a font for a family name used in the HTML. Other families are mapped to Helvetica, Times or Courier,
        /// which only have the characters of Western European languages.
        /// </summary>
        /// <param name="family">Name of the family.</param>
        /// <param name="regular">The font, see <see cref="FontFactory.FromFile"/>.</param>
        /// <param name="bold">Font for bold text. Missing styles use the regular font.</param>
        /// <param name="italic">Font for italic text.</param>
        /// <param name="boldItalic">Font for bold and italic text.</param>
        public HtmlConverter RegisterFont(string family, IFont regular, IFont? bold = null, IFont? italic = null, IFont? boldItalic = null)
        {
            if (family == null)
                throw new ArgumentNullException(nameof(family));
            _fonts.Register(family, regular ?? throw new ArgumentNullException(nameof(regular)), bold, italic, boldItalic);
            return this;
        }

        /// <summary>Sets the number of pages after which the conversion stops with an exception. The default is 2000.</summary>
        public HtmlConverter SetMaxPages(int pages)
        {
            _maxPages = pages;
            return this;
        }

        /// <summary>Sets the encoding of HTML files that do not declare one. The default is UTF-8.</summary>
        /// <exception cref="ArgumentException">The encoding is not known.</exception>
        public HtmlConverter SetEncoding(string encoding)
        {
            if (encoding == null || HtmlEncoding.Decode(Array.Empty<byte>(), encoding) == null)
                throw new ArgumentException("Unknown encoding: " + encoding, nameof(encoding));
            _encoding = encoding;
            return this;
        }

        /// <summary>
        /// Sets the media type for "@media" rules and style elements with a media attribute. The default is "print". With
        /// "screen", rules for print are ignored. Rules for all media always apply. Conditions such as "(max-width: 600px)"
        /// are never met for other types than "print".
        /// </summary>
        public HtmlConverter SetMediaType(string type)
        {
            type = Css.Trim(type ?? "").ToLowerInvariant();
            if (type.Length == 0 || type.Any(c => c < 'a' || c > 'z') || type == "all" || type == "not" || type == "only" || type == "and")
                throw new ArgumentException("The media type must be a word such as \"print\" or \"screen\"", nameof(type));
            _mediaType = type;
            return this;
        }

        /// <summary>
        /// Sets the http or https URL for relative links and image sources. Images are only downloaded after
        /// <see cref="AllowRemoteImages"/>.
        /// </summary>
        public HtmlConverter SetBaseUrl(string url)
        {
            if (url == null || !Regex.IsMatch(url, "^https?://", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw new ArgumentException("The base URL must start with http:// or https://", nameof(url));
            _baseUrl = url.EndsWith("/", StringComparison.Ordinal) ? url : url + "/";
            return this;
        }

        /// <summary>
        /// Allows images from local directories and the directories below them. Without this call the HTML can not read
        /// local files. Image sources are taken relative to the directories in the given order, also if they start with a
        /// slash. Absolute paths of files in them work too. Paths that lead out of them are refused.
        /// </summary>
        /// <remarks>
        /// Symbolic links are followed if they lead to a file in one of the directories. Before .NET 8, where the target of a
        /// link is not known, all links below the directories are refused.
        /// </remarks>
        /// <param name="directories">The directories. Without any, no local images are allowed, which is the default.</param>
        /// <exception cref="DirectoryNotFoundException">A directory does not exist.</exception>
        public HtmlConverter SetImageDirectory(params string[] directories)
        {
            foreach (var directory in directories)
            {
                if (!Directory.Exists(directory))
                    throw new DirectoryNotFoundException("Image directory not found: " + directory);
            }
            _imageDirectories = directories.ToArray();
            return this;
        }

        /// <summary>
        /// Allows images to be downloaded. They are not by default. The limits of <see cref="HttpFetcher"/> apply: public
        /// http and https servers only, and a limited size and time. At most 100 images are downloaded.
        /// </summary>
        public HtmlConverter AllowRemoteImages(bool allow = true)
        {
            _allowRemoteImages = allow;
            return this;
        }

        /// <summary>Sets the limits for <see cref="ConvertUrl"/> and remote images.</summary>
        public HtmlConverter SetHttpFetcher(HttpFetcher fetcher)
        {
            _fetcher = fetcher ?? throw new ArgumentNullException(nameof(fetcher));
            return this;
        }

        /// <summary>Enables or disables image loading.</summary>
        public HtmlConverter EnableImages(bool enable = true)
        {
            _enableImages = enable;
            return this;
        }

        /// <summary>
        /// Shows links with their own style and makes them clickable, or shows them like the text around them. Only http,
        /// https, mailto and tel links can be clicked. Relative ones need <see cref="SetBaseUrl"/>. Links to other places in
        /// the same document are only drawn.
        /// </summary>
        public HtmlConverter EnableLinks(bool enable = true)
        {
            _enableLinks = enable;
            return this;
        }

        /// <summary>
        /// Sets CSS declarations for all elements with a tag name, for example "color: red; margin: 0". Styles of the
        /// document win. Properties that are not given keep their default.
        /// </summary>
        public HtmlConverter SetDefaultStyle(string tag, string declarations)
        {
            if (tag == null)
                throw new ArgumentNullException(nameof(tag));
            tag = tag.ToLowerInvariant();
            if (!_defaultStyles.TryGetValue(tag, out var styles))
                _defaultStyles[tag] = styles = new Dictionary<string, string>(StringComparer.Ordinal);
            var (normal, important) = Css.ParseDeclarations(declarations ?? throw new ArgumentNullException(nameof(declarations)));
            Css.Replace(styles, normal);
            Css.Replace(styles, important);
            return this;
        }

        /// <summary>Calculates the place of everything in a document.</summary>
        internal (List<LayoutPage> Pages, PageSize PageSize, string? Title) Layout(
            string html, string? baseUrl, IReadOnlyList<string> imageDirectories)
        {
            _warnings = new List<string>();
            try
            {
                var parser = new HtmlParser(html, _mediaType);
                var elements = parser.Parse();
                _warnings.AddRange(parser.Warnings);
                var (pageSize, margins) = GetPageLayout(parser.PageStyles);
                var images = new ImageLoader(imageDirectories, baseUrl, _allowRemoteImages ? _fetcher : null);
                var engine = new LayoutEngine(pageSize, margins[0], margins[1], margins[2], margins[3])
                {
                    DefaultFontFamily = _defaultFontFamily,
                    DefaultFontSize = _defaultFontSize,
                    RootStyles = parser.RootStyles,
                    Fonts = _fonts,
                    MaxPages = _maxPages,
                    ImageLoader = _enableImages ? images.Load : (Func<string, Content.Image.Image?>?)null,
                };
                engine.SetDefaultStyles(_defaultStyles.Where(style => _enableLinks || style.Key != "a"));

                var pages = engine.Layout(elements);
                if (engine.Warning != null)
                    _warnings.Add(engine.Warning);
                _warnings.AddRange(images.Warnings);
                if (FontResolver.DescribeMissing(engine.MissingCharacters) is string missing)
                    _warnings.Add(missing);

                return (pages, pageSize, parser.Title);
            }
            catch (InsufficientExecutionStackException e)
            {
                throw new ConversionException("The HTML is nested too deeply for the stack of this thread", e);
            }
        }

        private PdfDocument Convert(string html, string? baseUrl, IReadOnlyList<string> imageDirectories)
        {
            var (pages, pageSize, title) = Layout(html, baseUrl, imageDirectories);
            var pdf = new LayoutRenderer(_enableLinks, baseUrl).Render(pages, pageSize);
            if (title != null)
                pdf.SetTitle(title);
            return pdf;
        }

        /// <summary>Gets the page size and margins. Those of "@page" replace the ones of the converter.</summary>
        private (PageSize PageSize, double[] Margins) GetPageLayout(Dictionary<string, string> css)
        {
            var pageSize = _pageSize;
            if (css.TryGetValue("size", out var size))
            {
                if (ParsePageSize(size, pageSize) is PageSize parsed)
                    pageSize = parsed;
                else
                    _warnings.Add("CSS without effect: @page size: " + StyleSheet.Shorten(TextRun.Clean(size), 40));
            }

            double Get(string side, double usual, double percentOf) => css.TryGetValue("margin-" + side, out var value)
                ? Math.Max(0, Css.Length(value, _defaultFontSize, _defaultFontSize, percentOf) ?? usual)
                : usual;
            var margins = new[]
            {
                Get("top", _marginTop, pageSize.Height), Get("right", _marginRight, pageSize.Width),
                Get("bottom", _marginBottom, pageSize.Height), Get("left", _marginLeft, pageSize.Width),
            };

            // The document must not be able to leave no space, for example with a tiny page.
            if (css.Count > 0 && (pageSize.Width - margins[1] - margins[3] < 36 || pageSize.Height - margins[0] - margins[2] < 36))
            {
                _warnings.Add("The margins of the page are too large, smaller ones are used");
                for (var i = 0; i < 4; i++)
                    margins[i] = Math.Min(margins[i], (i % 2 == 0 ? pageSize.Height : pageSize.Width) / 10);
            }

            return (pageSize, margins);
        }

        private static PageSize? ParsePageSize(string value, PageSize usual)
        {
            PageSize? size = null;
            var lengths = new List<double>();
            var orientation = "";
            foreach (var word in Css.Words(value.ToLowerInvariant()))
            {
                switch (word)
                {
                    case "auto": continue;
                    case "landscape":
                    case "portrait": orientation = word; continue;
                    case "a3": size = PageSize.A3(); continue;
                    case "a4": size = PageSize.A4(); continue;
                    case "a5": size = PageSize.A5(); continue;
                    case "a6": size = PageSize.A6(); continue;
                    case "b4": size = PageSize.B4(); continue;
                    case "b5": size = PageSize.B5(); continue;
                    case "letter": size = PageSize.Letter(); continue;
                    case "legal": size = PageSize.Legal(); continue;
                    case "ledger":
                    case "tabloid": size = PageSize.Tabloid(); continue;
                }
                if (!(Css.Length(word, 12, 12) is double length) || length < 48)
                    return null;
                lengths.Add(length);
            }
            if (lengths.Count > 2)
                return null;
            if (lengths.Count > 0)
                size = PageSize.FromPoints(lengths[0], lengths[lengths.Count - 1]);
            size ??= usual;

            return orientation == "landscape" ? size.Landscape() : orientation == "portrait" ? size.Portrait() : size;
        }

        private static Dictionary<string, Dictionary<string, string>> CreateDefaultStyles()
        {
            var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            foreach (var (tag, declarations) in new[]
            {
                ("body", "line-height: 1.4; color: #000000"),
                ("h1", "font-size: 24pt; font-weight: bold; margin-top: 20pt; margin-bottom: 10pt"),
                ("h2", "font-size: 20pt; font-weight: bold; margin-top: 18pt; margin-bottom: 8pt"),
                ("h3", "font-size: 16pt; font-weight: bold; margin-top: 16pt; margin-bottom: 6pt"),
                ("h4", "font-size: 14pt; font-weight: bold; margin-top: 14pt; margin-bottom: 4pt"),
                ("h5", "font-size: 12pt; font-weight: bold; margin-top: 12pt; margin-bottom: 4pt"),
                ("h6", "font-size: 10pt; font-weight: bold; margin-top: 10pt; margin-bottom: 4pt"),
                ("p", "margin-bottom: 10pt"),
                ("ul", "margin-bottom: 10pt; padding-left: 20pt"),
                ("ol", "margin-bottom: 10pt; padding-left: 20pt"),
                ("li", "margin-bottom: 4pt"),
                ("table", "border-collapse: separate; border-spacing: 2px; margin-bottom: 10pt"),
                ("th", "font-weight: bold; padding: 1px; text-align: center"),
                ("td", "padding: 1px"),
                ("a", "color: #0000ff; text-decoration: underline"),
                ("strong", "font-weight: bold"),
                ("b", "font-weight: bold"),
                ("em", "font-style: italic"),
                ("i", "font-style: italic"),
                ("u", "text-decoration: underline"),
                ("hr", "margin-top: 10pt; margin-bottom: 10pt; border-top: 1pt solid #000000"),
                ("blockquote", "margin-left: 20pt; margin-right: 20pt; padding-left: 10pt; border-left: 3pt solid #cccccc; color: #666666"),
                ("code", "font-family: Courier; background-color: #f5f5f5; padding: 2pt"),
                ("pre", "font-family: Courier; background-color: #f5f5f5; padding: 10pt; margin-bottom: 10pt; white-space: pre"),
                ("img", "max-width: 100%"),
                ("dd", "margin-left: 20pt"),
                ("figure", "margin-bottom: 10pt"),
                ("mark", "background-color: #ffff00"),
                ("caption", "text-align: center; margin-bottom: 4pt"),
                ("kbd", "font-family: Courier"),
                ("samp", "font-family: Courier"),
                ("tt", "font-family: Courier"),
            })
            {
                result[tag] = Css.ParseDeclarations(declarations).Normal;
            }

            return result;
        }
    }
}
