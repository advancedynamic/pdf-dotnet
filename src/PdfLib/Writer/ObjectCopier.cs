using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Exception;
using PdfLib.Parser;
using PdfLib.Parser.Objects;

namespace PdfLib.Writer
{
    /// <summary>
    /// Copies pages and everything they need from a file into a <see cref="PdfWriter"/>.
    /// Pages that are not selected are never reached through links, annotations or fields.
    /// Use one instance per source file, so that shared objects are copied only once.
    /// </summary>
    internal sealed class ObjectCopier
    {
        private const int MaxDepth = 200;
        private const int MaxReferenceChain = 32;
        private const int MaxRepeatedValues = 2000000;
        private const int RepeatedPageCost = 100;

        // Parent is set anew. The others need parts of the document that are not copied.
        private static readonly HashSet<string> DroppedPageKeys =
            new HashSet<string> { "Type", "Parent", "StructParents", "B", "Annots" };

        private readonly DocumentReader _source;
        private readonly PdfWriter _target;
        private readonly Dictionary<PdfReference, PdfReference?> _mapping = new Dictionary<PdfReference, PdfReference?>();
        private readonly Stack<(PdfReference Target, PdfObject Value)> _queue = new Stack<(PdfReference, PdfObject)>();
        private readonly Dictionary<int, PdfReference> _copiedPages = new Dictionary<int, PdfReference>();
        private readonly Dictionary<PdfObject, PdfReference> _inherited = new Dictionary<PdfObject, PdfReference>();
        private readonly List<(PdfDictionary Field, IReadOnlyList<PdfObject> Kids)> _fields =
            new List<(PdfDictionary, IReadOnlyList<PdfObject>)>();
        private readonly Dictionary<int, HashSet<int>> _annotationPages = new Dictionary<int, HashSet<int>>();
        private readonly List<PageNode> _pages;
        private bool _isRepeated;
        private int _repeatedValues;

        public ObjectCopier(DocumentReader source, PdfWriter target)
        {
            if (source.IsEncrypted)
                throw new SecurityException("Pages of encrypted documents cannot be copied.");
            _source = source;
            _target = target;
            _pages = PageTree.Collect(source);
            foreach (var page in _pages)
            {
                foreach (var annotation in source.GetItems(page.Dictionary.Get("Annots")).OfType<PdfReference>())
                {
                    if (!_annotationPages.TryGetValue(annotation.ObjectNumber, out var numbers))
                        _annotationPages[annotation.ObjectNumber] = numbers = new HashSet<int>();
                    numbers.Add(page.Reference?.ObjectNumber ?? 0);
                }
            }
        }

        public int PageCount => _pages.Count;

        /// <summary>Copies pages by their 0-based index and gives them a new parent.</summary>
        public List<PdfReference> CopyPages(IEnumerable<int> indexes, PdfReference parent)
        {
            // Number all pages first, so that links between them can be mapped.
            var selected = new List<(PageNode Page, PdfReference Target, bool IsRepeated)>();
            foreach (var index in indexes)
            {
                var page = _pages[index];
                var target = _target.ReserveObject();
                var number = page.Reference?.ObjectNumber ?? 0;
                var isRepeated = number > 0 && _copiedPages.ContainsKey(number);
                if (number > 0 && !isRepeated)
                    _copiedPages[number] = target;
                selected.Add((page, target, isRepeated));
            }

            // Objects left out earlier may belong to pages that are copied now.
            foreach (var key in _mapping.Where(item => item.Value is null).Select(item => item.Key).ToList())
                _mapping.Remove(key);

            foreach (var item in selected)
            {
                _isRepeated = item.IsRepeated;
                _target.SetObject(item.Target, CopyPage(item.Page, item.Target, parent, item.IsRepeated));
            }

            _isRepeated = false;
            ProcessQueue();
            return selected.Select(item => item.Target).ToList();
        }

        private void ProcessQueue()
        {
            while (_queue.Count > 0)
            {
                var (target, value) = _queue.Pop();
                _target.SetObject(target, CopyValue(value, 0));
            }

            foreach (var (field, kids) in _fields)
            {
                // Only the kids that were copied with their pages.
                var copies = kids.OfType<PdfReference>()
                    .Select(kid => _mapping.TryGetValue(kid, out var copy) ? copy : null)
                    .Where(copy => !(copy is null));
                field.Set("Kids", new PdfArray(copies!));
            }

            _fields.Clear();
        }

        private PdfReference? MapReference(PdfReference reference)
        {
            if (_mapping.TryGetValue(reference, out var known))
                return known;

            // An indirect object can be a reference itself.
            var last = reference;
            PdfObject? value = reference;
            for (var i = 0; value is PdfReference next; i++)
            {
                if (i == MaxReferenceChain)
                    return _mapping[reference] = null;
                last = next;
                value = _source.ResolveOnce(next);
            }

            if (last != reference)
                return _mapping[reference] = MapReference(last);
            if (_copiedPages.TryGetValue(reference.ObjectNumber, out var page))
                return _mapping[reference] = page;
            if (value == null || value is PdfNull || IsOutsideSelection(reference.ObjectNumber, value))
                return _mapping[reference] = null;

            var target = _target.ReserveObject();
            _mapping[reference] = target;
            _queue.Push((target, value));
            return target;
        }

        private bool IsOutsideSelection(int number, PdfObject value)
        {
            if (!(value is PdfDictionary dictionary))
                return false;
            var type = _source.GetName(dictionary.Get("Type"));
            if (type == "Page" || type == "Pages" || type == "Catalog")
                return true;
            return _annotationPages.TryGetValue(number, out var pages) && !pages.Any(_copiedPages.ContainsKey);
        }

        private PdfObject CopyValue(PdfObject value, int depth)
        {
            if (depth > MaxDepth)
                throw new WriterException("Objects are nested too deeply to copy them");
            // A small file can list the same large page any number of times.
            if (_isRepeated)
                CountRepeated(1);
            switch (value)
            {
                case PdfReference reference:
                    return MapReference(reference) ?? (PdfObject)PdfNull.Instance;
                case PdfArray array:
                    return new PdfArray(array.Select(item => CopyValue(item, depth + 1)));
                case StreamSlice slice:
                    // The data is taken over as it is, without decoding it.
                    return new PdfStream(CopyDictionary(slice, depth), ((PdfStream)_source.Detach(slice)!).RawData, true);
                case PdfDictionary dictionary:
                    return CopyDictionary(dictionary, depth);
                default:
                    return value;
            }
        }

        private void CountRepeated(int cost)
        {
            _repeatedValues += cost;
            if (_repeatedValues > MaxRepeatedValues)
                throw new WriterException("The same pages are repeated too often");
        }

        private PdfDictionary CopyDictionary(PdfDictionary source, int depth)
        {
            var copy = new PdfDictionary();
            var isField = source.Has("T") || source.Has("FT");
            foreach (var entry in source)
            {
                if (entry.Key == "Kids" && isField)
                {
                    // Following the kids would reach the fields of all other pages.
                    _fields.Add((copy, _source.GetItems(entry.Value)));
                    continue;
                }

                if (entry.Key == "Length" && source is StreamSlice)
                    continue; // The writer sets it from the data.
                copy.Set(entry.Key, CopyValue(entry.Value, depth + 1));
            }

            return copy;
        }

        private PdfDictionary CopyPage(PageNode page, PdfReference target, PdfReference parent, bool isRepeated)
        {
            // Every page is an object of its own, even if it has hardly any entries.
            if (isRepeated)
                CountRepeated(RepeatedPageCost);
            var copy = new PdfDictionary();
            copy.Set("Type", PdfName.Create("Page"));
            copy.Set("Parent", parent);
            foreach (var entry in page.Dictionary)
            {
                if (!DroppedPageKeys.Contains(entry.Key))
                    copy.Set(entry.Key, CopyValue(entry.Value, 1));
            }

            foreach (var entry in page.Inherited)
                copy.Set(entry.Key, CopyInherited(entry.Value));

            // Both are required. Letter is what readers assume for a missing MediaBox.
            if (!copy.Has("Resources"))
                copy.Set("Resources", new PdfDictionary());
            if (!copy.Has("MediaBox"))
                copy.Set("MediaBox", PdfArray.FromNumbers(0, 0, 612, 792));

            var annotations = CopyAnnotations(page, target, isRepeated);
            if (annotations.Count > 0)
                copy.Set("Annots", annotations);
            return copy;
        }

        private PdfArray CopyAnnotations(PageNode page, PdfReference target, bool isRepeated)
        {
            var copies = new PdfArray();
            foreach (var annotation in _source.GetItems(page.Dictionary.Get("Annots")))
            {
                if (!isRepeated)
                {
                    var value = CopyValue(annotation, 1);
                    if (!(value is PdfNull))
                        copies.Add(value);
                    continue;
                }

                // An annotation can be on one page only, so a repeated page gets copies of its own.
                var source = _source.GetDictionary(annotation);
                var subtype = source == null ? null : _source.GetName(source.Get("Subtype"));
                if (source == null || subtype == "Widget" || subtype == "Popup")
                    continue;
                var own = new PdfDictionary();
                foreach (var entry in source)
                {
                    if (entry.Key != "P" && entry.Key != "Popup" && entry.Key != "IRT" && entry.Key != "StructParent")
                        own.Set(entry.Key, entry.Value);
                }

                var copy = CopyDictionary(own, 1);
                copy.Set("P", target);
                copies.Add(_target.AddObject(copy));
            }

            return copies;
        }

        private PdfObject CopyInherited(PdfObject value)
        {
            if (!(value is PdfDictionary))
                return CopyValue(value, 1);

            // All pages below a node share its resources.
            if (!_inherited.TryGetValue(value, out var target))
            {
                _inherited[value] = target = _target.ReserveObject();
                _queue.Push((target, value));
            }

            return target;
        }
    }
}
