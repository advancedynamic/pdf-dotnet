using System;

namespace PdfLib.Content.Text
{
    /// <summary>
    /// A block of text with position and style.
    /// Represents a single-line text element that can be rendered to a content stream.
    /// </summary>
    public sealed class TextBlock
    {
        private string _text;
        private TextStyle _style;
        private double _x;
        private double _y;
        private double _angle;

        /// <summary>
        /// Creates a new text block.
        /// </summary>
        public TextBlock(string text, TextStyle style = null)
        {
            _text = text ?? string.Empty;
            _style = style ?? new TextStyle();
        }

        /// <summary>
        /// Creates a new text block.
        /// </summary>
        public static TextBlock Create(string text, TextStyle style = null)
        {
            return new TextBlock(text, style);
        }

        // Getters

        /// <summary>
        /// Gets the text.
        /// </summary>
        public string Text => _text;

        /// <summary>
        /// Gets the style.
        /// </summary>
        public TextStyle Style => _style;

        /// <summary>
        /// Gets the X position.
        /// </summary>
        public double X => _x;

        /// <summary>
        /// Gets the Y position.
        /// </summary>
        public double Y => _y;

        /// <summary>
        /// Gets the rotation angle.
        /// </summary>
        public double Angle => _angle;

        /// <summary>
        /// Gets the width of the text.
        /// </summary>
        public double Width => _style.GetTextWidth(_text);

        /// <summary>
        /// Gets the height of the text (font size).
        /// </summary>
        public double Height => _style.FontSize;

        // Fluent setters

        /// <summary>
        /// Sets the text.
        /// </summary>
        public TextBlock SetText(string text)
        {
            _text = text ?? string.Empty;
            return this;
        }

        /// <summary>
        /// Sets the style.
        /// </summary>
        public TextBlock SetStyle(TextStyle style)
        {
            _style = style;
            return this;
        }

        /// <summary>
        /// Sets the position.
        /// </summary>
        public TextBlock SetPosition(double x, double y)
        {
            _x = x;
            _y = y;
            return this;
        }

        /// <summary>
        /// Sets the X position.
        /// </summary>
        public TextBlock SetX(double x)
        {
            _x = x;
            return this;
        }

        /// <summary>
        /// Sets the Y position.
        /// </summary>
        public TextBlock SetY(double y)
        {
            _y = y;
            return this;
        }

        /// <summary>
        /// Sets the rotation angle.
        /// </summary>
        public TextBlock SetAngle(double angle)
        {
            _angle = angle;
            return this;
        }

        /// <summary>
        /// Renders the text block to a content stream.
        /// </summary>
        public void Render(ContentStream stream)
        {
            var style = _style;
            var fontName = stream.RegisterFont(style.Font);

            stream.SaveState();

            stream.SetFillColor(style.Color);
            stream.BeginText();
            stream.SetFont(fontName, style.FontSize);

            if (Math.Abs(style.CharacterSpacing) > 0.0001)
            {
                stream.SetCharacterSpacing(style.CharacterSpacing);
            }
            if (Math.Abs(style.WordSpacing) > 0.0001)
            {
                stream.SetWordSpacing(style.WordSpacing);
            }
            if (Math.Abs(style.HorizontalScaling - 100) > 0.0001)
            {
                stream.SetHorizontalScaling(style.HorizontalScaling);
            }
            if (Math.Abs(style.Rise) > 0.0001)
            {
                stream.SetTextRise(style.Rise);
            }
            if (style.RenderingMode != 0)
            {
                stream.SetTextRenderingMode(style.RenderingMode);
            }

            if (Math.Abs(_angle) > 0.0001)
            {
                var rad = _angle * Math.PI / 180;
                var cos = Math.Cos(rad);
                var sin = Math.Sin(rad);
                stream.SetTextMatrix(cos, sin, -sin, cos, _x, _y);
            }
            else
            {
                stream.SetTextMatrix(1, 0, 0, 1, _x, _y);
            }

            stream.ShowText(_text);
            stream.EndText();

            if (style.Underline)
            {
                DrawUnderline(stream);
            }

            if (style.Strikethrough)
            {
                DrawStrikethrough(stream);
            }

            stream.RestoreState();
        }

        private void DrawUnderline(ContentStream stream)
        {
            var font = _style.Font;
            var fontSize = _style.FontSize;

            var position = (font.UnderlinePosition * fontSize) / 1000.0;
            var thickness = (font.UnderlineThickness * fontSize) / 1000.0;
            var width = Width;

            var y = _y + position;

            stream.SetStrokeColor(_style.GetUnderlineColor());
            stream.SetLineWidth(thickness);

            if (Math.Abs(_angle) > 0.0001)
            {
                stream.SaveState();
                stream.Translate(_x, _y);
                stream.Rotate(_angle);
                stream.Line(0, position, width, position);
                stream.RestoreState();
            }
            else
            {
                stream.Line(_x, y, _x + width, y);
            }
        }

        private void DrawStrikethrough(ContentStream stream)
        {
            var font = _style.Font;
            var fontSize = _style.FontSize;

            var position = (font.XHeight * fontSize) / 2000.0;
            var thickness = (font.UnderlineThickness * fontSize) / 1000.0;
            var width = Width;

            var y = _y + position;

            stream.SetStrokeColor(_style.GetStrikethroughColor());
            stream.SetLineWidth(thickness);

            if (Math.Abs(_angle) > 0.0001)
            {
                stream.SaveState();
                stream.Translate(_x, _y);
                stream.Rotate(_angle);
                stream.Line(0, position, width, position);
                stream.RestoreState();
            }
            else
            {
                stream.Line(_x, y, _x + width, y);
            }
        }
    }
}
