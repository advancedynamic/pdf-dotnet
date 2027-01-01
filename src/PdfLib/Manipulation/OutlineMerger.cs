using System.Collections.Generic;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// Combines the bookmarks of several documents. Those that lead to a page that was not copied are left out,
    /// unless they have others below them.
    /// </summary>
    internal sealed class OutlineMerger
    {
        private const int MaxDepth = 64;

        private readonly PdfWriter _writer;
        private readonly List<Bookmark> _bookmarks = new List<Bookmark>();

        public OutlineMerger(PdfWriter writer)
        {
            _writer = writer;
        }

        public void Add(MergeSource source)
        {
            if (source.Reader.GetDictionary(source.Reader.GetCatalog().Get("Outlines")) is { } outline)
                _bookmarks.AddRange(Read(source, outline, new HashSet<PdfDictionary>(), 0));
        }

        /// <summary>Writes the bookmarks, and returns null if there are none.</summary>
        public PdfReference? Build()
        {
            if (_bookmarks.Count == 0)
                return null;
            var outline = new PdfDictionary().Set("Type", PdfName.Create("Outlines"));
            var reference = _writer.AddObject(outline);
            outline.Set("Count", PdfNumber.Int(Write(_bookmarks, outline, reference)));
            return reference;
        }

        private static List<Bookmark> Read(MergeSource source, PdfDictionary parent, HashSet<PdfDictionary> visited, int depth)
        {
            var reader = source.Reader;
            var result = new List<Bookmark>();
            var item = depth < MaxDepth ? reader.GetDictionary(parent.Get("First")) : null;
            while (item != null && visited.Add(item))
            {
                var children = Read(source, item, visited, depth + 1);
                var target = GetTarget(source, item);
                if (target != null || children.Count > 0)
                {
                    var entries = target ?? new PdfDictionary();
                    entries.Set("Title", item.Get("Title") ?? PdfString.Literal(""));
                    foreach (var key in new[] { "C", "F" })
                    {
                        if (item.Get(key) is { } value)
                            entries.Set(key, value);
                    }

                    var isOpen = reader.Resolve(item.Get("Count")) is PdfNumber count && count.Value > 0;
                    result.Add(new Bookmark((PdfDictionary)source.Copier.Copy(entries), isOpen, children));
                }

                item = reader.GetDictionary(item.Get("Next"));
            }

            return result;
        }

        /// <summary>Gets the entry that says where a bookmark leads, or null if it is of no use in the new document.</summary>
        private static PdfDictionary? GetTarget(MergeSource source, PdfDictionary item)
        {
            var destination = item.Get("Dest");
            if (destination == null && source.Reader.GetDictionary(item.Get("A")) is { } action)
            {
                if (source.Reader.GetName(action.Get("S")) != "GoTo")
                    return source.IsComplete ? new PdfDictionary().Set("A", action) : null;
                destination = action.Get("D");
            }

            if (destination == null)
                return source.IsComplete ? new PdfDictionary() : null;
            return source.GetDestination(destination) is { } target ? new PdfDictionary().Set("Dest", target) : null;
        }

        /// <summary>Writes bookmarks below a parent, and returns how many are visible when it is open.</summary>
        private int Write(List<Bookmark> bookmarks, PdfDictionary parent, PdfReference parentReference)
        {
            var visible = bookmarks.Count;
            PdfDictionary? previous = null;
            PdfReference? previousReference = null;
            foreach (var bookmark in bookmarks)
            {
                var reference = _writer.AddObject(bookmark.Entries);
                bookmark.Entries.Set("Parent", parentReference);
                if (previous == null)
                {
                    parent.Set("First", reference);
                }
                else
                {
                    previous.Set("Next", reference);
                    bookmark.Entries.Set("Prev", previousReference!);
                }

                if (bookmark.Children.Count > 0)
                {
                    var count = Write(bookmark.Children, bookmark.Entries, reference);
                    bookmark.Entries.Set("Count", PdfNumber.Int(bookmark.IsOpen ? count : -count));
                    if (bookmark.IsOpen)
                        visible += count;
                }

                previous = bookmark.Entries;
                previousReference = reference;
            }

            parent.Set("Last", previousReference!);
            return visible;
        }

        private sealed class Bookmark
        {
            public Bookmark(PdfDictionary entries, bool isOpen, List<Bookmark> children)
            {
                Entries = entries;
                IsOpen = isOpen;
                Children = children;
            }

            public PdfDictionary Entries { get; }

            public bool IsOpen { get; }

            public List<Bookmark> Children { get; }
        }
    }
}
