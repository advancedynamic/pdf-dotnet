using System;
using System.Collections.Generic;
using PdfLib.Color;

namespace PdfLib.Content.Graphics
{
    /// <summary>
    /// A shape with stroke and fill properties.
    /// </summary>
    public sealed class Shape
    {
        /// <summary>
        /// Butt line cap.
        /// </summary>
        public const int CapButt = 0;

        /// <summary>
        /// Round line cap.
        /// </summary>
        public const int CapRound = 1;

        /// <summary>
        /// Square line cap.
        /// </summary>
        public const int CapSquare = 2;

        /// <summary>
        /// Miter line join.
        /// </summary>
        public const int JoinMiter = 0;

        /// <summary>
        /// Round line join.
        /// </summary>
        public const int JoinRound = 1;

        /// <summary>
        /// Bevel line join.
        /// </summary>
        public const int JoinBevel = 2;

        private readonly Path _path;
        private IColor _fillColor;
        private IColor _strokeColor;
        private double _strokeWidth = 1.0;
        private int _lineCap;
        private int _lineJoin;
        private double _miterLimit = 10.0;
        private double[] _dashPattern = new double[0];
        private double _dashPhase;
        private bool _evenOddFill;

        /// <summary>
        /// Creates a new shape from a path.
        /// </summary>
        public Shape(Path path)
        {
            _path = path;
        }

        /// <summary>
        /// Creates a new shape from a path.
        /// </summary>
        public static Shape FromPath(Path path)
        {
            return new Shape(path);
        }

        // Factory methods for common shapes

        /// <summary>
        /// Creates a rectangle.
        /// </summary>
        public static Shape Rectangle(double x, double y, double width, double height)
        {
            var path = Path.Create()
                .MoveTo(x, y)
                .LineTo(x + width, y)
                .LineTo(x + width, y + height)
                .LineTo(x, y + height)
                .Close();

            return new Shape(path);
        }

        /// <summary>
        /// Creates a rounded rectangle.
        /// </summary>
        public static Shape RoundedRectangle(double x, double y, double width, double height, double radius)
        {
            radius = Math.Min(radius, Math.Min(width / 2, height / 2));

            var path = Path.Create()
                .MoveTo(x + radius, y)
                .LineTo(x + width - radius, y)
                .Arc(x + width - radius, y + radius, radius, -90, 0)
                .LineTo(x + width, y + height - radius)
                .Arc(x + width - radius, y + height - radius, radius, 0, 90)
                .LineTo(x + radius, y + height)
                .Arc(x + radius, y + height - radius, radius, 90, 180)
                .LineTo(x, y + radius)
                .Arc(x + radius, y + radius, radius, 180, 270)
                .Close();

            return new Shape(path);
        }

        /// <summary>
        /// Creates a circle.
        /// </summary>
        public static Shape Circle(double cx, double cy, double radius)
        {
            return Ellipse(cx, cy, radius, radius);
        }

        /// <summary>
        /// Creates an ellipse.
        /// </summary>
        public static Shape Ellipse(double cx, double cy, double rx, double ry)
        {
            const double kappa = 0.5522847498;
            var ox = rx * kappa;
            var oy = ry * kappa;

            var path = Path.Create()
                .MoveTo(cx - rx, cy)
                .CurveTo(cx - rx, cy + oy, cx - ox, cy + ry, cx, cy + ry)
                .CurveTo(cx + ox, cy + ry, cx + rx, cy + oy, cx + rx, cy)
                .CurveTo(cx + rx, cy - oy, cx + ox, cy - ry, cx, cy - ry)
                .CurveTo(cx - ox, cy - ry, cx - rx, cy - oy, cx - rx, cy)
                .Close();

            return new Shape(path);
        }

        /// <summary>
        /// Creates a line.
        /// </summary>
        public static Shape Line(double x1, double y1, double x2, double y2)
        {
            var path = Path.Create()
                .MoveTo(x1, y1)
                .LineTo(x2, y2);

            return new Shape(path).Stroke(RgbColor.Black());
        }

        /// <summary>
        /// Creates a polygon.
        /// </summary>
        public static Shape Polygon(double[][] points)
        {
            if (points.Length < 3)
            {
                throw new ArgumentException("Polygon requires at least 3 points");
            }

            var path = Path.Create().MoveTo(points[0][0], points[0][1]);

            for (var i = 1; i < points.Length; i++)
            {
                path.LineTo(points[i][0], points[i][1]);
            }

            path.Close();

            return new Shape(path);
        }

        /// <summary>
        /// Creates a regular polygon (equilateral).
        /// </summary>
        public static Shape RegularPolygon(double cx, double cy, double radius, int sides)
        {
            if (sides < 3)
            {
                throw new ArgumentException("Polygon requires at least 3 sides");
            }

            var points = new double[sides][];
            var angleStep = 2 * Math.PI / sides;
            var startAngle = -Math.PI / 2;

            for (var i = 0; i < sides; i++)
            {
                var angle = startAngle + i * angleStep;
                points[i] = new[] { cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle) };
            }

            return Polygon(points);
        }

        /// <summary>
        /// Creates a star.
        /// </summary>
        public static Shape Star(double cx, double cy, double outerRadius, double innerRadius, int points)
        {
            if (points < 3)
            {
                throw new ArgumentException("Star requires at least 3 points");
            }

            var vertices = new double[points * 2][];
            var angleStep = Math.PI / points;
            var startAngle = -Math.PI / 2;

            for (var i = 0; i < points * 2; i++)
            {
                var angle = startAngle + i * angleStep;
                var radius = i % 2 == 0 ? outerRadius : innerRadius;
                vertices[i] = new[] { cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle) };
            }

            return Polygon(vertices);
        }

        // Getters

        /// <summary>
        /// Gets the path.
        /// </summary>
        public Path Path => _path;

        /// <summary>
        /// Gets the fill color.
        /// </summary>
        public IColor FillColor => _fillColor;

        /// <summary>
        /// Gets the stroke color.
        /// </summary>
        public IColor StrokeColor => _strokeColor;

        /// <summary>
        /// Gets the stroke width.
        /// </summary>
        public double StrokeWidth => _strokeWidth;

        // Fluent setters

        /// <summary>
        /// Sets the fill color.
        /// </summary>
        public Shape Fill(IColor color)
        {
            _fillColor = color;
            return this;
        }

        /// <summary>
        /// Sets the stroke color and width.
        /// </summary>
        public Shape Stroke(IColor color, double width = 1.0)
        {
            _strokeColor = color;
            _strokeWidth = width;
            return this;
        }

        /// <summary>
        /// Sets the stroke width.
        /// </summary>
        public Shape SetStrokeWidth(double width)
        {
            _strokeWidth = width;
            return this;
        }

        /// <summary>
        /// Sets the line cap style.
        /// </summary>
        public Shape SetLineCap(int cap)
        {
            _lineCap = cap;
            return this;
        }

        /// <summary>
        /// Sets the line join style.
        /// </summary>
        public Shape SetLineJoin(int join)
        {
            _lineJoin = join;
            return this;
        }

        /// <summary>
        /// Sets the miter limit.
        /// </summary>
        public Shape SetMiterLimit(double limit)
        {
            _miterLimit = limit;
            return this;
        }

        /// <summary>
        /// Sets the dash pattern.
        /// </summary>
        public Shape SetDashPattern(double[] pattern, double phase = 0.0)
        {
            _dashPattern = pattern;
            _dashPhase = phase;
            return this;
        }

        /// <summary>
        /// Sets whether to use even-odd fill rule.
        /// </summary>
        public Shape SetEvenOddFill(bool evenOdd)
        {
            _evenOddFill = evenOdd;
            return this;
        }

        /// <summary>
        /// Renders the shape to a content stream.
        /// </summary>
        public void Render(ContentStream stream)
        {
            var hasFill = _fillColor != null;
            var hasStroke = _strokeColor != null;

            if (!hasFill && !hasStroke)
            {
                return;
            }

            stream.SaveState();

            if (hasStroke)
            {
                stream.SetStrokeColor(_strokeColor);
                stream.SetLineWidth(_strokeWidth);
                stream.SetLineCap(_lineCap);
                stream.SetLineJoin(_lineJoin);
                stream.SetMiterLimit(_miterLimit);

                if (_dashPattern.Length > 0)
                {
                    stream.SetDashPattern(_dashPattern, _dashPhase);
                }
            }

            if (hasFill)
            {
                stream.SetFillColor(_fillColor);
            }

            _path.ApplyTo(stream);

            if (hasFill && hasStroke)
            {
                if (_evenOddFill)
                {
                    stream.FillAndStrokeEvenOdd();
                }
                else
                {
                    stream.FillAndStroke();
                }
            }
            else if (hasFill)
            {
                if (_evenOddFill)
                {
                    stream.FillEvenOdd();
                }
                else
                {
                    stream.Fill();
                }
            }
            else
            {
                stream.Stroke();
            }

            stream.RestoreState();
        }
    }
}
