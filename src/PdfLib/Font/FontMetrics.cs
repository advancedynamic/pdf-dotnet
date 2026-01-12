using System;
using System.Collections.Generic;

namespace PdfLib.Font
{
    /// <summary>
    /// Font metrics data.
    /// All measurements are in font units (1/1000 em) unless otherwise specified.
    /// </summary>
    public sealed class FontMetrics
    {
        private readonly Dictionary<int, int> _widths;
        private readonly int[] _bbox;

        /// <summary>
        /// Gets the ascender height in font units.
        /// </summary>
        public int Ascender { get; }

        /// <summary>
        /// Gets the descender depth in font units (usually negative).
        /// </summary>
        public int Descender { get; }

        /// <summary>
        /// Gets the line gap in font units.
        /// </summary>
        public int LineGap { get; }

        /// <summary>
        /// Gets the cap height in font units.
        /// </summary>
        public int CapHeight { get; }

        /// <summary>
        /// Gets the x-height in font units.
        /// </summary>
        public int XHeight { get; }

        /// <summary>
        /// Gets the units per em.
        /// </summary>
        public int UnitsPerEm { get; }

        /// <summary>
        /// Gets the underline position in font units.
        /// </summary>
        public int UnderlinePosition { get; }

        /// <summary>
        /// Gets the underline thickness in font units.
        /// </summary>
        public int UnderlineThickness { get; }

        /// <summary>
        /// Gets the vertical stem width.
        /// </summary>
        public int StemV { get; }

        /// <summary>
        /// Gets the horizontal stem width.
        /// </summary>
        public int StemH { get; }

        /// <summary>
        /// Gets the italic angle in degrees.
        /// </summary>
        public int ItalicAngle { get; }

        /// <summary>
        /// Gets the font flags.
        /// </summary>
        public int Flags { get; }

        /// <summary>
        /// Gets the default character width.
        /// </summary>
        public int DefaultWidth { get; }

        /// <summary>
        /// Gets the missing character width.
        /// </summary>
        public int MissingWidth { get; }

        /// <summary>
        /// Gets the line height (ascender - descender + line gap).
        /// </summary>
        public int LineHeight => Ascender - Descender + LineGap;

        /// <summary>
        /// Creates font metrics.
        /// </summary>
        public FontMetrics(
            int ascender,
            int descender,
            int lineGap,
            int capHeight,
            int xHeight,
            int unitsPerEm,
            int underlinePosition,
            int underlineThickness,
            int stemV,
            int stemH,
            int italicAngle,
            int flags,
            int defaultWidth,
            Dictionary<int, int> widths,
            int[] bbox,
            int missingWidth = 0)
        {
            Ascender = ascender;
            Descender = descender;
            LineGap = lineGap;
            CapHeight = capHeight;
            XHeight = xHeight;
            UnitsPerEm = unitsPerEm;
            UnderlinePosition = underlinePosition;
            UnderlineThickness = underlineThickness;
            StemV = stemV;
            StemH = stemH;
            ItalicAngle = italicAngle;
            Flags = flags;
            DefaultWidth = defaultWidth;
            MissingWidth = missingWidth;
            _widths = new Dictionary<int, int>(widths);
            _bbox = (int[])bbox.Clone();
        }

        /// <summary>
        /// Gets the width of a character by code point.
        /// </summary>
        public int GetWidth(int charCode)
        {
            if (_widths.TryGetValue(charCode, out var width))
                return width;
            return MissingWidth != 0 ? MissingWidth : DefaultWidth;
        }

        /// <summary>
        /// Gets all character widths.
        /// </summary>
        public IReadOnlyDictionary<int, int> GetWidths()
        {
            return _widths;
        }

        /// <summary>
        /// Gets the font bounding box [llx, lly, urx, ury].
        /// </summary>
        public int[] GetBoundingBox()
        {
            return (int[])_bbox.Clone();
        }

        // Font flags (PDF Reference 9.8.2)

        /// <summary>
        /// Gets whether the font is fixed pitch.
        /// </summary>
        public bool IsFixedPitch => (Flags & 0x0001) != 0;

        /// <summary>
        /// Gets whether the font is serif.
        /// </summary>
        public bool IsSerif => (Flags & 0x0002) != 0;

        /// <summary>
        /// Gets whether the font is symbolic.
        /// </summary>
        public bool IsSymbolic => (Flags & 0x0004) != 0;

        /// <summary>
        /// Gets whether the font is script.
        /// </summary>
        public bool IsScript => (Flags & 0x0008) != 0;

        /// <summary>
        /// Gets whether the font is non-symbolic.
        /// </summary>
        public bool IsNonSymbolic => (Flags & 0x0020) != 0;

        /// <summary>
        /// Gets whether the font is italic.
        /// </summary>
        public bool IsItalic => (Flags & 0x0040) != 0;

        /// <summary>
        /// Gets whether the font is all caps.
        /// </summary>
        public bool IsAllCap => (Flags & 0x10000) != 0;

        /// <summary>
        /// Gets whether the font is small caps.
        /// </summary>
        public bool IsSmallCap => (Flags & 0x20000) != 0;

        /// <summary>
        /// Gets whether the font is force bold.
        /// </summary>
        public bool IsForceBold => (Flags & 0x40000) != 0;

        /// <summary>
        /// Scales a font unit value to a specific point size.
        /// </summary>
        public double Scale(int value, double fontSize)
        {
            return (value * fontSize) / UnitsPerEm;
        }

        /// <summary>
        /// Calculates text width at a specific point size.
        /// </summary>
        public double CalculateWidth(int[] charCodes, double fontSize)
        {
            int width = 0;
            foreach (var code in charCodes)
            {
                width += GetWidth(code);
            }
            return Scale(width, fontSize);
        }
    }
}
