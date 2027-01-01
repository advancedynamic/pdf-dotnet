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
        public InlineBox(double minimumWidth, double width, double height = 0, double ascent = 0, string align = "baseline",
            Canvas? canvas = null, bool isText = false)
        {
            MinimumWidth = minimumWidth;
            Width = width;
            Height = height;
            Ascent = ascent;
            Align = align;
            Canvas = canvas;
            IsText = isText;
        }

        public double MinimumWidth { get; }

        public double Width { get; }

        public double Height { get; }

        public double Ascent { get; }

        public string Align { get; }

        public Canvas? Canvas { get; }

        public bool IsText { get; }
    }
}
