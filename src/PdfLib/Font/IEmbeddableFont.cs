using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Font
{
    /// <summary>A font whose program is written to the document.</summary>
    internal interface IEmbeddableFont : IFont
    {
        /// <summary>Gets the character codes of a text, and marks its characters as used.</summary>
        byte[] EncodeText(string text);

        /// <summary>Writes the font with the characters that were used so far.</summary>
        PdfReference WriteTo(PdfWriter writer);
    }
}
