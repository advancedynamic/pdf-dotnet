using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Exception;
using PdfLib.Parser.Objects;

namespace PdfLib.Form
{
    /// <summary>A widget annotation, which shows a field on a page.</summary>
    internal sealed class FieldWidget
    {
        public FieldWidget(PdfReference? reference, PdfDictionary dictionary)
        {
            Reference = reference;
            Dictionary = dictionary;
        }

        /// <summary>Null if the dictionary is a direct object.</summary>
        public PdfReference? Reference { get; }

        public PdfDictionary Dictionary { get; }
    }

    /// <summary>A field without child fields.</summary>
    internal sealed class FieldNode
    {
        private readonly Dictionary<string, PdfObject> _inherited;

        public FieldNode(string name, FieldWidget field, Dictionary<string, PdfObject> inherited, List<FieldWidget> widgets)
        {
            Name = name;
            Field = field;
            _inherited = inherited;
            Widgets = widgets;
        }

        /// <summary>The full name, with those of the parents.</summary>
        public string Name { get; }

        public FieldWidget Field { get; }

        /// <summary>The widgets, or the field itself if it is one with its only widget.</summary>
        public IReadOnlyList<FieldWidget> Widgets { get; }

        /// <summary>Gets an attribute of the field or its parents. The value can be a reference.</summary>
        public PdfObject? Get(string key) =>
            Field.Dictionary.Get(key) ?? (_inherited.TryGetValue(key, out var value) ? value : null);
    }

    /// <summary>
    /// Reads the form of a document. Every dictionary is visited once, so cycles do no harm, and
    /// the entries that lead to parents are not used at all.
    /// </summary>
    internal sealed class FieldTree
    {
        private const int MaxDepth = 200;

        private static readonly string[] Inheritable = { "FT", "Ff", "V", "DV", "DA", "Q", "MaxLen", "Opt" };

        private readonly Func<PdfObject?, PdfObject?> _resolve;

        /// <param name="resolve">Gets the object behind a reference, or null</param>
        /// <param name="form">The form dictionary or a reference to it</param>
        public FieldTree(Func<PdfObject?, PdfObject?> resolve, PdfObject? form)
        {
            _resolve = resolve;
            Form = Resolve(form) as PdfDictionary;
            Fields = ReadFields();
        }

        public PdfDictionary? Form { get; }

        /// <summary>All fields in the order of the document.</summary>
        public IReadOnlyList<FieldNode> Fields { get; }

        public PdfObject? Resolve(PdfObject? value) => _resolve(value) is { } result && !(result is PdfNull) ? result : null;

        public IEnumerable<PdfObject> GetItems(PdfObject? value) => Resolve(value) as PdfArray ?? Enumerable.Empty<PdfObject>();

        /// <summary>Gets the numbers of an array, or none if it has anything else.</summary>
        public double[] GetNumbers(PdfObject? value)
        {
            var items = GetItems(value).Select(Resolve).ToList();
            return items.All(item => item is PdfNumber)
                ? items.Select(item => ((PdfNumber)item!).Value).ToArray()
                : Array.Empty<double>();
        }

        /// <summary>Gets Tx, Btn, Ch or Sig.</summary>
        public string? GetFieldType(FieldNode field) => (Resolve(field.Get("FT")) as PdfName)?.Value;

        public int GetInt(FieldNode field, string key) => (Resolve(field.Get(key)) as PdfNumber)?.IntValue ?? 0;

        public FieldFlags GetFlags(FieldNode field) => (FieldFlags)GetInt(field, "Ff");

        /// <summary>Gets a text, a list of texts, a state of a button, or null.</summary>
        public object? GetValue(FieldNode field, string key = "V")
        {
            switch (Resolve(field.Get(key)))
            {
                case PdfString text:
                    return text.GetTextValue();
                case PdfName name:
                    return name.Value;
                case PdfArray array:
                    return array.Select(Resolve).OfType<PdfString>().Select(item => item.GetTextValue()).ToArray();
                default:
                    return null;
            }
        }

        /// <summary>Gets the options of a choice field: the values, and the texts to show for them.</summary>
        public List<(string Value, string Display)> GetOptions(FieldNode field)
        {
            var options = new List<(string, string)>();
            foreach (var entry in GetItems(field.Get("Opt")).Select(Resolve))
            {
                var pair = entry as PdfArray;
                var value = pair == null ? entry : pair.Count > 0 ? Resolve(pair[0]) : null;
                var display = pair == null ? entry : pair.Count > 1 ? Resolve(pair[1]) : null;
                if (value is PdfString valueText && display is PdfString displayText)
                    options.Add((valueText.GetTextValue(), displayText.GetTextValue()));
            }

            return options;
        }

        /// <summary>Gets the normal appearance: a stream, or a dictionary with one for each state.</summary>
        public PdfDictionary? GetAppearance(PdfDictionary widget) =>
            Resolve((Resolve(widget.Get("AP")) as PdfDictionary)?.Get("N")) as PdfDictionary;

        /// <summary>Checks for an appearance. Those of the reader are not <see cref="PdfStream"/> yet.</summary>
        public static bool IsStream(PdfObject? value) => value is PdfStream || value is Parser.StreamSlice;

        /// <summary>Gets the states of a check box or radio button other than "Off".</summary>
        public List<string> GetOnStates(PdfDictionary widget)
        {
            var states = GetAppearance(widget);
            return states == null || IsStream(states) ? new List<string>() : states.Keys.Where(key => key != "Off").ToList();
        }

        private List<FieldNode> ReadFields()
        {
            var fields = new List<FieldNode>();
            var visited = new HashSet<PdfDictionary>();
            var stack = new Stack<(FieldWidget Field, string? Parent, Dictionary<string, PdfObject> Inherited, int Depth)>();
            Push(stack, GetItems(Form?.Get("Fields")), null, new Dictionary<string, PdfObject>(), 1);
            while (stack.Count > 0)
            {
                var (field, name, inherited, depth) = stack.Pop();
                if (!visited.Add(field.Dictionary))
                    continue;
                if (Resolve(field.Dictionary.Get("T")) is PdfString partial && partial.Bytes.Length > 0)
                    name = name == null ? partial.GetTextValue() : name + "." + partial.GetTextValue();

                var children = new List<PdfObject>();
                var widgets = new List<FieldWidget>();
                foreach (var kid in GetItems(field.Dictionary.Get("Kids")))
                {
                    if (!(Resolve(kid) is PdfDictionary dictionary))
                        continue;
                    if (dictionary.Has("T") || dictionary.Has("Kids"))
                        children.Add(kid);
                    else
                        widgets.Add(new FieldWidget(kid as PdfReference, dictionary));
                }

                if (children.Count == 0)
                {
                    if (widgets.Count == 0)
                        widgets.Add(field);
                    fields.Add(new FieldNode(name ?? "unnamed", field, inherited, widgets));
                    continue;
                }

                var attributes = new Dictionary<string, PdfObject>(inherited);
                foreach (var key in Inheritable)
                {
                    if (field.Dictionary.Get(key) is { } value)
                        attributes[key] = value;
                }

                if (depth == MaxDepth)
                    throw new FormException("The form fields are nested too deeply");
                Push(stack, children, name, attributes, depth + 1);
            }

            return fields;
        }

        private void Push(Stack<(FieldWidget, string?, Dictionary<string, PdfObject>, int)> stack, IEnumerable<PdfObject> fields,
            string? parent, Dictionary<string, PdfObject> inherited, int depth)
        {
            foreach (var field in fields.Reverse())
            {
                if (Resolve(field) is PdfDictionary dictionary)
                    stack.Push((new FieldWidget(field as PdfReference, dictionary), parent, inherited, depth));
            }
        }
    }
}
