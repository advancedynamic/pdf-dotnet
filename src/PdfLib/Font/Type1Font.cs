using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Parser.Objects;

namespace PdfLib.Font
{
    /// <summary>
    /// Type 1 font (PostScript fonts).
    /// Includes support for the standard 14 PDF fonts that are guaranteed
    /// to be available in all PDF viewers without embedding.
    /// </summary>
    public sealed class Type1Font : IFont
    {
        /// <summary>Standard 14 font names.</summary>
        public const string COURIER = "Courier";
        public const string COURIER_BOLD = "Courier-Bold";
        public const string COURIER_OBLIQUE = "Courier-Oblique";
        public const string COURIER_BOLD_OBLIQUE = "Courier-BoldOblique";
        public const string HELVETICA = "Helvetica";
        public const string HELVETICA_BOLD = "Helvetica-Bold";
        public const string HELVETICA_OBLIQUE = "Helvetica-Oblique";
        public const string HELVETICA_BOLD_OBLIQUE = "Helvetica-BoldOblique";
        public const string TIMES_ROMAN = "Times-Roman";
        public const string TIMES_BOLD = "Times-Bold";
        public const string TIMES_ITALIC = "Times-Italic";
        public const string TIMES_BOLD_ITALIC = "Times-BoldItalic";
        public const string SYMBOL = "Symbol";
        public const string ZAPF_DINGBATS = "ZapfDingbats";

        private readonly string _baseFont;
        private readonly Dictionary<char, byte>? _codes;

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public string PostScriptName => _baseFont;

        /// <inheritdoc/>
        public string Type => "Type1";

        /// <inheritdoc/>
        public string Encoding { get; } = "WinAnsiEncoding";

        /// <inheritdoc/>
        public bool IsEmbedded => false;

        /// <inheritdoc/>
        public FontMetrics Metrics { get; }

        /// <inheritdoc/>
        public int Ascender => Metrics.Ascender;

        /// <inheritdoc/>
        public int Descender => Metrics.Descender;

        /// <inheritdoc/>
        public int LineHeight => Metrics.LineHeight;

        /// <inheritdoc/>
        public int CapHeight => Metrics.CapHeight;

        /// <inheritdoc/>
        public int XHeight => Metrics.XHeight;

        /// <inheritdoc/>
        public int UnderlinePosition => Metrics.UnderlinePosition;

        /// <inheritdoc/>
        public int UnderlineThickness => Metrics.UnderlineThickness;

        private Type1Font(string name, FontMetrics metrics)
        {
            Name = name;
            _baseFont = name;
            Metrics = metrics;
            _codes = name == SYMBOL ? StandardFontData.SymbolCodes
                : name == ZAPF_DINGBATS ? StandardFontData.ZapfDingbatsCodes
                : null;
        }

        /// <summary>
        /// Creates a standard 14 font by name.
        /// </summary>
        public static Type1Font Create(string name)
        {
            var metrics = GetStandardMetrics(name);
            if (metrics == null)
            {
                throw new ArgumentException($"Unknown Type 1 font: {name}");
            }
            return new Type1Font(name, metrics);
        }

        /// <summary>
        /// Checks if a font name is a standard 14 font.
        /// </summary>
        public static bool IsStandard(string name)
        {
            return GetStandardFontNames().Contains(name);
        }

        /// <summary>
        /// Gets list of standard 14 font names.
        /// </summary>
        public static IReadOnlyList<string> GetStandardFontNames()
        {
            return new[]
            {
                COURIER, COURIER_BOLD, COURIER_OBLIQUE, COURIER_BOLD_OBLIQUE,
                HELVETICA, HELVETICA_BOLD, HELVETICA_OBLIQUE, HELVETICA_BOLD_OBLIQUE,
                TIMES_ROMAN, TIMES_BOLD, TIMES_ITALIC, TIMES_BOLD_ITALIC,
                SYMBOL, ZAPF_DINGBATS
            };
        }

        // Convenience factory methods
        public static Type1Font Courier() => Create(COURIER);
        public static Type1Font CourierBold() => Create(COURIER_BOLD);
        public static Type1Font CourierOblique() => Create(COURIER_OBLIQUE);
        public static Type1Font CourierBoldOblique() => Create(COURIER_BOLD_OBLIQUE);
        public static Type1Font Helvetica() => Create(HELVETICA);
        public static Type1Font HelveticaBold() => Create(HELVETICA_BOLD);
        public static Type1Font HelveticaOblique() => Create(HELVETICA_OBLIQUE);
        public static Type1Font HelveticaBoldOblique() => Create(HELVETICA_BOLD_OBLIQUE);
        public static Type1Font TimesRoman() => Create(TIMES_ROMAN);
        public static Type1Font TimesBold() => Create(TIMES_BOLD);
        public static Type1Font TimesItalic() => Create(TIMES_ITALIC);
        public static Type1Font TimesBoldItalic() => Create(TIMES_BOLD_ITALIC);
        public static Type1Font Symbol() => Create(SYMBOL);
        public static Type1Font ZapfDingbats() => Create(ZAPF_DINGBATS);

        /// <inheritdoc/>
        public bool HasCharacter(char c) => GetCode(c) != null;

        /// <inheritdoc/>
        /// <remarks>Characters that the font does not have are measured as their replacement.</remarks>
        public double GetTextWidth(string text, double fontSize)
        {
            long width = 0;
            foreach (var code in EncodeText(text))
            {
                width += Metrics.GetWidth(code);
            }
            return (width * fontSize) / 1000.0;
        }

        /// <inheritdoc/>
        public int GetCharWidth(char c) => Metrics.GetWidth(GetCode(c) ?? Replacement);

        /// <summary>
        /// Gets the character codes of a text. Characters that the font does not have become question marks,
        /// or a square in ZapfDingbats.
        /// </summary>
        internal byte[] EncodeText(string text)
        {
            var result = new List<byte>(text.Length);
            foreach (var codePoint in CodePoints.Of(text))
            {
                result.Add(GetCode(codePoint) ?? Replacement);
            }
            return result.ToArray();
        }

        private byte Replacement => _baseFont == ZAPF_DINGBATS ? (byte)0x6E : (byte)'?';

        private byte? GetCode(int codePoint)
        {
            if (_codes == null)
                return WinAnsi.GetCode(codePoint);
            if (codePoint <= 0xFFFF && _codes.TryGetValue((char)codePoint, out var code))
                return code;

            // ASCII characters select the glyph with the same code, so "a" in Symbol shows alpha.
            return codePoint < 0x7F && Metrics.GetWidths().ContainsKey(codePoint) ? (byte)codePoint : (byte?)null;
        }

        /// <inheritdoc/>
        public PdfDictionary ToDictionary()
        {
            var dict = new PdfDictionary();
            dict.Set("Type", PdfName.Create("Font"));
            dict.Set("Subtype", PdfName.Create("Type1"));
            dict.Set("BaseFont", PdfName.Create(_baseFont));

            // Standard 14 fonts don't need encoding except for Symbol and ZapfDingbats
            if (_baseFont != SYMBOL && _baseFont != ZAPF_DINGBATS)
            {
                dict.Set("Encoding", PdfName.Create(Encoding));
            }

            return dict;
        }

        private static FontMetrics? GetStandardMetrics(string name)
        {
            return name switch
            {
                COURIER or COURIER_BOLD or COURIER_OBLIQUE or COURIER_BOLD_OBLIQUE
                    => GetCourierMetrics(name),
                HELVETICA => GetHelveticaMetrics(),
                HELVETICA_BOLD => GetHelveticaBoldMetrics(),
                HELVETICA_OBLIQUE => GetHelveticaObliqueMetrics(),
                HELVETICA_BOLD_OBLIQUE => GetHelveticaBoldObliqueMetrics(),
                TIMES_ROMAN => GetTimesRomanMetrics(),
                TIMES_BOLD => GetTimesBoldMetrics(),
                TIMES_ITALIC => GetTimesItalicMetrics(),
                TIMES_BOLD_ITALIC => GetTimesBoldItalicMetrics(),
                SYMBOL => GetSymbolMetrics(),
                ZAPF_DINGBATS => GetZapfDingbatsMetrics(),
                _ => null
            };
        }

        private static FontMetrics GetCourierMetrics(string name)
        {
            // Courier is monospace - all chars are 600 units wide
            var widths = new Dictionary<int, int>();
            for (int i = 32; i < 256; i++)
                widths[i] = 600;
            foreach (var character in WinAnsi.SpecialCharacters)
                widths[character.Key] = 600;

            int flags = 0x0021; // FixedPitch, NonSymbolic
            if (name.Contains("Bold"))
                flags |= 0x40000; // ForceBold
            if (name.Contains("Oblique"))
                flags |= 0x0040; // Italic

            return new FontMetrics(
                ascender: 629,
                descender: -157,
                lineGap: 0,
                capHeight: 562,
                xHeight: 426,
                unitsPerEm: 1000,
                underlinePosition: -100,
                underlineThickness: 50,
                stemV: name.Contains("Bold") ? 106 : 51,
                stemH: name.Contains("Bold") ? 84 : 51,
                italicAngle: name.Contains("Oblique") ? -12 : 0,
                flags: flags,
                defaultWidth: 600,
                widths: widths,
                bbox: new[] { -23, -250, 715, 805 }
            );
        }

        private static FontMetrics GetHelveticaMetrics()
        {
            return new FontMetrics(
                ascender: 718,
                descender: -207,
                lineGap: 0,
                capHeight: 718,
                xHeight: 523,
                unitsPerEm: 1000,
                underlinePosition: -100,
                underlineThickness: 50,
                stemV: 88,
                stemH: 76,
                italicAngle: 0,
                flags: 0x0020,
                defaultWidth: 278,
                widths: CreateWidths(StandardFontData.Helvetica),
                bbox: new[] { -166, -225, 1000, 931 }
            );
        }

        private static FontMetrics GetHelveticaBoldMetrics()
        {
            return new FontMetrics(
                ascender: 718,
                descender: -207,
                lineGap: 0,
                capHeight: 718,
                xHeight: 532,
                unitsPerEm: 1000,
                underlinePosition: -100,
                underlineThickness: 50,
                stemV: 140,
                stemH: 118,
                italicAngle: 0,
                flags: 0x40020,
                defaultWidth: 278,
                widths: CreateWidths(StandardFontData.HelveticaBold),
                bbox: new[] { -170, -228, 1003, 962 }
            );
        }

        private static FontMetrics GetHelveticaObliqueMetrics()
        {
            return new FontMetrics(
                ascender: 718,
                descender: -207,
                lineGap: 0,
                capHeight: 718,
                xHeight: 523,
                unitsPerEm: 1000,
                underlinePosition: -100,
                underlineThickness: 50,
                stemV: 88,
                stemH: 76,
                italicAngle: -12,
                flags: 0x0060,
                defaultWidth: 278,
                widths: CreateWidths(StandardFontData.Helvetica),
                bbox: new[] { -170, -225, 1116, 931 }
            );
        }

        private static FontMetrics GetHelveticaBoldObliqueMetrics()
        {
            return new FontMetrics(
                ascender: 718,
                descender: -207,
                lineGap: 0,
                capHeight: 718,
                xHeight: 532,
                unitsPerEm: 1000,
                underlinePosition: -100,
                underlineThickness: 50,
                stemV: 140,
                stemH: 118,
                italicAngle: -12,
                flags: 0x40060,
                defaultWidth: 278,
                widths: CreateWidths(StandardFontData.HelveticaBold),
                bbox: new[] { -174, -228, 1114, 962 }
            );
        }

        private static FontMetrics GetTimesRomanMetrics()
        {
            return new FontMetrics(
                ascender: 683,
                descender: -217,
                lineGap: 0,
                capHeight: 662,
                xHeight: 450,
                unitsPerEm: 1000,
                underlinePosition: -100,
                underlineThickness: 50,
                stemV: 84,
                stemH: 28,
                italicAngle: 0,
                flags: 0x0022,
                defaultWidth: 250,
                widths: CreateWidths(StandardFontData.TimesRoman),
                bbox: new[] { -168, -218, 1000, 898 }
            );
        }

        private static FontMetrics GetTimesBoldMetrics()
        {
            return new FontMetrics(
                ascender: 683,
                descender: -217,
                lineGap: 0,
                capHeight: 676,
                xHeight: 461,
                unitsPerEm: 1000,
                underlinePosition: -100,
                underlineThickness: 50,
                stemV: 139,
                stemH: 44,
                italicAngle: 0,
                flags: 0x40022,
                defaultWidth: 250,
                widths: CreateWidths(StandardFontData.TimesBold),
                bbox: new[] { -168, -218, 1000, 935 }
            );
        }

        private static FontMetrics GetTimesItalicMetrics()
        {
            return new FontMetrics(
                ascender: 683,
                descender: -217,
                lineGap: 0,
                capHeight: 653,
                xHeight: 441,
                unitsPerEm: 1000,
                underlinePosition: -100,
                underlineThickness: 50,
                stemV: 76,
                stemH: 32,
                italicAngle: -15,
                flags: 0x0062,
                defaultWidth: 250,
                widths: CreateWidths(StandardFontData.TimesItalic),
                bbox: new[] { -169, -217, 1010, 883 }
            );
        }

        private static FontMetrics GetTimesBoldItalicMetrics()
        {
            return new FontMetrics(
                ascender: 683,
                descender: -217,
                lineGap: 0,
                capHeight: 669,
                xHeight: 462,
                unitsPerEm: 1000,
                underlinePosition: -100,
                underlineThickness: 50,
                stemV: 121,
                stemH: 42,
                italicAngle: -15,
                flags: 0x40062,
                defaultWidth: 250,
                widths: CreateWidths(StandardFontData.TimesBoldItalic),
                bbox: new[] { -200, -218, 996, 921 }
            );
        }

        private static FontMetrics GetSymbolMetrics()
        {
            return new FontMetrics(
                ascender: 1010,
                descender: -293,
                lineGap: 0,
                capHeight: 0,
                xHeight: 0,
                unitsPerEm: 1000,
                underlinePosition: -100,
                underlineThickness: 50,
                stemV: 85,
                stemH: 92,
                italicAngle: 0,
                flags: 0x0004,
                defaultWidth: 250,
                widths: CreateWidths(StandardFontData.Symbol, false),
                bbox: new[] { -180, -293, 1090, 1010 }
            );
        }

        private static FontMetrics GetZapfDingbatsMetrics()
        {
            return new FontMetrics(
                ascender: 820,
                descender: -143,
                lineGap: 0,
                capHeight: 0,
                xHeight: 0,
                unitsPerEm: 1000,
                underlinePosition: -100,
                underlineThickness: 50,
                stemV: 90,
                stemH: 28,
                italicAngle: 0,
                flags: 0x0004,
                defaultWidth: 278,
                widths: CreateWidths(StandardFontData.ZapfDingbats, false),
                bbox: new[] { -1, -143, 981, 820 }
            );
        }

        /// <summary>Gets widths by character code, and for text fonts also by Unicode character.</summary>
        private static Dictionary<int, int> CreateWidths(int[] data, bool isText = true)
        {
            var widths = new Dictionary<int, int>();
            for (var i = 0; i < data.Length; i++)
            {
                if (data[i] != 0)
                    widths[32 + i] = data[i];
            }
            if (isText)
            {
                foreach (var character in WinAnsi.SpecialCharacters)
                    widths[character.Key] = widths[character.Value];
            }
            return widths;
        }
    }
}
