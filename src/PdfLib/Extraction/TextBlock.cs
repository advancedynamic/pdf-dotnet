namespace PdfLib.Extraction
{
    /// <summary>A part of a page: a <see cref="TextLine"/> or a <see cref="TextTable"/>.</summary>
    public abstract class TextBlock
    {
        private protected TextBlock()
        {
        }

        /// <summary>Gets the text. A table has one line for each row, with tabs between the cells.</summary>
        public abstract string GetText();
    }
}
