using System.Collections.Generic;
using System.Linq;
using System.Text;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Manipulation
{
    /// <summary>Adds content and resources to the pages of a document that is written again.</summary>
    internal sealed class PageOverlay
    {
        private readonly PdfWriter _writer;
        private readonly IReadOnlyList<(string Category, string Prefix, PdfReference Value)> _additions;
        private readonly Dictionary<PdfReference, (PdfReference Resources, string[] Names)> _shared =
            new Dictionary<PdfReference, (PdfReference, string[])>();

        /// <param name="writer">Writer with the copied document</param>
        /// <param name="additions">Resources that each page gets, with the start of their names</param>
        public PageOverlay(PdfWriter writer, IReadOnlyList<(string Category, string Prefix, PdfReference Value)> additions)
        {
            _writer = writer;
            _additions = additions;
        }

        /// <summary>
        /// Gives a page the additional resources and gets their names, in the same order.
        /// Pages can share their resources with others and with forms, so these are not changed.
        /// </summary>
        public string[] AddResources(PdfDictionary page)
        {
            var original = page.Get("Resources");
            if (original is PdfReference known && _shared.TryGetValue(known, out var result))
            {
                page.Set("Resources", result.Resources);
                return result.Names;
            }

            var resources = CopyDictionary(original);
            var names = new string[_additions.Count];
            foreach (var group in _additions.Select((item, index) => (item, index)).GroupBy(entry => entry.item.Category))
            {
                var entries = CopyDictionary(resources.Get(group.Key));
                foreach (var (item, index) in group)
                {
                    var number = 1;
                    while (entries.Has(item.Prefix + number))
                        number++;
                    names[index] = item.Prefix + number;
                    entries.Set(names[index], item.Value);
                }

                resources.Set(group.Key, entries);
            }

            var reference = _writer.AddObject(resources);
            page.Set("Resources", reference);
            if (original is PdfReference shared)
                _shared[shared] = (reference, names);
            return names;
        }

        /// <summary>Adds content behind and over that of a page, which cannot affect it.</summary>
        public void AddContent(PdfDictionary page, (int Saves, int Restores) isolation, string background, string foreground)
        {
            var old = page.Get("Contents");
            var contents = Resolve(old) is PdfArray array ? array.ToList()
                : old == null ? new List<PdfObject>() : new List<PdfObject> { old };
            contents.Insert(0, AddStream(background + string.Concat(Enumerable.Repeat("q\n", isolation.Saves))));
            contents.Add(AddStream("\n" + string.Concat(Enumerable.Repeat("Q\n", isolation.Restores)) + foreground));
            page.Set("Contents", new PdfArray(contents));
        }

        private PdfReference AddStream(string content)
        {
            return _writer.AddObject(new PdfStream().SetData(Encoding.GetEncoding("ISO-8859-1").GetBytes(content)));
        }

        private PdfDictionary CopyDictionary(PdfObject? value)
        {
            return Resolve(value) is PdfDictionary source ? new PdfDictionary(source) : new PdfDictionary();
        }

        private PdfObject? Resolve(PdfObject? value) => value is PdfReference reference ? _writer.GetObject(reference) : value;
    }
}
