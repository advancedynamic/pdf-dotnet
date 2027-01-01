namespace PdfLib.Html
{
    /// <summary>A block that is placed in a line like a word, for "display: inline-block".</summary>
    internal sealed class InlineBox
    {
        /// <param name="minimumWidth">Narrowest width, to measure the content around it.</param>
        /// <param name="width">Width with margins.</param>
        /// <param name="height">Height with margins.</param>
        /// <param name="ascent">Distance from the top to the line on which the box stands.</param>
        /// <param name="align">Value of vertical-align.</param>
        /// <param name="canvas">Content, null if the box is only measured.</param>
        /// <param name="isText">Whether the line is only as high as its text.</param>
        /// <param name="floatSide">Side of the lines on which the box stands, "left" or "right", null if it is a part of a line.</param>
        public InlineBox(double minimumWidth, double width, double height = 0, double ascent = 0, string align = "baseline",
            Canvas? canvas = null, bool isText = false, string? floatSide = null)
        {
            MinimumWidth = minimumWidth;
            Width = width;
            Height = height;
            Ascent = ascent;
            Align = align;
            Canvas = canvas;
            IsText = isText;
            FloatSide = floatSide;
        }

        public double MinimumWidth { get; }

        public double Width { get; }

        public double Height { get; }

        public double Ascent { get; }

        public string Align { get; }

        public Canvas? Canvas { get; }

        public bool IsText { get; }

        public string? FloatSide { get; }
    }
}
