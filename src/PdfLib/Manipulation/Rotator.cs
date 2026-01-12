using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// PDF Rotator - Rotate PDF pages.
    /// Properly preserves page content, resources, fonts, and images.
    /// </summary>
    /// <example>
    /// <code>
    /// var rotator = new Rotator("document.pdf");
    /// rotator.RotatePages(90)  // Rotate all pages 90 clockwise
    ///        .Save("rotated.pdf");
    ///
    /// // Or rotate specific pages
    /// rotator.RotatePage(1, 90)
    ///        .RotatePage(3, 180)
    ///        .Save("rotated.pdf");
    /// </code>
    /// </example>
    public sealed class Rotator
    {
        private byte[] _content;
        private string _version = "1.7";
        private bool _loaded;
        private readonly Dictionary<int, int> _rotations = new Dictionary<int, int>();

        /// <summary>
        /// Creates a new Rotator instance.
        /// </summary>
        public Rotator()
        {
        }

        /// <summary>
        /// Creates a new Rotator instance with a file.
        /// </summary>
        public Rotator(string filePath)
        {
            LoadFile(filePath);
        }

        /// <summary>
        /// Load PDF from file.
        /// </summary>
        public Rotator LoadFile(string filePath)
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
        public Rotator LoadContent(string content)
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
        public Rotator LoadContent(byte[] content)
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
            _rotations.Clear();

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
        /// Rotate a single page.
        /// </summary>
        /// <param name="pageNum">1-indexed page number</param>
        /// <param name="degrees">Rotation in degrees (0, 90, 180, 270)</param>
        public Rotator RotatePage(int pageNum, int degrees)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            if (pageNum < 1 || pageNum > pageCount)
            {
                throw new ArgumentException($"Invalid page number: {pageNum}");
            }

            _rotations[pageNum] = NormalizeRotation(degrees);
            return this;
        }

        /// <summary>
        /// Rotate multiple pages.
        /// </summary>
        /// <param name="degrees">Rotation in degrees</param>
        /// <param name="pages">Page numbers or "all"</param>
        public Rotator RotatePages(int degrees, object pages = null)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            var pageNumbers = ResolvePages(pages ?? "all", pageCount);
            var normalizedDegrees = NormalizeRotation(degrees);

            foreach (var pageNum in pageNumbers)
            {
                _rotations[pageNum] = normalizedDegrees;
            }

            return this;
        }

        /// <summary>
        /// Rotate all pages 90 degrees clockwise.
        /// </summary>
        public Rotator RotateClockwise(object pages = null)
        {
            return RotatePages(90, pages);
        }

        /// <summary>
        /// Rotate all pages 90 degrees counter-clockwise (270 degrees).
        /// </summary>
        public Rotator RotateCounterClockwise(object pages = null)
        {
            return RotatePages(270, pages);
        }

        /// <summary>
        /// Rotate all pages 180 degrees (upside down).
        /// </summary>
        public Rotator RotateUpsideDown(object pages = null)
        {
            return RotatePages(180, pages);
        }

        /// <summary>
        /// Rotate odd pages only.
        /// </summary>
        public Rotator RotateOddPages(int degrees)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            var normalizedDegrees = NormalizeRotation(degrees);

            for (var i = 1; i <= pageCount; i += 2)
            {
                _rotations[i] = normalizedDegrees;
            }

            return this;
        }

        /// <summary>
        /// Rotate even pages only.
        /// </summary>
        public Rotator RotateEvenPages(int degrees)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            var normalizedDegrees = NormalizeRotation(degrees);

            for (var i = 2; i <= pageCount; i += 2)
            {
                _rotations[i] = normalizedDegrees;
            }

            return this;
        }

        /// <summary>
        /// Reset rotation for a specific page.
        /// </summary>
        public Rotator ResetPageRotation(int pageNum)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            if (pageNum < 1 || pageNum > pageCount)
            {
                throw new ArgumentException($"Invalid page number: {pageNum}");
            }

            _rotations[pageNum] = 0;
            return this;
        }

        /// <summary>
        /// Reset all rotations to 0.
        /// </summary>
        public Rotator ResetAllRotations()
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            for (var i = 1; i <= pageCount; i++)
            {
                _rotations[i] = 0;
            }

            return this;
        }

        /// <summary>
        /// Get rotation for a specific page.
        /// </summary>
        /// <param name="pageNum">1-indexed page number</param>
        /// <returns>Rotation in degrees</returns>
        public int GetPageRotation(int pageNum)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            if (pageNum < 1 || pageNum > pageCount)
            {
                throw new ArgumentException($"Invalid page number: {pageNum}");
            }

            // Check if we have a pending rotation
            if (_rotations.TryGetValue(pageNum, out var rotation))
            {
                return rotation;
            }

            // Get existing rotation from PDF
            var parser = new SimplePdfParser(_content);
            var pageDict = parser.GetPage(pageNum - 1);

            if (pageDict?.Dict != null && pageDict.Dict.TryGetValue("Rotate", out var rotateObj))
            {
                return (int)rotateObj.DoubleValue;
            }

            return 0;
        }

        /// <summary>
        /// Get all pending rotations.
        /// </summary>
        public Dictionary<int, int> GetAllRotations()
        {
            return new Dictionary<int, int>(_rotations);
        }

        /// <summary>
        /// Clear pending rotations.
        /// </summary>
        public Rotator ClearRotations()
        {
            _rotations.Clear();
            return this;
        }

        /// <summary>
        /// Apply rotations and return result.
        /// </summary>
        public SplitResult Apply()
        {
            EnsureLoaded();
            return new SplitResult(BuildRotatedPdf());
        }

        /// <summary>
        /// Apply rotations and save to file.
        /// </summary>
        public bool Save(string outputPath)
        {
            return Apply().Save(outputPath);
        }

        /// <summary>
        /// Apply rotations and save to file (alias for Save).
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

        /// <summary>
        /// Normalize rotation to valid PDF values (0, 90, 180, 270).
        /// </summary>
        private int NormalizeRotation(int degrees)
        {
            // Normalize to 0-359
            degrees = degrees % 360;
            if (degrees < 0)
            {
                degrees += 360;
            }

            // Round to nearest 90
            if (degrees < 45) return 0;
            if (degrees < 135) return 90;
            if (degrees < 225) return 180;
            if (degrees < 315) return 270;

            return 0;
        }

        private byte[] BuildRotatedPdf()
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

                // Calculate final rotation
                var existingRotation = 0;
                if (pageMap.Dict?.Dict != null && pageMap.Dict.Dict.TryGetValue("Rotate", out var rotateObj))
                {
                    existingRotation = (int)rotateObj.DoubleValue;
                }

                var finalRotation = existingRotation;
                if (_rotations.TryGetValue(pageNum, out var addedRotation))
                {
                    finalRotation = (existingRotation + addedRotation) % 360;
                }

                // Write page object with rotation
                var pageObjNum = objectNum++;
                pageRefs.Add(pageObjNum);
                objects[pageObjNum] = sb.Length;
                var pageContent = WritePageObject(pageObjNum, pageMap.Dict, objectMap, finalRotation, pagesObjNum);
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
            sb.Append($"{infoObjNum} 0 obj\n<<\n/Producer (PdfLib Rotator)\n/CreationDate ({date})\n>>\nendobj\n");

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

        private string WritePageObject(int objNum, PdfObjectData pageDict, Dictionary<int, int> objectMap, int rotation, int parentObjNum)
        {
            var sb = new StringBuilder();
            sb.Append($"{objNum} 0 obj\n<<\n");
            sb.Append("/Type /Page\n");

            // Write rotation if non-zero
            if (rotation != 0)
            {
                sb.Append($"/Rotate {rotation}\n");
            }

            var skipKeys = new HashSet<string> { "Type", "Parent", "Rotate" };

            // Write remaining page dictionary entries
            if (pageDict.Dict != null)
            {
                foreach (var kvp in pageDict.Dict)
                {
                    if (skipKeys.Contains(kvp.Key)) continue;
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
