using System;
using System.Globalization;

namespace PdfLib.Layout
{
    /// <summary>An opaque RGB colour.</summary>
    public readonly struct PdfColor : IEquatable<PdfColor>
    {
        /// <summary>Creates a colour from 8 bit components.</summary>
        public PdfColor(byte r, byte g, byte b)
        {
            R = r;
            G = g;
            B = b;
        }

        /// <summary>Red component.</summary>
        public byte R { get; }

        /// <summary>Green component.</summary>
        public byte G { get; }

        /// <summary>Blue component.</summary>
        public byte B { get; }

        /// <summary>Black.</summary>
        public static PdfColor Black => new PdfColor(0, 0, 0);

        /// <inheritdoc />
        public bool Equals(PdfColor other) => R == other.R && G == other.G && B == other.B;

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is PdfColor other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() => (R << 16) | (G << 8) | B;

        internal string Operands => string.Format(CultureInfo.InvariantCulture, "{0:0.###} {1:0.###} {2:0.###}",
            R / 255.0, G / 255.0, B / 255.0);
    }

    /// <summary>Line style of a border.</summary>
    public enum PdfLineStyle
    {
        /// <summary>Continuous line.</summary>
        Solid,

        /// <summary>Dashed line.</summary>
        Dashed,

        /// <summary>Dotted line.</summary>
        Dotted,

        /// <summary>Two thin lines.</summary>
        Double
    }

    /// <summary>One side of a border, or a standalone line.</summary>
    public readonly struct PdfPen
    {
        /// <summary>Creates a pen.</summary>
        public PdfPen(PdfColor color, double width = 1, PdfLineStyle style = PdfLineStyle.Solid)
        {
            Color = color;
            Width = width;
            Style = style;
        }

        /// <summary>Line colour.</summary>
        public PdfColor Color { get; }

        /// <summary>Line width in points.</summary>
        public double Width { get; }

        /// <summary>Line style.</summary>
        public PdfLineStyle Style { get; }
    }

    /// <summary>Horizontal alignment.</summary>
    public enum PdfAlign
    {
        /// <summary>Left.</summary>
        Left,

        /// <summary>Centre.</summary>
        Center,

        /// <summary>Right.</summary>
        Right
    }

    /// <summary>Vertical alignment.</summary>
    public enum PdfVerticalAlign
    {
        /// <summary>Top.</summary>
        Top,

        /// <summary>Middle.</summary>
        Middle,

        /// <summary>Bottom.</summary>
        Bottom
    }

    /// <summary>Appearance of a run of text.</summary>
    public sealed class PdfTextStyle
    {
        /// <summary>Font family as registered in the <see cref="FontLibrary"/>.</summary>
        public string Family { get; set; } = "Arial";

        /// <summary>Size in points.</summary>
        public double Size { get; set; } = 10;

        /// <summary>Bold.</summary>
        public bool Bold { get; set; }

        /// <summary>Italic.</summary>
        public bool Italic { get; set; }

        /// <summary>Underline.</summary>
        public bool Underline { get; set; }

        /// <summary>Text colour.</summary>
        public PdfColor Color { get; set; } = PdfColor.Black;
    }
}
