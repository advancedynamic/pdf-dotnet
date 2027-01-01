using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using PdfLib.Color;
using PdfLib.Font;
using PdfLib.Parser.Objects;

namespace PdfLib.Content
{
    /// <summary>
    /// PDF content stream builder.
    /// Builds PDF content stream operators for graphics, text, and images.
    /// All coordinates use PDF coordinate system (origin at bottom-left).
    /// </summary>
    public sealed class ContentStream
    {
        private static readonly Type1Font DefaultFont = Type1Font.Helvetica();

        private readonly List<string> _operations = new List<string>();
        private readonly Dictionary<string, IFont> _fonts = new Dictionary<string, IFont>();
        private readonly Dictionary<string, object> _images = new Dictionary<string, object>();
        private int _fontIndex = 0;
        private readonly SortedDictionary<int, double> _opacities = new SortedDictionary<int, double>();
        private readonly Stack<(IFont?, double, double)> _states = new Stack<(IFont?, double, double)>();
        private int _imageIndex = 0;
        private IFont? _font;
        private double _fontSize;
        private double _wordSpacing;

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
            return Encoding.GetEncoding("ISO-8859-1").GetBytes(GetString());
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
            foreach (var kvp in _fonts)
            {
                // Different font files can have the same name
                if (ReferenceEquals(kvp.Value, font) || (!font.IsEmbedded && !kvp.Value.IsEmbedded && kvp.Value.Name == font.Name))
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
            foreach (var kvp in _images)
            {
                if (ReferenceEquals(kvp.Value, image))
                {
                    return kvp.Key;
                }
            }

            var resourceName = "Im" + (++_imageIndex);
            _images[resourceName] = image;
            return resourceName;
        }

        /// <summary>
        /// Gets the graphics states by the resource names used in the content.
        /// </summary>
        internal IEnumerable<KeyValuePair<string, PdfDictionary>> GetGraphicsStates()
        {
            foreach (var opacity in _opacities)
            {
                var state = new PdfDictionary();
                state.Set("Type", PdfName.Create("ExtGState"));
                state.Set("ca", PdfNumber.Real(opacity.Value));
                state.Set("CA", PdfNumber.Real(opacity.Value));
                yield return new KeyValuePair<string, PdfDictionary>(GetStateName(opacity.Key), state);
            }
        }

        private static string GetStateName(int opacity) => "GS" + opacity.ToString(CultureInfo.InvariantCulture);

        // Graphics State Operators

        /// <summary>
        /// Makes everything transparent that is drawn until the graphics state is restored (gs).
        /// </summary>
        /// <param name="opacity">From 0, which is invisible, to 1.</param>
        public ContentStream SetOpacity(double opacity)
        {
            if (!(opacity >= 0 && opacity <= 1))
                throw new ArgumentOutOfRangeException(nameof(opacity), "Opacity must be between 0 and 1");

            var key = (int)Math.Round(opacity * 1000, MidpointRounding.AwayFromZero);
            _opacities[key] = key / 1000.0;
            _operations.Add("/" + GetStateName(key) + " gs");
            return this;
        }

        /// <summary>
        /// Saves graphics state (q).
        /// </summary>
        public ContentStream SaveState()
        {
            _operations.Add("q");
            _states.Push((_font, _fontSize, _wordSpacing));
            return this;
        }

        /// <summary>
        /// Restores graphics state (Q).
        /// </summary>
        public ContentStream RestoreState()
        {
            _operations.Add("Q");
            if (_states.Count > 0)
                (_font, _fontSize, _wordSpacing) = _states.Pop();
            return this;
        }

        /// <summary>
        /// Sets current transformation matrix (cm).
        /// </summary>
        public ContentStream Transform(double a, double b, double c, double d, double e, double f)
        {
            Add("cm", a, b, c, d, e, f);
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
            Add("w", width);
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
            Add("M", limit);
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
                patternParts.Add(Format(v));
            }
            var patternStr = "[" + string.Join(" ", patternParts) + "]";
            _operations.Add(patternStr + " " + Format(phase) + " d");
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
            Add("m", x, y);
            return this;
        }

        /// <summary>
        /// Lines to point (l).
        /// </summary>
        public ContentStream LineTo(double x, double y)
        {
            Add("l", x, y);
            return this;
        }

        /// <summary>
        /// Cubic Bezier curve (c).
        /// </summary>
        public ContentStream CurveTo(double x1, double y1, double x2, double y2, double x3, double y3)
        {
            Add("c", x1, y1, x2, y2, x3, y3);
            return this;
        }

        /// <summary>
        /// Cubic Bezier curve with first control point on current point (v).
        /// </summary>
        public ContentStream CurveToV(double x2, double y2, double x3, double y3)
        {
            Add("v", x2, y2, x3, y3);
            return this;
        }

        /// <summary>
        /// Cubic Bezier curve with second control point on end point (y).
        /// </summary>
        public ContentStream CurveToY(double x1, double y1, double x3, double y3)
        {
            Add("y", x1, y1, x3, y3);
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
            Add("re", x, y, width, height);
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
            _operations.Add("/" + fontName + " " + Format(size) + " Tf");
            _fonts.TryGetValue(fontName, out _font);
            _fontSize = size;
            return this;
        }

        /// <summary>
        /// Sets text matrix (Tm).
        /// </summary>
        public ContentStream SetTextMatrix(double a, double b, double c, double d, double e, double f)
        {
            Add("Tm", a, b, c, d, e, f);
            return this;
        }

        /// <summary>
        /// Moves text position (Td).
        /// </summary>
        public ContentStream MoveTextPosition(double tx, double ty)
        {
            Add("Td", tx, ty);
            return this;
        }

        /// <summary>
        /// Moves text position and sets leading (TD).
        /// </summary>
        public ContentStream MoveTextPositionWithLeading(double tx, double ty)
        {
            Add("TD", tx, ty);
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
            Add("Tc", spacing);
            return this;
        }

        /// <summary>
        /// Sets word spacing (Tw).
        /// </summary>
        public ContentStream SetWordSpacing(double spacing)
        {
            Add("Tw", spacing);
            _wordSpacing = spacing;
            return this;
        }

        /// <summary>
        /// Sets horizontal scaling (Tz).
        /// </summary>
        public ContentStream SetHorizontalScaling(double scale)
        {
            Add("Tz", scale);
            return this;
        }

        /// <summary>
        /// Sets text leading (TL).
        /// </summary>
        public ContentStream SetTextLeading(double leading)
        {
            Add("TL", leading);
            return this;
        }

        /// <summary>
        /// Sets text rise (Ts).
        /// </summary>
        public ContentStream SetTextRise(double rise)
        {
            Add("Ts", rise);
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
            _operations.Add(NeedsWordSpacing(text) ? "[" + EncodeWords(text) + "] TJ" : EncodeText(text) + " Tj");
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
                    parts.Add(NeedsWordSpacing(s) ? EncodeWords(s) : EncodeText(s));
                }
                else if (item is double d)
                {
                    parts.Add(Format(d));
                }
                else if (item is int i)
                {
                    parts.Add(i.ToString(CultureInfo.InvariantCulture));
                }
                else if (item is float f)
                {
                    parts.Add(Format(f));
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
            if (NeedsWordSpacing(text))
                return NextLine().ShowText(text);
            _operations.Add(EncodeText(text) + " '");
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
        private void Add(string name, params double[] operands)
        {
            var operation = new StringBuilder();
            foreach (var operand in operands)
            {
                operation.Append(Format(operand)).Append(' ');
            }
            _operations.Add(operation.Append(name).ToString());
        }

        private static string Format(double number)
        {
            if (double.IsNaN(number) || double.IsInfinity(number))
            {
                throw new ArgumentException("Content streams cannot contain infinite numbers or NaN");
            }
            return number.ToString("0.0000", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Writes text in the encoding of the current font.
        /// </summary>
        private string EncodeText(string text)
        {
            if (_font is IEmbeddableFont embeddable)
            {
                var hex = new StringBuilder("<");
                foreach (var code in embeddable.EncodeText(text))
                {
                    hex.Append(code.ToString("x2", CultureInfo.InvariantCulture));
                }
                return hex.Append('>').ToString();
            }

            var codes = (_font as Type1Font ?? DefaultFont).EncodeText(text);
            var result = new StringBuilder("(", codes.Length + 2);
            foreach (var code in codes)
            {
                if (code == '\\' || code == '(' || code == ')')
                {
                    result.Append('\\');
                }
                result.Append((char)code);
            }
            return result.Append(')').ToString();
        }

        /// <summary>
        /// Checks if spaces need their width in the text, because viewers apply word spacing only to codes of one byte.
        /// </summary>
        private bool NeedsWordSpacing(string text) =>
            _font is IEmbeddableFont && _wordSpacing != 0 && _fontSize != 0 && text.IndexOf(' ') >= 0;

        /// <summary>
        /// Encodes text as elements of a TJ array with word spacing after each space.
        /// </summary>
        private string EncodeWords(string text)
        {
            var adjustment = Format(-1000 * _wordSpacing / _fontSize);
            var words = text.Split(' ');
            var parts = new List<string>();
            for (var i = 0; i < words.Length - 1; i++)
            {
                parts.Add(EncodeText(words[i] + " "));
                parts.Add(adjustment);
            }
            if (words[words.Length - 1].Length > 0)
            {
                parts.Add(EncodeText(words[words.Length - 1]));
            }
            return string.Join(" ", parts);
        }
    }
}
