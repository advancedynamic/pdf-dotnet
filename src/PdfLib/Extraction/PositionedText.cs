namespace PdfLib.Extraction
{
    /// <summary>
    /// A stretch of text with its position. Coordinates are points on the page as displayed, with the origin at the bottom
    /// left. On a page without /Rotate they are the coordinates of the page itself, so they can be used to draw on it.
    /// </summary>
    public sealed class PositionedText
    {
        internal PositionedText(
            string text, double x, double y, double width, double fontSize, TextFont font, double angle, bool hasSpaceBefore)
        {
            Text = text;
            X = x;
            Y = y;
            Width = width;
            FontSize = fontSize;
            FontName = font.Name;
            IsBold = font.IsBold;
            IsItalic = font.IsItalic;
            Angle = angle;
            HasSpaceBefore = hasSpaceBefore;
        }

        /// <summary>Gets the text. U+FFFD stands for characters that the document does not identify.</summary>
        public string Text { get; }

        /// <summary>Gets the start of the baseline.</summary>
        public double X { get; }

        /// <summary>Gets the height of the baseline.</summary>
        public double Y { get; }

        /// <summary>Gets the length along the baseline.</summary>
        public double Width { get; }

        /// <summary>Gets the visible size in points, after all transformations.</summary>
        public double FontSize { get; }

        /// <summary>Gets the PostScript name without a subset prefix.</summary>
        public string FontName { get; }

        /// <summary>Gets whether the font is bold.</summary>
        public bool IsBold { get; }

        /// <summary>Gets whether the font is italic.</summary>
        public bool IsItalic { get; }

        /// <summary>Gets the writing direction in degrees, counter-clockwise. It is 0 for horizontal text.</summary>
        public double Angle { get; }

        /// <summary>Gets whether white space separates it from the previous text on the line.</summary>
        public bool HasSpaceBefore { get; }
    }
}
