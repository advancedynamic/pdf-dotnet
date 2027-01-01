using System.Collections.Generic;
using PdfLib.Content;
using PdfLib.Content.Image;
using PdfLib.Font;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Page
{
    /// <summary>Writes the fonts and images of pages, each of them once for the whole document.</summary>
    internal sealed class PageResourceWriter
    {
        private readonly PdfWriter _writer;
        private readonly Dictionary<object, PdfReference> _references = new Dictionary<object, PdfReference>();

        public PageResourceWriter(PdfWriter writer)
        {
            _writer = writer;
        }

        /// <summary>Creates the resource dictionary for content.</summary>
        public PdfDictionary Write(ContentStream content)
        {
            var fonts = new PdfDictionary();
            foreach (var font in content.GetFonts())
                fonts.Set(font.Key, WriteFont(font.Value));

            var images = new PdfDictionary();
            foreach (var image in content.GetImages())
            {
                if (image.Value is Image value)
                    images.Set(image.Key, WriteImage(value));
            }

            var states = new PdfDictionary();
            foreach (var state in content.GetGraphicsStates())
                states.Set(state.Key, state.Value);

            var resources = new PdfDictionary();
            foreach (var (name, entries) in new[] { ("Font", fonts), ("XObject", images), ("ExtGState", states) })
            {
                if (entries.Count > 0)
                    resources.Set(name, entries);
            }

            return resources;
        }

        private PdfReference WriteFont(IFont font)
        {
            // Fonts that are not embedded are the same if they have the same name
            var key = font.IsEmbedded ? (object)font : font.Name;
            if (!_references.TryGetValue(key, out var reference))
            {
                reference = font is IEmbeddableFont embeddable
                    ? embeddable.WriteTo(_writer)
                    : _writer.AddObject(font.ToDictionary());
                _references[key] = reference;
            }

            return reference;
        }

        private PdfReference WriteImage(Image image)
        {
            if (!_references.TryGetValue(image, out var reference))
            {
                var stream = image.ToPdfStream();
                if (image.HasSoftMask)
                    stream.Set("SMask", _writer.AddObject(image.CreateSoftMaskStream()));
                _references[image] = reference = _writer.AddObject(stream);
            }

            return reference;
        }
    }
}
