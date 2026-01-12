using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PdfLib.Parser.Objects
{
    /// <summary>
    /// Represents a PDF array object.
    /// Arrays are one-dimensional collections of objects.
    /// </summary>
    public sealed class PdfArray : PdfObject, IList<PdfObject>
    {
        private readonly List<PdfObject> _items;

        /// <summary>
        /// Creates an empty PDF array.
        /// </summary>
        public PdfArray()
        {
            _items = new List<PdfObject>();
        }

        /// <summary>
        /// Creates a PDF array with initial items.
        /// </summary>
        public PdfArray(IEnumerable<PdfObject> items)
        {
            _items = new List<PdfObject>(items);
        }

        /// <summary>
        /// Creates a PDF array with initial items.
        /// </summary>
        public PdfArray(params PdfObject[] items)
        {
            _items = new List<PdfObject>(items);
        }

        /// <inheritdoc />
        public override string TypeName => "array";

        /// <inheritdoc />
        public override string ToPdfString()
        {
            var sb = new StringBuilder();
            sb.Append('[');

            for (var i = 0; i < _items.Count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(_items[i].ToPdfString());
            }

            sb.Append(']');
            return sb.ToString();
        }

        /// <inheritdoc />
        public override object GetValue() => _items.Select(x => x.GetValue()).ToList();

        /// <summary>
        /// Gets the number of items in the array.
        /// </summary>
        public int Count => _items.Count;

        /// <summary>
        /// Gets whether the array is read-only.
        /// </summary>
        public bool IsReadOnly => false;

        /// <summary>
        /// Gets or sets an item at the specified index.
        /// </summary>
        public PdfObject this[int index]
        {
            get => _items[index];
            set => _items[index] = value;
        }

        /// <summary>
        /// Adds an item to the array.
        /// </summary>
        public void Add(PdfObject item) => _items.Add(item);

        /// <summary>
        /// Adds an item to the array (alias for Add).
        /// </summary>
        public PdfArray Push(PdfObject item)
        {
            _items.Add(item);
            return this;
        }

        /// <summary>
        /// Removes and returns the last item.
        /// </summary>
        public PdfObject? Pop()
        {
            if (_items.Count == 0) return null;
            var item = _items[_items.Count - 1];
            _items.RemoveAt(_items.Count - 1);
            return item;
        }

        /// <summary>
        /// Clears all items from the array.
        /// </summary>
        public void Clear() => _items.Clear();

        /// <summary>
        /// Checks if the array contains an item.
        /// </summary>
        public bool Contains(PdfObject item) => _items.Contains(item);

        /// <summary>
        /// Copies items to an array.
        /// </summary>
        public void CopyTo(PdfObject[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);

        /// <summary>
        /// Gets the index of an item.
        /// </summary>
        public int IndexOf(PdfObject item) => _items.IndexOf(item);

        /// <summary>
        /// Inserts an item at the specified index.
        /// </summary>
        public void Insert(int index, PdfObject item) => _items.Insert(index, item);

        /// <summary>
        /// Removes an item from the array.
        /// </summary>
        public bool Remove(PdfObject item) => _items.Remove(item);

        /// <summary>
        /// Removes an item at the specified index.
        /// </summary>
        public void RemoveAt(int index) => _items.RemoveAt(index);

        /// <summary>
        /// Gets the enumerator.
        /// </summary>
        public IEnumerator<PdfObject> GetEnumerator() => _items.GetEnumerator();

        /// <summary>
        /// Gets the enumerator.
        /// </summary>
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>
        /// Gets an item as a specific type.
        /// </summary>
        public T? GetAs<T>(int index) where T : PdfObject
        {
            if (index < 0 || index >= _items.Count) return null;
            return _items[index] as T;
        }

        /// <summary>
        /// Gets a number value at the specified index.
        /// </summary>
        public double? GetNumber(int index)
        {
            var num = GetAs<PdfNumber>(index);
            return num?.Value;
        }

        /// <summary>
        /// Gets an integer value at the specified index.
        /// </summary>
        public int? GetInt(int index)
        {
            var num = GetAs<PdfNumber>(index);
            return num?.IntValue;
        }

        /// <summary>
        /// Gets a string value at the specified index.
        /// </summary>
        public string? GetString(int index)
        {
            var str = GetAs<PdfString>(index);
            return str?.Value;
        }

        /// <summary>
        /// Gets a name value at the specified index.
        /// </summary>
        public string? GetName(int index)
        {
            var name = GetAs<PdfName>(index);
            return name?.Value;
        }

        /// <summary>
        /// Converts to an array of doubles (for rectangles, matrices, etc.).
        /// </summary>
        public double[] ToDoubleArray()
        {
            return _items
                .OfType<PdfNumber>()
                .Select(n => n.Value)
                .ToArray();
        }

        /// <summary>
        /// Creates a PdfArray from numbers.
        /// </summary>
        public static PdfArray FromNumbers(params double[] values)
        {
            var array = new PdfArray();
            foreach (var value in values)
            {
                array.Add(PdfNumber.Create(value));
            }
            return array;
        }

        /// <summary>
        /// Creates a rectangle array [x1, y1, x2, y2].
        /// </summary>
        public static PdfArray Rectangle(double x1, double y1, double x2, double y2)
        {
            return FromNumbers(x1, y1, x2, y2);
        }
    }
}
