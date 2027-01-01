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
        public bool HasCharacter(char c)
        {
            int code = c;
            return code >= 32 && code <= 255;
        }

        /// <inheritdoc/>
        public double GetTextWidth(string text, double fontSize)
        {
            int width = 0;
            foreach (var c in text)
            {
                width += GetCharWidth(c);
            }
            return (width * fontSize) / 1000.0;
        }

        /// <inheritdoc/>
        public int GetCharWidth(char c)
        {
            // Letters with an accent are as wide as without it.
            if (c > '~' && !Metrics.GetWidths().ContainsKey(c))
                c = c.ToString().Normalize(System.Text.NormalizationForm.FormD)[0];
            return Metrics.GetWidth(c);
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
                widths: GetHelveticaWidths(),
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
                widths: GetHelveticaBoldWidths(),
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
                widths: GetHelveticaWidths(),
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
                widths: GetHelveticaBoldWidths(),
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
                widths: GetTimesRomanWidths(),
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
                widths: GetTimesBoldWidths(),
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
                widths: GetTimesItalicWidths(),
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
                widths: GetTimesBoldItalicWidths(),
                bbox: new[] { -200, -218, 996, 921 }
            );
        }

        private static FontMetrics GetSymbolMetrics()
        {
            var widths = new Dictionary<int, int>();
            for (int i = 32; i < 256; i++)
                widths[i] = 500;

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
                widths: widths,
                bbox: new[] { -180, -293, 1090, 1010 }
            );
        }

        private static FontMetrics GetZapfDingbatsMetrics()
        {
            var widths = new Dictionary<int, int>();
            for (int i = 32; i < 256; i++)
                widths[i] = 500;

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
                widths: widths,
                bbox: new[] { -1, -143, 981, 820 }
            );
        }

        private static Dictionary<int, int> GetHelveticaWidths()
        {
            return new Dictionary<int, int>
            {
                { 32, 278 }, { 33, 278 }, { 34, 355 }, { 35, 556 }, { 36, 556 }, { 37, 889 }, { 38, 667 }, { 39, 191 },
                { 40, 333 }, { 41, 333 }, { 42, 389 }, { 43, 584 }, { 44, 278 }, { 45, 333 }, { 46, 278 }, { 47, 278 },
                { 48, 556 }, { 49, 556 }, { 50, 556 }, { 51, 556 }, { 52, 556 }, { 53, 556 }, { 54, 556 }, { 55, 556 },
                { 56, 556 }, { 57, 556 }, { 58, 278 }, { 59, 278 }, { 60, 584 }, { 61, 584 }, { 62, 584 }, { 63, 556 },
                { 64, 1015 }, { 65, 667 }, { 66, 667 }, { 67, 722 }, { 68, 722 }, { 69, 667 }, { 70, 611 }, { 71, 778 },
                { 72, 722 }, { 73, 278 }, { 74, 500 }, { 75, 667 }, { 76, 556 }, { 77, 833 }, { 78, 722 }, { 79, 778 },
                { 80, 667 }, { 81, 778 }, { 82, 722 }, { 83, 667 }, { 84, 611 }, { 85, 722 }, { 86, 667 }, { 87, 944 },
                { 88, 667 }, { 89, 667 }, { 90, 611 }, { 91, 278 }, { 92, 278 }, { 93, 278 }, { 94, 469 }, { 95, 556 },
                { 96, 333 }, { 97, 556 }, { 98, 556 }, { 99, 500 }, { 100, 556 }, { 101, 556 }, { 102, 278 }, { 103, 556 },
                { 104, 556 }, { 105, 222 }, { 106, 222 }, { 107, 500 }, { 108, 222 }, { 109, 833 }, { 110, 556 }, { 111, 556 },
                { 112, 556 }, { 113, 556 }, { 114, 333 }, { 115, 500 }, { 116, 278 }, { 117, 556 }, { 118, 500 }, { 119, 722 },
                { 120, 500 }, { 121, 500 }, { 122, 500 }, { 123, 334 }, { 124, 260 }, { 125, 334 }, { 126, 584 }
            };
        }

        private static Dictionary<int, int> GetHelveticaBoldWidths()
        {
            return new Dictionary<int, int>
            {
                { 32, 278 }, { 33, 333 }, { 34, 474 }, { 35, 556 }, { 36, 556 }, { 37, 889 }, { 38, 722 }, { 39, 238 },
                { 40, 333 }, { 41, 333 }, { 42, 389 }, { 43, 584 }, { 44, 278 }, { 45, 333 }, { 46, 278 }, { 47, 278 },
                { 48, 556 }, { 49, 556 }, { 50, 556 }, { 51, 556 }, { 52, 556 }, { 53, 556 }, { 54, 556 }, { 55, 556 },
                { 56, 556 }, { 57, 556 }, { 58, 333 }, { 59, 333 }, { 60, 584 }, { 61, 584 }, { 62, 584 }, { 63, 611 },
                { 64, 975 }, { 65, 722 }, { 66, 722 }, { 67, 722 }, { 68, 722 }, { 69, 667 }, { 70, 611 }, { 71, 778 },
                { 72, 722 }, { 73, 278 }, { 74, 556 }, { 75, 722 }, { 76, 611 }, { 77, 833 }, { 78, 722 }, { 79, 778 },
                { 80, 667 }, { 81, 778 }, { 82, 722 }, { 83, 667 }, { 84, 611 }, { 85, 722 }, { 86, 667 }, { 87, 944 },
                { 88, 667 }, { 89, 667 }, { 90, 611 }, { 91, 333 }, { 92, 278 }, { 93, 333 }, { 94, 584 }, { 95, 556 },
                { 96, 333 }, { 97, 556 }, { 98, 611 }, { 99, 556 }, { 100, 611 }, { 101, 556 }, { 102, 333 }, { 103, 611 },
                { 104, 611 }, { 105, 278 }, { 106, 278 }, { 107, 556 }, { 108, 278 }, { 109, 889 }, { 110, 611 }, { 111, 611 },
                { 112, 611 }, { 113, 611 }, { 114, 389 }, { 115, 556 }, { 116, 333 }, { 117, 611 }, { 118, 556 }, { 119, 778 },
                { 120, 556 }, { 121, 556 }, { 122, 500 }, { 123, 389 }, { 124, 280 }, { 125, 389 }, { 126, 584 }
            };
        }

        private static Dictionary<int, int> GetTimesRomanWidths()
        {
            return new Dictionary<int, int>
            {
                { 32, 250 }, { 33, 333 }, { 34, 408 }, { 35, 500 }, { 36, 500 }, { 37, 833 }, { 38, 778 }, { 39, 180 },
                { 40, 333 }, { 41, 333 }, { 42, 500 }, { 43, 564 }, { 44, 250 }, { 45, 333 }, { 46, 250 }, { 47, 278 },
                { 48, 500 }, { 49, 500 }, { 50, 500 }, { 51, 500 }, { 52, 500 }, { 53, 500 }, { 54, 500 }, { 55, 500 },
                { 56, 500 }, { 57, 500 }, { 58, 278 }, { 59, 278 }, { 60, 564 }, { 61, 564 }, { 62, 564 }, { 63, 444 },
                { 64, 921 }, { 65, 722 }, { 66, 667 }, { 67, 667 }, { 68, 722 }, { 69, 611 }, { 70, 556 }, { 71, 722 },
                { 72, 722 }, { 73, 333 }, { 74, 389 }, { 75, 722 }, { 76, 611 }, { 77, 889 }, { 78, 722 }, { 79, 722 },
                { 80, 556 }, { 81, 722 }, { 82, 667 }, { 83, 556 }, { 84, 611 }, { 85, 722 }, { 86, 722 }, { 87, 944 },
                { 88, 722 }, { 89, 722 }, { 90, 611 }, { 91, 333 }, { 92, 278 }, { 93, 333 }, { 94, 469 }, { 95, 500 },
                { 96, 333 }, { 97, 444 }, { 98, 500 }, { 99, 444 }, { 100, 500 }, { 101, 444 }, { 102, 333 }, { 103, 500 },
                { 104, 500 }, { 105, 278 }, { 106, 278 }, { 107, 500 }, { 108, 278 }, { 109, 778 }, { 110, 500 }, { 111, 500 },
                { 112, 500 }, { 113, 500 }, { 114, 333 }, { 115, 389 }, { 116, 278 }, { 117, 500 }, { 118, 500 }, { 119, 722 },
                { 120, 500 }, { 121, 500 }, { 122, 444 }, { 123, 480 }, { 124, 200 }, { 125, 480 }, { 126, 541 }
            };
        }

        private static Dictionary<int, int> GetTimesBoldWidths()
        {
            return new Dictionary<int, int>
            {
                { 32, 250 }, { 33, 333 }, { 34, 555 }, { 35, 500 }, { 36, 500 }, { 37, 1000 }, { 38, 833 }, { 39, 278 },
                { 40, 333 }, { 41, 333 }, { 42, 500 }, { 43, 570 }, { 44, 250 }, { 45, 333 }, { 46, 250 }, { 47, 278 },
                { 48, 500 }, { 49, 500 }, { 50, 500 }, { 51, 500 }, { 52, 500 }, { 53, 500 }, { 54, 500 }, { 55, 500 },
                { 56, 500 }, { 57, 500 }, { 58, 333 }, { 59, 333 }, { 60, 570 }, { 61, 570 }, { 62, 570 }, { 63, 500 },
                { 64, 930 }, { 65, 722 }, { 66, 667 }, { 67, 722 }, { 68, 722 }, { 69, 667 }, { 70, 611 }, { 71, 778 },
                { 72, 778 }, { 73, 389 }, { 74, 500 }, { 75, 778 }, { 76, 667 }, { 77, 944 }, { 78, 722 }, { 79, 778 },
                { 80, 611 }, { 81, 778 }, { 82, 722 }, { 83, 556 }, { 84, 667 }, { 85, 722 }, { 86, 722 }, { 87, 1000 },
                { 88, 722 }, { 89, 722 }, { 90, 667 }, { 91, 333 }, { 92, 278 }, { 93, 333 }, { 94, 581 }, { 95, 500 },
                { 96, 333 }, { 97, 500 }, { 98, 556 }, { 99, 444 }, { 100, 556 }, { 101, 444 }, { 102, 333 }, { 103, 500 },
                { 104, 556 }, { 105, 278 }, { 106, 333 }, { 107, 556 }, { 108, 278 }, { 109, 833 }, { 110, 556 }, { 111, 500 },
                { 112, 556 }, { 113, 556 }, { 114, 444 }, { 115, 389 }, { 116, 333 }, { 117, 556 }, { 118, 500 }, { 119, 722 },
                { 120, 500 }, { 121, 500 }, { 122, 444 }, { 123, 394 }, { 124, 220 }, { 125, 394 }, { 126, 520 }
            };
        }

        private static Dictionary<int, int> GetTimesItalicWidths()
        {
            return new Dictionary<int, int>
            {
                { 32, 250 }, { 33, 333 }, { 34, 420 }, { 35, 500 }, { 36, 500 }, { 37, 833 }, { 38, 778 }, { 39, 214 },
                { 40, 333 }, { 41, 333 }, { 42, 500 }, { 43, 675 }, { 44, 250 }, { 45, 333 }, { 46, 250 }, { 47, 278 },
                { 48, 500 }, { 49, 500 }, { 50, 500 }, { 51, 500 }, { 52, 500 }, { 53, 500 }, { 54, 500 }, { 55, 500 },
                { 56, 500 }, { 57, 500 }, { 58, 333 }, { 59, 333 }, { 60, 675 }, { 61, 675 }, { 62, 675 }, { 63, 500 },
                { 64, 920 }, { 65, 611 }, { 66, 611 }, { 67, 667 }, { 68, 722 }, { 69, 611 }, { 70, 611 }, { 71, 722 },
                { 72, 722 }, { 73, 333 }, { 74, 444 }, { 75, 667 }, { 76, 556 }, { 77, 833 }, { 78, 667 }, { 79, 722 },
                { 80, 611 }, { 81, 722 }, { 82, 611 }, { 83, 500 }, { 84, 556 }, { 85, 722 }, { 86, 611 }, { 87, 833 },
                { 88, 611 }, { 89, 556 }, { 90, 556 }, { 91, 389 }, { 92, 278 }, { 93, 389 }, { 94, 422 }, { 95, 500 },
                { 96, 333 }, { 97, 500 }, { 98, 500 }, { 99, 444 }, { 100, 500 }, { 101, 444 }, { 102, 278 }, { 103, 500 },
                { 104, 500 }, { 105, 278 }, { 106, 278 }, { 107, 444 }, { 108, 278 }, { 109, 722 }, { 110, 500 }, { 111, 500 },
                { 112, 500 }, { 113, 500 }, { 114, 389 }, { 115, 389 }, { 116, 278 }, { 117, 500 }, { 118, 444 }, { 119, 667 },
                { 120, 444 }, { 121, 444 }, { 122, 389 }, { 123, 400 }, { 124, 275 }, { 125, 400 }, { 126, 541 }
            };
        }

        private static Dictionary<int, int> GetTimesBoldItalicWidths()
        {
            return new Dictionary<int, int>
            {
                { 32, 250 }, { 33, 389 }, { 34, 555 }, { 35, 500 }, { 36, 500 }, { 37, 833 }, { 38, 778 }, { 39, 278 },
                { 40, 333 }, { 41, 333 }, { 42, 500 }, { 43, 570 }, { 44, 250 }, { 45, 333 }, { 46, 250 }, { 47, 278 },
                { 48, 500 }, { 49, 500 }, { 50, 500 }, { 51, 500 }, { 52, 500 }, { 53, 500 }, { 54, 500 }, { 55, 500 },
                { 56, 500 }, { 57, 500 }, { 58, 333 }, { 59, 333 }, { 60, 570 }, { 61, 570 }, { 62, 570 }, { 63, 500 },
                { 64, 832 }, { 65, 667 }, { 66, 667 }, { 67, 667 }, { 68, 722 }, { 69, 667 }, { 70, 667 }, { 71, 722 },
                { 72, 778 }, { 73, 389 }, { 74, 500 }, { 75, 667 }, { 76, 611 }, { 77, 889 }, { 78, 722 }, { 79, 722 },
                { 80, 611 }, { 81, 722 }, { 82, 667 }, { 83, 556 }, { 84, 611 }, { 85, 722 }, { 86, 667 }, { 87, 889 },
                { 88, 667 }, { 89, 611 }, { 90, 611 }, { 91, 333 }, { 92, 278 }, { 93, 333 }, { 94, 570 }, { 95, 500 },
                { 96, 333 }, { 97, 500 }, { 98, 500 }, { 99, 444 }, { 100, 500 }, { 101, 444 }, { 102, 333 }, { 103, 500 },
                { 104, 556 }, { 105, 278 }, { 106, 278 }, { 107, 500 }, { 108, 278 }, { 109, 778 }, { 110, 556 }, { 111, 500 },
                { 112, 500 }, { 113, 500 }, { 114, 389 }, { 115, 389 }, { 116, 278 }, { 117, 556 }, { 118, 444 }, { 119, 667 },
                { 120, 500 }, { 121, 444 }, { 122, 389 }, { 123, 348 }, { 124, 220 }, { 125, 348 }, { 126, 570 }
            };
        }
    }
}
