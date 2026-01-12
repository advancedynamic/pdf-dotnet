using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PdfLib.Parser.Objects
{
    /// <summary>
    /// Represents a PDF dictionary object.
    /// Dictionaries are associative tables with names as keys and any PDF objects as values.
    /// </summary>
    public class PdfDictionary : PdfObject, IDictionary<string, PdfObject>
    {
        private readonly Dictionary<string, PdfObject> _entries;

        /// <summary>
        /// Creates an empty PDF dictionary.
        /// </summary>
        public PdfDictionary()
        {
            _entries = new Dictionary<string, PdfObject>();
        }

        /// <summary>
        /// Creates a PDF dictionary with initial entries.
        /// </summary>
        public PdfDictionary(IDictionary<string, PdfObject> entries)
        {
            _entries = new Dictionary<string, PdfObject>(entries);
        }

        /// <inheritdoc />
        public override string TypeName => "dictionary";

        /// <inheritdoc />
        public override string ToPdfString()
        {
            var sb = new StringBuilder();
            sb.Append("<<");

            foreach (var entry in _entries)
            {
                sb.Append('/');
                sb.Append(entry.Key);
                sb.Append(' ');
                sb.Append(entry.Value.ToPdfString());
                sb.Append(' ');
            }

            sb.Append(">>");
            return sb.ToString();
        }

        /// <inheritdoc />
        public override object GetValue()
        {
            return _entries.ToDictionary(x => x.Key, x => x.Value.GetValue());
        }

        /// <summary>
        /// Gets the number of entries in the dictionary.
        /// </summary>
        public int Count => _entries.Count;

        /// <summary>
        /// Gets whether the dictionary is read-only.
        /// </summary>
        public bool IsReadOnly => false;

        /// <summary>
        /// Gets the keys in the dictionary.
        /// </summary>
        public ICollection<string> Keys => _entries.Keys;

        /// <summary>
        /// Gets the values in the dictionary.
        /// </summary>
        public ICollection<PdfObject> Values => _entries.Values;

        /// <summary>
        /// Gets or sets an entry by key.
        /// </summary>
        public PdfObject this[string key]
        {
            get => _entries.TryGetValue(key, out var value) ? value : PdfNull.Instance;
            set => _entries[key] = value;
        }

        /// <summary>
        /// Sets an entry (fluent interface).
        /// </summary>
        public PdfDictionary Set(string key, PdfObject value)
        {
            _entries[key] = value;
            return this;
        }

        /// <summary>
        /// Sets an entry with a PdfName key.
        /// </summary>
        public PdfDictionary Set(PdfName key, PdfObject value)
        {
            _entries[key.Value] = value;
            return this;
        }

        /// <summary>
        /// Gets an entry.
        /// </summary>
        public PdfObject? Get(string key)
        {
            return _entries.TryGetValue(key, out var value) ? value : null;
        }

        /// <summary>
        /// Gets an entry with a PdfName key.
        /// </summary>
        public PdfObject? Get(PdfName key)
        {
            return Get(key.Value);
        }

        /// <summary>
        /// Adds an entry.
        /// </summary>
        public void Add(string key, PdfObject value) => _entries.Add(key, value);

        /// <summary>
        /// Adds an entry.
        /// </summary>
        public void Add(KeyValuePair<string, PdfObject> item) => _entries.Add(item.Key, item.Value);

        /// <summary>
        /// Clears all entries.
        /// </summary>
        public void Clear() => _entries.Clear();

        /// <summary>
        /// Checks if the dictionary contains an entry.
        /// </summary>
        public bool Contains(KeyValuePair<string, PdfObject> item)
            => _entries.TryGetValue(item.Key, out var value) && value == item.Value;

        /// <summary>
        /// Checks if the dictionary contains a key.
        /// </summary>
        public bool ContainsKey(string key) => _entries.ContainsKey(key);

        /// <summary>
        /// Checks if the dictionary has an entry.
        /// </summary>
        public bool Has(string key) => _entries.ContainsKey(key);

        /// <summary>
        /// Copies entries to an array.
        /// </summary>
        public void CopyTo(KeyValuePair<string, PdfObject>[] array, int arrayIndex)
        {
            ((ICollection<KeyValuePair<string, PdfObject>>)_entries).CopyTo(array, arrayIndex);
        }

        /// <summary>
        /// Removes an entry.
        /// </summary>
        public bool Remove(string key) => _entries.Remove(key);

        /// <summary>
        /// Removes an entry.
        /// </summary>
        public bool Remove(KeyValuePair<string, PdfObject> item) => _entries.Remove(item.Key);

        /// <summary>
        /// Tries to get an entry.
        /// </summary>
        public bool TryGetValue(string key, out PdfObject value)
        {
            var result = _entries.TryGetValue(key, out var v);
            value = v ?? PdfNull.Instance;
            return result;
        }

        /// <summary>
        /// Gets the enumerator.
        /// </summary>
        public IEnumerator<KeyValuePair<string, PdfObject>> GetEnumerator() => _entries.GetEnumerator();

        /// <summary>
        /// Gets the enumerator.
        /// </summary>
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        // Type-safe getters

        /// <summary>
        /// Gets an entry as a specific type.
        /// </summary>
        public T? GetAs<T>(string key) where T : PdfObject
        {
            return Get(key) as T;
        }

        /// <summary>
        /// Gets a number value.
        /// </summary>
        public double? GetNumber(string key)
        {
            return GetAs<PdfNumber>(key)?.Value;
        }

        /// <summary>
        /// Gets an integer value.
        /// </summary>
        public int? GetInt(string key)
        {
            return GetAs<PdfNumber>(key)?.IntValue;
        }

        /// <summary>
        /// Gets a boolean value.
        /// </summary>
        public bool? GetBool(string key)
        {
            return GetAs<PdfBoolean>(key)?.Value;
        }

        /// <summary>
        /// Gets a boolean value (alias for GetBool).
        /// </summary>
        public bool? GetBoolean(string key)
        {
            return GetBool(key);
        }

        /// <summary>
        /// Gets a string value.
        /// </summary>
        public string? GetString(string key)
        {
            return GetAs<PdfString>(key)?.Value;
        }

        /// <summary>
        /// Gets a name value.
        /// </summary>
        public string? GetName(string key)
        {
            return GetAs<PdfName>(key)?.Value;
        }

        /// <summary>
        /// Gets an array.
        /// </summary>
        public PdfArray? GetArray(string key)
        {
            return GetAs<PdfArray>(key);
        }

        /// <summary>
        /// Gets a dictionary.
        /// </summary>
        public PdfDictionary? GetDictionary(string key)
        {
            return GetAs<PdfDictionary>(key);
        }

        /// <summary>
        /// Gets a reference.
        /// </summary>
        public PdfReference? GetReference(string key)
        {
            return GetAs<PdfReference>(key);
        }

        /// <summary>
        /// Gets the /Type name value.
        /// </summary>
        public string? GetTypeName()
        {
            return GetName("Type");
        }

        /// <summary>
        /// Gets the /Subtype name value.
        /// </summary>
        public string? GetSubtypeName()
        {
            return GetName("Subtype");
        }

        /// <summary>
        /// Merges another dictionary into this one.
        /// </summary>
        public PdfDictionary Merge(PdfDictionary other)
        {
            foreach (var entry in other)
            {
                _entries[entry.Key] = entry.Value;
            }
            return this;
        }
    }
}
