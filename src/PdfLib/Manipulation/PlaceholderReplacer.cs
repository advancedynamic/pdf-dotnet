#if !NO_ZXING
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using PdfLib.Content;
using PdfLib.Content.QrCode;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// Replaces placeholders in PDF documents with QR codes or other content.
    /// </summary>
    /// <example>
    /// <code>
    /// var replacer = new PlaceholderReplacer("template.pdf");
    /// replacer.ReplaceWithQrCode("{{QR_CODE}}", "https://example.com")
    ///         .ReplaceWithQrCode("{{QR_LINK}}", "https://other.com", QrCodeOptions.Large())
    ///         .Save("output.pdf");
    /// </code>
    /// </example>
    public sealed class PlaceholderReplacer
    {
        private byte[]? _content;
        private string _version = "1.7";
        private bool _loaded;
        private readonly List<PlaceholderReplacement> _replacements = new();

        private class PlaceholderReplacement
        {
            public string Placeholder { get; set; } = "";
            public string Type { get; set; } = "qrcode";
            public string QrContent { get; set; } = "";
            public QrCodeOptions? QrOptions { get; set; }
            public double OffsetX { get; set; }
            public double OffsetY { get; set; }
        }

        /// <summary>
        /// Creates a new PlaceholderReplacer instance.
        /// </summary>
        public PlaceholderReplacer()
        {
        }

        /// <summary>
        /// Creates a new PlaceholderReplacer instance with a file.
        /// </summary>
        public PlaceholderReplacer(string filePath)
        {
            LoadFile(filePath);
        }

        /// <summary>
        /// Load PDF from file.
        /// </summary>
        public PlaceholderReplacer LoadFile(string filePath)
        {
            if (!File.Exists(filePath))
            {
                throw new ArgumentException($"PDF file not found: {filePath}");
            }

            var content = File.ReadAllBytes(filePath);
            return LoadContent(content);
        }

        /// <summary>
        /// Load PDF from byte array.
        /// </summary>
        public PlaceholderReplacer LoadContent(byte[] content)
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
        /// Replace a placeholder with a QR code.
        /// </summary>
        /// <param name="placeholder">The placeholder text to find (e.g., "{{QR_CODE}}")</param>
        /// <param name="qrContent">The content to encode in the QR code</param>
        /// <param name="options">Optional QR code options</param>
        /// <param name="offsetX">X offset from placeholder position</param>
        /// <param name="offsetY">Y offset from placeholder position</param>
        public PlaceholderReplacer ReplaceWithQrCode(string placeholder, string qrContent, QrCodeOptions? options = null, double offsetX = 0, double offsetY = 0)
        {
            _replacements.Add(new PlaceholderReplacement
            {
                Placeholder = placeholder,
                Type = "qrcode",
                QrContent = qrContent,
                QrOptions = options,
                OffsetX = offsetX,
                OffsetY = offsetY
            });
            return this;
        }

        /// <summary>
        /// Apply all replacements and return the result.
        /// </summary>
        public SplitResult Apply()
        {
            EnsureLoaded();
            return new SplitResult(BuildReplacedPdf());
        }

        /// <summary>
        /// Apply replacements and save to file.
        /// </summary>
        public bool Save(string outputPath)
        {
            return Apply().Save(outputPath);
        }

        private void EnsureLoaded()
        {
            if (!_loaded)
            {
                throw new InvalidOperationException("No PDF loaded. Call LoadFile() or LoadContent() first.");
            }
        }

        private byte[] BuildReplacedPdf()
        {
            var parser = new SimplePdfParser(_content);
            var pageCount = parser.GetPageCount();

            var sb = new StringBuilder();

            // First pass: count objects and find placeholders
            var totalObjects = 0;
            var pageObjectMaps = new List<PageObjectMap>();
            var placeholderPositions = new Dictionary<int, List<PlaceholderPosition>>();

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

                // Find placeholders in this page's content stream
                var positions = FindPlaceholderPositions(pageDict, referencedObjects, pageIndex);
                if (positions.Count > 0)
                {
                    placeholderPositions[pageIndex] = positions;
                }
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

                // Get page dimensions
                double width = 612, height = 792;
                if (pageMap.Dict.Dict != null && pageMap.Dict.Dict.TryGetValue("MediaBox", out var mediaBox) &&
                    mediaBox.Array != null && mediaBox.Array.Count >= 4)
                {
                    width = mediaBox.Array[2].DoubleValue;
                    height = mediaBox.Array[3].DoubleValue;
                }

                foreach (var kvp in pageMap.Referenced)
                {
                    var newId = objectMap[kvp.Key];
                    objects[newId] = sb.Length;

                    var content = WriteObject(newId, kvp.Value, objectMap);

                    // Check if this is a content stream that needs modification
                    if (kvp.Value.Type == PdfObjectType.Stream && kvp.Value.Dict != null)
                    {
                        var isContentStream = false;
                        if (pageMap.Dict.Dict != null)
                        {
                            foreach (var entry in pageMap.Dict.Dict)
                            {
                                if (entry.Key == "Contents" && entry.Value.Type == PdfObjectType.Reference &&
                                    entry.Value.IntValue == kvp.Key)
                                {
                                    isContentStream = true;
                                    break;
                                }
                            }
                        }

                        if (isContentStream && placeholderPositions.TryGetValue(pageMap.PageIndex, out var positions))
                        {
                            // Generate QR code content for each placeholder
                            var qrContent = GenerateQrCodeContent(positions);

                            // Modify content stream to hide placeholder and add QR codes
                            content = ModifyContentStream(content, qrContent, positions);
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
            sb.Append($"{infoObjNum} 0 obj\n<<\n/Producer (PdfLib PlaceholderReplacer)\n/CreationDate ({date})\n>>\nendobj\n");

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

        private List<PlaceholderPosition> FindPlaceholderPositions(PdfObjectData pageDict, Dictionary<int, PdfObjectData> referencedObjects, int pageIndex)
        {
            var positions = new List<PlaceholderPosition>();

            // Find content stream
            if (pageDict.Dict == null) return positions;
            if (!pageDict.Dict.TryGetValue("Contents", out var contentsRef)) return positions;
            if (contentsRef.Type != PdfObjectType.Reference) return positions;

            var contentObjId = contentsRef.IntValue;
            if (!referencedObjects.TryGetValue(contentObjId, out var contentObj)) return positions;
            if (contentObj.Type != PdfObjectType.Stream || string.IsNullOrEmpty(contentObj.StreamData)) return positions;

            var streamData = contentObj.StreamData;

            // Parse content stream to find text positions
            // Look for patterns like: x y Td (placeholder) Tj
            foreach (var replacement in _replacements)
            {
                var escapedPlaceholder = EscapePdfString(replacement.Placeholder);

                // Pattern to find text positioning followed by the placeholder text
                // Matches: x y Td (text) Tj or x y Tm (text) Tj
                var pattern = @"(\d+\.?\d*)\s+(\d+\.?\d*)\s+T[dm]\s*\n?\s*\(" + Regex.Escape(escapedPlaceholder) + @"\)\s*Tj";
                var matches = Regex.Matches(streamData, pattern);

                foreach (Match match in matches)
                {
                    if (double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                        double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                    {
                        positions.Add(new PlaceholderPosition
                        {
                            Placeholder = replacement.Placeholder,
                            X = x + replacement.OffsetX,
                            Y = y + replacement.OffsetY,
                            PageIndex = pageIndex,
                            MatchText = match.Value,
                            QrContent = replacement.QrContent,
                            QrOptions = replacement.QrOptions
                        });
                    }
                }

                // Also try simpler pattern without Td/Tm (when position is set by matrix)
                var simplePattern = @"\(" + Regex.Escape(escapedPlaceholder) + @"\)\s*Tj";
                var simpleMatches = Regex.Matches(streamData, simplePattern);

                // If we found simple matches but no positioned matches, use default position
                if (simpleMatches.Count > 0 && !positions.Exists(p => p.Placeholder == replacement.Placeholder))
                {
                    // Try to extract position from BT...ET block
                    var btPattern = @"BT\s*(.*?)" + Regex.Escape(simplePattern);
                    var btMatch = Regex.Match(streamData, btPattern, RegexOptions.Singleline);
                    if (btMatch.Success)
                    {
                        var btContent = btMatch.Groups[1].Value;
                        var posMatch = Regex.Match(btContent, @"(\d+\.?\d*)\s+(\d+\.?\d*)\s+T[dm]");
                        if (posMatch.Success &&
                            double.TryParse(posMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var px) &&
                            double.TryParse(posMatch.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var py))
                        {
                            positions.Add(new PlaceholderPosition
                            {
                                Placeholder = replacement.Placeholder,
                                X = px + replacement.OffsetX,
                                Y = py + replacement.OffsetY,
                                PageIndex = pageIndex,
                                MatchText = simpleMatches[0].Value,
                                QrContent = replacement.QrContent,
                                QrOptions = replacement.QrOptions
                            });
                        }
                    }
                }
            }

            return positions;
        }

        private static string GenerateQrCodeContent(List<PlaceholderPosition> positions)
        {
            var sb = new StringBuilder();

            foreach (var pos in positions)
            {
                var options = pos.QrOptions ?? QrCodeOptions.Default();
                var qr = QrCode.Create(pos.QrContent, options);

                // Generate QR code rendering content
                var stream = new ContentStream();
                qr.Render(stream, pos.X, pos.Y);
                sb.Append(stream.GetString());
            }

            return sb.ToString();
        }

        private static string ModifyContentStream(string objectContent, string qrContent, List<PlaceholderPosition> positions)
        {
            if (string.IsNullOrEmpty(qrContent))
            {
                return objectContent;
            }

            // Extract stream data
            var streamMatch = Regex.Match(objectContent, @"stream\r?\n(.*?)\r?\nendstream", RegexOptions.Singleline);
            if (!streamMatch.Success)
            {
                return objectContent;
            }

            var originalStream = streamMatch.Groups[1].Value;

            // Remove/hide placeholder text by making it invisible (set to white or zero-size)
            var modifiedStream = originalStream;
            foreach (var pos in positions)
            {
                var escapedPlaceholder = EscapePdfString(pos.Placeholder);

                // Replace the placeholder text with empty string to hide it
                // This removes the Tj command for the placeholder
                var pattern = @"\(" + Regex.Escape(escapedPlaceholder) + @"\)\s*Tj";
                modifiedStream = Regex.Replace(modifiedStream, pattern, "() Tj");
            }

            // Append QR code content
            var newStream = modifiedStream + "\n" + qrContent;
            var newLength = newStream.Length;

            // Update length and stream content
            objectContent = Regex.Replace(objectContent, @"/Length\s+\d+", $"/Length {newLength}");
            objectContent = objectContent.Replace(streamMatch.Value, $"stream\n{newStream}\nendstream");

            return objectContent;
        }

        private static string EscapePdfString(string text)
        {
            return text
                .Replace("\\", "\\\\")
                .Replace("(", "\\(")
                .Replace(")", "\\)")
                .Replace("\n", "\\n")
                .Replace("\r", "\\r");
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

        private static string SerializeObject(PdfObjectData obj, Dictionary<int, int> objectMap)
        {
            if (obj == null) return "null";

            switch (obj.Type)
            {
                case PdfObjectType.Reference:
                    var oldId = obj.IntValue;
                    var newId = objectMap.TryGetValue(oldId, out var mappedId) ? mappedId : oldId;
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
                    var items = new List<string>();
                    foreach (var item in obj.Array)
                    {
                        items.Add(SerializeObject(item, objectMap));
                    }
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
                    return obj.DoubleValue.ToString("G", CultureInfo.InvariantCulture);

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
            public Dictionary<int, PdfObjectData> Referenced { get; set; } = new();
            public PdfObjectData Dict { get; set; } = new();
        }

        private class PlaceholderPosition
        {
            public string Placeholder { get; set; } = "";
            public double X { get; set; }
            public double Y { get; set; }
            public int PageIndex { get; set; }
            public string MatchText { get; set; } = "";
            public string QrContent { get; set; } = "";
            public QrCodeOptions? QrOptions { get; set; }
        }
    }
}
#endif
