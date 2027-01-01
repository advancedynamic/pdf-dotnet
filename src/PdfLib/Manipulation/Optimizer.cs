using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PdfLib.Exception;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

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

        private const int MaxMergePasses = 10;

        // Objects that are used only by what they say. Others, such as annotations, can be needed twice.
        private static readonly HashSet<string> MergeableTypes =
            new HashSet<string> { "Font", "FontDescriptor", "Encoding", "ExtGState" };

        private LoadedDocument? _document;
        private byte[]? _optimizedContent;
        private int _level = LevelStandard;
        private bool _compress = true;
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
            return Use(LoadedDocument.FromFile(filePath));
        }

        /// <summary>
        /// Load PDF from string content.
        /// </summary>
        public Optimizer LoadContent(string content)
        {
            return Use(LoadedDocument.FromString(content));
        }

        /// <summary>
        /// Load PDF from byte array. The array must not be changed afterwards.
        /// </summary>
        public Optimizer LoadContent(byte[] content)
        {
            return Use(LoadedDocument.FromBytes(content));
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

            return this;
        }

        /// <summary>
        /// Set compression level (0-9). With 0, streams stay as they are; all others mean the best compression.
        /// </summary>
        public Optimizer SetCompressionLevel(int level)
        {
            _compress = level > 0;
            return this;
        }

        /// <summary>
        /// Optimize the PDF and return content. This is the original file if it cannot be made smaller.
        /// Encrypted and signed documents are refused.
        /// </summary>
        public byte[] Optimize()
        {
            var document = Document;
            var source = new PdfWriter();
            var copier = new ObjectCopier(document.Reader, source);
            copier.CopyDocument(keepConformance: true); // Nothing but the compression changes.
            if (copier.HadSignatures)
                throw new SecurityException("Cannot optimize a signed document: its signatures would become invalid");

            if (_compress)
            {
                for (var number = 1; number <= source.ObjectCount; number++)
                {
                    var reference = new PdfReference(number);
                    if (source.GetObject(reference) is PdfStream stream)
                        source.SetObject(reference, OptimizeStream(stream, source));
                }
            }

            var duplicates = _level >= LevelMaximum ? FindDuplicates(source) : new Dictionary<int, int>();
            var result = Rebuild(source, duplicates);
            var original = document.Reader.Entries.Values.Count(entry => entry.Kind != EntryKind.Free);
            _duplicatesRemoved = duplicates.Count;
            _objectsRemoved = Math.Max(0, original - source.ObjectCount);
            if (result.Length >= document.Content.Length)
            {
                result = (byte[])document.Content.Clone();
                _duplicatesRemoved = _objectsRemoved = 0;
            }

            return _optimizedContent = result;
        }

        /// <summary>
        /// Get optimized content as string.
        /// </summary>
        public string GetOptimizedContent()
        {
            return Encoding.GetEncoding("ISO-8859-1").GetString(_optimizedContent ?? Optimize());
        }

        /// <summary>
        /// Optimize and save to file.
        /// </summary>
        public bool Save(string outputPath)
        {
            File.WriteAllBytes(outputPath, Optimize());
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
            var originalSize = _document?.Content.Length ?? 0;
            var optimizedSize = _optimizedContent?.Length ?? originalSize;
            return new OptimizationStatistics
            {
                OriginalSize = originalSize,
                OptimizedSize = optimizedSize,
                CompressionRatio = originalSize > 0 ? Math.Round((1 - (double)optimizedSize / originalSize) * 100, 2) : 0,
                ObjectsRemoved = _objectsRemoved,
                DuplicatesRemoved = _duplicatesRemoved
            };
        }

        private LoadedDocument Document => LoadedDocument.Require(_document);

        private Optimizer Use(LoadedDocument document)
        {
            _document = document;
            _optimizedContent = null;
            _objectsRemoved = _duplicatesRemoved = 0;
            return this;
        }

        /// <summary>Gets a smaller version of a stream, or the stream itself.</summary>
        private PdfStream OptimizeStream(PdfStream stream, PdfWriter writer)
        {
            // Data in another file, or metadata that other programs look for as plain text.
            if (stream.Has("F") || (Resolve(stream.Get("Type")) as PdfName)?.Value == "Metadata")
                return stream;

            var filter = Resolve(stream.Get("Filter"));
            if (filter is PdfArray { Count: 0 } || filter is PdfNull)
                filter = null;
            else if (filter is PdfArray { Count: 1 } list)
                filter = Resolve(list[0]);

            byte[] plain;
            if (filter == null)
            {
                plain = stream.RawData;
            }
            else if ((filter as PdfName)?.Value == "FlateDecode" && _level >= LevelStandard)
            {
                // A predictor is applied before the compression, so it is not affected.
                var compressed = new PdfDictionary().Set("Filter", PdfName.Create("FlateDecode"));
                try
                {
                    plain = new StreamDecoder(value => value, isStrict: true).Decode(compressed, stream.RawData);
                }
                catch (PdfException)
                {
                    return stream;
                }
            }
            else
            {
                return stream;
            }

            var data = plain.Length == 0 ? plain : new PdfStream().SetData(plain).RawData;
            if (data.Length == 0 || data.Length >= stream.RawData.Length)
                return stream;
            var result = new PdfDictionary(stream).Set("Filter", PdfName.Create("FlateDecode"));
            if (filter == null)
                result.Remove("DecodeParms");
            return new PdfStream(result, data, true);

            PdfObject? Resolve(PdfObject? value)
            {
                for (var i = 0; value is PdfReference reference && i < 32; i++)
                    value = writer.GetObject(reference);
                return value;
            }
        }

        /// <summary>Gets the numbers of objects that can be replaced with an identical one, and the number of that.</summary>
        private static Dictionary<int, int> FindDuplicates(PdfWriter writer)
        {
            var candidates = new SortedDictionary<int, PdfObject>();
            for (var number = 1; number <= writer.ObjectCount; number++)
            {
                var value = writer.GetObject(new PdfReference(number))!;
                if (value is PdfStream || (value is PdfDictionary dictionary && MergeableTypes.Contains(dictionary.GetTypeName() ?? "")))
                    candidates[number] = value;
            }

            var duplicates = new Dictionary<int, int>();
            using var hash = SHA256.Create();
            for (var pass = 0; pass < MaxMergePasses; pass++)
            {
                // Objects can become identical once the objects they refer to are merged.
                var known = new Dictionary<string, int>();
                var found = new List<int>();
                foreach (var item in candidates)
                {
                    using var data = new MemoryStream();
                    new ObjectWriter(data).WriteIndirectObject(1, 0, ReplaceReferences(item.Value, duplicates));
                    var key = Convert.ToBase64String(hash.ComputeHash(data.ToArray()));
                    if (known.TryGetValue(key, out var first))
                    {
                        duplicates[item.Key] = first;
                        found.Add(item.Key);
                    }
                    else
                    {
                        known[key] = item.Key;
                    }
                }

                if (found.Count == 0)
                    break;
                foreach (var number in found)
                    candidates.Remove(number);
                foreach (var number in duplicates.Keys.ToList())
                {
                    if (duplicates.TryGetValue(duplicates[number], out var target))
                        duplicates[number] = target;
                }
            }

            return duplicates;
        }

        private static byte[] Rebuild(PdfWriter source, Dictionary<int, int> duplicates)
        {
            if (duplicates.Count == 0)
                return source.ToArray();

            var writer = new PdfWriter { Version = source.Version, FirstId = source.FirstId };
            var numbers = new Dictionary<int, int>();
            for (var number = 1; number <= source.ObjectCount; number++)
            {
                if (!duplicates.ContainsKey(number))
                    numbers[number] = writer.ReserveObject().ObjectNumber;
            }

            var mapping = new Dictionary<int, int>(numbers);
            foreach (var item in duplicates)
                mapping[item.Key] = numbers[item.Value];
            foreach (var item in numbers)
                writer.SetObject(new PdfReference(item.Value), ReplaceReferences(source.GetObject(new PdfReference(item.Key))!, mapping));

            writer.Root = new PdfReference(mapping[source.Root!.ObjectNumber]);
            if (source.Info != null)
                writer.Info = new PdfReference(mapping[source.Info.ObjectNumber]);
            return writer.ToArray();
        }

        private static PdfObject ReplaceReferences(PdfObject value, Dictionary<int, int> numbers)
        {
            switch (value)
            {
                case PdfReference reference:
                    return numbers.TryGetValue(reference.ObjectNumber, out var number) ? new PdfReference(number) : reference;
                case PdfArray array:
                    return new PdfArray(array.Select(item => ReplaceReferences(item, numbers)));
                case PdfDictionary dictionary:
                    var copy = new PdfDictionary();
                    foreach (var entry in dictionary)
                        copy.Set(entry.Key, ReplaceReferences(entry.Value, numbers));
                    return dictionary is PdfStream stream ? new PdfStream(copy, stream.RawData, stream.IsEncoded) : copy;
                default:
                    return value;
            }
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
