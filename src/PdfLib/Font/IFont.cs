using PdfLib.Parser.Objects;

namespace PdfLib.Font
{
    /// <summary>
    /// Interface for PDF fonts.
    /// PDF supports several font types:
    /// - Type 1: PostScript fonts (includes the standard 14 fonts)
    /// - TrueType: TTF/OTF fonts
    /// - Type 0: Composite fonts (for CJK and Unicode)
    /// - Type 3: User-defined fonts
    /// </summary>
    public interface IFont
    {
        /// <summary>
        /// Gets the font name as it appears in the PDF.
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Gets the PostScript name of the font.
        /// </summary>
        string PostScriptName { get; }

        /// <summary>
        /// Gets the PDF font type.
        /// </summary>
        string Type { get; }

        /// <summary>
        /// Gets the encoding used by this font.
        /// </summary>
        string Encoding { get; }

        /// <summary>
        /// Gets whether this font is embedded in the PDF.
        /// </summary>
        bool IsEmbedded { get; }

        /// <summary>
        /// Checks if this font supports a specific character.
        /// </summary>
        bool HasCharacter(char c);

        /// <summary>
        /// Gets the width of a string in points.
        /// </summary>
        /// <param name="text">The text to measure</param>
        /// <param name="fontSize">The font size in points</param>
        /// <returns>Width in points</returns>
        double GetTextWidth(string text, double fontSize);

        /// <summary>
        /// Gets the width of a single character in font units (1/1000 em).
        /// </summary>
        int GetCharWidth(char c);

        /// <summary>
        /// Gets the font metrics.
        /// </summary>
        FontMetrics Metrics { get; }

        /// <summary>
        /// Gets the ascender height in font units (1/1000 em).
        /// </summary>
        int Ascender { get; }

        /// <summary>
        /// Gets the descender depth in font units (1/1000 em).
        /// Usually negative.
        /// </summary>
        int Descender { get; }

        /// <summary>
        /// Gets the line height (ascender - descender + line gap).
        /// </summary>
        int LineHeight { get; }

        /// <summary>
        /// Gets the cap height in font units.
        /// </summary>
        int CapHeight { get; }

        /// <summary>
        /// Gets the x-height in font units.
        /// </summary>
        int XHeight { get; }

        /// <summary>
        /// Gets the underline position in font units.
        /// </summary>
        int UnderlinePosition { get; }

        /// <summary>
        /// Gets the underline thickness in font units.
        /// </summary>
        int UnderlineThickness { get; }

        /// <summary>
        /// Converts to PDF dictionary for embedding.
        /// </summary>
        PdfDictionary ToDictionary();
    }
}
