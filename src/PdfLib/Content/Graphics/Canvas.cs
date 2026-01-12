using PdfLib.Color;
using PdfLib.Content.Text;
using PdfLib.Font;

namespace PdfLib.Content.Graphics
{
    /// <summary>
    /// High-level drawing canvas for PDF pages.
    /// Provides a convenient API for drawing shapes, text, and images.
    /// </summary>
    public sealed class Canvas
    {
        private readonly ContentStream _stream;
        private readonly double _width;
        private readonly double _height;

        private IColor _fillColor;
        private IColor _strokeColor;
        private double _lineWidth = 1.0;
        private IFont _font;
        private double _fontSize = 12;

        /// <summary>
        /// Creates a new canvas with the given dimensions.
        /// </summary>
        public Canvas(double width, double height)
        {
            _width = width;
            _height = height;
            _stream = new ContentStream();
            _fillColor = RgbColor.Black();
            _strokeColor = RgbColor.Black();
        }

        /// <summary>
        /// Creates a new canvas with the given dimensions.
        /// </summary>
        public static Canvas Create(double width, double height)
        {
            return new Canvas(width, height);
        }

        /// <summary>
        /// Gets the content stream.
        /// </summary>
        public ContentStream ContentStream => _stream;

        /// <summary>
        /// Gets the canvas width.
        /// </summary>
        public double Width => _width;

        /// <summary>
        /// Gets the canvas height.
        /// </summary>
        public double Height => _height;

        // State management

        /// <summary>
        /// Saves the current graphics state.
        /// </summary>
        public Canvas Save()
        {
            _stream.SaveState();
            return this;
        }

        /// <summary>
        /// Restores the previous graphics state.
        /// </summary>
        public Canvas Restore()
        {
            _stream.RestoreState();
            return this;
        }

        // Color and style

        /// <summary>
        /// Sets the fill color.
        /// </summary>
        public Canvas SetFillColor(IColor color)
        {
            _fillColor = color;
            return this;
        }

        /// <summary>
        /// Sets the stroke color.
        /// </summary>
        public Canvas SetStrokeColor(IColor color)
        {
            _strokeColor = color;
            return this;
        }

        /// <summary>
        /// Sets both fill and stroke color.
        /// </summary>
        public Canvas SetColor(IColor color)
        {
            _fillColor = color;
            _strokeColor = color;
            return this;
        }

        /// <summary>
        /// Sets the line width for strokes.
        /// </summary>
        public Canvas SetLineWidth(double width)
        {
            _lineWidth = width;
            return this;
        }

        /// <summary>
        /// Sets the current font.
        /// </summary>
        public Canvas SetFont(IFont font, double size)
        {
            _font = font;
            _fontSize = size;
            return this;
        }

        // Transformations

        /// <summary>
        /// Translates the coordinate system.
        /// </summary>
        public Canvas Translate(double x, double y)
        {
            _stream.Translate(x, y);
            return this;
        }

        /// <summary>
        /// Scales the coordinate system.
        /// </summary>
        public Canvas Scale(double sx, double sy)
        {
            _stream.Scale(sx, sy);
            return this;
        }

        /// <summary>
        /// Rotates the coordinate system.
        /// </summary>
        public Canvas Rotate(double angle)
        {
            _stream.Rotate(angle);
            return this;
        }

        // Basic shapes

        /// <summary>
        /// Draws a line.
        /// </summary>
        public Canvas Line(double x1, double y1, double x2, double y2)
        {
            _stream.SaveState();
            if (_strokeColor != null)
            {
                _stream.SetStrokeColor(_strokeColor);
            }
            _stream.SetLineWidth(_lineWidth);
            _stream.Line(x1, y1, x2, y2);
            _stream.RestoreState();
            return this;
        }

        /// <summary>
        /// Draws a rectangle.
        /// </summary>
        public Canvas Rect(double x, double y, double width, double height, bool fill = true, bool stroke = false)
        {
            var shape = Shape.Rectangle(x, y, width, height);

            if (fill && _fillColor != null)
            {
                shape.Fill(_fillColor);
            }
            if (stroke && _strokeColor != null)
            {
                shape.Stroke(_strokeColor, _lineWidth);
            }

            shape.Render(_stream);
            return this;
        }

        /// <summary>
        /// Draws a filled rectangle.
        /// </summary>
        public Canvas FillRect(double x, double y, double width, double height)
        {
            return Rect(x, y, width, height, true, false);
        }

        /// <summary>
        /// Draws a stroked rectangle.
        /// </summary>
        public Canvas StrokeRect(double x, double y, double width, double height)
        {
            return Rect(x, y, width, height, false, true);
        }

        /// <summary>
        /// Draws a rounded rectangle.
        /// </summary>
        public Canvas RoundedRect(double x, double y, double width, double height, double radius, bool fill = true, bool stroke = false)
        {
            var shape = Shape.RoundedRectangle(x, y, width, height, radius);

            if (fill && _fillColor != null)
            {
                shape.Fill(_fillColor);
            }
            if (stroke && _strokeColor != null)
            {
                shape.Stroke(_strokeColor, _lineWidth);
            }

            shape.Render(_stream);
            return this;
        }

        /// <summary>
        /// Draws a circle.
        /// </summary>
        public Canvas Circle(double cx, double cy, double radius, bool fill = true, bool stroke = false)
        {
            var shape = Shape.Circle(cx, cy, radius);

            if (fill && _fillColor != null)
            {
                shape.Fill(_fillColor);
            }
            if (stroke && _strokeColor != null)
            {
                shape.Stroke(_strokeColor, _lineWidth);
            }

            shape.Render(_stream);
            return this;
        }

        /// <summary>
        /// Draws an ellipse.
        /// </summary>
        public Canvas Ellipse(double cx, double cy, double rx, double ry, bool fill = true, bool stroke = false)
        {
            var shape = Shape.Ellipse(cx, cy, rx, ry);

            if (fill && _fillColor != null)
            {
                shape.Fill(_fillColor);
            }
            if (stroke && _strokeColor != null)
            {
                shape.Stroke(_strokeColor, _lineWidth);
            }

            shape.Render(_stream);
            return this;
        }

        /// <summary>
        /// Draws a polygon.
        /// </summary>
        public Canvas Polygon(double[][] points, bool fill = true, bool stroke = false)
        {
            var shape = Shape.Polygon(points);

            if (fill && _fillColor != null)
            {
                shape.Fill(_fillColor);
            }
            if (stroke && _strokeColor != null)
            {
                shape.Stroke(_strokeColor, _lineWidth);
            }

            shape.Render(_stream);
            return this;
        }

        /// <summary>
        /// Draws a shape.
        /// </summary>
        public Canvas DrawShape(Shape shape)
        {
            shape.Render(_stream);
            return this;
        }

        /// <summary>
        /// Draws a path.
        /// </summary>
        public Canvas DrawPath(Path path, bool fill = false, bool stroke = true)
        {
            var shape = Shape.FromPath(path);

            if (fill && _fillColor != null)
            {
                shape.Fill(_fillColor);
            }
            if (stroke && _strokeColor != null)
            {
                shape.Stroke(_strokeColor, _lineWidth);
            }

            shape.Render(_stream);
            return this;
        }

        // Text

        /// <summary>
        /// Draws text at a position.
        /// </summary>
        public Canvas Text(string text, double x, double y, TextStyle style = null)
        {
            if (style == null)
            {
                style = new TextStyle(_font, _fontSize, _fillColor);
            }

            var textBlock = new TextBlock(text, style);
            textBlock.SetPosition(x, y);
            textBlock.Render(_stream);

            return this;
        }

        /// <summary>
        /// Draws a text block.
        /// </summary>
        public Canvas DrawTextBlock(TextBlock block)
        {
            block.Render(_stream);
            return this;
        }

        // Clipping

        /// <summary>
        /// Sets a rectangular clipping region.
        /// </summary>
        public Canvas ClipRect(double x, double y, double width, double height)
        {
            _stream.Rectangle(x, y, width, height);
            _stream.Clip();
            _stream.EndPath();
            return this;
        }

        /// <summary>
        /// Sets a circular clipping region.
        /// </summary>
        public Canvas ClipCircle(double cx, double cy, double radius)
        {
            _stream.Circle(cx, cy, radius);
            _stream.Clip();
            _stream.EndPath();
            return this;
        }

        // Images

        /// <summary>
        /// Draws an image (XObject reference).
        /// </summary>
        public Canvas Image(string imageName, double x, double y, double width, double height)
        {
            _stream.DrawImage(imageName, x, y, width, height);
            return this;
        }

        // Utility

        /// <summary>
        /// Adds raw content to the stream.
        /// </summary>
        public Canvas Raw(string content)
        {
            _stream.Raw(content);
            return this;
        }

        /// <summary>
        /// Gets the content as string.
        /// </summary>
        public string GetString()
        {
            return _stream.GetString();
        }
    }
}
