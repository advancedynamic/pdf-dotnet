using System;
using System.Collections.Generic;
using System.Linq;

namespace PdfLib.Html
{
    /// <summary>A side of a box.</summary>
    internal enum Side
    {
        Top,
        Right,
        Bottom,
        Left,
    }

    /// <summary>Background and borders of a box on a <see cref="Canvas"/>.</summary>
    internal sealed class BoxDecoration
    {
        /// <param name="x">Left edge.</param>
        /// <param name="top">Upper edge.</param>
        /// <param name="width">Width.</param>
        /// <param name="background">Color of the area.</param>
        /// <param name="borders">Width, color and "dashed" or "dotted" by side.</param>
        /// <param name="radii">Radius of the corners from the upper left, clockwise, and whether it is a part of the size.</param>
        public BoxDecoration(double x, double top, double width, Rgba? background,
            Dictionary<Side, (double Width, Rgba Color, string? Dash)>? borders = null, (double Radius, bool IsPart)[]? radii = null)
        {
            X = x;
            Top = top;
            Bottom = top;
            Width = width;
            Background = background;
            Borders = borders ?? new Dictionary<Side, (double, Rgba, string?)>();
            Radii = radii ?? Array.Empty<(double, bool)>();
        }

        public double X { get; set; }

        public double Top { get; set; }

        public double Width { get; set; }

        public double Bottom { get; set; }

        public Rgba? Background { get; }

        public Dictionary<Side, (double Width, Rgba Color, string? Dash)> Borders { get; }

        public (double Radius, bool IsPart)[] Radii { get; }

        public double Opacity { get; set; } = 1;

        /// <summary>Gets or sets a transformation around the upper left corner.</summary>
        public Matrix? Transform { get; set; }

        /// <summary>Gets the width of the borders that the box next to this one draws.</summary>
        public Dictionary<Side, double> Shared { get; } = new Dictionary<Side, double>();

        /// <summary>Gets or sets whether the dashes of borders in the same place have to match, as in a table.</summary>
        public bool AlignsDashes { get; set; }

        /// <summary>Gets the radii for a height, small enough to fit. The result is empty without round corners.</summary>
        public double[] GetRadii(double height)
        {
            var radii = Radii.Select(radius => radius.IsPart ? radius.Radius * Math.Min(Width, height) : radius.Radius).ToArray();
            if (radii.Length != 4 || radii.Sum() <= 0)
                return Array.Empty<double>();

            var horizontal = Math.Max(0.001, Math.Max(radii[0] + radii[1], radii[2] + radii[3]));
            var vertical = Math.Max(0.001, Math.Max(radii[0] + radii[3], radii[1] + radii[2]));
            var scale = Math.Min(1, Math.Min(Width / horizontal, height / vertical));
            return radii.Select(radius => radius * scale).ToArray();
        }
    }
}
