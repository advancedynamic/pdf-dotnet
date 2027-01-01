using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using PdfLib.Content;
using PdfLib.Font;
using PdfLib.Parser.Objects;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// PDF Stamper - Add watermarks, page numbers, headers/footers.
    /// </summary>
    /// <example>
    /// <code>
    /// var stamper = new Stamper("document.pdf");
    /// stamper.AddWatermark("CONFIDENTIAL", rotation: 45, opacity: 0.3)
    ///        .AddPageNumbers("Page {page} of {total}", position: PositionBottomCenter)
    ///        .Save("stamped.pdf");
    /// </code>
    /// </example>
    public sealed class Stamper
    {
        // Position constants
        public const string PositionTopLeft = "top-left";
        public const string PositionTopCenter = "top-center";
        public const string PositionTopRight = "top-right";
        public const string PositionCenterLeft = "center-left";
        public const string PositionCenter = "center";
        public const string PositionCenterRight = "center-right";
        public const string PositionBottomLeft = "bottom-left";
        public const string PositionBottomCenter = "bottom-center";
        public const string PositionBottomRight = "bottom-right";

        // Layer constants
        public const string LayerForeground = "foreground";
        public const string LayerBackground = "background";

        private LoadedDocument? _document;
        private readonly List<StampConfig> _stamps = new List<StampConfig>();

        private sealed class StampConfig
        {
            public StampConfig(string text, bool isPageNumber, StampOptions options, string layer)
            {
                Text = text;
                IsPageNumber = isPageNumber;
                Options = options;
                IsBackground = layer == LayerBackground;
            }

            public string Text { get; }
            public bool IsPageNumber { get; }
            public StampOptions Options { get; }
            public bool IsBackground { get; }
        }

        /// <summary>
        /// Creates a new Stamper instance.
        /// </summary>
        public Stamper()
        {
        }

        /// <summary>
        /// Creates a new Stamper instance with a file.
        /// </summary>
        public Stamper(string filePath)
        {
            LoadFile(filePath);
        }

        /// <summary>
        /// Load PDF from file.
        /// </summary>
        public Stamper LoadFile(string filePath)
        {
            return Use(LoadedDocument.FromFile(filePath));
        }

        /// <summary>
        /// Load PDF from string content.
        /// </summary>
        public Stamper LoadContent(string content)
        {
            return Use(LoadedDocument.FromString(content));
        }

        /// <summary>
        /// Load PDF from byte array. The array must not be changed afterwards.
        /// </summary>
        public Stamper LoadContent(byte[] content)
        {
            return Use(LoadedDocument.FromBytes(content));
        }

        /// <summary>
        /// Add a text stamp.
        /// </summary>
        public Stamper AddTextStamp(string text, StampOptions? options = null, string layer = LayerForeground)
        {
            return Add(text, false, (options ?? new StampOptions()).Clone(), layer);
        }

        /// <summary>
        /// Add a watermark (centered, rotated text). It is drawn behind the content, so an image that fills
        /// the page hides it; use <see cref="AddTextStamp"/> for scanned pages.
        /// </summary>
        public Stamper AddWatermark(string text, double rotation = 45.0, double opacity = 0.3, StampOptions? options = null)
        {
            var opts = (options ?? new StampOptions()).Clone();
            opts.Position = PositionCenter;
            opts.Rotation = rotation;
            opts.Opacity = opacity;
            opts.FontSize = opts.FontSize ?? 72.0;

            return Add(text, false, opts, LayerBackground);
        }

        /// <summary>
        /// Add a "DRAFT" watermark.
        /// </summary>
        public Stamper AddDraftWatermark(object? pages = null)
        {
            return AddWatermark("DRAFT", 45.0, 0.3, new StampOptions
            {
                Color = new[] { 0.8, 0.0, 0.0 },
                Pages = pages
            });
        }

        /// <summary>
        /// Add a "CONFIDENTIAL" watermark.
        /// </summary>
        public Stamper AddConfidentialWatermark(object? pages = null)
        {
            return AddWatermark("CONFIDENTIAL", 45.0, 0.3, new StampOptions
            {
                Color = new[] { 0.8, 0.0, 0.0 },
                Pages = pages
            });
        }

        /// <summary>
        /// Add a "COPY" watermark.
        /// </summary>
        public Stamper AddCopyWatermark(object? pages = null)
        {
            return AddWatermark("COPY", 45.0, 0.3, new StampOptions
            {
                Color = new[] { 0.5, 0.5, 0.5 },
                Pages = pages
            });
        }

        /// <summary>
        /// Add page numbers.
        /// </summary>
        /// <param name="format">Format string with {page} and {total} placeholders</param>
        /// <param name="position">Position on page</param>
        /// <param name="options">Additional options</param>
        public Stamper AddPageNumbers(string format = "Page {page} of {total}", string position = PositionBottomCenter, StampOptions? options = null)
        {
            var opts = (options ?? new StampOptions()).Clone();
            opts.Position = position;
            opts.FontSize = opts.FontSize ?? 10.0;

            return Add(format, true, opts, LayerForeground);
        }

        /// <summary>
        /// Add a header.
        /// </summary>
        public Stamper AddHeader(string text, StampOptions? options = null)
        {
            var opts = (options ?? new StampOptions()).Clone();
            opts.Position = PositionTopCenter;
            opts.FontSize = opts.FontSize ?? 10.0;
            opts.Margin = opts.Margin ?? 36.0;

            return AddTextStamp(text, opts, LayerForeground);
        }

        /// <summary>
        /// Add a footer.
        /// </summary>
        public Stamper AddFooter(string text, StampOptions? options = null)
        {
            var opts = (options ?? new StampOptions()).Clone();
            opts.Position = PositionBottomCenter;
            opts.FontSize = opts.FontSize ?? 10.0;
            opts.Margin = opts.Margin ?? 36.0;

            return AddTextStamp(text, opts, LayerForeground);
        }

        /// <summary>
        /// Add a date stamp.
        /// </summary>
        /// <param name="format">DateTime format string</param>
        /// <param name="position">Position on page</param>
        /// <param name="options">Additional options</param>
        public Stamper AddDateStamp(string format = "yyyy-MM-dd", string position = PositionTopRight, StampOptions? options = null)
        {
            var opts = (options ?? new StampOptions()).Clone();
            opts.Position = position;
            opts.FontSize = opts.FontSize ?? 10.0;
            opts.Margin = opts.Margin ?? 36.0;

            return AddTextStamp(DateTime.Now.ToString(format, CultureInfo.InvariantCulture), opts, LayerForeground);
        }

        /// <summary>
        /// Add a "VOID" stamp.
        /// </summary>
        public Stamper AddVoidStamp(object? pages = null)
        {
            return AddTextStamp("VOID", new StampOptions
            {
                Position = PositionCenter,
                FontSize = 144.0,
                Color = new[] { 1.0, 0.0, 0.0 },
                Opacity = 0.5,
                Rotation = 0.0,
                Pages = pages
            }, LayerForeground);
        }

        /// <summary>
        /// Clear all stamps.
        /// </summary>
        public Stamper ClearStamps()
        {
            _stamps.Clear();
            return this;
        }

        /// <summary>
        /// Apply all stamps and return result.
        /// </summary>
        public SplitResult Apply()
        {
            var document = Document;
            var total = document.PageCount;
            var stamps = _stamps.Select(stamp =>
                (Stamp: stamp, Pages: new HashSet<int>(PageSelection.Resolve(stamp.Options.Pages, total)))).ToList();
            return document.Rewrite((writer, pages) =>
            {
                if (stamps.Count == 0)
                    return;

                var additions = new List<(string, string, PdfReference)>
                {
                    ("Font", "PdfLibF", writer.AddObject(Type1Font.Helvetica().ToDictionary())),
                };
                foreach (var opacity in stamps.Select(item => GetOpacity(item.Stamp)).Where(value => value < 1))
                {
                    additions.Add(("ExtGState", "PdfLibG", writer.AddObject(new PdfDictionary()
                        .Set("Type", PdfName.Create("ExtGState"))
                        .Set("ca", PdfNumber.Real(opacity))
                        .Set("CA", PdfNumber.Real(opacity)))));
                }

                // Transparency came with PDF 1.4.
                if (additions.Count > 1 && string.CompareOrdinal(writer.Version, "1.4") < 0)
                    writer.Version = "1.4";

                var overlay = new PageOverlay(writer, additions);
                for (var number = 1; number <= total; number++)
                {
                    var applied = stamps.Where(item => item.Pages.Contains(number)).ToList();
                    if (applied.Count == 0)
                        continue;

                    var page = pages[number - 1];
                    var names = overlay.AddResources(page);
                    var layers = new[] { new StringBuilder(), new StringBuilder() };
                    foreach (var (stamp, _) in applied)
                    {
                        var state = GetOpacity(stamp) < 1
                            ? names[1 + stamps.Where(item => GetOpacity(item.Stamp) < 1).ToList().FindIndex(item => item.Stamp == stamp)]
                            : null;
                        Draw(layers[stamp.IsBackground ? 0 : 1], stamp, document, number, names[0], state);
                    }

                    overlay.AddContent(page, ContentScanner.GetIsolation(document.GetContent(number)),
                        layers[0].ToString(), layers[1].ToString());
                }
            });
        }

        /// <summary>
        /// Apply stamps and save to file.
        /// </summary>
        public bool Save(string outputPath)
        {
            return Apply().Save(outputPath);
        }

        /// <summary>
        /// Apply stamps and save to file (alias for Save).
        /// </summary>
        public bool ApplyToFile(string outputPath)
        {
            return Save(outputPath);
        }

        private LoadedDocument Document => LoadedDocument.Require(_document);

        private Stamper Use(LoadedDocument document)
        {
            _document = document;
            return this;
        }

        private Stamper Add(string text, bool isPageNumber, StampOptions options, string layer)
        {
            if (layer != LayerForeground && layer != LayerBackground)
                throw new ArgumentException("Layer must be one of the Layer constants");
            if (WinAnsi.Encode(text ?? throw new ArgumentNullException(nameof(text))) == null)
                throw new ArgumentException("The stamp has characters that Helvetica does not have: " + text);
            if (options.Color != null && options.Color.Length != 3)
                throw new ArgumentException("A color needs three values: red, green and blue");
            var numbers = new[] { options.FontSize, options.Opacity, options.Rotation, options.X, options.Y, options.Margin }
                .Where(value => value != null).Select(value => value!.Value).Concat(options.Color ?? new double[0]);
            if (numbers.Any(value => double.IsNaN(value) || double.IsInfinity(value)))
                throw new ArgumentException("The options must be finite numbers");

            _stamps.Add(new StampConfig(text, isPageNumber, options, layer));
            return this;
        }

        private static double GetOpacity(StampConfig stamp) => Math.Max(0, Math.Min(1, stamp.Options.Opacity ?? 1));

        private static void Draw(StringBuilder content, StampConfig stamp, LoadedDocument document, int number, string font, string? state)
        {
            var text = stamp.Text;
            if (stamp.IsPageNumber)
            {
                text = text.Replace("{page}", number.ToString(CultureInfo.InvariantCulture))
                    .Replace("{total}", document.PageCount.ToString(CultureInfo.InvariantCulture));
            }

            if (text.Length == 0)
                return;

            var options = stamp.Options;
            var codes = WinAnsi.Encode(text)!;
            var size = options.FontSize ?? 12;
            var metrics = Type1Font.Helvetica().Metrics;
            var textWidth = codes.Sum(code => metrics.GetWidth(code)) * size / 1000;

            // Positions are those on the page as it is displayed.
            var box = document.GetVisibleBox(number);
            var rotation = document.GetRotation(number);
            var isSideways = rotation % 180 != 0;
            var width = isSideways ? box[3] - box[1] : box[2] - box[0];
            var height = isSideways ? box[2] - box[0] : box[3] - box[1];
            var (x, y) = CalculatePosition(options.Position, width, height, options.Margin ?? 36, size, textWidth);

            // Turn the text around its center, so that it stays at its position.
            var angle = (options.Rotation ?? 0) * Math.PI / 180;
            var middle = size * 0.35;
            x += textWidth / 2 - Math.Cos(angle) * textWidth / 2 + Math.Sin(angle) * middle;
            y += middle - Math.Sin(angle) * textWidth / 2 - Math.Cos(angle) * middle;

            // An explicit position is that of the start of the text.
            x = options.X ?? x;
            y = options.Y ?? y;
            var (pageX, pageY) = rotation switch
            {
                90 => (box[2] - y, box[1] + x),
                180 => (box[2] - x, box[3] - y),
                270 => (box[0] + y, box[3] - x),
                _ => (box[0] + x, box[1] + y),
            };
            angle += rotation * Math.PI / 180;

            var color = options.Color ?? new double[] { 0, 0, 0 };
            content.Append("q\n");
            if (state != null)
                content.Append('/').Append(state).Append(" gs\n");
            content.Append(Numbers(color[0], color[1], color[2])).Append(" rg\nBT\n/").Append(font).Append(' ')
                .Append(Numbers(size)).Append(" Tf\n")
                .Append(Numbers(Math.Cos(angle), Math.Sin(angle), -Math.Sin(angle), Math.Cos(angle), pageX, pageY))
                .Append(" Tm\n").Append(PdfString.HexFromBytes(codes).ToHexString()).Append(" Tj\nET\nQ\n");
        }

        private static string Numbers(params double[] values) =>
            string.Join(" ", values.Select(value => value.ToString("0.#####", CultureInfo.InvariantCulture)));

        private static (double X, double Y) CalculatePosition(string? position, double width, double height,
            double margin, double fontSize, double textWidth)
        {
            var center = (width - textWidth) / 2;
            var right = width - margin - textWidth;
            // Capital letters are about 0.7 of the font size high.
            var middle = height / 2 - fontSize * 0.35;
            return position switch
            {
                PositionTopLeft => (margin, height - margin),
                PositionTopCenter => (center, height - margin),
                PositionTopRight => (right, height - margin),
                PositionCenterLeft => (margin, middle),
                PositionCenterRight => (right, middle),
                PositionBottomLeft => (margin, margin + fontSize),
                PositionBottomCenter => (center, margin + fontSize),
                PositionBottomRight => (right, margin + fontSize),
                _ => (center, middle),
            };
        }
    }

    /// <summary>
    /// Options for stamp configuration.
    /// </summary>
    public class StampOptions
    {
        /// <summary>
        /// Font size in points.
        /// </summary>
        public double? FontSize { get; set; }

        /// <summary>
        /// RGB color values (0-1).
        /// </summary>
        public double[]? Color { get; set; }

        /// <summary>
        /// Opacity (0-1).
        /// </summary>
        public double? Opacity { get; set; }

        /// <summary>
        /// Rotation in degrees.
        /// </summary>
        public double? Rotation { get; set; }

        /// <summary>
        /// Position constant.
        /// </summary>
        public string? Position { get; set; }

        /// <summary>
        /// Explicit X position.
        /// </summary>
        public double? X { get; set; }

        /// <summary>
        /// Explicit Y position.
        /// </summary>
        public double? Y { get; set; }

        /// <summary>
        /// Margin from edge.
        /// </summary>
        public double? Margin { get; set; }

        /// <summary>
        /// Pages to apply stamp to ("all", "first", "last", "odd", "even", a range such as "1-3,5", or int[]).
        /// </summary>
        public object? Pages { get; set; }

        internal StampOptions Clone() => (StampOptions)MemberwiseClone();
    }
}
