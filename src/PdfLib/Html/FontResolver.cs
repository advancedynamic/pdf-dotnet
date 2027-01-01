using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using PdfLib.Font;

namespace PdfLib.Html
{
    /// <summary>
    /// Maps font family names from documents to fonts that can be written. Registered fonts win. Everything else is
    /// mapped to the closest of Helvetica, Times and Courier, because these need no font file.
    /// </summary>
    internal sealed class FontResolver
    {
        private static readonly Regex Monospace = new Regex(
            "courier|mono|consolas|menlo|monaco|lucida console|typewriter", RegexOptions.CultureInvariant);

        private static readonly Regex Serif = new Regex(
            "times|georgia|garamond|cambria|palatino|antiqua|century|minion|bookman|baskerville|(?<!sans-)(?<!sans )\\bserif",
            RegexOptions.CultureInvariant);

        private static readonly Regex Sans = new Regex(
            "arial|helvetica|sans|calibri|carlito|verdana|tahoma|trebuchet|segoe|roboto|aptos|geneva|system-ui",
            RegexOptions.CultureInvariant);

        private static readonly IFont[][] Standard =
        {
            new IFont[] { FontFactory.Courier(), FontFactory.CourierBold(), FontFactory.CourierOblique(), FontFactory.CourierBoldOblique() },
            new IFont[] { FontFactory.TimesRoman(), FontFactory.TimesBold(), FontFactory.TimesItalic(), FontFactory.TimesBoldItalic() },
            new IFont[] { FontFactory.Helvetica(), FontFactory.HelveticaBold(), FontFactory.HelveticaOblique(), FontFactory.HelveticaBoldOblique() },
        };

        /// <summary>Regular, bold, italic and bold italic fonts by family.</summary>
        private readonly Dictionary<string, IFont[]> _registered = new Dictionary<string, IFont[]>();

        private readonly Dictionary<string, IFont[]> _cache = new Dictionary<string, IFont[]>();

        /// <summary>Registers the fonts of a family. Missing styles use the regular font.</summary>
        public void Register(string family, IFont regular, IFont? bold = null, IFont? italic = null, IFont? boldItalic = null)
        {
            _registered[Normalize(family)] = new[]
            {
                regular, bold ?? regular, italic ?? regular, boldItalic ?? bold ?? italic ?? regular,
            };
            _cache.Clear();
        }

        /// <summary>Gets the font for a comma separated list of families.</summary>
        public IFont Resolve(string families, bool bold = false, bool italic = false)
        {
            if (!_cache.TryGetValue(families, out var fonts))
            {
                if (_cache.Count >= 1000)
                    _cache.Clear();
                _cache[families] = fonts = Find(families);
            }

            return fonts[(bold ? 1 : 0) + (italic ? 2 : 0)];
        }

        /// <summary>Describes missing characters for the warnings of a converter.</summary>
        public static string? DescribeMissing(IReadOnlyCollection<int> characters) => characters.Count == 0
            ? null
            : string.Format(CultureInfo.InvariantCulture, "{0} characters are not in the font, register one that has them: {1}",
                characters.Count, string.Join(" ", characters.Take(20).Select(char.ConvertFromUtf32)));

        private IFont[] Find(string families)
        {
            foreach (var part in families.Split(','))
            {
                var family = Normalize(part);
                if (_registered.TryGetValue(family, out var fonts))
                    return fonts;
                if (Monospace.IsMatch(family))
                    return Standard[0];
                if (Serif.IsMatch(family))
                    return Standard[1];
                if (Sans.IsMatch(family))
                    return Standard[2];
            }

            return Standard[2];
        }

        private static string Normalize(string family) =>
            family.Trim(' ', '\t', '\r', '\n', '"', '\'').ToLowerInvariant();
    }
}
