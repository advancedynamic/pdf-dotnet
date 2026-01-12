using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace PdfLib.Form
{
    /// <summary>
    /// A collection of form fields.
    /// </summary>
    public sealed class FormFieldCollection : IReadOnlyList<FormField>, IEnumerable<FormField>
    {
        private readonly List<FormField> _fields;
        private readonly Dictionary<string, FormField> _fieldsByName;

        /// <summary>
        /// Gets the number of fields.
        /// </summary>
        public int Count => _fields.Count;

        /// <summary>
        /// Gets a field by index.
        /// </summary>
        public FormField this[int index] => _fields[index];

        /// <summary>
        /// Gets a field by name.
        /// </summary>
        public FormField? this[string name] => GetByName(name);

        /// <summary>
        /// Creates a new form field collection.
        /// </summary>
        public FormFieldCollection()
        {
            _fields = new List<FormField>();
            _fieldsByName = new Dictionary<string, FormField>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Adds a field to the collection.
        /// </summary>
        public void Add(FormField field)
        {
            if (field == null)
                throw new ArgumentNullException(nameof(field));

            if (_fieldsByName.ContainsKey(field.Name))
                throw new ArgumentException($"A field with name '{field.Name}' already exists.", nameof(field));

            _fields.Add(field);
            _fieldsByName[field.Name] = field;
        }

        /// <summary>
        /// Removes a field from the collection.
        /// </summary>
        public bool Remove(FormField field)
        {
            if (_fields.Remove(field))
            {
                _fieldsByName.Remove(field.Name);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Removes a field by name.
        /// </summary>
        public bool Remove(string name)
        {
            if (_fieldsByName.TryGetValue(name, out var field))
            {
                _fields.Remove(field);
                _fieldsByName.Remove(name);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Gets a field by name.
        /// </summary>
        public FormField? GetByName(string name)
        {
            return _fieldsByName.TryGetValue(name, out var field) ? field : null;
        }

        /// <summary>
        /// Checks if a field exists by name.
        /// </summary>
        public bool Contains(string name)
        {
            return _fieldsByName.ContainsKey(name);
        }

        /// <summary>
        /// Checks if a field exists.
        /// </summary>
        public bool Contains(FormField field)
        {
            return _fields.Contains(field);
        }

        /// <summary>
        /// Clears all fields.
        /// </summary>
        public void Clear()
        {
            _fields.Clear();
            _fieldsByName.Clear();
        }

        /// <summary>
        /// Gets all field names.
        /// </summary>
        public IEnumerable<string> Names => _fieldsByName.Keys;

        /// <summary>
        /// Gets all text fields.
        /// </summary>
        public IEnumerable<TextField> TextFields => _fields.OfType<TextField>();

        /// <summary>
        /// Gets all checkbox fields.
        /// </summary>
        public IEnumerable<CheckboxField> CheckboxFields => _fields.OfType<CheckboxField>();

        /// <summary>
        /// Gets all radio button groups.
        /// </summary>
        public IEnumerable<RadioButtonGroup> RadioGroups => _fields.OfType<RadioButtonGroup>();

        /// <summary>
        /// Gets all dropdown fields.
        /// </summary>
        public IEnumerable<DropdownField> DropdownFields => _fields.OfType<DropdownField>();

        /// <summary>
        /// Gets all list box fields.
        /// </summary>
        public IEnumerable<ListBoxField> ListBoxFields => _fields.OfType<ListBoxField>();

        /// <summary>
        /// Gets fields on a specific page.
        /// </summary>
        public IEnumerable<FormField> GetFieldsOnPage(int page)
        {
            return _fields.Where(f => f.Page == page);
        }

        /// <summary>
        /// Gets field values as a dictionary.
        /// </summary>
        public Dictionary<string, object?> GetValues()
        {
            return _fields.ToDictionary(f => f.Name, f => f.Value);
        }

        /// <summary>
        /// Sets field values from a dictionary.
        /// </summary>
        public void SetValues(Dictionary<string, object?> values)
        {
            foreach (var kvp in values)
            {
                if (_fieldsByName.TryGetValue(kvp.Key, out var field))
                {
                    field.Value = kvp.Value;
                }
            }
        }

        /// <inheritdoc/>
        public IEnumerator<FormField> GetEnumerator()
        {
            return _fields.GetEnumerator();
        }

        /// <inheritdoc/>
        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
