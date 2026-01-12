using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// PDF Optimizer - Reduce PDF file size through compression and cleanup.
    /// </summary>
    /// <example>
    /// <code>
    /// var optimizer = new Optimizer("document.pdf");
    /// optimizer.SetLevel(Optimizer.LevelMaximum)
    ///          .Save("optimized.pdf");
    ///
    /// var stats = optimizer.GetStatistics();
    /// Console.WriteLine($"Reduced by {stats.CompressionRatio}%");
    /// </code>
    /// </example>
    public sealed class Optimizer
    {
        /// <summary>
        /// Stream compression only.
        /// </summary>
        public const int LevelMinimal = 1;

        /// <summary>
        /// Streams + unused object removal.
        /// </summary>
        public const int LevelStandard = 2;

        /// <summary>
        /// All optimizations + duplicate detection.
        /// </summary>
        public const int LevelMaximum = 3;

        private byte[] _content;
        private byte[] _optimizedContent;
        private string _version = "1.7";
        private int _level = LevelStandard;
        private int _compressionLevel = 6;
        private bool _loaded;

        private Dictionary<int, PdfObjectInfo> _objects = new Dictionary<int, PdfObjectInfo>();
        private Dictionary<int, bool> _usedObjects = new Dictionary<int, bool>();
        private Dictionary<int, int> _duplicates = new Dictionary<int, int>();
        private Dictionary<int, int> _objectMap = new Dictionary<int, int>();

        private int _objectsRemoved;
        private int _duplicatesRemoved;

        /// <summary>
        /// Creates a new Optimizer instance.
        /// </summary>
        public Optimizer()
        {
        }

        /// <summary>
        /// Creates a new Optimizer instance with a file.
        /// </summary>
        public Optimizer(string filePath)
        {
            LoadFile(filePath);
        }

        /// <summary>
        /// Load PDF from file.
        /// </summary>
        public Optimizer LoadFile(string filePath)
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
        public Optimizer LoadContent(string content)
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
        public Optimizer LoadContent(byte[] content)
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
            _optimizedContent = null;
            _objects = new Dictionary<int, PdfObjectInfo>();
            _usedObjects = new Dictionary<int, bool>();
            _duplicates = new Dictionary<int, int>();
            _objectMap = new Dictionary<int, int>();
            _objectsRemoved = 0;
            _duplicatesRemoved = 0;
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
        /// Set optimization level.
        /// </summary>
        public Optimizer SetLevel(int level)
        {
            if (level < LevelMinimal || level > LevelMaximum)
            {
                throw new ArgumentException("Invalid optimization level");
            }

            _level = level;

            // Set compression level based on optimization level
            switch (level)
            {
                case LevelMinimal:
                    _compressionLevel = 6;
                    break;
                case LevelStandard:
                case LevelMaximum:
                    _compressionLevel = 9;
                    break;
            }

            return this;
        }

        /// <summary>
        /// Set compression level (0-9).
        /// </summary>
        public Optimizer SetCompressionLevel(int level)
        {
            _compressionLevel = Math.Max(0, Math.Min(9, level));
            return this;
        }

        /// <summary>
        /// Optimize the PDF and return content.
        /// </summary>
        public byte[] Optimize()
        {
            EnsureLoaded();

            // Extract all objects
            ExtractObjects();

            // Remove unused objects (standard and maximum levels)
            if (_level >= LevelStandard)
            {
                RemoveUnusedObjects();
            }

            // Remove duplicate objects (maximum level only)
            if (_level >= LevelMaximum)
            {
                RemoveDuplicateObjects();
            }

            // Rebuild PDF with optimized objects
            _optimizedContent = RebuildPdf();

            return _optimizedContent;
        }

        /// <summary>
        /// Get optimized content as string.
        /// </summary>
        public string GetOptimizedContent()
        {
            if (_optimizedContent == null)
            {
                Optimize();
            }
            return Encoding.GetEncoding("ISO-8859-1").GetString(_optimizedContent);
        }

        /// <summary>
        /// Optimize and save to file.
        /// </summary>
        public bool Save(string outputPath)
        {
            var content = Optimize();
            File.WriteAllBytes(outputPath, content);
            return true;
        }

        /// <summary>
        /// Optimize and save to file (alias for Save).
        /// </summary>
        public bool OptimizeToFile(string outputPath)
        {
            return Save(outputPath);
        }

        /// <summary>
        /// Get optimization statistics.
        /// </summary>
        public OptimizationStatistics GetStatistics()
        {
            var originalSize = _content != null ? _content.Length : 0;
            var optimizedSize = _optimizedContent != null ? _optimizedContent.Length : originalSize;

            double ratio = 0.0;
            if (originalSize > 0)
            {
                ratio = (1 - ((double)optimizedSize / originalSize)) * 100;
            }

            return new OptimizationStatistics
            {
                OriginalSize = originalSize,
                OptimizedSize = optimizedSize,
                CompressionRatio = Math.Round(ratio, 2),
                ObjectsRemoved = _objectsRemoved,
                DuplicatesRemoved = _duplicatesRemoved
            };
        }

        private void EnsureLoaded()
        {
            if (!_loaded)
            {
                throw new InvalidOperationException("No PDF loaded. Call LoadFile() or LoadContent() first.");
            }
        }

        private void ExtractObjects()
        {
            var contentStr = Encoding.GetEncoding("ISO-8859-1").GetString(_content);

            // Match objects: "n 0 obj ... endobj"
            var pattern = new Regex(@"(\d+)\s+0\s+obj\s*(.*?)\s*endobj", RegexOptions.Singleline);
            var matches = pattern.Matches(contentStr);

            foreach (Match match in matches)
            {
                var objNum = int.Parse(match.Groups[1].Value);
                var objContent = match.Groups[2].Value;

                // Separate stream data if present
                var stream = new byte[0];
                var streamPattern = new Regex(@"(.*)stream\r?\n(.*?)\r?\nendstream", RegexOptions.Singleline);
                var streamMatch = streamPattern.Match(objContent);

                if (streamMatch.Success)
                {
                    objContent = streamMatch.Groups[1].Value;
                    var streamStr = streamMatch.Groups[2].Value;
                    var streamBytes = Encoding.GetEncoding("ISO-8859-1").GetBytes(streamStr);

                    // Try to compress stream
                    stream = OptimizeStream(objContent, streamBytes);
                }

                _objects[objNum] = new PdfObjectInfo
                {
                    Content = objContent,
                    Stream = stream
                };
            }
        }

        private byte[] OptimizeStream(string dictionary, byte[] streamData)
        {
            // Check if already compressed
            if (dictionary.Contains("/Filter"))
            {
                // Already has a filter, check if it's FlateDecode
                if (dictionary.Contains("/FlateDecode"))
                {
                    // Try to re-compress with higher level
                    var decompressed = TryDecompress(streamData);
                    if (decompressed != null)
                    {
                        var recompressed = TryCompress(decompressed);
                        if (recompressed != null && recompressed.Length < streamData.Length)
                        {
                            return recompressed;
                        }
                    }
                }
                return streamData;
            }

            // Compress uncompressed stream
            var compressed = TryCompress(streamData);
            if (compressed != null && compressed.Length < streamData.Length)
            {
                return compressed;
            }

            return streamData;
        }

        private byte[] TryCompress(byte[] data)
        {
            try
            {
                using (var output = new MemoryStream())
                {
                    // Write zlib header
                    output.WriteByte(0x78);
                    output.WriteByte(0x9C);

                    using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true))
                    {
                        deflate.Write(data, 0, data.Length);
                    }

                    // Calculate Adler-32 checksum
                    var checksum = CalculateAdler32(data);
                    output.WriteByte((byte)(checksum >> 24));
                    output.WriteByte((byte)(checksum >> 16));
                    output.WriteByte((byte)(checksum >> 8));
                    output.WriteByte((byte)checksum);

                    return output.ToArray();
                }
            }
            catch
            {
                return null;
            }
        }

        private byte[] TryDecompress(byte[] data)
        {
            try
            {
                if (data.Length < 2)
                {
                    return null;
                }

                using (var input = new MemoryStream(data))
                {
                    // Skip zlib header if present
                    if (data[0] == 0x78)
                    {
                        input.ReadByte();
                        input.ReadByte();
                    }

                    using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
                    using (var output = new MemoryStream())
                    {
                        deflate.CopyTo(output);
                        return output.ToArray();
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private uint CalculateAdler32(byte[] data)
        {
            uint a = 1, b = 0;
            foreach (var byte_ in data)
            {
                a = (a + byte_) % 65521;
                b = (b + a) % 65521;
            }
            return (b << 16) | a;
        }

        private void RemoveUnusedObjects()
        {
            var contentStr = Encoding.GetEncoding("ISO-8859-1").GetString(_content);

            // Find root object
            var rootMatch = Regex.Match(contentStr, @"/Root\s+(\d+)\s+\d+\s+R");
            if (rootMatch.Success)
            {
                var rootNum = int.Parse(rootMatch.Groups[1].Value);
                TraceReferences(rootNum);
            }

            // Find info object
            var infoMatch = Regex.Match(contentStr, @"/Info\s+(\d+)\s+\d+\s+R");
            if (infoMatch.Success)
            {
                var infoNum = int.Parse(infoMatch.Groups[1].Value);
                TraceReferences(infoNum);
            }

            // Count removed objects
            var originalCount = _objects.Count;
            var keysToRemove = _objects.Keys.Where(k => !_usedObjects.ContainsKey(k)).ToList();
            foreach (var key in keysToRemove)
            {
                _objects.Remove(key);
            }
            _objectsRemoved = originalCount - _objects.Count;
        }

        private void TraceReferences(int objNum)
        {
            if (_usedObjects.ContainsKey(objNum) || !_objects.ContainsKey(objNum))
            {
                return;
            }

            _usedObjects[objNum] = true;

            var content = _objects[objNum].Content;

            // Find all references in this object
            var refMatches = Regex.Matches(content, @"(\d+)\s+\d+\s+R");
            foreach (Match match in refMatches)
            {
                var refNum = int.Parse(match.Groups[1].Value);
                TraceReferences(refNum);
            }
        }

        private void RemoveDuplicateObjects()
        {
            var hashes = new Dictionary<string, int>();

            var keysToRemove = new List<int>();

            foreach (var kvp in _objects)
            {
                var objNum = kvp.Key;
                var obj = kvp.Value;

                var hashInput = obj.Content + Encoding.GetEncoding("ISO-8859-1").GetString(obj.Stream);
                var hash = ComputeMd5Hash(hashInput);

                if (hashes.ContainsKey(hash))
                {
                    // This is a duplicate
                    _duplicates[objNum] = hashes[hash];
                    keysToRemove.Add(objNum);
                    _duplicatesRemoved++;
                }
                else
                {
                    hashes[hash] = objNum;
                }
            }

            foreach (var key in keysToRemove)
            {
                _objects.Remove(key);
            }
        }

        private string ComputeMd5Hash(string input)
        {
            using (var md5 = MD5.Create())
            {
                var inputBytes = Encoding.GetEncoding("ISO-8859-1").GetBytes(input);
                var hashBytes = md5.ComputeHash(inputBytes);
                var sb = new StringBuilder();
                foreach (var b in hashBytes)
                {
                    sb.Append(b.ToString("x2"));
                }
                return sb.ToString();
            }
        }

        private byte[] RebuildPdf()
        {
            var output = new StringBuilder();
            output.Append($"%PDF-{_version}\n");
            output.Append("%\xE2\xE3\xCF\xD3\n"); // Binary marker

            var offsets = new Dictionary<int, int>();
            var newObjNum = 1;

            // Create object number mapping
            foreach (var oldNum in _objects.Keys.OrderBy(k => k))
            {
                _objectMap[oldNum] = newObjNum++;
            }

            // Add duplicate mappings
            foreach (var kvp in _duplicates)
            {
                var oldNum = kvp.Key;
                var targetNum = kvp.Value;
                if (_objectMap.ContainsKey(targetNum))
                {
                    _objectMap[oldNum] = _objectMap[targetNum];
                }
            }

            // Write objects
            var binaryStreams = new Dictionary<int, byte[]>();

            foreach (var kvp in _objects.OrderBy(k => k.Key))
            {
                var oldNum = kvp.Key;
                var obj = kvp.Value;
                var newNum = _objectMap[oldNum];
                offsets[newNum] = output.Length;

                // Update references in content
                var content = UpdateReferences(obj.Content);

                output.Append($"{newNum} 0 obj\n");

                if (obj.Stream != null && obj.Stream.Length > 0)
                {
                    // Update dictionary with new stream length
                    var streamLen = obj.Stream.Length;
                    content = Regex.Replace(content, @"/Length\s+\d+", $"/Length {streamLen}");

                    // Add filter if we compressed
                    if (!content.Contains("/Filter") && IsCompressed(obj.Stream))
                    {
                        content = content.TrimEnd();
                        if (!content.EndsWith(">>"))
                        {
                            content += "\n/Filter /FlateDecode\n>>";
                        }
                        else
                        {
                            content = content.Substring(0, content.Length - 2) + "\n/Filter /FlateDecode\n>>";
                        }
                    }

                    output.Append($"{content}\nstream\n");
                    binaryStreams[newNum] = obj.Stream;
                    output.Append($"STREAM_PLACEHOLDER_{newNum}");
                    output.Append("\nendstream\n");
                }
                else
                {
                    output.Append($"{content}\n");
                }

                output.Append("endobj\n");
            }

            // Convert to bytes and replace stream placeholders
            var outputStr = output.ToString();
            var outputBytes = Encoding.GetEncoding("ISO-8859-1").GetBytes(outputStr);

            // Replace stream placeholders with actual binary data
            foreach (var kvp in binaryStreams)
            {
                var placeholder = $"STREAM_PLACEHOLDER_{kvp.Key}";
                var placeholderBytes = Encoding.GetEncoding("ISO-8859-1").GetBytes(placeholder);
                var pos = FindBytes(outputBytes, placeholderBytes);
                if (pos >= 0)
                {
                    var newOutput = new byte[outputBytes.Length - placeholderBytes.Length + kvp.Value.Length];
                    Array.Copy(outputBytes, 0, newOutput, 0, pos);
                    Array.Copy(kvp.Value, 0, newOutput, pos, kvp.Value.Length);
                    Array.Copy(outputBytes, pos + placeholderBytes.Length, newOutput, pos + kvp.Value.Length, outputBytes.Length - pos - placeholderBytes.Length);
                    outputBytes = newOutput;

                    // Update offsets for objects after this one
                    var diff = kvp.Value.Length - placeholderBytes.Length;
                    foreach (var key in offsets.Keys.ToList())
                    {
                        if (offsets[key] > pos)
                        {
                            offsets[key] += diff;
                        }
                    }
                }
            }

            // Write xref table
            var xrefOffset = outputBytes.Length;
            var numObjects = _objects.Count + 1;

            var xref = new StringBuilder();
            xref.Append("xref\n");
            xref.Append($"0 {numObjects}\n");
            xref.Append("0000000000 65535 f \n");

            for (var i = 1; i < numObjects; i++)
            {
                var offset = offsets.ContainsKey(i) ? offsets[i] : 0;
                xref.Append($"{offset:D10} 00000 n \n");
            }

            // Find root and info in mapped objects
            var contentStr = Encoding.GetEncoding("ISO-8859-1").GetString(_content);
            var rootNum = 1;
            int? infoNum = null;

            var rootMatch = Regex.Match(contentStr, @"/Root\s+(\d+)\s+\d+\s+R");
            if (rootMatch.Success)
            {
                var oldRoot = int.Parse(rootMatch.Groups[1].Value);
                if (_objectMap.ContainsKey(oldRoot))
                {
                    rootNum = _objectMap[oldRoot];
                }
            }

            var infoMatch = Regex.Match(contentStr, @"/Info\s+(\d+)\s+\d+\s+R");
            if (infoMatch.Success)
            {
                var oldInfo = int.Parse(infoMatch.Groups[1].Value);
                if (_objectMap.ContainsKey(oldInfo))
                {
                    infoNum = _objectMap[oldInfo];
                }
            }

            // Write trailer
            xref.Append("trailer\n");
            xref.Append("<<\n");
            xref.Append($"/Size {numObjects}\n");
            xref.Append($"/Root {rootNum} 0 R\n");
            if (infoNum.HasValue)
            {
                xref.Append($"/Info {infoNum.Value} 0 R\n");
            }
            xref.Append(">>\n");
            xref.Append("startxref\n");
            xref.Append($"{xrefOffset}\n");
            xref.Append("%%EOF\n");

            var xrefBytes = Encoding.GetEncoding("ISO-8859-1").GetBytes(xref.ToString());

            // Combine output and xref
            var result = new byte[outputBytes.Length + xrefBytes.Length];
            Array.Copy(outputBytes, 0, result, 0, outputBytes.Length);
            Array.Copy(xrefBytes, 0, result, outputBytes.Length, xrefBytes.Length);

            return result;
        }

        private string UpdateReferences(string content)
        {
            return Regex.Replace(content, @"(\d+)\s+(\d+)\s+R", match =>
            {
                var oldNum = int.Parse(match.Groups[1].Value);
                var newNum = _objectMap.ContainsKey(oldNum) ? _objectMap[oldNum] : oldNum;
                return $"{newNum} 0 R";
            });
        }

        private bool IsCompressed(byte[] data)
        {
            // Check for zlib header (0x78)
            if (data.Length >= 2)
            {
                return data[0] == 0x78;
            }
            return false;
        }

        private int FindBytes(byte[] haystack, byte[] needle)
        {
            for (var i = 0; i <= haystack.Length - needle.Length; i++)
            {
                var found = true;
                for (var j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j])
                    {
                        found = false;
                        break;
                    }
                }
                if (found)
                {
                    return i;
                }
            }
            return -1;
        }

        private class PdfObjectInfo
        {
            public string Content { get; set; }
            public byte[] Stream { get; set; }
        }
    }

    /// <summary>
    /// Optimization statistics.
    /// </summary>
    public class OptimizationStatistics
    {
        /// <summary>
        /// Original file size in bytes.
        /// </summary>
        public int OriginalSize { get; set; }

        /// <summary>
        /// Optimized file size in bytes.
        /// </summary>
        public int OptimizedSize { get; set; }

        /// <summary>
        /// Compression ratio as percentage.
        /// </summary>
        public double CompressionRatio { get; set; }

        /// <summary>
        /// Number of unused objects removed.
        /// </summary>
        public int ObjectsRemoved { get; set; }

        /// <summary>
        /// Number of duplicate objects removed.
        /// </summary>
        public int DuplicatesRemoved { get; set; }
    }
}
