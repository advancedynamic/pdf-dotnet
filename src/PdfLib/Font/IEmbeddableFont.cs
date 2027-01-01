using System;
using PdfLib.Parser.Objects;

namespace PdfLib.Font
{
    /// <summary>A font whose program is written to the document.</summary>
    internal interface IEmbeddableFont : IFont
    {
        /// <summary>Gets the character codes of a text, and marks its characters as used.</summary>
        byte[] EncodeText(string text);

        /// <summary>Writes the font with the characters that were used so far.</summary>
        /// <param name="add">Adds an object to the file.</param>
        PdfReference WriteTo(Func<PdfObject, PdfReference> add);
    }
}
