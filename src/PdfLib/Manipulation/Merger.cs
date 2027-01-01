using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// PDF Merger - Combine multiple PDFs into one.
    /// Properly copies page content streams, resources, fonts, and images.
    /// </summary>
    /// <example>
    /// <code>
    /// var merger = new Merger();
    /// merger.AddFile("doc1.pdf")
    ///       .AddFile("doc2.pdf", new[] { 1, 3, 5 })
    ///       .AddFile("doc3.pdf", "1-10")
    ///       .Save("merged.pdf");
    /// </code>
    /// </example>
    public sealed class Merger
    {
        private readonly List<PdfSource> _sources = new List<PdfSource>();
        private string _version = "1.7";

        private class PdfSource
        {
            public byte[] Content { get; set; }
            public object Pages { get; set; } // "all", int[], or string range
        }

        /// <summary>
        /// Add a PDF file to merge.
        /// </summary>
        /// <param name="filePath">Path to PDF file</param>
        /// <param name="pages">Page numbers (1-indexed) or "all"</param>
        public Merger AddFile(string filePath, object pages = null)
        {
            if (!File.Exists(filePath))
            {
                throw new ArgumentException($"PDF file not found: {filePath}");
            }

            var content = File.ReadAllBytes(filePath);
            return AddContent(content, pages ?? "all");
        }

        /// <summary>
        /// Add PDF content to merge.
        /// </summary>
        /// <param name="content">Raw PDF content</param>
        /// <param name="pages">Page numbers (1-indexed) or "all"</param>
        public Merger AddContent(byte[] content, object pages = null)
        {
            if (content == null || content.Length < 5)
            {
                throw new ArgumentException("Invalid PDF content");
            }

            // Check PDF header
            var header = Encoding.ASCII.GetString(content, 0, Math.Min(5, content.Length));
            if (!header.StartsWith("%PDF-"))
            {
                throw new ArgumentException("Invalid PDF content");
            }

            _sources.Add(new PdfSource
            {
                Content = content,
                Pages = pages ?? "all"
            });

            return this;
        }

        /// <summary>
        /// Add PDF content string to merge.
        /// </summary>
        public Merger AddContent(string content, object pages = null)
        {
            if (string.IsNullOrEmpty(content))
            {
                throw new ArgumentException("Invalid PDF content");
            }

            return AddContent(Encoding.GetEncoding("ISO-8859-1").GetBytes(content), pages);
        }

        /// <summary>
        /// Set output PDF version.
        /// </summary>
        public Merger SetVersion(string version)
        {
            _version = version;
            return this;
        }

        /// <summary>
        /// Get source count.
        /// </summary>
        public int SourceCount => _sources.Count;

        /// <summary>
        /// Clear all sources.
        /// </summary>
        public Merger Clear()
        {
            _sources.Clear();
            return this;
        }

        /// <summary>
        /// Merge all sources and return PDF content.
        /// </summary>
        public byte[] Merge()
        {
            if (_sources.Count == 0)
            {
                throw new InvalidOperationException("No PDF sources to merge");
            }

            var writer = new PdfWriter { Version = _version };
            writer.Root = writer.ReserveObject();
            var tree = writer.ReserveObject();
            var kids = new PdfArray();
            foreach (var source in _sources)
            {
                var copier = new ObjectCopier(DocumentReader.Open(source.Content), writer);
                var pages = ResolvePages(source.Pages, copier.PageCount).Select(number => number - 1);
                foreach (var page in copier.CopyPages(pages, tree))
                    kids.Add(page);
            }

            var pageTree = new PdfDictionary();
            pageTree.Set("Type", PdfName.Create("Pages"));
            pageTree.Set("Kids", kids);
            pageTree.Set("Count", PdfNumber.Int(kids.Count));
            writer.SetObject(tree, pageTree);

            var catalog = new PdfDictionary();
            catalog.Set("Type", PdfName.Create("Catalog"));
            catalog.Set("Pages", tree);
            writer.SetObject(writer.Root, catalog);

            var info = new PdfDictionary();
            info.Set("Producer", PdfString.Literal("PdfLib Merger"));
            info.Set("CreationDate", PdfString.Literal(
                "D:" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z"));
            writer.Info = writer.AddObject(info);
            return writer.ToArray();
        }

        /// <summary>
        /// Merge and save to file.
        /// </summary>
        public bool Save(string outputPath)
        {
            var content = Merge();
            try
            {
                File.WriteAllBytes(outputPath, content);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Merge and save to file (alias for Save).
        /// </summary>
        public bool MergeToFile(string outputPath)
        {
            return Save(outputPath);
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
                            if (i >= 1)
                            {
                                result.Add(i);
                            }
                        }
                    }
                }
                else if (int.TryParse(trimmed, out var num))
                {
                    if (num >= 1 && num <= totalPages)
                    {
                        result.Add(num);
                    }
                }
            }

            return result.Distinct().ToArray();
        }
    }

    internal enum PdfObjectType
    {
        Null,
        Boolean,
        Number,
        String,
        Name,
        Array,
        Dictionary,
        Stream,
        Reference
    }

    internal class PdfObjectData
    {
        public PdfObjectType Type { get; set; }
        public string StringValue { get; set; }
        public string RawString { get; set; }
        public double DoubleValue { get; set; }
        public int IntValue { get; set; }
        public bool BoolValue { get; set; }
        public List<PdfObjectData> Array { get; set; }
        public Dictionary<string, PdfObjectData> Dict { get; set; }
        public string StreamData { get; set; }
    }

    internal class SimplePdfParser
    {
        private readonly string _content;
        private readonly Dictionary<int, int> _xref = new Dictionary<int, int>();
        private readonly Dictionary<int, PdfObjectData> _objectCache = new Dictionary<int, PdfObjectData>();
        private int _rootRef;
        private List<PdfObjectData> _pages;

        public SimplePdfParser(byte[] content)
        {
            _content = Encoding.GetEncoding("ISO-8859-1").GetString(content);
            ParseXref();
            FindRoot();
        }

        public int GetPageCount()
        {
            EnsurePages();
            return _pages.Count;
        }

        public PdfObjectData GetPage(int index)
        {
            EnsurePages();
            if (index >= 0 && index < _pages.Count)
            {
                return _pages[index];
            }
            return null;
        }

        public Dictionary<int, PdfObjectData> CollectReferencedObjects(PdfObjectData obj)
        {
            var objects = new Dictionary<int, PdfObjectData>();
            var visited = new HashSet<int>();
            CollectReferences(obj, objects, visited);
            return objects;
        }

        private void CollectReferences(PdfObjectData obj, Dictionary<int, PdfObjectData> objects, HashSet<int> visited)
        {
            if (obj == null) return;

            if (obj.Type == PdfObjectType.Reference)
            {
                var id = obj.IntValue;
                if (visited.Contains(id)) return;
                visited.Add(id);

                var resolved = ResolveReference(id);
                if (resolved != null)
                {
                    objects[id] = resolved;
                    CollectReferences(resolved, objects, visited);
                }
            }
            else if (obj.Type == PdfObjectType.Dictionary || obj.Type == PdfObjectType.Stream)
            {
                if (obj.Dict != null)
                {
                    foreach (var kvp in obj.Dict)
                    {
                        if (kvp.Key == "Parent") continue;
                        CollectReferences(kvp.Value, objects, visited);
                    }
                }
            }
            else if (obj.Type == PdfObjectType.Array && obj.Array != null)
            {
                foreach (var item in obj.Array)
                {
                    CollectReferences(item, objects, visited);
                }
            }
        }

        public PdfObjectData ResolveReference(int objNum)
        {
            if (_objectCache.TryGetValue(objNum, out var cached))
            {
                return cached;
            }

            if (!_xref.TryGetValue(objNum, out var offset))
            {
                return null;
            }

            var obj = ParseObjectAt(offset);
            _objectCache[objNum] = obj;
            return obj;
        }

        private void ParseXref()
        {
            // Find startxref
            var startxrefMatch = Regex.Match(_content, @"startxref\s+(\d+)", RegexOptions.RightToLeft);
            if (!startxrefMatch.Success) return;

            var xrefOffset = int.Parse(startxrefMatch.Groups[1].Value);

            // Check if it's an xref table or stream
            if (xrefOffset < _content.Length && _content.Substring(xrefOffset).TrimStart().StartsWith("xref"))
            {
                ParseXrefTable(xrefOffset);
            }
            else
            {
                // Try to find objects directly
                ParseObjectsDirectly();
            }
        }

        private void ParseXrefTable(int offset)
        {
            var pattern = @"(\d+)\s+(\d+)\s*\n((?:\d{10}\s+\d{5}\s+[nf]\s*\n?)+)";
            var content = _content.Substring(offset);
            var matches = Regex.Matches(content, pattern);

            foreach (Match match in matches)
            {
                var startObj = int.Parse(match.Groups[1].Value);
                var count = int.Parse(match.Groups[2].Value);
                var entries = match.Groups[3].Value;

                var entryPattern = @"(\d{10})\s+(\d{5})\s+([nf])";
                var entryMatches = Regex.Matches(entries, entryPattern);

                var objNum = startObj;
                foreach (Match entry in entryMatches)
                {
                    var entryOffset = int.Parse(entry.Groups[1].Value);
                    var type = entry.Groups[3].Value;

                    if (type == "n" && entryOffset > 0)
                    {
                        _xref[objNum] = entryOffset;
                    }
                    objNum++;
                }
            }
        }

        private void ParseObjectsDirectly()
        {
            var pattern = @"(\d+)\s+\d+\s+obj";
            var matches = Regex.Matches(_content, pattern);

            foreach (Match match in matches)
            {
                var objNum = int.Parse(match.Groups[1].Value);
                _xref[objNum] = match.Index;
            }
        }

        private void FindRoot()
        {
            var match = Regex.Match(_content, @"/Root\s+(\d+)\s+\d+\s+R");
            if (match.Success)
            {
                _rootRef = int.Parse(match.Groups[1].Value);
            }
        }

        private void EnsurePages()
        {
            if (_pages != null) return;
            _pages = new List<PdfObjectData>();

            var root = ResolveReference(_rootRef);
            if (root?.Dict == null) return;

            if (root.Dict.TryGetValue("Pages", out var pagesRef) && pagesRef.Type == PdfObjectType.Reference)
            {
                var pagesDict = ResolveReference(pagesRef.IntValue);
                if (pagesDict?.Dict != null)
                {
                    CollectPages(pagesDict, _pages);
                }
            }
        }

        private void CollectPages(PdfObjectData node, List<PdfObjectData> pages)
        {
            if (node?.Dict == null) return;

            if (node.Dict.TryGetValue("Type", out var typeObj))
            {
                if (typeObj.StringValue == "Page")
                {
                    pages.Add(node);
                    return;
                }
            }

            if (node.Dict.TryGetValue("Kids", out var kidsObj) && kidsObj.Array != null)
            {
                foreach (var kid in kidsObj.Array)
                {
                    if (kid.Type == PdfObjectType.Reference)
                    {
                        var kidDict = ResolveReference(kid.IntValue);
                        CollectPages(kidDict, pages);
                    }
                }
            }
        }

        private PdfObjectData ParseObjectAt(int offset)
        {
            // Skip to object definition
            var match = Regex.Match(_content.Substring(offset), @"^\s*\d+\s+\d+\s+obj\s*");
            if (!match.Success) return null;

            var contentStart = offset + match.Length;
            return ParseValue(contentStart, out _);
        }

        private PdfObjectData ParseValue(int pos, out int endPos)
        {
            endPos = pos;
            if (pos >= _content.Length) return null;

            // Skip whitespace
            while (pos < _content.Length && char.IsWhiteSpace(_content[pos]))
            {
                pos++;
            }

            if (pos >= _content.Length) return null;

            var c = _content[pos];

            // Reference: n n R
            var refMatch = Regex.Match(_content.Substring(pos), @"^(\d+)\s+\d+\s+R");
            if (refMatch.Success)
            {
                endPos = pos + refMatch.Length;
                return new PdfObjectData
                {
                    Type = PdfObjectType.Reference,
                    IntValue = int.Parse(refMatch.Groups[1].Value)
                };
            }

            // Dictionary or stream
            if (pos + 1 < _content.Length && _content[pos] == '<' && _content[pos + 1] == '<')
            {
                return ParseDictionary(pos, out endPos);
            }

            // Array
            if (c == '[')
            {
                return ParseArray(pos, out endPos);
            }

            // Name
            if (c == '/')
            {
                return ParseName(pos, out endPos);
            }

            // String
            if (c == '(')
            {
                return ParseLiteralString(pos, out endPos);
            }

            // Hex string
            if (c == '<')
            {
                return ParseHexString(pos, out endPos);
            }

            // Boolean
            if (_content.Substring(pos).StartsWith("true"))
            {
                endPos = pos + 4;
                return new PdfObjectData { Type = PdfObjectType.Boolean, BoolValue = true };
            }
            if (_content.Substring(pos).StartsWith("false"))
            {
                endPos = pos + 5;
                return new PdfObjectData { Type = PdfObjectType.Boolean, BoolValue = false };
            }

            // Null
            if (_content.Substring(pos).StartsWith("null"))
            {
                endPos = pos + 4;
                return new PdfObjectData { Type = PdfObjectType.Null };
            }

            // Number
            var numMatch = Regex.Match(_content.Substring(pos), @"^[+-]?\d*\.?\d+");
            if (numMatch.Success)
            {
                endPos = pos + numMatch.Length;
                var value = double.Parse(numMatch.Value, System.Globalization.CultureInfo.InvariantCulture);
                return new PdfObjectData
                {
                    Type = PdfObjectType.Number,
                    DoubleValue = value,
                    IntValue = (int)value
                };
            }

            // Check for endobj
            if (_content.Substring(pos).TrimStart().StartsWith("endobj"))
            {
                return null;
            }

            endPos = pos + 1;
            return null;
        }

        private PdfObjectData ParseDictionary(int pos, out int endPos)
        {
            var dict = new Dictionary<string, PdfObjectData>();
            pos += 2; // Skip <<

            while (pos < _content.Length)
            {
                // Skip whitespace
                while (pos < _content.Length && char.IsWhiteSpace(_content[pos]))
                {
                    pos++;
                }

                if (pos >= _content.Length) break;

                // Check for end of dictionary
                if (pos + 1 < _content.Length && _content[pos] == '>' && _content[pos + 1] == '>')
                {
                    pos += 2;
                    break;
                }

                // Parse key (name)
                if (_content[pos] != '/')
                {
                    pos++;
                    continue;
                }

                var nameObj = ParseName(pos, out pos);
                if (nameObj == null) break;

                var key = nameObj.StringValue;

                // Parse value
                var value = ParseValue(pos, out pos);
                if (value != null)
                {
                    dict[key] = value;
                }
            }

            endPos = pos;

            // Check for stream
            while (pos < _content.Length && char.IsWhiteSpace(_content[pos]))
            {
                pos++;
            }

            if (pos + 6 < _content.Length && _content.Substring(pos, 6) == "stream")
            {
                pos += 6;
                if (pos < _content.Length && _content[pos] == '\r') pos++;
                if (pos < _content.Length && _content[pos] == '\n') pos++;

                var streamStart = pos;
                var endstreamPos = _content.IndexOf("endstream", pos, StringComparison.Ordinal);
                if (endstreamPos > 0)
                {
                    var streamEnd = endstreamPos;
                    // Remove trailing newline
                    if (streamEnd > 0 && _content[streamEnd - 1] == '\n') streamEnd--;
                    if (streamEnd > 0 && _content[streamEnd - 1] == '\r') streamEnd--;

                    var streamData = _content.Substring(streamStart, streamEnd - streamStart);
                    endPos = endstreamPos + 9;

                    return new PdfObjectData
                    {
                        Type = PdfObjectType.Stream,
                        Dict = dict,
                        StreamData = streamData
                    };
                }
            }

            return new PdfObjectData
            {
                Type = PdfObjectType.Dictionary,
                Dict = dict
            };
        }

        private PdfObjectData ParseArray(int pos, out int endPos)
        {
            var array = new List<PdfObjectData>();
            pos++; // Skip [

            while (pos < _content.Length)
            {
                // Skip whitespace
                while (pos < _content.Length && char.IsWhiteSpace(_content[pos]))
                {
                    pos++;
                }

                if (pos >= _content.Length) break;

                // Check for end of array
                if (_content[pos] == ']')
                {
                    pos++;
                    break;
                }

                var value = ParseValue(pos, out pos);
                if (value != null)
                {
                    array.Add(value);
                }
                else
                {
                    break;
                }
            }

            endPos = pos;
            return new PdfObjectData
            {
                Type = PdfObjectType.Array,
                Array = array
            };
        }

        private PdfObjectData ParseName(int pos, out int endPos)
        {
            pos++; // Skip /
            var start = pos;

            while (pos < _content.Length && !IsDelimiter(_content[pos]) && !char.IsWhiteSpace(_content[pos]))
            {
                pos++;
            }

            endPos = pos;
            var name = _content.Substring(start, pos - start);

            // Handle #XX escape sequences
            name = Regex.Replace(name, @"#([0-9A-Fa-f]{2})", m =>
                ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());

            return new PdfObjectData
            {
                Type = PdfObjectType.Name,
                StringValue = name
            };
        }

        private PdfObjectData ParseLiteralString(int pos, out int endPos)
        {
            var sb = new StringBuilder();
            pos++; // Skip (
            var depth = 1;
            var start = pos - 1;

            while (pos < _content.Length && depth > 0)
            {
                var c = _content[pos];
                if (c == '\\' && pos + 1 < _content.Length)
                {
                    pos++;
                    c = _content[pos];
                    switch (c)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case '(': sb.Append('('); break;
                        case ')': sb.Append(')'); break;
                        case '\\': sb.Append('\\'); break;
                        default:
                            if (c >= '0' && c <= '7')
                            {
                                var octal = c.ToString();
                                if (pos + 1 < _content.Length && _content[pos + 1] >= '0' && _content[pos + 1] <= '7')
                                {
                                    pos++;
                                    octal += _content[pos];
                                    if (pos + 1 < _content.Length && _content[pos + 1] >= '0' && _content[pos + 1] <= '7')
                                    {
                                        pos++;
                                        octal += _content[pos];
                                    }
                                }
                                sb.Append((char)Convert.ToInt32(octal, 8));
                            }
                            else
                            {
                                sb.Append(c);
                            }
                            break;
                    }
                }
                else if (c == '(')
                {
                    depth++;
                    sb.Append(c);
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth > 0) sb.Append(c);
                }
                else
                {
                    sb.Append(c);
                }
                pos++;
            }

            endPos = pos;
            var raw = _content.Substring(start, pos - start);

            return new PdfObjectData
            {
                Type = PdfObjectType.String,
                StringValue = sb.ToString(),
                RawString = raw
            };
        }

        private PdfObjectData ParseHexString(int pos, out int endPos)
        {
            pos++; // Skip <
            var start = pos - 1;
            var hexContent = new StringBuilder();

            while (pos < _content.Length && _content[pos] != '>')
            {
                if (!char.IsWhiteSpace(_content[pos]))
                {
                    hexContent.Append(_content[pos]);
                }
                pos++;
            }

            if (pos < _content.Length) pos++; // Skip >
            endPos = pos;

            var hex = hexContent.ToString();
            if (hex.Length % 2 == 1) hex += "0";

            var sb = new StringBuilder();
            for (var i = 0; i < hex.Length; i += 2)
            {
                sb.Append((char)Convert.ToInt32(hex.Substring(i, 2), 16));
            }

            var raw = _content.Substring(start, pos - start);

            return new PdfObjectData
            {
                Type = PdfObjectType.String,
                StringValue = sb.ToString(),
                RawString = raw
            };
        }

        private bool IsDelimiter(char c)
        {
            return c == '(' || c == ')' || c == '<' || c == '>' ||
                   c == '[' || c == ']' || c == '{' || c == '}' ||
                   c == '/' || c == '%';
        }
    }
}
