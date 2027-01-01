using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace PdfLib.Conversion
{
    /// <summary>Writes the ZIP package of an Office document.</summary>
    internal sealed class OfficeFileWriter : IDisposable
    {
        private const string Types = "http://schemas.openxmlformats.org/package/2006/content-types";
        private const string PackageRelations = "http://schemas.openxmlformats.org/package/2006/relationships";
        private const string OfficeRelations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string CoreProperties = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";

        private readonly MemoryStream _stream = new MemoryStream();
        private readonly ZipArchive _archive;

        public OfficeFileWriter()
        {
            _archive = new ZipArchive(_stream, ZipArchiveMode.Create, true);
        }

        /// <summary>Adds an XML file.</summary>
        public void Add(string name, Action<XmlWriter> write)
        {
            using var stream = _archive.CreateEntry(name).Open();
            using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
            writer.WriteStartDocument(true);
            write(writer);
        }

        /// <summary>Adds the list of the types of all files.</summary>
        public void AddContentTypes(params (string Name, string Type)[] parts)
        {
            Add("[Content_Types].xml", writer =>
            {
                writer.WriteStartElement("Types", Types);
                foreach (var (extension, type) in new[]
                {
                    ("rels", "application/vnd.openxmlformats-package.relationships+xml"), ("xml", "application/xml")
                })
                {
                    writer.WriteStartElement("Default", Types);
                    writer.WriteAttributeString("Extension", extension);
                    writer.WriteAttributeString("ContentType", type);
                    writer.WriteEndElement();
                }

                WriteOverride(writer, "docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml");
                foreach (var (name, type) in parts)
                    WriteOverride(writer, name, "application/vnd.openxmlformats-officedocument." + type + "+xml");
                writer.WriteEndElement();
            });
        }

        /// <summary>Adds the files that lead to the main document, and the properties of the document.</summary>
        public void AddProperties(string mainDocument, string? title, string? author)
        {
            Add("_rels/.rels", writer =>
            {
                writer.WriteStartElement("Relationships", PackageRelations);
                WriteRelationship(writer, "rId1", OfficeRelations + "/officeDocument", mainDocument);
                WriteRelationship(writer, "rId2", PackageRelations + "/metadata/core-properties", "docProps/core.xml");
                writer.WriteEndElement();
            });

            Add("docProps/core.xml", writer =>
            {
                const string elements = "http://purl.org/dc/elements/1.1/";
                writer.WriteStartElement("cp", "coreProperties", CoreProperties);
                if (!string.IsNullOrEmpty(title))
                    writer.WriteElementString("dc", "title", elements, Clean(title!));
                writer.WriteElementString("dc", "creator", elements, string.IsNullOrEmpty(author) ? "PdfLib" : Clean(author!));
                foreach (var name in new[] { "created", "modified" })
                {
                    writer.WriteStartElement("dcterms", name, "http://purl.org/dc/terms/");
                    writer.WriteAttributeString(
                        "xsi", "type", "http://www.w3.org/2001/XMLSchema-instance", "dcterms:W3CDTF");
                    writer.WriteString(DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
            });
        }

        /// <summary>Adds the relations of a file. They get the ids rId1, rId2 and so on.</summary>
        public void AddRelationships(string name, params (string Type, string Target)[] targets)
        {
            Add(name, writer =>
            {
                writer.WriteStartElement("Relationships", PackageRelations);
                for (var i = 0; i < targets.Length; i++)
                    WriteRelationship(writer, "rId" + Number(i + 1), OfficeRelations + "/" + targets[i].Type, targets[i].Target);
                writer.WriteEndElement();
            });
        }

        /// <summary>Gets the finished file.</summary>
        public byte[] ToArray()
        {
            _archive.Dispose();
            return _stream.ToArray();
        }

        public void Dispose()
        {
            _archive.Dispose();
            _stream.Dispose();
        }

        /// <summary>Removes control characters and replaces other characters that XML does not allow.</summary>
        public static string Clean(string text)
        {
            var result = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    result.Append(c).Append(text[++i]);
                else if (char.IsSurrogate(c) || c >= '\uFFFE')
                    result.Append('\uFFFD');
                else if (c >= ' ' || c == '\t' || c == '\n' || c == '\r')
                    result.Append(c);
            }

            return result.ToString();
        }

        public static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

        private static void WriteOverride(XmlWriter writer, string name, string type)
        {
            writer.WriteStartElement("Override", Types);
            writer.WriteAttributeString("PartName", "/" + name);
            writer.WriteAttributeString("ContentType", type);
            writer.WriteEndElement();
        }

        private static void WriteRelationship(XmlWriter writer, string id, string type, string target)
        {
            writer.WriteStartElement("Relationship", PackageRelations);
            writer.WriteAttributeString("Id", id);
            writer.WriteAttributeString("Type", type);
            writer.WriteAttributeString("Target", target);
            writer.WriteEndElement();
        }
    }
}
