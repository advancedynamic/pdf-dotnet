using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using PdfLib.Content;
using PdfLib.Exception;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Form
{
    /// <summary>
    /// Makes form fields a part of the page, so that they can no longer be filled.
    /// </summary>
    /// <remarks>
    /// The changes are appended, so the original file with the values is still in the result. Fields are named by
    /// their full name, and the name of a parent stands for all fields below it. Hidden fields are removed without
    /// being drawn. Encrypted and damaged files are refused.
    /// </remarks>
    /// <example>
    /// <code>
    /// FormFlattener.FromFile("filled.pdf").Exclude("signature").Save("flat.pdf");
    /// </code>
    /// </example>
    public sealed class FormFlattener
    {
        private const int MaxDepth = 200;

        private readonly byte[] _content;
        private string[]? _only;
        private string[] _excluded = new string[0];

        /// <summary>Opens a document. The array must not be changed afterwards.</summary>
        public FormFlattener(byte[] content)
        {
            _content = content ?? throw new ArgumentNullException(nameof(content));
        }

        /// <summary>Opens a file.</summary>
        public static FormFlattener FromFile(string path) => new FormFlattener(File.ReadAllBytes(path));

        /// <summary>Flattens only these fields instead of all.</summary>
        public FormFlattener Only(params string[] names)
        {
            _only = names;
            return this;
        }

        /// <summary>Keeps these fields.</summary>
        public FormFlattener Exclude(params string[] names)
        {
            _excluded = names;
            return this;
        }

        /// <summary>Flattens the fields and writes the document to a file.</summary>
        public void Save(string path) => File.WriteAllBytes(path, Flatten());

        /// <summary>Gets the document with flattened fields.</summary>
        public byte[] Flatten() => new Update(_content).Run(_only, _excluded);

        private static bool Matches(string field, string[] names) =>
            names.Any(name => field == name || field.StartsWith(name + ".", StringComparison.Ordinal));

        private sealed class Update
        {
            private readonly IncrementalWriter _writer;
            private readonly FieldTree _tree;
            private readonly FieldAppearance _appearance;
            private readonly List<PageNode> _pages;

            public Update(byte[] content)
            {
                _writer = new IncrementalWriter(content);
                _tree = FormFiller.CreateTree(_writer);
                _appearance = new FieldAppearance(_tree);
                _pages = PageTree.Collect(_writer.Reader);
            }

            public byte[] Run(string[]? only, string[] excluded)
            {
                foreach (var name in (only ?? new string[0]).Concat(excluded))
                {
                    if (!_tree.Fields.Any(field => Matches(field.Name, new[] { name })))
                        throw FormException.FieldNotFound(name);
                }

                var fields = _tree.Fields
                    .Where(field => !Matches(field.Name, excluded) && (only == null || Matches(field.Name, only))).ToList();
                if (fields.Count == 0)
                    return _writer.ToArray();

                // Every widget with what it shows, or null if that is nothing.
                var widgets = new Dictionary<int, (PdfObject Value, string Matrix)?>();
                var flattened = new HashSet<int>();
                foreach (var field in fields)
                {
                    flattened.Add(GetNumber(field, field.Field));
                    foreach (var widget in field.Widgets)
                        widgets[GetNumber(field, widget)] = GetAppearance(field, widget.Dictionary);
                }

                var visited = new HashSet<int>();
                foreach (var page in _pages)
                {
                    if (page.Reference != null && visited.Add(page.Reference.ObjectNumber))
                        UpdatePage(page, widgets);
                }

                UpdateForm(flattened);
                return _writer.ToArray();
            }

            private static int GetNumber(FieldNode field, FieldWidget part) =>
                part.Reference?.ObjectNumber ?? throw FormException.FlattenFailed(field.Name + " is not an object of its own");

            private (PdfObject Value, string Matrix)? GetAppearance(FieldNode field, PdfDictionary widget)
            {
                var flags = (AnnotationFlags)((_tree.Resolve(widget.Get("F")) as PdfNumber)?.IntValue ?? 0);
                var rectangle = _tree.GetNumbers(widget.Get("Rect"));
                if ((flags & (AnnotationFlags.Hidden | AnnotationFlags.NoView)) != 0 || rectangle.Length != 4)
                    return null;

                var value = FindAppearance(field, widget);
                if (value == null)
                    return null;
                var stream = (PdfDictionary)_tree.Resolve(value)!;
                var width = Math.Abs(rectangle[2] - rectangle[0]);
                var height = Math.Abs(rectangle[3] - rectangle[1]);
                var box = _tree.GetNumbers(stream.Get("BBox"));

                // A form XObject needs entries that appearances often lack.
                if (box.Length != 4 || !stream.Has("Resources") || (_tree.Resolve(stream.Get("Subtype")) as PdfName)?.Value != "Form")
                {
                    if (box.Length != 4)
                        box = new[] { 0, 0, width, height };
                    var copy = stream as PdfStream ?? (PdfStream)_writer.Reader.Detach(stream)!;
                    var dictionary = new PdfDictionary(copy);
                    dictionary.Set("Type", PdfName.Create("XObject")).Set("Subtype", PdfName.Create("Form"))
                        .Set("BBox", PdfArray.FromNumbers(box));
                    if (!dictionary.Has("Resources"))
                        dictionary.Set("Resources", _tree.Form?.Get("DR") ?? new PdfDictionary());
                    value = new PdfStream(dictionary, copy.RawData, true);
                }

                var matrix = _tree.GetNumbers(stream.Get("Matrix"));
                var placement = GetPlacement(rectangle, box, matrix.Length == 6 ? matrix : new double[] { 1, 0, 0, 1, 0, 0 });
                return placement == null ? null : (value, placement);
            }

            /// <summary>Gets the appearance for the current state: a new stream or a reference to an old one.</summary>
            private PdfObject? FindAppearance(FieldNode field, PdfDictionary widget)
            {
                var normal = _tree.GetAppearance(widget);
                var type = _tree.GetFieldType(field);
                var isOutdated = (_tree.Resolve(_tree.Form?.Get("NeedAppearances")) as PdfBoolean)?.Value ?? false;
                if ((type == "Tx" || type == "Ch") && (isOutdated || !FieldTree.IsStream(normal)))
                {
                    var isList = type == "Ch" && (_tree.GetFlags(field) & FieldFlags.Combo) == 0;
                    var value = _tree.GetValue(field);
                    var texts = value as string[] ?? (value == null ? new string[0] : new[] { (string)value });
                    if (isList ? texts.Length > 0 || _tree.GetOptions(field).Count > 0 : texts.Length > 0 && texts[0].Length > 0)
                    {
                        var stream = isList
                            ? _appearance.BuildList(field, widget, texts)
                            : _appearance.Build(field, widget, type == "Tx" ? texts[0]
                                : _tree.GetOptions(field).Where(option => option.Value == texts[0])
                                    .Select(option => option.Display).FirstOrDefault() ?? texts[0]);
                        if (stream != null)
                            return stream;
                        if (!FieldTree.IsStream(normal))
                            throw FormException.FlattenFailed("the text of " + field.Name + " cannot be drawn with the standard fonts");
                    }
                }

                var entry = (_tree.Resolve(widget.Get("AP")) as PdfDictionary)?.Get("N");
                if (normal != null && !FieldTree.IsStream(normal))
                    entry = normal.Get((_tree.Resolve(widget.Get("AS")) as PdfName)?.Value ?? "Off");
                return FieldTree.IsStream(_tree.Resolve(entry)) ? entry : null;
            }

            /// <summary>Gets the matrix that places an appearance in its rectangle (ISO 32000, 12.5.5).</summary>
            private static string? GetPlacement(double[] rectangle, double[] box, double[] m)
            {
                var corners = new[] { (box[0], box[1]), (box[0], box[3]), (box[2], box[1]), (box[2], box[3]) };
                var x = corners.Select(corner => m[0] * corner.Item1 + m[2] * corner.Item2 + m[4]).ToList();
                var y = corners.Select(corner => m[1] * corner.Item1 + m[3] * corner.Item2 + m[5]).ToList();
                var width = x.Max() - x.Min();
                var height = y.Max() - y.Min();
                if (!(width > 0) || !(height > 0))
                    return null;
                var scaleX = Math.Abs(rectangle[2] - rectangle[0]) / width;
                var scaleY = Math.Abs(rectangle[3] - rectangle[1]) / height;
                return string.Format(CultureInfo.InvariantCulture, "{0:0.######} 0 0 {1:0.######} {2:0.####} {3:0.####} cm", scaleX, scaleY,
                    Math.Min(rectangle[0], rectangle[2]) - x.Min() * scaleX, Math.Min(rectangle[1], rectangle[3]) - y.Min() * scaleY);
            }

            private void UpdatePage(PageNode source, Dictionary<int, (PdfObject Value, string Matrix)?> widgets)
            {
                var annotations = _tree.GetItems(source.Dictionary.Get("Annots")).ToList();
                var flat = annotations.OfType<PdfReference>().Where(item => widgets.ContainsKey(item.ObjectNumber)).Distinct().ToList();
                if (flat.Count == 0)
                    return;

                var page = new PdfDictionary(source.Dictionary);
                var remaining = annotations.Where(item => !(item is PdfReference reference && widgets.ContainsKey(reference.ObjectNumber))).ToList();
                if (remaining.Count == 0)
                    page.Remove("Annots");
                else
                    page.Set("Annots", new PdfArray(remaining));

                var visible = flat.Where(item => widgets[item.ObjectNumber] != null).ToList();
                if (visible.Count > 0)
                {
                    source.Inherited.TryGetValue("Resources", out var inherited);
                    var resources = Copy(source.Dictionary.Get("Resources") ?? inherited);
                    var objects = Copy(resources.Get("XObject"));
                    var content = new StringBuilder();
                    foreach (var item in visible)
                    {
                        var (value, matrix) = widgets[item.ObjectNumber]!.Value;
                        var name = "FlatField" + item.ObjectNumber;
                        while (objects.Has(name))
                            name += "x";
                        objects.Set(name, value is PdfReference ? value : _writer.AddObject(value));
                        content.Append($"q {matrix} /{name} Do Q\n");
                    }

                    page.Set("Resources", resources.Set("XObject", objects));
                    var old = source.Dictionary.Get("Contents");
                    var streams = _tree.Resolve(old) is PdfArray array ? array.ToList()
                        : _tree.Resolve(old) == null ? new List<PdfObject>() : new List<PdfObject> { old! };

                    // The page can leave a changed coordinate system behind.
                    var isolation = ContentScanner.GetIsolation(_writer.Reader.GetContent(source.Dictionary));
                    streams.Insert(0, AddStream(string.Concat(Enumerable.Repeat("q\n", isolation.Saves))));
                    streams.Add(AddStream("\n" + string.Concat(Enumerable.Repeat("Q\n", isolation.Restores)) + content));
                    page.Set("Contents", new PdfArray(streams));
                }

                _writer.UpdateObject(source.Reference!, page);
            }

            private PdfReference AddStream(string content) =>
                _writer.AddObject(new PdfStream().SetData(Encoding.GetEncoding("ISO-8859-1").GetBytes(content)));

            private PdfDictionary Copy(PdfObject? value) =>
                _tree.Resolve(value) is PdfDictionary dictionary ? new PdfDictionary(dictionary) : new PdfDictionary();

            private void UpdateForm(HashSet<int> flattened)
            {
                var remaining = Prune(_tree.GetItems(_tree.Form!.Get("Fields")), flattened, new HashSet<int>(), 0);
                if (remaining.Count == 0)
                {
                    FormFiller.UpdateForm(_writer, null);
                    return;
                }

                var form = new PdfDictionary(_tree.Form!).Set("Fields", new PdfArray(remaining));
                form.Remove("XFA"); // It describes the fields that are gone.
                if (form.Has("CO"))
                {
                    form.Set("CO", new PdfArray(_tree.GetItems(form.Get("CO"))
                        .Where(item => !(item is PdfReference reference && flattened.Contains(reference.ObjectNumber)))));
                }

                FormFiller.UpdateForm(_writer, form);
            }

            /// <summary>Removes flattened fields, and parents that have no others.</summary>
            private List<PdfObject> Prune(IEnumerable<PdfObject> fields, HashSet<int> flattened, HashSet<int> visited, int depth)
            {
                if (depth > MaxDepth)
                    throw FormException.FlattenFailed("the fields are nested too deeply");
                var remaining = new List<PdfObject>();
                foreach (var field in fields)
                {
                    if (!(field is PdfReference reference))
                    {
                        remaining.Add(field);
                        continue;
                    }

                    if (flattened.Contains(reference.ObjectNumber) || !visited.Add(reference.ObjectNumber))
                        continue;
                    var dictionary = _tree.Resolve(field) as PdfDictionary;
                    var kids = _tree.GetItems(dictionary?.Get("Kids")).ToList();
                    if (kids.Count > 0)
                    {
                        var remainingKids = Prune(kids, flattened, visited, depth + 1);
                        if (remainingKids.Count == 0)
                            continue;
                        if (remainingKids.Count != kids.Count)
                            _writer.UpdateObject(reference, new PdfDictionary(dictionary!).Set("Kids", new PdfArray(remainingKids)));
                    }

                    remaining.Add(field);
                }

                return remaining;
            }
        }
    }
}
