using System;
using System.Collections.Generic;

namespace PdfLib.Font
{
    /// <summary>Splits text into Unicode code points.</summary>
    internal static class CodePoints
    {
        /// <summary>
        /// Gets the code points of a text. Tabs and line breaks, which have no glyph, become spaces.
        /// </summary>
        /// <exception cref="ArgumentException">The text has half of a surrogate pair.</exception>
        public static IEnumerable<int> Of(string text)
        {
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c >= '\t' && c <= '\r')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                        i++;
                    yield return ' ';
                }
                else if (!char.IsSurrogate(c))
                {
                    yield return c;
                }
                else if (i + 1 < text.Length && char.IsSurrogatePair(c, text[i + 1]))
                {
                    yield return char.ConvertToUtf32(c, text[++i]);
                }
                else
                {
                    throw new ArgumentException("Text is not valid Unicode", nameof(text));
                }
            }
        }

        /// <summary>Checks if a font has a character, which can be outside the basic plane.</summary>
        public static bool HasCharacter(IFont font, int codePoint) => font is TrueTypeFont trueType
            ? trueType.HasCodePoint(codePoint)
            : codePoint <= 0xFFFF && font.HasCharacter((char)codePoint);
    }
}
