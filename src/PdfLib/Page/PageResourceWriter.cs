using System.Collections.Generic;
using System.Text.RegularExpressions;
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
        private readonly bool _omitUnusedFonts;
        private readonly Dictionary<object, PdfReference> _references = new Dictionary<object, PdfReference>();

        /// <param name="writer">The new file.</param>
        /// <param name="omitUnusedFonts">
        /// Leaves out fonts that the content does not name, such as the Helvetica that every page starts with. PDF/A does not
        /// allow it, because it is not embedded.
        /// </param>
        public PageResourceWriter(PdfWriter writer, bool omitUnusedFonts = false)
        {
            _writer = writer;
            _omitUnusedFonts = omitUnusedFonts;
        }

        /// <summary>Creates the resource dictionary for content.</summary>
        public PdfDictionary Write(ContentStream content)
        {
            var fonts = new PdfDictionary();
            var text = _omitUnusedFonts ? content.GetString() : "";
            foreach (var font in content.GetFonts())
            {
                if (_omitUnusedFonts && !font.Value.IsEmbedded && !Regex.IsMatch(text, "/" + Regex.Escape(font.Key) + @"(?![^\s/<>\[\](){}%])"))
                    continue;
                fonts.Set(font.Key, WriteFont(font.Value));
            }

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
                    ? embeddable.WriteTo(_writer.AddObject)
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
