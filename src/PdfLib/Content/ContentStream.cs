using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using PdfLib.Color;
using PdfLib.Font;

namespace PdfLib.Content
{
    /// <summary>
    /// PDF content stream builder.
    /// Builds PDF content stream operators for graphics, text, and images.
    /// All coordinates use PDF coordinate system (origin at bottom-left).
    /// </summary>
    public sealed class ContentStream
    {
        private readonly List<string> _operations = new List<string>();
        private readonly Dictionary<string, IFont> _fonts = new Dictionary<string, IFont>();
        private readonly Dictionary<string, object> _images = new Dictionary<string, object>();
        private int _fontIndex = 0;
        private int _imageIndex = 0;

        /// <summary>
        /// Gets the content stream string.
        /// </summary>
        public string GetString()
        {
            return string.Join("\n", _operations);
        }

        /// <summary>
        /// Gets the content stream as bytes.
        /// </summary>
        public byte[] GetBytes()
        {
            return Encoding.ASCII.GetBytes(GetString());
        }

        /// <summary>
        /// Gets registered fonts.
        /// </summary>
        public IReadOnlyDictionary<string, IFont> GetFonts()
        {
            return _fonts;
        }

        /// <summary>
        /// Gets registered images.
        /// </summary>
        public IReadOnlyDictionary<string, object> GetImages()
        {
            return _images;
        }

        /// <summary>
        /// Registers a font and returns its resource name.
        /// </summary>
        public string RegisterFont(IFont font)
        {
            var name = font.Name;

            foreach (var kvp in _fonts)
            {
                if (kvp.Value.Name == name)
                {
                    return kvp.Key;
                }
            }

            var resourceName = "F" + (++_fontIndex);
            _fonts[resourceName] = font;
            return resourceName;
        }

        /// <summary>
        /// Registers an image and returns its resource name.
        /// </summary>
        public string RegisterImage(object image)
        {
            var resourceName = "Im" + (++_imageIndex);
            _images[resourceName] = image;
            return resourceName;
        }

        // Graphics State Operators

        /// <summary>
        /// Saves graphics state (q).
        /// </summary>
        public ContentStream SaveState()
        {
            _operations.Add("q");
            return this;
        }

        /// <summary>
        /// Restores graphics state (Q).
        /// </summary>
        public ContentStream RestoreState()
        {
            _operations.Add("Q");
            return this;
        }

        /// <summary>
        /// Sets current transformation matrix (cm).
        /// </summary>
        public ContentStream Transform(double a, double b, double c, double d, double e, double f)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture,
                "{0:0.0000} {1:0.0000} {2:0.0000} {3:0.0000} {4:0.0000} {5:0.0000} cm",
                a, b, c, d, e, f));
            return this;
        }

        /// <summary>
        /// Applies translation.
        /// </summary>
        public ContentStream Translate(double x, double y)
        {
            return Transform(1, 0, 0, 1, x, y);
        }

        /// <summary>
        /// Applies scaling.
        /// </summary>
        public ContentStream Scale(double sx, double sy)
        {
            return Transform(sx, 0, 0, sy, 0, 0);
        }

        /// <summary>
        /// Applies rotation (degrees).
        /// </summary>
        public ContentStream Rotate(double angle)
        {
            var rad = angle * Math.PI / 180;
            var cos = Math.Cos(rad);
            var sin = Math.Sin(rad);
            return Transform(cos, sin, -sin, cos, 0, 0);
        }

        /// <summary>
        /// Sets line width (w).
        /// </summary>
        public ContentStream SetLineWidth(double width)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0000} w", width));
            return this;
        }

        /// <summary>
        /// Sets line cap style (J).
        /// 0 = butt, 1 = round, 2 = square
        /// </summary>
        public ContentStream SetLineCap(int style)
        {
            _operations.Add(style + " J");
            return this;
        }

        /// <summary>
        /// Sets line join style (j).
        /// 0 = miter, 1 = round, 2 = bevel
        /// </summary>
        public ContentStream SetLineJoin(int style)
        {
            _operations.Add(style + " j");
            return this;
        }

        /// <summary>
        /// Sets miter limit (M).
        /// </summary>
        public ContentStream SetMiterLimit(double limit)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0000} M", limit));
            return this;
        }

        /// <summary>
        /// Sets dash pattern (d).
        /// </summary>
        public ContentStream SetDashPattern(double[] pattern, double phase = 0)
        {
            var patternParts = new List<string>();
            foreach (var v in pattern)
            {
                patternParts.Add(v.ToString("0.0000", CultureInfo.InvariantCulture));
            }
            var patternStr = "[" + string.Join(" ", patternParts) + "]";
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1:0.0000} d", patternStr, phase));
            return this;
        }

        /// <summary>
        /// Sets solid line (no dash).
        /// </summary>
        public ContentStream SetSolidLine()
        {
            _operations.Add("[] 0 d");
            return this;
        }

        // Color Operators

        /// <summary>
        /// Sets stroke color.
        /// </summary>
        public ContentStream SetStrokeColor(IColor color)
        {
            _operations.Add(color.GetStrokeOperator());
            return this;
        }

        /// <summary>
        /// Sets fill color.
        /// </summary>
        public ContentStream SetFillColor(IColor color)
        {
            _operations.Add(color.GetFillOperator());
            return this;
        }

        // Path Construction Operators

        /// <summary>
        /// Moves to point (m).
        /// </summary>
        public ContentStream MoveTo(double x, double y)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0000} {1:0.0000} m", x, y));
            return this;
        }

        /// <summary>
        /// Lines to point (l).
        /// </summary>
        public ContentStream LineTo(double x, double y)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0000} {1:0.0000} l", x, y));
            return this;
        }

        /// <summary>
        /// Cubic Bezier curve (c).
        /// </summary>
        public ContentStream CurveTo(double x1, double y1, double x2, double y2, double x3, double y3)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture,
                "{0:0.0000} {1:0.0000} {2:0.0000} {3:0.0000} {4:0.0000} {5:0.0000} c",
                x1, y1, x2, y2, x3, y3));
            return this;
        }

        /// <summary>
        /// Cubic Bezier curve with first control point on current point (v).
        /// </summary>
        public ContentStream CurveToV(double x2, double y2, double x3, double y3)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture,
                "{0:0.0000} {1:0.0000} {2:0.0000} {3:0.0000} v", x2, y2, x3, y3));
            return this;
        }

        /// <summary>
        /// Cubic Bezier curve with second control point on end point (y).
        /// </summary>
        public ContentStream CurveToY(double x1, double y1, double x3, double y3)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture,
                "{0:0.0000} {1:0.0000} {2:0.0000} {3:0.0000} y", x1, y1, x3, y3));
            return this;
        }

        /// <summary>
        /// Closes subpath (h).
        /// </summary>
        public ContentStream ClosePath()
        {
            _operations.Add("h");
            return this;
        }

        /// <summary>
        /// Rectangle (re).
        /// </summary>
        public ContentStream Rectangle(double x, double y, double width, double height)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture,
                "{0:0.0000} {1:0.0000} {2:0.0000} {3:0.0000} re", x, y, width, height));
            return this;
        }

        // Path Painting Operators

        /// <summary>
        /// Strokes path (S).
        /// </summary>
        public ContentStream Stroke()
        {
            _operations.Add("S");
            return this;
        }

        /// <summary>
        /// Closes and strokes path (s).
        /// </summary>
        public ContentStream CloseAndStroke()
        {
            _operations.Add("s");
            return this;
        }

        /// <summary>
        /// Fills path using nonzero winding rule (f).
        /// </summary>
        public ContentStream Fill()
        {
            _operations.Add("f");
            return this;
        }

        /// <summary>
        /// Fills path using even-odd rule (f*).
        /// </summary>
        public ContentStream FillEvenOdd()
        {
            _operations.Add("f*");
            return this;
        }

        /// <summary>
        /// Fills and strokes path using nonzero winding rule (B).
        /// </summary>
        public ContentStream FillAndStroke()
        {
            _operations.Add("B");
            return this;
        }

        /// <summary>
        /// Fills and strokes path using even-odd rule (B*).
        /// </summary>
        public ContentStream FillAndStrokeEvenOdd()
        {
            _operations.Add("B*");
            return this;
        }

        /// <summary>
        /// Closes, fills, and strokes path (b).
        /// </summary>
        public ContentStream CloseFillAndStroke()
        {
            _operations.Add("b");
            return this;
        }

        /// <summary>
        /// Ends path without filling or stroking (n).
        /// </summary>
        public ContentStream EndPath()
        {
            _operations.Add("n");
            return this;
        }

        // Clipping Path Operators

        /// <summary>
        /// Sets clipping path using nonzero winding rule (W).
        /// </summary>
        public ContentStream Clip()
        {
            _operations.Add("W");
            return this;
        }

        /// <summary>
        /// Sets clipping path using even-odd rule (W*).
        /// </summary>
        public ContentStream ClipEvenOdd()
        {
            _operations.Add("W*");
            return this;
        }

        // Text Operators

        /// <summary>
        /// Begins text object (BT).
        /// </summary>
        public ContentStream BeginText()
        {
            _operations.Add("BT");
            return this;
        }

        /// <summary>
        /// Ends text object (ET).
        /// </summary>
        public ContentStream EndText()
        {
            _operations.Add("ET");
            return this;
        }

        /// <summary>
        /// Sets text font and size (Tf).
        /// </summary>
        public ContentStream SetFont(string fontName, double size)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "/{0} {1:0.0000} Tf", fontName, size));
            return this;
        }

        /// <summary>
        /// Sets text matrix (Tm).
        /// </summary>
        public ContentStream SetTextMatrix(double a, double b, double c, double d, double e, double f)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture,
                "{0:0.0000} {1:0.0000} {2:0.0000} {3:0.0000} {4:0.0000} {5:0.0000} Tm",
                a, b, c, d, e, f));
            return this;
        }

        /// <summary>
        /// Moves text position (Td).
        /// </summary>
        public ContentStream MoveTextPosition(double tx, double ty)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0000} {1:0.0000} Td", tx, ty));
            return this;
        }

        /// <summary>
        /// Moves text position and sets leading (TD).
        /// </summary>
        public ContentStream MoveTextPositionWithLeading(double tx, double ty)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0000} {1:0.0000} TD", tx, ty));
            return this;
        }

        /// <summary>
        /// Moves to start of next line (T*).
        /// </summary>
        public ContentStream NextLine()
        {
            _operations.Add("T*");
            return this;
        }

        /// <summary>
        /// Sets character spacing (Tc).
        /// </summary>
        public ContentStream SetCharacterSpacing(double spacing)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0000} Tc", spacing));
            return this;
        }

        /// <summary>
        /// Sets word spacing (Tw).
        /// </summary>
        public ContentStream SetWordSpacing(double spacing)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0000} Tw", spacing));
            return this;
        }

        /// <summary>
        /// Sets horizontal scaling (Tz).
        /// </summary>
        public ContentStream SetHorizontalScaling(double scale)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0000} Tz", scale));
            return this;
        }

        /// <summary>
        /// Sets text leading (TL).
        /// </summary>
        public ContentStream SetTextLeading(double leading)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0000} TL", leading));
            return this;
        }

        /// <summary>
        /// Sets text rise (Ts).
        /// </summary>
        public ContentStream SetTextRise(double rise)
        {
            _operations.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0000} Ts", rise));
            return this;
        }

        /// <summary>
        /// Sets text rendering mode (Tr).
        /// 0=fill, 1=stroke, 2=fill+stroke, 3=invisible, 4-7=clip variants
        /// </summary>
        public ContentStream SetTextRenderingMode(int mode)
        {
            _operations.Add(mode + " Tr");
            return this;
        }

        /// <summary>
        /// Shows text string (Tj).
        /// </summary>
        public ContentStream ShowText(string text)
        {
            var escaped = EscapeString(text);
            _operations.Add("(" + escaped + ") Tj");
            return this;
        }

        /// <summary>
        /// Shows text with individual character positioning (TJ).
        /// </summary>
        public ContentStream ShowTextWithPositioning(object[] array)
        {
            var parts = new List<string>();
            foreach (var item in array)
            {
                if (item is string s)
                {
                    parts.Add("(" + EscapeString(s) + ")");
                }
                else if (item is double d)
                {
                    parts.Add(d.ToString("0.0000", CultureInfo.InvariantCulture));
                }
                else if (item is int i)
                {
                    parts.Add(i.ToString(CultureInfo.InvariantCulture));
                }
                else if (item is float f)
                {
                    parts.Add(f.ToString("0.0000", CultureInfo.InvariantCulture));
                }
            }
            _operations.Add("[" + string.Join(" ", parts) + "] TJ");
            return this;
        }

        /// <summary>
        /// Shows text on next line (').
        /// </summary>
        public ContentStream ShowTextOnNextLine(string text)
        {
            var escaped = EscapeString(text);
            _operations.Add("(" + escaped + ") '");
            return this;
        }

        // XObject (Image) Operators

        /// <summary>
        /// Draws XObject (Do).
        /// </summary>
        public ContentStream DrawXObject(string name)
        {
            _operations.Add("/" + name + " Do");
            return this;
        }

        /// <summary>
        /// Draws image at position with size.
        /// </summary>
        public ContentStream DrawImage(string name, double x, double y, double width, double height)
        {
            SaveState();
            Transform(width, 0, 0, height, x, y);
            DrawXObject(name);
            RestoreState();
            return this;
        }

        // Convenience methods

        /// <summary>
        /// Draws a line.
        /// </summary>
        public ContentStream Line(double x1, double y1, double x2, double y2)
        {
            return MoveTo(x1, y1).LineTo(x2, y2).Stroke();
        }

        /// <summary>
        /// Draws a stroked rectangle.
        /// </summary>
        public ContentStream StrokeRect(double x, double y, double width, double height)
        {
            return Rectangle(x, y, width, height).Stroke();
        }

        /// <summary>
        /// Draws a filled rectangle.
        /// </summary>
        public ContentStream FillRect(double x, double y, double width, double height)
        {
            return Rectangle(x, y, width, height).Fill();
        }

        /// <summary>
        /// Draws an ellipse (approximated with Bezier curves).
        /// </summary>
        public ContentStream Ellipse(double cx, double cy, double rx, double ry)
        {
            const double kappa = 0.5522847498; // 4 * (sqrt(2) - 1) / 3

            var ox = rx * kappa;
            var oy = ry * kappa;

            MoveTo(cx - rx, cy);
            CurveTo(cx - rx, cy + oy, cx - ox, cy + ry, cx, cy + ry);
            CurveTo(cx + ox, cy + ry, cx + rx, cy + oy, cx + rx, cy);
            CurveTo(cx + rx, cy - oy, cx + ox, cy - ry, cx, cy - ry);
            CurveTo(cx - ox, cy - ry, cx - rx, cy - oy, cx - rx, cy);

            return this;
        }

        /// <summary>
        /// Draws a circle.
        /// </summary>
        public ContentStream Circle(double cx, double cy, double radius)
        {
            return Ellipse(cx, cy, radius, radius);
        }

        /// <summary>
        /// Draws text at a position.
        /// </summary>
        public ContentStream Text(string text, double x, double y)
        {
            return BeginText()
                .SetTextMatrix(1, 0, 0, 1, x, y)
                .ShowText(text)
                .EndText();
        }

        /// <summary>
        /// Adds raw content.
        /// </summary>
        public ContentStream Raw(string content)
        {
            _operations.Add(content);
            return this;
        }

        /// <summary>
        /// Escapes special characters in a PDF string.
        /// </summary>
        private static string EscapeString(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                switch (c)
                {
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    case '(':
                        sb.Append("\\(");
                        break;
                    case ')':
                        sb.Append("\\)");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\t':
                        sb.Append("\\t");
                        break;
                    default:
                        sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
