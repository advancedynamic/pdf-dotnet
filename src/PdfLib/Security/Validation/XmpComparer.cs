using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;

namespace PdfLib.Security.Validation
{
    /// <summary>Compares two versions of the XMP metadata of a document.</summary>
    internal static class XmpComparer
    {
        private const int MaxSize = 5 * 1024 * 1024;
        private const int MaxDepth = 100;
        private const string Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        private const string MediaManagement = "http://ns.adobe.com/xap/1.0/mm/";

        private static readonly Dictionary<string, string> InfoKeys = new Dictionary<string, string>
        {
            ["http://purl.org/dc/elements/1.1/ title"] = "Title",
            ["http://purl.org/dc/elements/1.1/ creator"] = "Author",
            ["http://purl.org/dc/elements/1.1/ description"] = "Subject",
            ["http://ns.adobe.com/pdf/1.3/ Keywords"] = "Keywords",
            ["http://ns.adobe.com/pdf/1.3/ Producer"] = "Producer",
            ["http://ns.adobe.com/xap/1.0/ CreatorTool"] = "Creator",
        };

        /// <summary>Properties that say nothing about the content.</summary>
        private static readonly HashSet<string> Technical = new HashSet<string>
        {
            "http://purl.org/dc/elements/1.1/ format",
            "http://ns.adobe.com/xap/1.0/ CreateDate",
            "http://ns.adobe.com/xap/1.0/ ModifyDate",
            "http://ns.adobe.com/xap/1.0/ MetadataDate",
        };

        /// <summary>
        /// Checks if XMP says the same as before, except for dates and identifiers.
        /// It may also repeat what the info dictionary says.
        /// </summary>
        public static bool IsUpdate(byte[]? before, byte[] after, Func<string, string?> getInfo)
        {
            var old = before == null ? new Dictionary<string, string>() : GetProperties(before);
            var current = GetProperties(after);
            if (old == null || current == null)
                return false;
            foreach (var name in old.Keys)
            {
                if (!current.ContainsKey(name))
                    return false;
            }

            foreach (var item in current)
            {
                if (old.TryGetValue(item.Key, out var value) && value == item.Value)
                    continue;
                var text = InfoKeys.TryGetValue(item.Key, out var key) ? getInfo(key) : null;
                if (text == null || Collapse(text) != item.Value)
                    return false;
            }

            return true;
        }

        /// <summary>Reads XMP, or gets null if it is damaged, too large, nested too deeply or has a document type.</summary>
        public static XmlDocument? Load(byte[] xmp)
        {
            var length = xmp.Length;
            while (length > 0 && (xmp[length - 1] == 0 || xmp[length - 1] <= 32))
                length--;
            if (length == 0 || length > MaxSize)
                return null;

            var document = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            try
            {
                // XmlDocument reads nested elements recursively, so the depth has to be checked before.
                using (var check = XmlReader.Create(new MemoryStream(xmp, 0, length), settings))
                {
                    while (check.Read())
                    {
                        if (check.Depth > MaxDepth)
                            return null;
                    }
                }

                using var reader = XmlReader.Create(new MemoryStream(xmp, 0, length), settings);
                document.Load(reader);
            }
            catch (XmlException)
            {
                return null;
            }

            return document;
        }

        private static Dictionary<string, string>? GetProperties(byte[] xmp)
        {
            if (!(Load(xmp) is { } document))
                return null;
            var result = new Dictionary<string, string>();
            bool Add(XmlNode node)
            {
                var name = node.NamespaceURI + " " + node.LocalName;
                if (node.NamespaceURI == Rdf || node.NamespaceURI == MediaManagement ||
                    node.NamespaceURI == "http://www.w3.org/2000/xmlns/" || Technical.Contains(name))
                    return true;
                if (result.ContainsKey(name))
                    return false;
                result[name] = Collapse(node is XmlAttribute ? node.Value ?? "" : node.InnerText);
                return true;
            }

            foreach (XmlNode description in document.GetElementsByTagName("Description", Rdf))
            {
                foreach (XmlNode child in description.ChildNodes)
                {
                    if (child is XmlElement && !Add(child))
                        return null;
                }

                foreach (XmlNode attribute in description.Attributes!)
                {
                    if (!Add(attribute))
                        return null;
                }
            }

            return result;
        }

        private static string Collapse(string text) => Regex.Replace(text, @"\s+", " ").Trim();
    }
}
