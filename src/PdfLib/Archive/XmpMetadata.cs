using System.Linq;
using System.Text;
using System.Xml;
using PdfLib.Document;
using PdfLib.Security.Validation;

namespace PdfLib.Archive
{
    /// <summary>Describes a document in XMP with the same values as its info dictionary.</summary>
    internal static class XmpMetadata
    {
        private const string ConformanceNamespace = "http://www.aiim.org/pdfa/ns/id/";

        public static byte[] Create(Metadata metadata, PdfAConformance conformance)
        {
            var text = new StringBuilder();
            text.Append("<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n")
                .Append("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">\n")
                .Append(" <rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">\n")
                .Append("  <rdf:Description rdf:about=\"\"\n")
                .Append("    xmlns:pdfaid=\"" + ConformanceNamespace + "\"\n")
                .Append("    xmlns:dc=\"http://purl.org/dc/elements/1.1/\"\n")
                .Append("    xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\"\n")
                .Append("    xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\">\n");

            void Add(string name, string? value, string before = "", string after = "")
            {
                // The info dictionary has no empty entries either.
                if (!string.IsNullOrEmpty(value))
                    text.Append("   <" + name + ">" + before + Escape(value!) + after + "</" + name + ">\n");
            }

            const string language = "<rdf:Alt><rdf:li xml:lang=\"x-default\">";
            Add("pdfaid:part", conformance == PdfAConformance.PdfA3b ? "3" : "2");
            Add("pdfaid:conformance", "B");
            Add("dc:format", "application/pdf");
            Add("dc:title", metadata.Title, language, "</rdf:li></rdf:Alt>");
            Add("dc:description", metadata.Subject, language, "</rdf:li></rdf:Alt>");
            Add("dc:creator", metadata.Author, "<rdf:Seq><rdf:li>", "</rdf:li></rdf:Seq>");
            Add("pdf:Keywords", metadata.Keywords);
            Add("pdf:Producer", metadata.Producer);
            Add("xmp:CreatorTool", metadata.Creator);
            var (created, modified) = (metadata.CreationDate, metadata.ModDate);
            Add("xmp:CreateDate", created is { } first ? PdfDate.FormatXmp(first) : null);
            Add("xmp:ModifyDate", modified is { } second ? PdfDate.FormatXmp(second) : null);
            Add("xmp:MetadataDate", (modified ?? created) is { } last ? PdfDate.FormatXmp(last) : null);

            text.Append("  </rdf:Description>\n </rdf:RDF>\n</x:xmpmeta>\n<?xpacket end=\"w\"?>");
            return new UTF8Encoding(false).GetBytes(text.ToString());
        }

        /// <summary>Checks if a document declares in its XMP that it conforms to PDF/A.</summary>
        public static bool HasConformance(byte[] xmp) =>
            XmpComparer.Load(xmp) is { } document && FindConformance(document).Length > 0;

        /// <summary>
        /// Takes the declaration of PDF/A conformance out of the XMP of a document. The result is the same array if there is
        /// none, and null if the XMP cannot be read, so that it is not known.
        /// </summary>
        public static byte[]? RemoveConformance(byte[] xmp)
        {
            if (!(XmpComparer.Load(xmp) is { } document))
                return null;
            var nodes = FindConformance(document);
            if (nodes.Length == 0)
                return xmp;
            foreach (var node in nodes)
            {
                if (node is XmlAttribute attribute)
                    attribute.OwnerElement?.RemoveAttributeNode(attribute);
                else
                    node.ParentNode?.RemoveChild(node);
            }

            // Without the XML declaration, which would be in front of the packet header.
            var text = string.Concat(document.ChildNodes.Cast<XmlNode>()
                .Where(node => !(node is XmlDeclaration)).Select(node => node.OuterXml));
            return new UTF8Encoding(false).GetBytes(text.Trim());
        }

        private static XmlNode[] FindConformance(XmlDocument document)
        {
            const string condition = "[namespace-uri() = '" + ConformanceNamespace + "']";
            return document.SelectNodes("//*" + condition + " | //@*" + condition)!.Cast<XmlNode>().ToArray();
        }

        private static string Escape(string value)
        {
            try
            {
                XmlConvert.VerifyXmlChars(value);
            }
            catch (XmlException exception)
            {
                // Leaving such characters out would make XMP differ from the info dictionary.
                throw new PdfAException("Document metadata contains characters that are not allowed in XML", exception);
            }

            // A parser would turn a plain carriage return into a line feed.
            return value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;")
                .Replace("'", "&apos;").Replace("\r", "&#13;");
        }
    }
}
