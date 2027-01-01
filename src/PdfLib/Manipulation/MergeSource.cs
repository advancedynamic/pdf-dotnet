using System.Collections.Generic;
using System.Linq;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Manipulation
{
    /// <summary>A document whose pages were copied into another one.</summary>
    internal sealed class MergeSource
    {
        private const int MaxDestinationLength = 10;

        private readonly PdfWriter _writer;
        private Dictionary<string, PdfArray>? _destinations;

        public MergeSource(DocumentReader reader, ObjectCopier copier, PdfWriter writer, bool isComplete)
        {
            Reader = reader;
            Copier = copier;
            _writer = writer;
            IsComplete = isComplete;
        }

        public DocumentReader Reader { get; }

        public ObjectCopier Copier { get; }

        /// <summary>Gets whether every page was copied once.</summary>
        public bool IsComplete { get; }

        /// <summary>Gets an explicit destination whose page was copied, or null.</summary>
        /// <param name="value">A destination of the source, or its name</param>
        public PdfArray? GetDestination(PdfObject? value)
        {
            value = Reader.Resolve(value);
            if (GetName(value) is { } name)
                value = GetDestinations().TryGetValue(name, out var known) ? known : null;
            return value is PdfArray array && array.Count > 0 && array.Count <= MaxDestinationLength &&
                   Reader.Resolve(array[0]) != null && Copier.GetCopy(array[0]) != null ? array : null;
        }

        /// <summary>Makes links independent of the named destinations, which are not copied.</summary>
        public void ReplaceNamedDestinations(IEnumerable<PdfReference> pages)
        {
            foreach (var reference in pages)
            {
                var page = (PdfDictionary)_writer.GetObject(reference)!;
                foreach (var item in Resolve(page.Get("Annots")) as PdfArray ?? new PdfArray())
                {
                    if (!(Resolve(item) is PdfDictionary annotation))
                        continue;
                    if (GetName(Resolve(annotation.Get("Dest"))) != null)
                        Replace(annotation, "Dest");
                    if (Resolve(annotation.Get("A")) is PdfDictionary action && (Resolve(action.Get("S")) as PdfName)?.Value == "GoTo" &&
                        GetName(Resolve(action.Get("D"))) != null)
                        Replace(action, "D");
                }
            }
        }

        private void Replace(PdfDictionary target, string key)
        {
            if (GetDestination(Resolve(target.Get(key))) is { } destination)
                target.Set(key, Copier.Copy(destination));
        }

        private PdfObject? Resolve(PdfObject? value) => value is PdfReference reference ? _writer.GetObject(reference) : value;

        private static string? GetName(PdfObject? value) => (value as PdfString)?.Value ?? (value as PdfName)?.Value;

        private Dictionary<string, PdfArray> GetDestinations()
        {
            if (_destinations != null)
                return _destinations;
            _destinations = new Dictionary<string, PdfArray>();
            var catalog = Reader.GetCatalog();
            foreach (var entry in Reader.GetDictionary(catalog.Get("Dests")) ?? new PdfDictionary())
                AddDestination(entry.Key, entry.Value);

            foreach (var (name, value) in ReadNames("Dests"))
                AddDestination(name, value);
            return _destinations;
        }

        /// <summary>Gets the entries of a name tree.</summary>
        public IEnumerable<(string Name, PdfObject Value)> ReadNames(string category)
        {
            var visited = new HashSet<PdfDictionary>();
            var stack = new Stack<PdfObject?>();
            stack.Push(Reader.GetDictionary(Reader.GetCatalog().Get("Names"))?.Get(category));
            while (stack.Count > 0)
            {
                var node = Reader.GetDictionary(stack.Pop());
                if (node == null || !visited.Add(node))
                    continue;
                var names = Reader.GetItems(node.Get("Names"));
                for (var i = 0; i + 1 < names.Count; i += 2)
                {
                    if (Reader.Resolve(names[i]) is PdfString name)
                        yield return (name.Value, names[i + 1]);
                }

                foreach (var kid in Reader.GetItems(node.Get("Kids")).Reverse())
                    stack.Push(kid);
            }
        }

        private void AddDestination(string name, PdfObject value)
        {
            var destination = Reader.Resolve(value);
            if (destination is PdfDictionary dictionary)
                destination = Reader.Resolve(dictionary.Get("D"));
            if (destination is PdfArray array && !_destinations!.ContainsKey(name))
                _destinations[name] = array;
        }
    }
}
