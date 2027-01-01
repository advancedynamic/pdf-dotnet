using System.Collections.Generic;
using PdfLib.Content.Image;
using PdfLib.Html;

namespace PdfLib.Conversion
{
    internal enum PptxGeometry
    {
        Rectangle,
        Ellipse,
        Line
    }

    /// <summary>A shape on a slide. Lengths are in points, measured from the upper left corner.</summary>
    internal sealed class PptxShape
    {
        public PptxShape(double x, double y, double width, double height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public double X { get; }

        public double Y { get; }

        public double Width { get; }

        public double Height { get; }

        public PptxGeometry Geometry { get; set; }

        /// <summary>Gets or sets whether a line goes from the lower left to the upper right.</summary>
        public bool IsRising { get; set; }

        public Rgba? Fill { get; set; }

        public Rgba? Stroke { get; set; }

        public double StrokeWidth { get; set; } = 0.75;

        public Image? Image { get; set; }

        public List<PptxParagraph> Paragraphs { get; } = new List<PptxParagraph>();

        /// <summary>Gets or sets the vertical position of the text: "t", "ctr" or "b".</summary>
        public string Anchor { get; set; } = "t";

        /// <summary>Gets or sets whether the text as a whole is centered between the sides.</summary>
        public bool IsCentered { get; set; }

        /// <summary>Gets or sets whether long lines are broken at the width of the shape.</summary>
        public bool Wraps { get; set; } = true;

        /// <summary>Gets the left, top, right and bottom distance of the text.</summary>
        public double[] Insets { get; } = { 7.2, 3.6, 7.2, 3.6 };
    }

    /// <summary>A paragraph in a shape.</summary>
    internal sealed class PptxParagraph
    {
        public List<TextRun> Runs { get; } = new List<TextRun>();

        public TextRun? Marker { get; set; }

        public string Align { get; set; } = "left";

        public double MarginLeft { get; set; }

        public double Indent { get; set; }

        public double SpaceBefore { get; set; }

        public double SpaceAfter { get; set; }
    }
}
