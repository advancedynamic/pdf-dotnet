using System;
using System.Collections.Generic;

namespace PdfLib.Font
{
    /// <summary>
    /// Factory for creating and loading fonts.
    /// </summary>
    public static class FontFactory
    {
        /// <summary>
        /// Font aliases for common names.
        /// </summary>
        private static readonly Dictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "courier", Type1Font.COURIER },
            { "courier-bold", Type1Font.COURIER_BOLD },
            { "courier-italic", Type1Font.COURIER_OBLIQUE },
            { "courier-oblique", Type1Font.COURIER_OBLIQUE },
            { "courier-bolditalic", Type1Font.COURIER_BOLD_OBLIQUE },
            { "courier-boldoblique", Type1Font.COURIER_BOLD_OBLIQUE },

            { "helvetica", Type1Font.HELVETICA },
            { "arial", Type1Font.HELVETICA },
            { "helvetica-bold", Type1Font.HELVETICA_BOLD },
            { "arial-bold", Type1Font.HELVETICA_BOLD },
            { "helvetica-italic", Type1Font.HELVETICA_OBLIQUE },
            { "helvetica-oblique", Type1Font.HELVETICA_OBLIQUE },
            { "arial-italic", Type1Font.HELVETICA_OBLIQUE },
            { "helvetica-bolditalic", Type1Font.HELVETICA_BOLD_OBLIQUE },
            { "helvetica-boldoblique", Type1Font.HELVETICA_BOLD_OBLIQUE },
            { "arial-bolditalic", Type1Font.HELVETICA_BOLD_OBLIQUE },

            { "times", Type1Font.TIMES_ROMAN },
            { "times-roman", Type1Font.TIMES_ROMAN },
            { "timesroman", Type1Font.TIMES_ROMAN },
            { "times-new-roman", Type1Font.TIMES_ROMAN },
            { "times-bold", Type1Font.TIMES_BOLD },
            { "timesbold", Type1Font.TIMES_BOLD },
            { "times-italic", Type1Font.TIMES_ITALIC },
            { "timesitalic", Type1Font.TIMES_ITALIC },
            { "times-bolditalic", Type1Font.TIMES_BOLD_ITALIC },
            { "timesbolditalic", Type1Font.TIMES_BOLD_ITALIC },

            { "symbol", Type1Font.SYMBOL },
            { "zapfdingbats", Type1Font.ZAPF_DINGBATS },
            { "dingbats", Type1Font.ZAPF_DINGBATS },
        };

        /// <summary>
        /// Creates a font by name.
        /// Supports:
        /// - Standard 14 font names (Helvetica, Times-Roman, Courier, etc.)
        /// - Common aliases (Arial -> Helvetica, etc.)
        /// </summary>
        public static IFont Create(string name)
        {
            var normalizedName = NormalizeName(name);

            // Check aliases
            if (Aliases.TryGetValue(normalizedName, out var fontName))
            {
                return Type1Font.Create(fontName);
            }

            // Check if it's a standard 14 font
            if (Type1Font.IsStandard(name))
            {
                return Type1Font.Create(name);
            }

            throw new ArgumentException($"Unknown font: {name}");
        }

        /// <summary>
        /// Gets a standard Type 1 font.
        /// </summary>
        public static Type1Font Standard(string name)
        {
            return Type1Font.Create(name);
        }

        /// <summary>
        /// Loads a TrueType font, which is embedded in the document. See <see cref="TrueTypeFont.FromFile"/>.
        /// </summary>
        public static TrueTypeFont FromFile(string path, bool ignoreEmbeddingRestrictions = false) =>
            TrueTypeFont.FromFile(path, ignoreEmbeddingRestrictions);

        // Convenience methods for standard fonts
        public static Type1Font Courier() => Type1Font.Courier();
        public static Type1Font CourierBold() => Type1Font.CourierBold();
        public static Type1Font CourierOblique() => Type1Font.CourierOblique();
        public static Type1Font CourierBoldOblique() => Type1Font.CourierBoldOblique();
        public static Type1Font Helvetica() => Type1Font.Helvetica();
        public static Type1Font HelveticaBold() => Type1Font.HelveticaBold();
        public static Type1Font HelveticaOblique() => Type1Font.HelveticaOblique();
        public static Type1Font HelveticaBoldOblique() => Type1Font.HelveticaBoldOblique();
        public static Type1Font TimesRoman() => Type1Font.TimesRoman();
        public static Type1Font TimesBold() => Type1Font.TimesBold();
        public static Type1Font TimesItalic() => Type1Font.TimesItalic();
        public static Type1Font TimesBoldItalic() => Type1Font.TimesBoldItalic();
        public static Type1Font Symbol() => Type1Font.Symbol();
        public static Type1Font ZapfDingbats() => Type1Font.ZapfDingbats();

        /// <summary>
        /// Gets list of available standard font names.
        /// </summary>
        public static IReadOnlyList<string> GetStandardFontNames()
        {
            return Type1Font.GetStandardFontNames();
        }

        /// <summary>
        /// Gets the font aliases.
        /// </summary>
        public static IReadOnlyDictionary<string, string> GetAliases()
        {
            return Aliases;
        }

        /// <summary>
        /// Checks if a font name is available.
        /// </summary>
        public static bool IsAvailable(string name)
        {
            var normalizedName = NormalizeName(name);
            return Aliases.ContainsKey(normalizedName) || Type1Font.IsStandard(name);
        }

        /// <summary>
        /// Normalizes a font name for lookup.
        /// </summary>
        private static string NormalizeName(string name)
        {
            return name.Trim().Replace(" ", "-").Replace("_", "-").ToLowerInvariant();
        }
    }
}
