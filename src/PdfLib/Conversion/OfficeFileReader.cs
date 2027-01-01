using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using PdfLib.Content.Image;
using PdfLib.Exception;
using PdfLib.Html;

namespace PdfLib.Conversion
{
    /// <summary>Reads the files in the ZIP package of an Office document, within limits.</summary>
    internal sealed class OfficeFileReader : IDisposable
    {
        /// <summary>Namespace of the attributes that refer to a relationship.</summary>
        public static readonly XNamespace Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        private static readonly XNamespace PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";

        private const int MaxDepth = 256;
        private const int MaxAttributes = 1000;

        private readonly ZipArchive _archive;
        private readonly OfficeLimits _limits;

        private readonly Dictionary<string, Dictionary<string, (string Type, string Target)>> _relationships =
            new Dictionary<string, Dictionary<string, (string, string)>>(StringComparer.Ordinal);

        private readonly Dictionary<string, Image?> _images = new Dictionary<string, Image?>(StringComparer.Ordinal);
        private readonly List<string> _warnings = new List<string>();
        private long _totalBytes;
        private long _pixels;

        /// <param name="file">The document.</param>
        /// <param name="type">Name of the file type for messages.</param>
        /// <param name="limits">The limits.</param>
        /// <exception cref="ConversionException">The file is not a ZIP archive, or has too many entries.</exception>
        public OfficeFileReader(byte[] file, string type, OfficeLimits limits)
        {
            if (file == null || file.Length == 0)
                throw new ArgumentException(type + " content cannot be empty", nameof(file));

            _limits = limits;
            try
            {
                _archive = new ZipArchive(new MemoryStream(file, false), ZipArchiveMode.Read);
                if (_archive.Entries.Count > limits.MaxEntries)
                    throw new ConversionException("The file has more than " + limits.MaxEntries + " entries");
            }
            catch (System.Exception e) when (IsArchiveError(e))
            {
                throw new ConversionException("The file is not a valid " + type + " file", e);
            }
        }

        /// <summary>Gets messages about pictures that were left out.</summary>
        public IReadOnlyList<string> Warnings => _warnings;

        public bool Has(string name) => _archive.GetEntry(name) != null;

        /// <summary>Reads an XML file. The result is null if it does not exist.</summary>
        public XElement? GetDocument(string name)
        {
            var data = Read(name);
            if (data == null)
                return null;

            // The objects need many times the size of the XML, so they are counted first.
            var nodes = 0;
            foreach (var reader in ReadXml(name, data))
            {
                nodes += 1 + reader.AttributeCount;
                if (nodes > _limits.MaxXmlNodes)
                    throw new ConversionException(name + " has more than " + _limits.MaxXmlNodes + " nodes");
                if (reader.Depth >= MaxDepth || reader.AttributeCount > MaxAttributes)
                    throw new ConversionException(name + " is nested too deeply or has too many attributes");
            }

            using var source = CreateReader(data);
            return XDocument.Load(source, LoadOptions.PreserveWhitespace).Root;
        }

        /// <summary>Reads an XML file node by node. There are none if it does not exist.</summary>
        public IEnumerable<XmlReader> Stream(string name)
        {
            var data = Read(name);
            return data == null ? Enumerable.Empty<XmlReader>() : ReadXml(name, data);
        }

        /// <summary>
        /// Gets the relationships of a file by their ID. Targets outside of the package are left out. The type is the last
        /// part of its address.
        /// </summary>
        public Dictionary<string, (string Type, string Target)> GetRelationships(string part)
        {
            if (_relationships.TryGetValue(part, out var result))
                return result;

            _relationships[part] = result = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
            var directory = part.Substring(0, part.LastIndexOf('/') + 1);
            var document = GetDocument(directory + "_rels/" + part.Substring(directory.Length) + ".rels");
            foreach (var node in document?.DescendantsAndSelf(PackageRelationships + "Relationship") ?? Enumerable.Empty<XElement>())
            {
                string Get(string name) => (string?)node.Attribute(name) ?? "";
                if (Get("TargetMode").Equals("External", StringComparison.OrdinalIgnoreCase))
                    continue;

                var target = Get("Target");
                var segments = new List<string>();
                foreach (var segment in (target.StartsWith("/", StringComparison.Ordinal) ? target : directory + target).Split('/'))
                {
                    if (segment == "..")
                    {
                        if (segments.Count > 0)
                            segments.RemoveAt(segments.Count - 1);
                    }
                    else if (segment.Length > 0 && segment != ".")
                    {
                        segments.Add(segment);
                    }
                }
                result[Get("Id")] = (Get("Type").TrimEnd('/').Split('/').Last(), string.Join("/", segments));
            }

            return result;
        }

        /// <summary>Gets the target of a relationship by its ID.</summary>
        public string? GetTarget(string part, string id) =>
            GetRelationships(part).TryGetValue(id, out var relationship) ? relationship.Target : null;

        /// <summary>Gets the first target of a relationship type, for example "styles".</summary>
        public string? FindTarget(string part, string type) =>
            GetRelationships(part).Values.Where(relationship => relationship.Type == type).Select(relationship => relationship.Target)
                .FirstOrDefault();

        /// <summary>Gets the name of a file in the same directory as another one.</summary>
        public static string GetSibling(string part, string name) => part.Substring(0, part.LastIndexOf('/') + 1) + name;

        /// <summary>Loads a picture. The result is null if it does not exist or has an unsupported format.</summary>
        public Image? GetImage(string name)
        {
            if (_images.TryGetValue(name, out var image))
                return image;

            var data = Read(name);
            if (data != null)
            {
                try
                {
                    image = ImageLoader.Decode(data);
                    _pixels += (long)image.Width * image.Height;
                    if (_pixels > 4 * ImageLoader.MaxPixels)
                        throw new ConversionException("The pictures of the document are too large");
                }
                catch (ConversionException e)
                {
                    // For example EMF, WMF and SVG.
                    image = null;
                    _warnings.Add("Picture " + StyleSheet.Shorten(TextRun.Clean(name), 200) + ": " + e.Message);
                }
            }

            return _images[name] = image;
        }

        public void Dispose() => _archive.Dispose();

        private byte[]? Read(string name)
        {
            var entry = _archive.GetEntry(name);
            if (entry == null)
                return null;

            var limit = Math.Min(_limits.MaxEntryBytes, _limits.MaxTotalBytes - _totalBytes);
            try
            {
                if (entry.Length > limit)
                    throw CreateSizeException(name);

                // The size in the archive can be wrong, so the real size is checked too.
                using var source = entry.Open();
                using var target = new MemoryStream();
                var buffer = new byte[81920];
                for (int count; (count = source.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    if (target.Length + count > limit)
                        throw CreateSizeException(name);
                    target.Write(buffer, 0, count);
                }
                _totalBytes += target.Length;
                return target.ToArray();
            }
            catch (System.Exception e) when (IsArchiveError(e))
            {
                throw new ConversionException("Could not read " + name, e);
            }
        }

        private static IEnumerable<XmlReader> ReadXml(string name, byte[] data)
        {
            using var reader = CreateReader(data);
            while (true)
            {
                try
                {
                    if (!reader.Read())
                        yield break;
                }
                catch (System.Exception e) when (e is XmlException || e is ArgumentException || e is NotSupportedException)
                {
                    // The message also tells if the file has a DTD.
                    throw new ConversionException(name + " is not valid XML: " + e.Message, e);
                }
                yield return reader;
            }
        }

        /// <summary>Creates a reader that refuses DTDs, and with them all entities.</summary>
        private static XmlReader CreateReader(byte[] data) => XmlReader.Create(
            new MemoryStream(data, false), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });

        private static bool IsArchiveError(System.Exception e) =>
            e is InvalidDataException || e is IOException || e is NotSupportedException || e is ArgumentException;

        private static ConversionException CreateSizeException(string name) =>
            new ConversionException(name + " is too large, see OfficeLimits");
    }
}
