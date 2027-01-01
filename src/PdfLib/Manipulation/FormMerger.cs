using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Form;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// Combines the forms of several documents. Fields with the same name would share one value, so a field
    /// whose name is taken is renamed. So are fonts that clash, with the default appearances that use them.
    /// </summary>
    internal sealed class FormMerger
    {
        private const int MaxCompareDepth = 12;
        private const int MaxComparedObjects = 20000;

        private readonly PdfWriter _writer;
        private readonly HashSet<string> _names = new HashSet<string>();
        private readonly PdfArray _fields = new PdfArray();
        private readonly PdfArray _order = new PdfArray();
        private readonly Dictionary<string, PdfDictionary> _resources = new Dictionary<string, PdfDictionary>();
        private readonly SortedDictionary<string, PdfObject> _scripts = new SortedDictionary<string, PdfObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _numbers = new Dictionary<string, int>();
        private PdfDictionary? _defaults;
        private bool _needsAppearances;
        private int _compared;

        public FormMerger(PdfWriter writer)
        {
            _writer = writer;
        }

        /// <summary>Adds the fields that are on the copied pages.</summary>
        public void Add(MergeSource source)
        {
            var reader = source.Reader;
            if (!(reader.GetDictionary(reader.GetCatalog().Get("AcroForm")) is { } form))
                return;

            var fields = new List<PdfReference>();
            var known = new HashSet<PdfReference>();
            foreach (var field in reader.GetItems(form.Get("Fields")).OfType<PdfReference>())
            {
                // Fields without a widget, such as hidden totals, are not on any page.
                var copy = source.Copier.GetCopy(field) ?? (source.IsComplete ? source.Copier.Copy(field) as PdfReference : null);
                if (copy != null && Resolve(copy) is PdfDictionary && known.Add(copy))
                    fields.Add(copy);
            }

            if (fields.Count == 0)
                return;

            ClaimNames(fields);
            var defaults = new PdfDictionary();
            foreach (var key in new[] { "DR", "DA", "Q" })
            {
                if (form.Get(key) is { } value)
                    defaults.Set(key, source.Copier.Copy(value));
            }

            var renamed = AddResources(defaults);
            if (_defaults == null)
            {
                _defaults = defaults;
            }
            else
            {
                // The defaults of this form would be lost.
                foreach (var field in fields.Select(Resolve).OfType<PdfDictionary>())
                {
                    foreach (var key in new[] { "DA", "Q" })
                    {
                        if (Resolve(defaults.Get(key)) is { } value && !field.Has(key))
                            field.Set(key, value);
                    }
                }
            }

            UpdateFields(fields, renamed);
            fields.ForEach(_fields.Add);
            foreach (var copy in reader.GetItems(form.Get("CO")).Select(source.Copier.GetCopy).Where(copy => copy != null))
                _order.Add(copy!);

            // Fields can call functions that are defined for the whole document.
            foreach (var (name, value) in source.ReadNames("JavaScript"))
            {
                var unique = _scripts.ContainsKey(name) ? GetFreeName(name, _scripts.ContainsKey) : name;
                if (source.Copier.Copy(value) is { } script && !(script is PdfNull))
                    _scripts[unique] = script;
            }

            _needsAppearances |= (reader.Resolve(form.Get("NeedAppearances")) as PdfBoolean)?.Value ?? false;
        }

        /// <summary>Gets the name tree with the scripts of the forms, or null if there are none.</summary>
        public PdfDictionary? BuildScripts()
        {
            return _scripts.Count == 0 ? null : new PdfDictionary().Set("Names",
                new PdfArray(_scripts.SelectMany(item => new[] { PdfString.Literal(item.Key), item.Value })));
        }

        /// <summary>Gets the combined form, or null if there are no fields.</summary>
        public PdfReference? Build()
        {
            if (_defaults == null)
                return null;
            var resources = new PdfDictionary();
            foreach (var category in _resources)
                resources.Set(category.Key, category.Value);
            var form = new PdfDictionary().Set("Fields", _fields).Set("DR", resources);
            foreach (var key in new[] { "DA", "Q" })
            {
                if (_defaults.Get(key) is { } value)
                    form.Set(key, value);
            }

            if (_order.Count > 0)
                form.Set("CO", _order);
            if (_needsAppearances)
                form.Set("NeedAppearances", PdfBoolean.True);
            return _writer.AddObject(form);
        }

        private void ClaimNames(IEnumerable<PdfReference> fields)
        {
            var claimed = new HashSet<string>();
            foreach (var field in fields.Select(Resolve).OfType<PdfDictionary>())
            {
                if (!(Resolve(field.Get("T")) is PdfString text))
                    continue;
                var name = text.GetTextValue();
                if (_names.Contains(name))
                {
                    name = GetFreeName(name, other => _names.Contains(other) || claimed.Contains(other));
                    field.Set("T", PdfString.FromText(name));
                }

                claimed.Add(name);
            }

            _names.UnionWith(claimed);
        }

        private string GetFreeName(string name, Func<string, bool> isTaken)
        {
            // Goes on with the last number, since a file can have any number of fields with the same name.
            if (!_numbers.TryGetValue(name, out var number))
                number = 1;
            do
                number++;
            while (isTaken(name + "_" + number));
            _numbers[name] = number;
            return name + "_" + number;
        }

        /// <summary>Adds the default resources of a form, and returns the new names of renamed fonts.</summary>
        private Dictionary<string, string> AddResources(PdfDictionary defaults)
        {
            var renamed = new Dictionary<string, string>();
            foreach (var category in Resolve(defaults.Get("DR")) as PdfDictionary ?? new PdfDictionary())
            {
                if (!(Resolve(category.Value) is PdfDictionary entries))
                    continue;
                if (!_resources.TryGetValue(category.Key, out var known))
                    _resources[category.Key] = known = new PdfDictionary();
                foreach (var entry in entries)
                {
                    var name = entry.Key;
                    for (var number = 2; category.Key == "Font" && !IsFree(known, entries, name, entry); number++)
                        name = entry.Key + "x" + number;

                    if (name != entry.Key)
                        renamed[entry.Key] = name;
                    if (!known.Has(name))
                        known.Set(name, entry.Value);
                }
            }

            return renamed;
        }

        /// <summary>Checks that a name is not used yet, or for the same font.</summary>
        private bool IsFree(PdfDictionary known, PdfDictionary entries, string name, KeyValuePair<string, PdfObject> entry)
        {
            if (name != entry.Key && entries.Has(name))
                return false;
            return !(known.Get(name) is { } existing) || IsSame(existing, entry.Value);
        }

        private void UpdateFields(IEnumerable<PdfReference> fields, Dictionary<string, string> renamed)
        {
            var visited = new HashSet<PdfDictionary>();
            var stack = new Stack<(PdfObject Field, bool IsSignature)>(fields.Select(field => ((PdfObject)field, false)));
            while (stack.Count > 0)
            {
                var (value, isSignature) = stack.Pop();
                if (!(Resolve(value) is PdfDictionary field) || !visited.Add(field))
                    continue;
                if (Resolve(field.Get("FT")) is PdfName type)
                    isSignature = type.Value == "Sig";
                if (isSignature)
                    field.Remove("Lock"); // It takes effect with the signature, which is gone.
                if (renamed.Count > 0 && Resolve(field.Get("DA")) is PdfString appearance)
                    field.Set("DA", PdfString.Literal(FieldAppearance.RenameFonts(appearance.Value, renamed)));
                foreach (var kid in Resolve(field.Get("Kids")) as PdfArray ?? new PdfArray())
                    stack.Push((kid, isSignature));
            }
        }

        private bool IsSame(PdfObject left, PdfObject right)
        {
            _compared = 0;
            return IsSame(left, right, 0);
        }

        private bool IsSame(PdfObject? left, PdfObject? right, int depth)
        {
            left = Resolve(left);
            right = Resolve(right);
            if (left == null || right == null || ReferenceEquals(left, right))
                return ReferenceEquals(left, right);
            if (depth > MaxCompareDepth || ++_compared > MaxComparedObjects || left.GetType() != right.GetType())
                return false;
            if (left is PdfDictionary dictionary)
            {
                var other = (PdfDictionary)right;
                return dictionary.Count == other.Count &&
                       dictionary.All(entry => other.Get(entry.Key) is { } value && IsSame(entry.Value, value, depth + 1)) &&
                       (!(left is PdfStream stream) || stream.RawData.SequenceEqual(((PdfStream)right).RawData));
            }

            if (left is PdfArray array)
                return array.Count == ((PdfArray)right).Count && !array.Where((item, i) => !IsSame(item, ((PdfArray)right)[i], depth + 1)).Any();
            return left is PdfString text ? text.Bytes.SequenceEqual(((PdfString)right).Bytes) : left.ToPdfString() == right.ToPdfString();
        }

        private PdfObject? Resolve(PdfObject? value)
        {
            var result = value is PdfReference reference ? _writer.GetObject(reference) : value;
            return result is PdfNull ? null : result;
        }
    }
}
