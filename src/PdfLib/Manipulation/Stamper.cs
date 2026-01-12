using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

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

        private byte[] _content;
        private string _version = "1.7";
        private bool _loaded;
        private readonly List<StampConfig> _stamps = new List<StampConfig>();

        private class StampConfig
        {
            public string Type { get; set; }
            public Dictionary<string, object> Config { get; set; }
            public string Layer { get; set; }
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
            if (!File.Exists(filePath))
            {
                throw new ArgumentException($"PDF file not found: {filePath}");
            }

            var content = File.ReadAllBytes(filePath);
            return LoadContent(content);
        }

        /// <summary>
        /// Load PDF from string content.
        /// </summary>
        public Stamper LoadContent(string content)
        {
            if (string.IsNullOrEmpty(content))
            {
                throw new ArgumentException("Invalid PDF content");
            }

            return LoadContent(Encoding.GetEncoding("ISO-8859-1").GetBytes(content));
        }

        /// <summary>
        /// Load PDF from byte array.
        /// </summary>
        public Stamper LoadContent(byte[] content)
        {
            if (content == null || content.Length < 5)
            {
                throw new ArgumentException("Invalid PDF content");
            }

            var header = Encoding.ASCII.GetString(content, 0, Math.Min(5, content.Length));
            if (!header.StartsWith("%PDF-"))
            {
                throw new ArgumentException("Invalid PDF content");
            }

            _content = content;
            _loaded = true;

            // Extract version
            var versionStr = Encoding.ASCII.GetString(content, 5, Math.Min(3, content.Length - 5));
            if (versionStr.Length >= 3 && char.IsDigit(versionStr[0]))
            {
                _version = versionStr.Substring(0, 3);
            }

            return this;
        }

        /// <summary>
        /// Add a text stamp.
        /// </summary>
        public Stamper AddTextStamp(string text, StampOptions options = null, string layer = LayerForeground)
        {
            var config = new Dictionary<string, object> { { "text", text } };

            if (options != null)
            {
                if (options.FontSize.HasValue) config["fontSize"] = options.FontSize.Value;
                if (options.Color != null) config["color"] = options.Color;
                if (options.Opacity.HasValue) config["opacity"] = options.Opacity.Value;
                if (options.Rotation.HasValue) config["rotation"] = options.Rotation.Value;
                if (!string.IsNullOrEmpty(options.Position)) config["position"] = options.Position;
                if (options.X.HasValue) config["x"] = options.X.Value;
                if (options.Y.HasValue) config["y"] = options.Y.Value;
                if (options.Pages != null) config["pages"] = options.Pages;
                if (options.Margin.HasValue) config["margin"] = options.Margin.Value;
            }

            _stamps.Add(new StampConfig
            {
                Type = "text",
                Config = config,
                Layer = layer
            });

            return this;
        }

        /// <summary>
        /// Add a watermark (centered, rotated text).
        /// </summary>
        public Stamper AddWatermark(string text, double rotation = 45.0, double opacity = 0.3, StampOptions options = null)
        {
            var opts = options ?? new StampOptions();
            opts.Position = PositionCenter;
            opts.Rotation = rotation;
            opts.Opacity = opacity;
            opts.FontSize = opts.FontSize ?? 72.0;

            return AddTextStamp(text, opts, LayerBackground);
        }

        /// <summary>
        /// Add a "DRAFT" watermark.
        /// </summary>
        public Stamper AddDraftWatermark(object pages = null)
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
        public Stamper AddConfidentialWatermark(object pages = null)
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
        public Stamper AddCopyWatermark(object pages = null)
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
        public Stamper AddPageNumbers(string format = "Page {page} of {total}", string position = PositionBottomCenter, StampOptions options = null)
        {
            var config = new Dictionary<string, object>
            {
                { "format", format },
                { "position", position },
                { "fontSize", 10.0 }
            };

            if (options != null)
            {
                if (options.FontSize.HasValue) config["fontSize"] = options.FontSize.Value;
                if (options.Color != null) config["color"] = options.Color;
                if (options.Margin.HasValue) config["margin"] = options.Margin.Value;
                if (options.Pages != null) config["pages"] = options.Pages;
            }

            _stamps.Add(new StampConfig
            {
                Type = "page_number",
                Config = config,
                Layer = LayerForeground
            });

            return this;
        }

        /// <summary>
        /// Add a header.
        /// </summary>
        public Stamper AddHeader(string text, StampOptions options = null)
        {
            var opts = options ?? new StampOptions();
            opts.Position = PositionTopCenter;
            opts.FontSize = opts.FontSize ?? 10.0;
            opts.Margin = opts.Margin ?? 36.0;

            return AddTextStamp(text, opts, LayerForeground);
        }

        /// <summary>
        /// Add a footer.
        /// </summary>
        public Stamper AddFooter(string text, StampOptions options = null)
        {
            var opts = options ?? new StampOptions();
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
        public Stamper AddDateStamp(string format = "yyyy-MM-dd", string position = PositionTopRight, StampOptions options = null)
        {
            var opts = options ?? new StampOptions();
            opts.Position = position;
            opts.FontSize = opts.FontSize ?? 10.0;
            opts.Margin = opts.Margin ?? 36.0;

            return AddTextStamp(DateTime.Now.ToString(format), opts, LayerForeground);
        }

        /// <summary>
        /// Add a "VOID" stamp.
        /// </summary>
        public Stamper AddVoidStamp(object pages = null)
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
            EnsureLoaded();
            return new SplitResult(BuildStampedPdf());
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

        private void EnsureLoaded()
        {
            if (!_loaded)
            {
                throw new InvalidOperationException("No PDF loaded. Call LoadFile() or LoadContent() first.");
            }
        }

        private byte[] BuildStampedPdf()
        {
            var parser = new SimplePdfParser(_content);
            var pageCount = parser.GetPageCount();

            var sb = new StringBuilder();

            // First pass: count objects
            var totalObjects = 0;
            var pageObjectMaps = new List<PageObjectMap>();

            for (var pageIndex = 0; pageIndex < pageCount; pageIndex++)
            {
                var pageDict = parser.GetPage(pageIndex);
                if (pageDict == null) continue;

                var referencedObjects = parser.CollectReferencedObjects(pageDict);
                pageObjectMaps.Add(new PageObjectMap
                {
                    PageIndex = pageIndex,
                    Referenced = referencedObjects,
                    Dict = pageDict
                });
                totalObjects += referencedObjects.Count + 1;
            }

            // Add font object
            var fontObjNum = totalObjects + 1;
            totalObjects++;

            var pagesObjNum = totalObjects + 1;

            sb.Append($"%PDF-{_version}\n");
            sb.Append("%\xE2\xE3\xCF\xD3\n");

            var objects = new Dictionary<int, int>();
            var objectNum = 1;
            var pageRefs = new List<int>();

            // Second pass: write objects
            foreach (var pageMap in pageObjectMaps)
            {
                var pageNum = pageMap.PageIndex + 1;
                var objectMap = new Dictionary<int, int>();

                foreach (var oldId in pageMap.Referenced.Keys)
                {
                    objectMap[oldId] = objectNum++;
                }

                foreach (var kvp in pageMap.Referenced)
                {
                    var newId = objectMap[kvp.Key];
                    objects[newId] = sb.Length;

                    // Check if this is a content stream that needs stamping
                    var content = WriteObject(newId, kvp.Value, objectMap);

                    // If this is a content stream, append stamp content
                    if (kvp.Value.Type == PdfObjectType.Stream && kvp.Value.Dict != null)
                    {
                        var isContentStream = false;
                        foreach (var entry in pageMap.Dict.Dict)
                        {
                            if (entry.Key == "Contents" && entry.Value.Type == PdfObjectType.Reference &&
                                entry.Value.IntValue == kvp.Key)
                            {
                                isContentStream = true;
                                break;
                            }
                        }

                        if (isContentStream)
                        {
                            // Get page dimensions
                            double width = 612, height = 792;
                            if (pageMap.Dict.Dict.TryGetValue("MediaBox", out var mediaBox) && mediaBox.Array != null && mediaBox.Array.Count >= 4)
                            {
                                width = mediaBox.Array[2].DoubleValue;
                                height = mediaBox.Array[3].DoubleValue;
                            }

                            // Generate stamp content stream
                            var stampContent = GenerateStampContent(pageNum, pageCount, width, height);

                            // Modify content stream to include stamps
                            content = ModifyContentStream(content, stampContent, kvp.Value);
                        }
                    }

                    sb.Append(content);
                }

                // Write page object
                var pageObjNum = objectNum++;
                pageRefs.Add(pageObjNum);
                objects[pageObjNum] = sb.Length;
                var pageContent = WritePageObject(pageObjNum, pageMap.Dict, objectMap, pagesObjNum, fontObjNum);
                sb.Append(pageContent);
            }

            // Write font object (Helvetica)
            objects[fontObjNum] = sb.Length;
            sb.Append($"{fontObjNum} 0 obj\n<<\n/Type /Font\n/Subtype /Type1\n/BaseFont /Helvetica\n>>\nendobj\n");
            objectNum = fontObjNum + 1;

            // Write Pages object
            objects[pagesObjNum] = sb.Length;
            sb.Append($"{pagesObjNum} 0 obj\n<<\n/Type /Pages\n/Kids [");
            foreach (var pageRef in pageRefs)
            {
                sb.Append($"{pageRef} 0 R ");
            }
            sb.Append($"]\n/Count {pageRefs.Count}\n>>\nendobj\n");
            objectNum = pagesObjNum + 1;

            // Write Catalog
            var catalogObjNum = objectNum++;
            objects[catalogObjNum] = sb.Length;
            sb.Append($"{catalogObjNum} 0 obj\n<<\n/Type /Catalog\n/Pages {pagesObjNum} 0 R\n>>\nendobj\n");

            // Write Info
            var infoObjNum = objectNum++;
            objects[infoObjNum] = sb.Length;
            var date = $"D:{DateTime.Now:yyyyMMddHHmmss}+00'00'";
            sb.Append($"{infoObjNum} 0 obj\n<<\n/Producer (PdfLib Stamper)\n/CreationDate ({date})\n>>\nendobj\n");

            // Write xref
            var xrefOffset = sb.Length;
            sb.Append($"xref\n0 {objectNum}\n");
            sb.Append("0000000000 65535 f \n");

            for (var i = 1; i < objectNum; i++)
            {
                if (objects.TryGetValue(i, out var offset))
                {
                    sb.Append($"{offset:D10} 00000 n \n");
                }
                else
                {
                    sb.Append("0000000000 00000 f \n");
                }
            }

            // Write trailer
            var id = Guid.NewGuid().ToString("N");
            sb.Append("trailer\n<<\n");
            sb.Append($"/Size {objectNum}\n");
            sb.Append($"/Root {catalogObjNum} 0 R\n");
            sb.Append($"/Info {infoObjNum} 0 R\n");
            sb.Append($"/ID [<{id}> <{id}>]\n");
            sb.Append($">>\nstartxref\n{xrefOffset}\n%%EOF\n");

            return Encoding.GetEncoding("ISO-8859-1").GetBytes(sb.ToString());
        }

        private string GenerateStampContent(int pageNum, int totalPages, double width, double height)
        {
            var sb = new StringBuilder();

            foreach (var stamp in _stamps)
            {
                var config = stamp.Config;

                // Check if stamp applies to this page
                var pages = config.ContainsKey("pages") ? config["pages"] : "all";
                if (!StampAppliesToPage(pages, pageNum, totalPages))
                {
                    continue;
                }

                // Get text content
                var text = "";
                if (stamp.Type == "page_number")
                {
                    var format = config.ContainsKey("format") ? config["format"].ToString() : "Page {page} of {total}";
                    text = format.Replace("{page}", pageNum.ToString()).Replace("{total}", totalPages.ToString());
                }
                else
                {
                    text = config.ContainsKey("text") ? config["text"].ToString() : "";
                }

                if (string.IsNullOrEmpty(text)) continue;

                // Get styling
                var fontSize = config.ContainsKey("fontSize") ? Convert.ToDouble(config["fontSize"]) : 12.0;
                var position = config.ContainsKey("position") ? config["position"].ToString() : PositionCenter;
                var margin = config.ContainsKey("margin") ? Convert.ToDouble(config["margin"]) : 36.0;
                var rotation = config.ContainsKey("rotation") ? Convert.ToDouble(config["rotation"]) : 0.0;
                var opacity = config.ContainsKey("opacity") ? Convert.ToDouble(config["opacity"]) : 1.0;

                double[] color = { 0, 0, 0 };
                if (config.ContainsKey("color") && config["color"] is double[] colorArr)
                {
                    color = colorArr;
                }

                // Calculate position
                var (x, y) = CalculatePosition(position, width, height, margin, fontSize, text);

                // Override with explicit x/y if provided
                if (config.ContainsKey("x")) x = Convert.ToDouble(config["x"]);
                if (config.ContainsKey("y")) y = Convert.ToDouble(config["y"]);

                // Generate PDF operators
                sb.Append("q\n"); // Save state

                // Set opacity if not 1
                if (opacity < 1.0)
                {
                    sb.Append($"/GS0 gs\n"); // Would need extended graphics state
                }

                // Set color
                sb.Append($"{color[0]:F3} {color[1]:F3} {color[2]:F3} rg\n");

                // Apply rotation if needed
                if (Math.Abs(rotation) > 0.01)
                {
                    var rad = rotation * Math.PI / 180;
                    var cos = Math.Cos(rad);
                    var sin = Math.Sin(rad);
                    sb.Append($"{cos:F4} {sin:F4} {-sin:F4} {cos:F4} {x:F2} {y:F2} cm\n");
                    x = 0;
                    y = 0;
                }

                // Draw text
                sb.Append("BT\n");
                sb.Append($"/F1 {fontSize:F1} Tf\n");
                sb.Append($"{x:F2} {y:F2} Td\n");
                sb.Append($"({EscapePdfString(text)}) Tj\n");
                sb.Append("ET\n");

                sb.Append("Q\n"); // Restore state
            }

            return sb.ToString();
        }

        private string ModifyContentStream(string objectContent, string stampContent, PdfObjectData streamObj)
        {
            if (string.IsNullOrEmpty(stampContent))
            {
                return objectContent;
            }

            // Extract stream data and append stamp content
            var streamMatch = System.Text.RegularExpressions.Regex.Match(objectContent, @"stream\r?\n(.*?)\r?\nendstream", System.Text.RegularExpressions.RegexOptions.Singleline);
            if (streamMatch.Success)
            {
                var originalStream = streamMatch.Groups[1].Value;
                var newStream = originalStream + "\n" + stampContent;
                var newLength = newStream.Length;

                // Update length and stream content
                objectContent = System.Text.RegularExpressions.Regex.Replace(objectContent, @"/Length\s+\d+", $"/Length {newLength}");
                objectContent = objectContent.Replace(streamMatch.Value, $"stream\n{newStream}\nendstream");
            }

            return objectContent;
        }

        private bool StampAppliesToPage(object pages, int pageNum, int totalPages)
        {
            if (pages == null) return true;

            if (pages is string pagesStr)
            {
                switch (pagesStr)
                {
                    case "all": return true;
                    case "first": return pageNum == 1;
                    case "last": return pageNum == totalPages;
                    case "odd": return pageNum % 2 == 1;
                    case "even": return pageNum % 2 == 0;
                }
            }

            if (pages is int[] intArray)
            {
                return intArray.Contains(pageNum);
            }

            if (pages is IEnumerable<int> intEnumerable)
            {
                return intEnumerable.Contains(pageNum);
            }

            return true;
        }

        private (double x, double y) CalculatePosition(string position, double width, double height, double margin, double fontSize, string text)
        {
            var textWidth = text.Length * fontSize * 0.5;

            switch (position)
            {
                case PositionTopLeft:
                    return (margin, height - margin);
                case PositionTopCenter:
                    return ((width - textWidth) / 2, height - margin);
                case PositionTopRight:
                    return (width - margin - textWidth, height - margin);
                case PositionCenterLeft:
                    return (margin, height / 2);
                case PositionCenter:
                    return ((width - textWidth) / 2, height / 2);
                case PositionCenterRight:
                    return (width - margin - textWidth, height / 2);
                case PositionBottomLeft:
                    return (margin, margin + fontSize);
                case PositionBottomCenter:
                    return ((width - textWidth) / 2, margin + fontSize);
                case PositionBottomRight:
                    return (width - margin - textWidth, margin + fontSize);
                default:
                    return ((width - textWidth) / 2, height / 2);
            }
        }

        private string EscapePdfString(string text)
        {
            return text
                .Replace("\\", "\\\\")
                .Replace("(", "\\(")
                .Replace(")", "\\)");
        }

        private string WriteObject(int objNum, PdfObjectData obj, Dictionary<int, int> objectMap)
        {
            var sb = new StringBuilder();
            sb.Append($"{objNum} 0 obj\n");
            sb.Append(SerializeObject(obj, objectMap));
            sb.Append("\nendobj\n");
            return sb.ToString();
        }

        private string WritePageObject(int objNum, PdfObjectData pageDict, Dictionary<int, int> objectMap, int parentObjNum, int fontObjNum)
        {
            var sb = new StringBuilder();
            sb.Append($"{objNum} 0 obj\n<<\n");
            sb.Append("/Type /Page\n");

            var skipKeys = new HashSet<string> { "Type", "Parent", "Resources" };

            // Write remaining page dictionary entries
            if (pageDict.Dict != null)
            {
                foreach (var kvp in pageDict.Dict)
                {
                    if (skipKeys.Contains(kvp.Key)) continue;
                    sb.Append($"/{kvp.Key} {SerializeObject(kvp.Value, objectMap)}\n");
                }
            }

            // Write resources with font
            sb.Append("/Resources <<\n");

            // Copy existing resources
            if (pageDict.Dict != null && pageDict.Dict.TryGetValue("Resources", out var resources))
            {
                if (resources.Type == PdfObjectType.Dictionary && resources.Dict != null)
                {
                    foreach (var kvp in resources.Dict)
                    {
                        if (kvp.Key != "Font")
                        {
                            sb.Append($"/{kvp.Key} {SerializeObject(kvp.Value, objectMap)}\n");
                        }
                    }

                    // Merge fonts
                    sb.Append("/Font <<\n");
                    if (resources.Dict.TryGetValue("Font", out var existingFonts) && existingFonts.Dict != null)
                    {
                        foreach (var font in existingFonts.Dict)
                        {
                            sb.Append($"/{font.Key} {SerializeObject(font.Value, objectMap)}\n");
                        }
                    }
                    sb.Append($"/F1 {fontObjNum} 0 R\n");
                    sb.Append(">>\n");
                }
                else
                {
                    sb.Append($"/Font << /F1 {fontObjNum} 0 R >>\n");
                }
            }
            else
            {
                sb.Append($"/Font << /F1 {fontObjNum} 0 R >>\n");
            }

            sb.Append(">>\n");
            sb.Append($"/Parent {parentObjNum} 0 R\n");
            sb.Append(">>\nendobj\n");
            return sb.ToString();
        }

        private string SerializeObject(PdfObjectData obj, Dictionary<int, int> objectMap)
        {
            if (obj == null) return "null";

            switch (obj.Type)
            {
                case PdfObjectType.Reference:
                    var oldId = obj.IntValue;
                    var newId = objectMap.ContainsKey(oldId) ? objectMap[oldId] : oldId;
                    return $"{newId} 0 R";

                case PdfObjectType.Dictionary:
                    var dictSb = new StringBuilder("<<\n");
                    if (obj.Dict != null)
                    {
                        foreach (var kvp in obj.Dict)
                        {
                            dictSb.Append($"/{kvp.Key} {SerializeObject(kvp.Value, objectMap)}\n");
                        }
                    }
                    dictSb.Append(">>");
                    return dictSb.ToString();

                case PdfObjectType.Array:
                    if (obj.Array == null) return "[]";
                    var items = obj.Array.Select(item => SerializeObject(item, objectMap));
                    return "[" + string.Join(" ", items) + "]";

                case PdfObjectType.Stream:
                    var streamSb = new StringBuilder("<<\n");
                    if (obj.Dict != null)
                    {
                        foreach (var kvp in obj.Dict)
                        {
                            if (kvp.Key == "Length")
                            {
                                streamSb.Append($"/Length {obj.StreamData?.Length ?? 0}\n");
                            }
                            else
                            {
                                streamSb.Append($"/{kvp.Key} {SerializeObject(kvp.Value, objectMap)}\n");
                            }
                        }
                        if (!obj.Dict.ContainsKey("Length"))
                        {
                            streamSb.Append($"/Length {obj.StreamData?.Length ?? 0}\n");
                        }
                    }
                    streamSb.Append(">>\nstream\n");
                    streamSb.Append(obj.StreamData ?? "");
                    streamSb.Append("\nendstream");
                    return streamSb.ToString();

                case PdfObjectType.Name:
                    return "/" + obj.StringValue;

                case PdfObjectType.Number:
                    if (Math.Abs(obj.DoubleValue - Math.Floor(obj.DoubleValue)) < 0.0001)
                    {
                        return ((int)obj.DoubleValue).ToString();
                    }
                    return obj.DoubleValue.ToString("G");

                case PdfObjectType.String:
                    return obj.RawString ?? $"({obj.StringValue})";

                case PdfObjectType.Boolean:
                    return obj.BoolValue ? "true" : "false";

                case PdfObjectType.Null:
                    return "null";

                default:
                    return obj.StringValue ?? "null";
            }
        }

        private class PageObjectMap
        {
            public int PageIndex { get; set; }
            public Dictionary<int, PdfObjectData> Referenced { get; set; }
            public PdfObjectData Dict { get; set; }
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
        public double[] Color { get; set; }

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
        public string Position { get; set; }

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
        /// Pages to apply stamp to ("all", "first", "last", "odd", "even", or int[]).
        /// </summary>
        public object Pages { get; set; }
    }
}
