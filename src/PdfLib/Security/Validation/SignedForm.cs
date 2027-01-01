#if !NO_BOUNCYCASTLE
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using PdfLib.Exception;
using PdfLib.Parser.Objects;

namespace PdfLib.Security.Validation
{
    /// <summary>A form field with its first widget, which can be the same dictionary.</summary>
    internal sealed class FieldNode
    {
        public FieldNode(string name, string? type, PdfReference? reference, PdfDictionary dictionary,
            PdfReference? widgetReference, PdfDictionary widget)
        {
            Name = name;
            Type = type;
            Reference = reference;
            Dictionary = dictionary;
            WidgetReference = widgetReference;
            Widget = widget;
        }

        /// <summary>Full name, with the names of the parents.</summary>
        public string Name { get; }

        public string? Type { get; }

        public PdfReference? Reference { get; }

        public PdfDictionary Dictionary { get; }

        public PdfReference? WidgetReference { get; }

        public PdfDictionary Widget { get; }

        public bool IsSignature => Type == "Sig";
    }

    /// <summary>Finds the form fields of a document.</summary>
    internal static class SignedForm
    {
        private const int MaxDepth = 100;
        private const int MaxFields = 100000;

        public static List<FieldNode> GetFields(RevisionReader reader)
        {
            var result = new List<FieldNode>();
            var visited = new HashSet<PdfDictionary>(new SameInstance());
            var stack = new Stack<(PdfObject Item, string Name, string? Type, int Depth)>();

            void Push(PdfObject? list, string name, string? type, int depth)
            {
                var items = reader.GetItems(list);
                for (var i = items.Count - 1; i >= 0; i--)
                    stack.Push((items[i], name, type, depth));
            }

            Push(reader.GetDictionary(reader.GetCatalog().Get("AcroForm"))?.Get("Fields"), "", null, 0);
            while (stack.Count > 0)
            {
                var (item, parentName, type, depth) = stack.Pop();
                var dictionary = reader.GetDictionary(item);
                if (dictionary == null || depth > MaxDepth || !visited.Add(dictionary))
                    continue;
                if (visited.Count > MaxFields || stack.Count > MaxFields)
                    throw new ParserException("The document has too many form fields");

                var partialName = reader.GetText(dictionary.Get("T")) ?? "";
                var name = parentName != "" && partialName != "" ? parentName + "." + partialName : parentName + partialName;
                type = reader.GetName(dictionary.Get("FT")) ?? type;

                var kids = reader.GetItems(dictionary.Get("Kids"));
                var first = kids.Count > 0 ? reader.GetDictionary(kids[0]) : null;
                if (first != null && (first.Has("T") || first.Has("Kids")))
                {
                    Push(dictionary.Get("Kids"), name, type, depth + 1);
                    continue;
                }

                result.Add(new FieldNode(name, type, item as PdfReference, dictionary,
                    (first == null ? item : kids[0]) as PdfReference, first ?? dictionary));
            }

            return result;
        }

        private sealed class SameInstance : IEqualityComparer<PdfDictionary>
        {
            public bool Equals(PdfDictionary? x, PdfDictionary? y) => ReferenceEquals(x, y);

            public int GetHashCode(PdfDictionary obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
#endif
