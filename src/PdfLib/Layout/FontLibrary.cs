using System;
using System.Collections.Generic;

namespace PdfLib.Layout
{
    /// <summary>
    /// Fonts supplied by the caller, looked up by family name and style.
    /// Register everything first; lookups afterwards are safe from several threads.
    /// </summary>
    public sealed class FontLibrary
    {
        private readonly Dictionary<string, TrueTypeFont?[]> _families =
            new Dictionary<string, TrueTypeFont?[]>(StringComparer.OrdinalIgnoreCase);

        private string[] _fallbacks = new string[0];

        /// <summary>Registers one style of a family.</summary>
        public FontLibrary Add(string family, TrueTypeFont font, bool bold = false, bool italic = false)
        {
            if (string.IsNullOrEmpty(family)) throw new ArgumentException("Family name is required.", nameof(family));
            if (!_families.TryGetValue(family, out var styles))
                _families[family] = styles = new TrueTypeFont?[4];
            styles[Index(bold, italic)] = font ?? throw new ArgumentNullException(nameof(font));
            return this;
        }

        /// <summary>
        /// Chooses the registered families used, in order, when a requested family is missing or lacks a character.
        /// </summary>
        public FontLibrary SetFallback(params string[] families)
        {
            foreach (var family in families)
            {
                if (!_families.ContainsKey(family))
                    throw new ArgumentException("Register the family '" + family + "' before using it as fallback.", nameof(families));
            }

            _fallbacks = (string[])families.Clone();
            return this;
        }

        internal TrueTypeFont Resolve(string family, bool bold, bool italic)
        {
            if (_families.TryGetValue(family, out var styles))
                return Pick(styles, bold, italic);
            if (_fallbacks.Length > 0)
                return Pick(_families[_fallbacks[0]], bold, italic);
            throw new InvalidOperationException(
                "Font family '" + family + "' is not registered and no fallback family is set.");
        }

        /// <summary>The first fallback font that has the character.</summary>
        internal TrueTypeFont? Fallback(int codePoint, bool bold, bool italic, out int glyph)
        {
            foreach (var family in _fallbacks)
            {
                var font = Pick(_families[family], bold, italic);
                if (font.TryGetGlyph(codePoint, out glyph)) return font;
            }

            glyph = 0;
            return null;
        }

        private static int Index(bool bold, bool italic) => (bold ? 1 : 0) + (italic ? 2 : 0);

        private static TrueTypeFont Pick(TrueTypeFont?[] styles, bool bold, bool italic)
        {
            var font = styles[Index(bold, italic)] ?? styles[Index(bold, false)] ?? styles[Index(false, italic)] ?? styles[0];
            if (font != null) return font;
            foreach (var any in styles)
                if (any != null) return any;
            throw new InvalidOperationException("Font family has no styles.");
        }
    }
}
