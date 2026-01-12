using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// PDF Cropper - Modify page boxes (MediaBox, CropBox, BleedBox, TrimBox, ArtBox).
    /// Properly preserves page content, resources, fonts, and images.
    /// </summary>
    /// <example>
    /// <code>
    /// var cropper = new Cropper("document.pdf");
    /// cropper.SetCropBox(50, 50, 545, 742)  // Add 50pt margins
    ///        .Save("cropped.pdf");
    ///
    /// // Or resize to standard size
    /// cropper.ResizeTo("A4")
    ///        .Save("resized.pdf");
    /// </code>
    /// </example>
    public sealed class Cropper
    {
        // Standard page sizes in points (72 points = 1 inch)
        public static readonly double[] SizeA0 = { 2384, 3370 };
        public static readonly double[] SizeA1 = { 1684, 2384 };
        public static readonly double[] SizeA2 = { 1191, 1684 };
        public static readonly double[] SizeA3 = { 842, 1191 };
        public static readonly double[] SizeA4 = { 595, 842 };
        public static readonly double[] SizeA5 = { 420, 595 };
        public static readonly double[] SizeA6 = { 298, 420 };
        public static readonly double[] SizeLetter = { 612, 792 };
        public static readonly double[] SizeLegal = { 612, 1008 };
        public static readonly double[] SizeTabloid = { 792, 1224 };

        // Position constants for cropping alignment
        public const string PositionCenter = "center";
        public const string PositionTopLeft = "top-left";
        public const string PositionTopRight = "top-right";
        public const string PositionBottomLeft = "bottom-left";
        public const string PositionBottomRight = "bottom-right";

        private static readonly Dictionary<string, double[]> Sizes = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "A0", SizeA0 },
            { "A1", SizeA1 },
            { "A2", SizeA2 },
            { "A3", SizeA3 },
            { "A4", SizeA4 },
            { "A5", SizeA5 },
            { "A6", SizeA6 },
            { "LETTER", SizeLetter },
            { "LEGAL", SizeLegal },
            { "TABLOID", SizeTabloid }
        };

        private byte[] _content;
        private string _version = "1.7";
        private bool _loaded;
        private readonly Dictionary<int, Dictionary<string, double[]>> _pageBoxes = new Dictionary<int, Dictionary<string, double[]>>();

        /// <summary>
        /// Creates a new Cropper instance.
        /// </summary>
        public Cropper()
        {
        }

        /// <summary>
        /// Creates a new Cropper instance with a file.
        /// </summary>
        public Cropper(string filePath)
        {
            LoadFile(filePath);
        }

        /// <summary>
        /// Load PDF from file.
        /// </summary>
        public Cropper LoadFile(string filePath)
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
        public Cropper LoadContent(string content)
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
        public Cropper LoadContent(byte[] content)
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
            _pageBoxes.Clear();

            // Extract version
            var versionStr = Encoding.ASCII.GetString(content, 5, Math.Min(3, content.Length - 5));
            if (versionStr.Length >= 3 && char.IsDigit(versionStr[0]))
            {
                _version = versionStr.Substring(0, 3);
            }

            return this;
        }

        /// <summary>
        /// Get total page count.
        /// </summary>
        public int GetPageCount()
        {
            EnsureLoaded();
            var parser = new SimplePdfParser(_content);
            return parser.GetPageCount();
        }

        /// <summary>
        /// Set MediaBox for pages.
        /// </summary>
        public Cropper SetMediaBox(double llx, double lly, double urx, double ury, object pages = null)
        {
            return SetBox("MediaBox", llx, lly, urx, ury, pages ?? "all");
        }

        /// <summary>
        /// Set CropBox for pages.
        /// </summary>
        public Cropper SetCropBox(double llx, double lly, double urx, double ury, object pages = null)
        {
            return SetBox("CropBox", llx, lly, urx, ury, pages ?? "all");
        }

        /// <summary>
        /// Set BleedBox for pages.
        /// </summary>
        public Cropper SetBleedBox(double llx, double lly, double urx, double ury, object pages = null)
        {
            return SetBox("BleedBox", llx, lly, urx, ury, pages ?? "all");
        }

        /// <summary>
        /// Set TrimBox for pages.
        /// </summary>
        public Cropper SetTrimBox(double llx, double lly, double urx, double ury, object pages = null)
        {
            return SetBox("TrimBox", llx, lly, urx, ury, pages ?? "all");
        }

        /// <summary>
        /// Set ArtBox for pages.
        /// </summary>
        public Cropper SetArtBox(double llx, double lly, double urx, double ury, object pages = null)
        {
            return SetBox("ArtBox", llx, lly, urx, ury, pages ?? "all");
        }

        /// <summary>
        /// Crop to specific dimensions.
        /// </summary>
        public Cropper CropTo(double width, double height, object pages = null, string position = PositionCenter)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            var pageNumbers = ResolvePages(pages ?? "all", pageCount);
            var parser = new SimplePdfParser(_content);

            foreach (var pageNum in pageNumbers)
            {
                var pageDict = parser.GetPage(pageNum - 1);
                if (pageDict == null) continue;

                var currentWidth = 612.0;
                var currentHeight = 792.0;

                if (pageDict.Dict != null && pageDict.Dict.TryGetValue("MediaBox", out var mediaBox) && mediaBox.Array != null)
                {
                    if (mediaBox.Array.Count >= 4)
                    {
                        currentWidth = mediaBox.Array[2].DoubleValue;
                        currentHeight = mediaBox.Array[3].DoubleValue;
                    }
                }

                var (llx, lly) = CalculateCropPosition(position, currentWidth, currentHeight, width, height);
                SetBox("CropBox", llx, lly, llx + width, lly + height, new[] { pageNum });
            }

            return this;
        }

        /// <summary>
        /// Crop to standard size.
        /// </summary>
        public Cropper CropToSize(string size, object pages = null, string position = PositionCenter)
        {
            var dimensions = GetPageSizeDimensions(size);
            if (dimensions == null)
            {
                throw new ArgumentException($"Unknown page size: {size}");
            }

            return CropTo(dimensions[0], dimensions[1], pages, position);
        }

        /// <summary>
        /// Resize pages to standard size (changes MediaBox).
        /// </summary>
        public Cropper ResizeTo(string size, object pages = null)
        {
            var dimensions = GetPageSizeDimensions(size);
            if (dimensions == null)
            {
                throw new ArgumentException($"Unknown page size: {size}");
            }

            return ResizeToCustom(dimensions[0], dimensions[1], pages);
        }

        /// <summary>
        /// Resize pages to custom dimensions (changes MediaBox).
        /// </summary>
        public Cropper ResizeToCustom(double width, double height, object pages = null)
        {
            return SetMediaBox(0, 0, width, height, pages);
        }

        /// <summary>
        /// Add uniform margin to all sides.
        /// </summary>
        public Cropper AddMargin(double margin, object pages = null)
        {
            return AddMargins(margin, margin, margin, margin, pages);
        }

        /// <summary>
        /// Add different margins to each side.
        /// </summary>
        public Cropper AddMargins(double top, double right, double bottom, double left, object pages = null)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            var pageNumbers = ResolvePages(pages ?? "all", pageCount);
            var parser = new SimplePdfParser(_content);

            foreach (var pageNum in pageNumbers)
            {
                var pageDict = parser.GetPage(pageNum - 1);
                if (pageDict == null) continue;

                var width = 612.0;
                var height = 792.0;

                if (pageDict.Dict != null && pageDict.Dict.TryGetValue("MediaBox", out var mediaBox) && mediaBox.Array != null)
                {
                    if (mediaBox.Array.Count >= 4)
                    {
                        width = mediaBox.Array[2].DoubleValue;
                        height = mediaBox.Array[3].DoubleValue;
                    }
                }

                SetBox("CropBox", left, bottom, width - right, height - top, new[] { pageNum });
            }

            return this;
        }

        /// <summary>
        /// Remove margins by expanding CropBox to MediaBox.
        /// </summary>
        public Cropper RemoveMargins(object pages = null)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            var pageNumbers = ResolvePages(pages ?? "all", pageCount);
            var parser = new SimplePdfParser(_content);

            foreach (var pageNum in pageNumbers)
            {
                var pageDict = parser.GetPage(pageNum - 1);
                if (pageDict == null) continue;

                if (pageDict.Dict != null && pageDict.Dict.TryGetValue("MediaBox", out var mediaBox) && mediaBox.Array != null)
                {
                    if (mediaBox.Array.Count >= 4)
                    {
                        SetBox("CropBox",
                            mediaBox.Array[0].DoubleValue,
                            mediaBox.Array[1].DoubleValue,
                            mediaBox.Array[2].DoubleValue,
                            mediaBox.Array[3].DoubleValue,
                            new[] { pageNum });
                    }
                }
            }

            return this;
        }

        /// <summary>
        /// Get MediaBox for a specific page.
        /// </summary>
        public double[] GetMediaBox(int pageNum)
        {
            return GetBox("MediaBox", pageNum);
        }

        /// <summary>
        /// Get all boxes for a specific page.
        /// </summary>
        public Dictionary<string, double[]> GetAllBoxes(int pageNum)
        {
            EnsureLoaded();

            var boxes = new Dictionary<string, double[]>();
            foreach (var boxType in new[] { "MediaBox", "CropBox", "BleedBox", "TrimBox", "ArtBox" })
            {
                var box = GetBox(boxType, pageNum);
                if (box != null && box.Length == 4)
                {
                    boxes[boxType] = box;
                }
            }

            return boxes;
        }

        /// <summary>
        /// Get supported standard sizes.
        /// </summary>
        public static Dictionary<string, double[]> GetSupportedSizes()
        {
            return new Dictionary<string, double[]>(Sizes);
        }

        /// <summary>
        /// Get dimensions for a standard size.
        /// </summary>
        public static double[] GetPageSizeDimensions(string size)
        {
            return Sizes.TryGetValue(size, out var dims) ? dims : null;
        }

        /// <summary>
        /// Clear all pending box modifications.
        /// </summary>
        public Cropper ClearBoxes()
        {
            _pageBoxes.Clear();
            return this;
        }

        /// <summary>
        /// Apply box modifications and return result.
        /// </summary>
        public SplitResult Apply()
        {
            EnsureLoaded();
            return new SplitResult(BuildCroppedPdf());
        }

        /// <summary>
        /// Apply box modifications and save to file.
        /// </summary>
        public bool Save(string outputPath)
        {
            return Apply().Save(outputPath);
        }

        /// <summary>
        /// Apply box modifications and save to file (alias for Save).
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

        private Cropper SetBox(string boxType, double llx, double lly, double urx, double ury, object pages)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            var pageNumbers = ResolvePages(pages, pageCount);

            foreach (var pageNum in pageNumbers)
            {
                if (!_pageBoxes.ContainsKey(pageNum))
                {
                    _pageBoxes[pageNum] = new Dictionary<string, double[]>();
                }
                _pageBoxes[pageNum][boxType] = new[] { llx, lly, urx, ury };
            }

            return this;
        }

        private double[] GetBox(string boxType, int pageNum)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            if (pageNum < 1 || pageNum > pageCount)
            {
                throw new ArgumentException($"Invalid page number: {pageNum}");
            }

            // Check pending modifications first
            if (_pageBoxes.TryGetValue(pageNum, out var boxes) && boxes.TryGetValue(boxType, out var box))
            {
                return box;
            }

            // Get from parsed PDF
            var parser = new SimplePdfParser(_content);
            var pageDict = parser.GetPage(pageNum - 1);

            if (pageDict?.Dict != null && pageDict.Dict.TryGetValue(boxType, out var boxObj) && boxObj.Array != null)
            {
                if (boxObj.Array.Count >= 4)
                {
                    return new[]
                    {
                        boxObj.Array[0].DoubleValue,
                        boxObj.Array[1].DoubleValue,
                        boxObj.Array[2].DoubleValue,
                        boxObj.Array[3].DoubleValue
                    };
                }
            }

            // Default MediaBox if nothing found
            if (boxType == "MediaBox")
            {
                return new[] { 0.0, 0.0, 612.0, 792.0 };
            }

            return null;
        }

        private (double llx, double lly) CalculateCropPosition(string position, double currentWidth, double currentHeight, double newWidth, double newHeight)
        {
            switch (position)
            {
                case PositionTopLeft:
                    return (0, currentHeight - newHeight);
                case PositionTopRight:
                    return (currentWidth - newWidth, currentHeight - newHeight);
                case PositionBottomLeft:
                    return (0, 0);
                case PositionBottomRight:
                    return (currentWidth - newWidth, 0);
                default: // center
                    return ((currentWidth - newWidth) / 2, (currentHeight - newHeight) / 2);
            }
        }

        private byte[] BuildCroppedPdf()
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
                    var content = WriteObject(newId, kvp.Value, objectMap);
                    sb.Append(content);
                }

                // Write page object with box modifications
                var pageObjNum = objectNum++;
                pageRefs.Add(pageObjNum);
                var boxMods = _pageBoxes.ContainsKey(pageNum) ? _pageBoxes[pageNum] : new Dictionary<string, double[]>();
                objects[pageObjNum] = sb.Length;
                var pageContent = WritePageObject(pageObjNum, pageMap.Dict, objectMap, boxMods, pagesObjNum);
                sb.Append(pageContent);
            }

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
            sb.Append($"{infoObjNum} 0 obj\n<<\n/Producer (PdfLib Cropper)\n/CreationDate ({date})\n>>\nendobj\n");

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

        private string WriteObject(int objNum, PdfObjectData obj, Dictionary<int, int> objectMap)
        {
            var sb = new StringBuilder();
            sb.Append($"{objNum} 0 obj\n");
            sb.Append(SerializeObject(obj, objectMap));
            sb.Append("\nendobj\n");
            return sb.ToString();
        }

        private string WritePageObject(int objNum, PdfObjectData pageDict, Dictionary<int, int> objectMap, Dictionary<string, double[]> boxMods, int parentObjNum)
        {
            var sb = new StringBuilder();
            sb.Append($"{objNum} 0 obj\n<<\n");
            sb.Append("/Type /Page\n");

            var writtenKeys = new HashSet<string> { "Type", "Parent" };

            // Write box modifications first
            foreach (var kvp in boxMods)
            {
                sb.Append($"/{kvp.Key} [{kvp.Value[0]} {kvp.Value[1]} {kvp.Value[2]} {kvp.Value[3]}]\n");
                writtenKeys.Add(kvp.Key);
            }

            // Write remaining page dictionary entries
            if (pageDict.Dict != null)
            {
                foreach (var kvp in pageDict.Dict)
                {
                    if (writtenKeys.Contains(kvp.Key)) continue;
                    sb.Append($"/{kvp.Key} {SerializeObject(kvp.Value, objectMap)}\n");
                }
            }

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

        private int[] ResolvePages(object pages, int totalPages)
        {
            if (pages is string pagesStr)
            {
                if (pagesStr == "all")
                {
                    return Enumerable.Range(1, totalPages).ToArray();
                }
                return ParsePageRange(pagesStr, totalPages);
            }

            if (pages is int[] intArray)
            {
                return intArray.Where(p => p >= 1 && p <= totalPages).ToArray();
            }

            if (pages is IEnumerable<int> intEnumerable)
            {
                return intEnumerable.Where(p => p >= 1 && p <= totalPages).ToArray();
            }

            return Enumerable.Range(1, totalPages).ToArray();
        }

        private int[] ParsePageRange(string range, int totalPages)
        {
            var result = new List<int>();
            var parts = range.Split(',');

            foreach (var part in parts)
            {
                var trimmed = part.Trim();
                if (trimmed.Contains("-"))
                {
                    var rangeParts = trimmed.Split('-');
                    if (rangeParts.Length == 2 &&
                        int.TryParse(rangeParts[0], out var start) &&
                        int.TryParse(rangeParts[1], out var end))
                    {
                        for (var i = start; i <= end && i <= totalPages; i++)
                        {
                            if (i >= 1) result.Add(i);
                        }
                    }
                }
                else if (int.TryParse(trimmed, out var num))
                {
                    if (num >= 1 && num <= totalPages) result.Add(num);
                }
            }

            return result.Distinct().ToArray();
        }

        private class PageObjectMap
        {
            public int PageIndex { get; set; }
            public Dictionary<int, PdfObjectData> Referenced { get; set; }
            public PdfObjectData Dict { get; set; }
        }
    }
}
