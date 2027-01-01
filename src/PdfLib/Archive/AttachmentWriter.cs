using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using PdfLib.Document;
using PdfLib.Exception;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Archive
{
    /// <summary>Writes attachments and adds them to those that the document already has.</summary>
    internal static class AttachmentWriter
    {
        public static void Write(PdfWriter writer, IReadOnlyCollection<Attachment> attachments)
        {
            var catalog = (PdfDictionary)writer.GetObject(writer.Root!)!;
            // New dictionaries, because the old ones may be shared.
            var names = Resolve(writer, catalog.Get("Names")) is PdfDictionary old and not PdfStream
                ? new PdfDictionary(old)
                : new PdfDictionary();
            var entries = ReadNameTree(writer, names.Get("EmbeddedFiles"));
            var associated = new PdfArray((Resolve(writer, catalog.Get("AF")) as PdfArray)?.ToList() ?? new List<PdfObject>());

            // With one encoding for all names, the order of their bytes is also that of their characters.
            var isAscii = attachments.All(attachment => attachment.Name.All(c => c <= '~')) &&
                !entries.Any(entry => entry.Key.Length > 1 && entry.Key[0] == 0xFE && entry.Key[1] == 0xFF);
            var known = new HashSet<string>(entries.Select(entry => PdfString.FromBytes(entry.Key).GetTextValue()));
            foreach (var attachment in attachments)
            {
                var key = (isAscii ? PdfString.Literal(attachment.Name) : PdfString.Utf16Be(attachment.Name)).Bytes;
                if (!known.Add(attachment.Name))
                    throw new WriterException("The document has two attachments named " + attachment.Name);
                var reference = Write(writer, attachment);
                entries.Add((key, reference));
                associated.Add(reference);
            }

            // Names are sorted by their bytes. Equal ones stay in the order of the file.
            var pairs = new PdfArray();
            foreach (var entry in entries.OrderBy(entry => entry.Key, Comparer<byte[]>.Create(Compare)))
            {
                pairs.Add(PdfString.HexFromBytes(entry.Key));
                pairs.Add(entry.Value);
            }

            names.Set("EmbeddedFiles", new PdfDictionary().Set("Names", pairs));
            catalog.Set("Names", names);
            catalog.Set("AF", associated);
        }

        private static PdfReference Write(PdfWriter writer, Attachment attachment)
        {
            var parameters = new PdfDictionary().Set("Size", PdfNumber.Int(attachment.Data.Length));
#pragma warning disable CA5351 // PDF defines the checksum as MD5. It is no protection.
            using (var md5 = MD5.Create())
                parameters.Set("CheckSum", PdfString.HexFromBytes(md5.ComputeHash(attachment.Data)));
#pragma warning restore CA5351
            if (attachment.ModificationDate is { } date)
                parameters.Set("ModDate", PdfString.Literal(PdfDate.Format(date.DateTime, date.Offset)));

            var file = StreamWriter.CreateCompressedStream(attachment.Data);
            file.Set("Type", PdfName.Create("EmbeddedFile"));
            file.Set("Subtype", PdfName.Create(attachment.MimeType));
            file.Set("Params", parameters);
            var reference = writer.AddObject(file);

            var name = PdfString.FromText(attachment.Name);
            var specification = new PdfDictionary()
                .Set("Type", PdfName.Create("Filespec"))
                .Set("F", name)
                .Set("UF", name)
                .Set("EF", new PdfDictionary().Set("F", reference).Set("UF", reference))
                .Set("AFRelationship", PdfName.Create(attachment.Relationship.ToString()));
            if (attachment.Description != null)
                specification.Set("Desc", PdfString.FromText(attachment.Description));
            return writer.AddObject(specification);
        }

        /// <summary>Reads a name tree that was copied from a loaded file and may be malformed.</summary>
        private static List<(byte[] Key, PdfObject Value)> ReadNameTree(PdfWriter writer, PdfObject? root)
        {
            var entries = new List<(byte[], PdfObject)>();
            var visited = new HashSet<PdfObject>(SameObject.Instance);
            var stack = new Stack<PdfObject?>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                if (!(Resolve(writer, stack.Pop()) is PdfDictionary node) || node is PdfStream || !visited.Add(node))
                    continue;

                if (Resolve(writer, node.Get("Names")) is PdfArray pairs)
                {
                    for (var i = 0; i + 1 < pairs.Count; i += 2)
                    {
                        if (Resolve(writer, pairs[i]) is PdfString key)
                            entries.Add((key.Bytes, pairs[i + 1]));
                    }
                }

                if (Resolve(writer, node.Get("Kids")) is PdfArray kids)
                {
                    foreach (var kid in kids.Reverse())
                        stack.Push(kid);
                }
            }

            return entries;
        }

        private static int Compare(byte[] first, byte[] second)
        {
            for (var i = 0; i < first.Length && i < second.Length; i++)
            {
                if (first[i] != second[i])
                    return first[i] - second[i];
            }

            return first.Length - second.Length;
        }

        private static PdfObject? Resolve(PdfWriter writer, PdfObject? value)
        {
            for (var i = 0; value is PdfReference reference && i < 32; i++)
                value = writer.GetObject(reference);
            return value;
        }
    }
}
