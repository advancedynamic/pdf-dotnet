using System.Collections.Generic;
using System.Linq;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Manipulation
{
    /// <summary>Combines the layers of several documents. Without them, hidden content would become visible.</summary>
    internal sealed class LayerMerger
    {
        private static readonly string[] Lists = { "ON", "OFF", "Order", "AS", "RBGroups", "Locked" };

        private readonly PdfWriter _writer;
        private readonly List<PdfDictionary> _properties = new List<PdfDictionary>();

        public LayerMerger(PdfWriter writer)
        {
            _writer = writer;
        }

        public void Add(MergeSource source)
        {
            if (source.Reader.GetDictionary(source.Reader.GetCatalog().Get("OCProperties")) is { } properties)
                _properties.Add((PdfDictionary)source.Copier.Copy(properties));
        }

        /// <summary>Gets the combined entry for the catalog, or null if there are no layers.</summary>
        public PdfDictionary? Build()
        {
            if (_properties.Count < 2)
                return _properties.FirstOrDefault();

            var groups = new PdfArray();
            var lists = Lists.ToDictionary(key => key, key => new PdfArray());
            foreach (var properties in _properties)
            {
                var own = GetItems(properties.Get("OCGs")).ToList();
                own.ForEach(groups.Add);
                var configuration = Resolve(properties.Get("D")) as PdfDictionary ?? new PdfDictionary();

                // The base state is for all groups, so it has to be spelled out.
                if ((Resolve(configuration.Get("BaseState")) as PdfName)?.Value == "OFF")
                {
                    var visible = new HashSet<PdfObject>(GetItems(configuration.Get("ON")));
                    own.Where(group => !visible.Contains(group)).ToList().ForEach(lists["OFF"].Add);
                }

                foreach (var list in lists)
                    GetItems(configuration.Get(list.Key)).ToList().ForEach(list.Value.Add);
            }

            var combined = new PdfDictionary();
            foreach (var list in lists.Where(item => item.Value.Count > 0))
                combined.Set(list.Key, list.Value);
            return new PdfDictionary().Set("OCGs", groups).Set("D", combined);
        }

        private IEnumerable<PdfObject> GetItems(PdfObject? value) => Resolve(value) as PdfArray ?? Enumerable.Empty<PdfObject>();

        private PdfObject? Resolve(PdfObject? value) => value is PdfReference reference ? _writer.GetObject(reference) : value;
    }
}
