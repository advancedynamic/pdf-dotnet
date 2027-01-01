using System.Collections.Generic;
using PdfLib.Parser.Objects;

namespace PdfLib.Parser
{
    /// <summary>A page and the attributes that it takes from the nodes above it.</summary>
    internal sealed class PageNode
    {
        public PageNode(PdfReference? reference, PdfDictionary dictionary, Dictionary<string, PdfObject> inherited)
        {
            Reference = reference;
            Dictionary = dictionary;
            Inherited = inherited;
        }

        public PdfReference? Reference { get; }

        public PdfDictionary Dictionary { get; }

        public Dictionary<string, PdfObject> Inherited { get; }
    }

    internal static class PageTree
    {
        private static readonly string[] Inheritable = { "Resources", "MediaBox", "CropBox", "Rotate" };

        /// <summary>Gets the pages in order. The counts in the tree are not used, since they can be wrong.</summary>
        public static List<PageNode> Collect(DocumentReader reader)
        {
            var pages = new List<PageNode>();
            var visited = new HashSet<PdfDictionary>();
            var stack = new Stack<(PdfObject? Node, Dictionary<string, PdfObject> Inherited)>();
            stack.Push((reader.GetCatalog().Get("Pages"), new Dictionary<string, PdfObject>()));
            while (stack.Count > 0)
            {
                var (value, inherited) = stack.Pop();
                var node = reader.GetDictionary(value);
                if (node == null)
                    continue;

                var type = reader.GetName(node.Get("Type"));
                var own = new Dictionary<string, PdfObject>();
                foreach (var key in Inheritable)
                {
                    if (node.Get(key) is { } attribute && reader.Resolve(attribute) != null)
                        own[key] = attribute;
                }

                if (type == "Page" || !node.Has("Kids"))
                {
                    if (type == "Pages")
                        continue; // An empty node
                    var missing = new Dictionary<string, PdfObject>();
                    foreach (var item in inherited)
                    {
                        if (!own.ContainsKey(item.Key))
                            missing[item.Key] = item.Value;
                    }

                    pages.Add(new PageNode(value as PdfReference, node, missing));
                    continue;
                }

                // A node may appear only once, which also stops cycles.
                if (!visited.Add(node))
                    continue;
                foreach (var item in inherited)
                {
                    if (!own.ContainsKey(item.Key))
                        own[item.Key] = item.Value;
                }

                var kids = reader.GetItems(node.Get("Kids"));
                for (var i = kids.Count - 1; i >= 0; i--)
                    stack.Push((kids[i], own));
            }

            return pages;
        }
    }
}
