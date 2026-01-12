using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Parser.Objects;

namespace PdfLib.Page
{
    /// <summary>
    /// Manages a collection of PDF pages (page tree).
    /// </summary>
    public sealed class PageCollection : IList<Page>, IReadOnlyList<Page>
    {
        private readonly List<Page> _pages;

        /// <summary>
        /// Creates an empty page collection.
        /// </summary>
        public PageCollection()
        {
            _pages = new List<Page>();
        }

        /// <summary>
        /// Creates a page collection from existing pages.
        /// </summary>
        public PageCollection(IEnumerable<Page> pages)
        {
            _pages = new List<Page>(pages);
        }

        /// <summary>
        /// Gets or sets the page at the specified index.
        /// </summary>
        public Page this[int index]
        {
            get => _pages[index];
            set => _pages[index] = value;
        }

        /// <summary>
        /// Gets the number of pages in the collection.
        /// </summary>
        public int Count => _pages.Count;

        /// <summary>
        /// Gets whether the collection is read-only.
        /// </summary>
        public bool IsReadOnly => false;

        /// <summary>
        /// Adds a page to the collection.
        /// </summary>
        public PageCollection Add(Page page)
        {
            _pages.Add(page);
            return this;
        }

        /// <summary>
        /// Adds a page to the collection (ICollection interface).
        /// </summary>
        void ICollection<Page>.Add(Page page)
        {
            _pages.Add(page);
        }

        /// <summary>
        /// Inserts a page at a specific index.
        /// </summary>
        public PageCollection InsertAt(int index, Page page)
        {
            _pages.Insert(index, page);
            return this;
        }

        /// <summary>
        /// Inserts a page at a specific index (IList interface).
        /// </summary>
        void IList<Page>.Insert(int index, Page page)
        {
            _pages.Insert(index, page);
        }

        /// <summary>
        /// Removes a page at a specific index.
        /// </summary>
        public PageCollection RemoveAt(int index)
        {
            if (index >= 0 && index < _pages.Count)
            {
                _pages.RemoveAt(index);
            }
            return this;
        }

        /// <summary>
        /// Removes a page at a specific index (IList interface).
        /// </summary>
        void IList<Page>.RemoveAt(int index)
        {
            _pages.RemoveAt(index);
        }

        /// <summary>
        /// Gets a page by index.
        /// </summary>
        public Page? Get(int index)
        {
            if (index >= 0 && index < _pages.Count)
                return _pages[index];
            return null;
        }

        /// <summary>
        /// Gets the first page.
        /// </summary>
        public Page? First()
        {
            return _pages.Count > 0 ? _pages[0] : null;
        }

        /// <summary>
        /// Gets the last page.
        /// </summary>
        public Page? Last()
        {
            return _pages.Count > 0 ? _pages[_pages.Count - 1] : null;
        }

        /// <summary>
        /// Gets all pages as an array.
        /// </summary>
        public Page[] All()
        {
            return _pages.ToArray();
        }

        /// <summary>
        /// Checks if the collection is empty.
        /// </summary>
        public bool IsEmpty => _pages.Count == 0;

        /// <summary>
        /// Moves a page from one position to another.
        /// </summary>
        public PageCollection Move(int from, int to)
        {
            if (from < 0 || from >= _pages.Count)
                return this;

            var page = _pages[from];
            _pages.RemoveAt(from);

            if (to > _pages.Count)
                to = _pages.Count;
            if (to < 0)
                to = 0;

            _pages.Insert(to, page);
            return this;
        }

        /// <summary>
        /// Reverses the page order.
        /// </summary>
        public PageCollection Reverse()
        {
            _pages.Reverse();
            return this;
        }

        /// <summary>
        /// Extracts a range of pages into a new collection.
        /// </summary>
        public PageCollection Slice(int start, int? length = null)
        {
            var actualLength = length ?? (_pages.Count - start);
            if (start < 0) start = 0;
            if (start >= _pages.Count) return new PageCollection();
            if (start + actualLength > _pages.Count)
                actualLength = _pages.Count - start;

            var sliced = _pages.GetRange(start, actualLength);
            return new PageCollection(sliced);
        }

        /// <summary>
        /// Extracts specific page numbers into a new collection.
        /// </summary>
        public PageCollection Extract(params int[] pageNumbers)
        {
            var collection = new PageCollection();
            foreach (var pageNum in pageNumbers)
            {
                var page = Get(pageNum);
                if (page != null)
                {
                    collection.Add(page);
                }
            }
            return collection;
        }

        /// <summary>
        /// Extracts odd pages (1st, 3rd, 5th...) into a new collection.
        /// </summary>
        public PageCollection OddPages()
        {
            var collection = new PageCollection();
            for (int i = 0; i < _pages.Count; i++)
            {
                if (i % 2 == 0) // 0-indexed, so 0 is 1st page
                {
                    collection.Add(_pages[i]);
                }
            }
            return collection;
        }

        /// <summary>
        /// Extracts even pages (2nd, 4th, 6th...) into a new collection.
        /// </summary>
        public PageCollection EvenPages()
        {
            var collection = new PageCollection();
            for (int i = 0; i < _pages.Count; i++)
            {
                if (i % 2 == 1) // 0-indexed, so 1 is 2nd page
                {
                    collection.Add(_pages[i]);
                }
            }
            return collection;
        }

        /// <summary>
        /// Appends another collection.
        /// </summary>
        public PageCollection Append(PageCollection other)
        {
            foreach (var page in other._pages)
            {
                _pages.Add(page);
            }
            return this;
        }

        /// <summary>
        /// Prepends another collection.
        /// </summary>
        public PageCollection Prepend(PageCollection other)
        {
            _pages.InsertRange(0, other._pages);
            return this;
        }

        /// <summary>
        /// Applies a rotation to all pages.
        /// </summary>
        public PageCollection RotateAll(int degrees)
        {
            foreach (var page in _pages)
            {
                page.SetRotation(page.Rotation + degrees);
            }
            return this;
        }

        /// <summary>
        /// Creates a Pages dictionary for the page tree.
        /// </summary>
        public PdfDictionary ToPagesDict(PdfReference[] pageRefs)
        {
            var dict = new PdfDictionary();
            dict.Set("Type", PdfName.Create("Pages"));
            dict.Set("Kids", new PdfArray(pageRefs));
            dict.Set("Count", PdfNumber.Int(pageRefs.Length));
            return dict;
        }

        /// <summary>
        /// Clears all pages from the collection.
        /// </summary>
        public void Clear()
        {
            _pages.Clear();
        }

        /// <summary>
        /// Determines whether the collection contains a specific page.
        /// </summary>
        public bool Contains(Page page)
        {
            return _pages.Contains(page);
        }

        /// <summary>
        /// Copies the pages to an array.
        /// </summary>
        public void CopyTo(Page[] array, int arrayIndex)
        {
            _pages.CopyTo(array, arrayIndex);
        }

        /// <summary>
        /// Removes the first occurrence of a specific page.
        /// </summary>
        public bool Remove(Page page)
        {
            return _pages.Remove(page);
        }

        /// <summary>
        /// Determines the index of a specific page.
        /// </summary>
        public int IndexOf(Page page)
        {
            return _pages.IndexOf(page);
        }

        /// <summary>
        /// Returns an enumerator that iterates through the pages.
        /// </summary>
        public IEnumerator<Page> GetEnumerator()
        {
            return _pages.GetEnumerator();
        }

        /// <summary>
        /// Returns an enumerator that iterates through the pages.
        /// </summary>
        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
