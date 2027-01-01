using PdfLib.Content.Image;

namespace PdfLib.Html
{
    internal enum LayoutElementType
    {
        Text,
        Image,
        Rectangle,
    }

    /// <summary>
    /// Something with a place on a page. X is the left edge. Y is the baseline of text and the bottom edge of the rest.
    /// </summary>
    internal sealed class LayoutElement
    {
        private double _opacity = 1;

        private LayoutElement(LayoutElementType type, double x, double y, double width, double height)
        {
            Type = type;
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public LayoutElementType Type { get; }

        public double X { get; set; }

        public double Y { get; set; }

        public double Width { get; }

        public double Height { get; }

        /// <summary>Gets the text and its style, without the parts that are on other lines.</summary>
        public TextRun? Run { get; private set; }

        public string Text { get; private set; } = "";

        public Image? Image { get; private set; }

        /// <summary>Gets the address, if this is a link.</summary>
        public string? Href => Run?.Href;

        /// <summary>Gets the color of a rectangle.</summary>
        public Rgba Color { get; private set; }

        /// <summary>Gets the width of the line around a rectangle, or null if it is filled.</summary>
        public double? LineWidth { get; private set; }

        /// <summary>Gets or sets the radii of the corners from the upper left, clockwise. Empty without round corners.</summary>
        public double[] Radii { get; set; } = System.Array.Empty<double>();

        /// <summary>Gets or sets the style of a border, "dashed" or "dotted", or null if it is solid.</summary>
        public string? Dash { get; set; }

        /// <summary>Gets or sets whether the dashes run from bottom to top.</summary>
        public bool IsVertical { get; set; }

        /// <summary>Gets or sets whether lines that cover each other must have the same dashes.</summary>
        public bool AlignsDashes { get; set; }

        /// <summary>Gets or sets the area outside of which nothing is drawn, from the place of this element.</summary>
        public ClipArea? Clip { get; set; }

        /// <summary>Gets a transformation around the place of this element.</summary>
        public Matrix? Transform { get; private set; }

        public double Opacity => _opacity * (Type == LayoutElementType.Text ? Run!.Color.Alpha
            : Type == LayoutElementType.Rectangle ? Color.Alpha : 1);

        public static LayoutElement CreateText(TextRun run, string text, double x, double y, double width) =>
            new LayoutElement(LayoutElementType.Text, x, y, width, run.FontSize) { Run = run, Text = text };

        public static LayoutElement CreateImage(TextRun run, double x, double y) =>
            new LayoutElement(LayoutElementType.Image, x, y, run.Width, run.Height) { Run = run, Image = run.Image };

        public static LayoutElement Fill(Rgba color, double x, double y, double width, double height) =>
            new LayoutElement(LayoutElementType.Rectangle, x, y, width, height) { Color = color };

        public static LayoutElement Outline(Rgba color, double lineWidth, double x, double y, double width, double height) =>
            new LayoutElement(LayoutElementType.Rectangle, x, y, width, height) { Color = color, LineWidth = lineWidth };

        public LayoutElement Clone() => (LayoutElement)MemberwiseClone();

        /// <summary>Makes the element more transparent, or transforms it around a point relative to its place.</summary>
        public void AddEffect(double opacity, Matrix? matrix, double x, double y)
        {
            _opacity *= opacity;
            if (matrix != null)
                Transform = Matrix.Append(Transform, matrix, x, y);
        }

        /// <summary>A rectangle with round corners.</summary>
        internal sealed class ClipArea
        {
            public ClipArea(double x, double y, double width, double height, double[] radii)
            {
                X = x;
                Y = y;
                Width = width;
                Height = height;
                Radii = radii;
            }

            public double X { get; }

            public double Y { get; }

            public double Width { get; }

            public double Height { get; }

            public double[] Radii { get; }
        }
    }
}
