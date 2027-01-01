using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PdfLib.Exception;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Form
{
    /// <summary>
    /// Fills the form of an existing document. The changes are appended, so the original bytes stay as they
    /// are. Fields are named by their full name ("parent.child").
    /// </summary>
    /// <remarks>
    /// Text fields, combo boxes and list boxes are drawn with their new value. Where that is not possible, for
    /// example for characters that the standard fonts do not have, the reader is asked to draw the field. An XFA
    /// form is removed, because readers would show its old data. Encrypted and damaged files are refused.
    /// </remarks>
    /// <example>
    /// <code>
    /// FormFiller.FromFile("form.pdf")
    ///     .SetFieldValue("name", "Alice")
    ///     .SetFieldValue("agree", true)
    ///     .Save("filled.pdf");
    /// </code>
    /// </example>
    public sealed class FormFiller
    {
        private readonly byte[] _content;
        private readonly FieldTree _tree;
        private readonly Dictionary<string, object?> _values = new Dictionary<string, object?>();

        /// <summary>Opens a document. The array must not be changed afterwards.</summary>
        public FormFiller(byte[] content)
        {
            _content = content;
            _tree = CreateTree(new IncrementalWriter(content));
        }

        /// <summary>Opens a file.</summary>
        public static FormFiller FromFile(string path) => new FormFiller(File.ReadAllBytes(path));

        /// <summary>Gets whether there are fields.</summary>
        public bool HasForm => _tree.Fields.Count > 0;

        /// <summary>Gets the full names of all fields.</summary>
        public IReadOnlyList<string> FieldNames => _tree.Fields.Select(item => item.Name).Distinct().ToList();

        /// <summary>
        /// Gets the values in the document: a string, an array of strings for several selected options, or null.
        /// For check boxes and radio buttons it is the name of the state, which is "Off" if nothing is selected.
        /// </summary>
        public IReadOnlyDictionary<string, object?> GetFieldValues()
        {
            var values = new Dictionary<string, object?>();
            foreach (var field in _tree.Fields)
                values[field.Name] = _tree.GetValue(field);
            return values;
        }

        /// <summary>Gets the values that can be chosen for a field: its options, or the states of its buttons.</summary>
        public IReadOnlyList<string> GetOptions(string name)
        {
            var fields = _tree.Fields.Where(field => field.Name == name).ToList();
            if (fields.Count == 0)
                throw FormException.FieldNotFound(name);
            return fields.SelectMany(field => _tree.GetFieldType(field) == "Btn"
                ? field.Widgets.SelectMany(widget => _tree.GetOnStates(widget.Dictionary))
                : _tree.GetOptions(field).Select(option => option.Value)).Distinct().ToList();
        }

        /// <summary>Sets a value. Null removes it.</summary>
        /// <param name="name">Full name of the field</param>
        /// <param name="value">
        /// A text or number for text fields; true, false or a state for check boxes; the value for radio buttons;
        /// the value or the text of an option for lists, or several of them
        /// </param>
        public FormFiller SetFieldValue(string name, object? value)
        {
            _values[name ?? throw new ArgumentNullException(nameof(name))] = value;
            return this;
        }

        /// <summary>Sets several values.</summary>
        public FormFiller SetFieldValues(IEnumerable<KeyValuePair<string, object?>> values)
        {
            foreach (var item in values)
                SetFieldValue(item.Key, item.Value);
            return this;
        }

        /// <summary>Gets the document with the new values.</summary>
        public byte[] Fill()
        {
            if (!HasForm)
                throw FormException.FormNotFound();
            return _values.Count == 0 ? (byte[])_content.Clone() : new Update(_content).Run(_values);
        }

        /// <summary>Fills the form and writes the document to a file.</summary>
        public void Save(string path) => File.WriteAllBytes(path, Fill());

        internal static FieldTree CreateTree(IncrementalWriter writer) =>
            new FieldTree(writer.Reader.Resolve, writer.Reader.GetCatalog().Get("AcroForm"));

        /// <summary>Changes the form dictionary, which can be a part of the catalog.</summary>
        internal static void UpdateForm(IncrementalWriter writer, PdfDictionary? form)
        {
            var catalog = new PdfDictionary((PdfDictionary)writer.GetObject(writer.Root)!);
            if (form != null && catalog.Get("AcroForm") is PdfReference reference)
            {
                writer.UpdateObject(reference, form);
                return;
            }

            if (form == null)
                catalog.Remove("AcroForm");
            else
                catalog.Set("AcroForm", form);
            writer.UpdateObject(writer.Root, catalog);
        }

        private sealed class Update
        {
            private readonly IncrementalWriter _writer;
            private readonly FieldTree _tree;
            private readonly FieldAppearance _appearance;
            private readonly Dictionary<int, PdfDictionary> _edited = new Dictionary<int, PdfDictionary>();
            private bool _needsAppearances;

            public Update(byte[] content)
            {
                _writer = new IncrementalWriter(content);
                _tree = CreateTree(_writer);
                _appearance = new FieldAppearance(_tree);
            }

            public byte[] Run(Dictionary<string, object?> values)
            {
                var fields = _tree.Fields.ToLookup(field => field.Name);
                foreach (var item in values)
                {
                    if (!fields.Contains(item.Key))
                        throw FormException.FieldNotFound(item.Key);
                    foreach (var field in fields[item.Key])
                        SetValue(field, item.Value);
                }

                if (_needsAppearances || _tree.Form!.Has("XFA"))
                {
                    var form = new PdfDictionary(_tree.Form!);
                    form.Remove("XFA");
                    if (_needsAppearances)
                        form.Set("NeedAppearances", PdfBoolean.True);
                    UpdateForm(_writer, form);
                }

                return _writer.ToArray();
            }

            private void SetValue(FieldNode field, object? value)
            {
                var flags = _tree.GetFlags(field);
                switch (_tree.GetFieldType(field))
                {
                    case "Tx":
                        SetText(field, value);
                        break;
                    case "Ch":
                        SetChoice(field, value, flags);
                        break;
                    case "Btn" when (flags & FieldFlags.Pushbutton) == 0:
                        SetButton(field, value, (flags & FieldFlags.Radio) != 0);
                        break;
                    default:
                        throw FormException.InvalidValue(field.Name, "fields of this type cannot be filled");
                }
            }

            private void SetText(FieldNode field, object? value)
            {
                var text = value == null ? null : ToText(field, value);
                var maxLength = _tree.GetInt(field, "MaxLen");
                if (text != null && maxLength > 0 && new StringInfo(text).LengthInTextElements > maxLength)
                    throw FormException.InvalidValue(field.Name, $"longer than {maxLength} characters");

                var dictionary = Edit(field, field.Field);
                if (text == null)
                    dictionary.Remove("V");
                else
                    dictionary.Set("V", PdfString.FromText(text));
                dictionary.Remove("RV"); // The formatted text would show the old value.
                Redraw(field, widget => _appearance.Build(field, widget, text ?? ""));
            }

            private void SetChoice(FieldNode field, object? value, FieldFlags flags)
            {
                var isCombo = (flags & FieldFlags.Combo) != 0;
                var selected = value == null ? new List<object?>()
                    : value is IEnumerable list && !(value is string) ? list.Cast<object?>().ToList()
                    : new List<object?> { value };
                if (selected.Count > 1 && (isCombo || (flags & FieldFlags.MultiSelect) == 0))
                    throw FormException.InvalidValue(field.Name, "only one option can be selected");

                var options = _tree.GetOptions(field);
                var values = new List<string>();
                var displays = new List<string>();
                var indexes = new SortedSet<int>();
                foreach (var item in selected)
                {
                    var text = ToText(field, item);
                    var index = options.FindIndex(option => option.Value == text);
                    if (index < 0)
                        index = options.FindIndex(option => option.Display == text);
                    if (index < 0 && options.Count > 0 && !(isCombo && (flags & FieldFlags.Edit) != 0))
                        throw FormException.InvalidValue(field.Name, $"\"{text}\" is not one of the options");
                    values.Add(index < 0 ? text : options[index].Value);
                    displays.Add(index < 0 ? text : options[index].Display);
                    if (index >= 0)
                        indexes.Add(index);
                }

                var dictionary = Edit(field, field.Field);
                if (values.Count == 0)
                    dictionary.Remove("V");
                else if (values.Count == 1)
                    dictionary.Set("V", PdfString.FromText(values[0]));
                else
                    dictionary.Set("V", new PdfArray(values.Select(PdfString.FromText)));

                // Readers prefer the indexes over the value, so they must agree.
                if (indexes.Count > 0 && !isCombo)
                    dictionary.Set("I", new PdfArray(indexes.Select(index => PdfNumber.Int(index))));
                else
                    dictionary.Remove("I");
                Redraw(field, widget => isCombo
                    ? _appearance.Build(field, widget, displays.FirstOrDefault() ?? "")
                    : _appearance.BuildList(field, widget, values));
            }

            private void SetButton(FieldNode field, object? value, bool isRadio)
            {
                var state = FindState(field, value, isRadio);
                Edit(field, field.Field).Set("V", PdfName.Create(state));
                foreach (var widget in field.Widgets)
                {
                    var states = _tree.GetOnStates(widget.Dictionary);
                    var hasState = states.Count == 0 ? !isRadio : states.Contains(state);
                    var dictionary = Edit(field, widget);
                    dictionary.Set("AS", PdfName.Create(hasState ? state : "Off"));
                    if (states.Count == 0)
                        DropAppearance(dictionary); // One picture cannot show the new state.
                }
            }

            private string FindState(FieldNode field, object? value, bool isRadio)
            {
                var isOn = value is bool flag ? flag : (bool?)null;
                var text = isOn != null || value == null ? null : ToText(field, value);
                if (value == null || isOn == false || text == "" || text == "Off")
                    return "Off";

                var states = field.Widgets.Select(widget => _tree.GetOnStates(widget.Dictionary)).ToList();
                if (text != null && states.Any(names => names.Contains(text)))
                    return text;

                // States can be numbered, with the real values listed in Opt.
                var exports = _tree.GetItems(field.Get("Opt")).Select(_tree.Resolve).ToList();
                var index = text == null ? -1 : exports.FindIndex(item => (item as PdfString)?.GetTextValue() == text);
                if (index >= 0 && index < states.Count && states[index].Count > 0)
                    return states[index][0];

                if (!isRadio && (isOn == true || text == "1" || text == "true" || text == "Yes" || text == "On"))
                    return states.FirstOrDefault(names => names.Count > 0)?[0] ?? "Yes";
                if (!isRadio && (text == "0" || text == "false"))
                    return "Off";
                throw FormException.InvalidValue(field.Name, "no button has this value");
            }

            private void Redraw(FieldNode field, Func<PdfDictionary, PdfStream?> draw)
            {
                foreach (var widget in field.Widgets)
                {
                    var dictionary = Edit(field, widget);
                    if (draw(widget.Dictionary) is { } appearance)
                        dictionary.Set("AP", new PdfDictionary().Set("N", _writer.AddObject(appearance)));
                    else
                        DropAppearance(dictionary);
                }
            }

            private void DropAppearance(PdfDictionary widget)
            {
                widget.Remove("AP");
                _needsAppearances = true;
            }

            private PdfDictionary Edit(FieldNode field, FieldWidget part)
            {
                if (part.Reference == null)
                    throw FormException.InvalidValue(field.Name, "the field is not an object of its own");
                if (!_edited.TryGetValue(part.Reference.ObjectNumber, out var copy))
                {
                    _edited[part.Reference.ObjectNumber] = copy = new PdfDictionary(part.Dictionary);
                    _writer.UpdateObject(part.Reference, copy);
                }

                return copy;
            }

            private static string ToText(FieldNode field, object? value)
            {
                return value is string || value is char || value is IFormattable
                    ? Convert.ToString(value, CultureInfo.InvariantCulture)!
                    : throw FormException.InvalidValue(field.Name, "expected a text, got " + (value?.GetType().Name ?? "null"));
            }
        }
    }
}
