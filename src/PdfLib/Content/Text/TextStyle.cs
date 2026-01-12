using System;
using PdfLib.Color;
using PdfLib.Font;

namespace PdfLib.Content.Text
{
    /// <summary>
    /// Text style configuration.
    /// Defines font, size, color, and other text properties.
    /// This class is immutable - all With* methods return new instances.
    /// </summary>
    public sealed class TextStyle
    {
        /// <summary>
        /// Text rendering mode: fill.
        /// </summary>
        public const int RenderFill = 0;

        /// <summary>
        /// Text rendering mode: stroke.
        /// </summary>
        public const int RenderStroke = 1;

        /// <summary>
        /// Text rendering mode: fill and stroke.
        /// </summary>
        public const int RenderFillStroke = 2;

        /// <summary>
        /// Text rendering mode: invisible.
        /// </summary>
        public const int RenderInvisible = 3;

        /// <summary>
        /// Text rendering mode: fill with clipping.
        /// </summary>
        public const int RenderFillClip = 4;

        /// <summary>
        /// Text rendering mode: stroke with clipping.
        /// </summary>
        public const int RenderStrokeClip = 5;

        /// <summary>
        /// Text rendering mode: fill, stroke with clipping.
        /// </summary>
        public const int RenderFillStrokeClip = 6;

        /// <summary>
        /// Text rendering mode: clipping only.
        /// </summary>
        public const int RenderClip = 7;

        /// <summary>
        /// Gets the font.
        /// </summary>
        public IFont Font { get; }

        /// <summary>
        /// Gets the font size in points.
        /// </summary>
        public double FontSize { get; }

        /// <summary>
        /// Gets the text color.
        /// </summary>
        public IColor Color { get; }

        /// <summary>
        /// Gets the character spacing.
        /// </summary>
        public double CharacterSpacing { get; }

        /// <summary>
        /// Gets the word spacing.
        /// </summary>
        public double WordSpacing { get; }

        /// <summary>
        /// Gets the horizontal scaling (100 = normal).
        /// </summary>
        public double HorizontalScaling { get; }

        /// <summary>
        /// Gets the line leading.
        /// </summary>
        public double Leading { get; }

        /// <summary>
        /// Gets the text rise (for superscript/subscript).
        /// </summary>
        public double Rise { get; }

        /// <summary>
        /// Gets the rendering mode.
        /// </summary>
        public int RenderingMode { get; }

        /// <summary>
        /// Gets whether underline is enabled.
        /// </summary>
        public bool Underline { get; }

        /// <summary>
        /// Gets whether strikethrough is enabled.
        /// </summary>
        public bool Strikethrough { get; }

        /// <summary>
        /// Gets the underline color (null = use text color).
        /// </summary>
        public IColor UnderlineColor { get; }

        /// <summary>
        /// Gets the strikethrough color (null = use text color).
        /// </summary>
        public IColor StrikethroughColor { get; }

        /// <summary>
        /// Creates a new text style with default settings.
        /// </summary>
        public TextStyle()
            : this(null, 12, null)
        {
        }

        /// <summary>
        /// Creates a new text style.
        /// </summary>
        public TextStyle(IFont font = null, double fontSize = 12, IColor color = null)
        {
            Font = font ?? Type1Font.Helvetica();
            FontSize = fontSize;
            Color = color ?? RgbColor.Black();
            CharacterSpacing = 0;
            WordSpacing = 0;
            HorizontalScaling = 100;
            Leading = fontSize * 1.2;
            Rise = 0;
            RenderingMode = RenderFill;
            Underline = false;
            Strikethrough = false;
            UnderlineColor = null;
            StrikethroughColor = null;
        }

        private TextStyle(TextStyle source)
        {
            Font = source.Font;
            FontSize = source.FontSize;
            Color = source.Color;
            CharacterSpacing = source.CharacterSpacing;
            WordSpacing = source.WordSpacing;
            HorizontalScaling = source.HorizontalScaling;
            Leading = source.Leading;
            Rise = source.Rise;
            RenderingMode = source.RenderingMode;
            Underline = source.Underline;
            Strikethrough = source.Strikethrough;
            UnderlineColor = source.UnderlineColor;
            StrikethroughColor = source.StrikethroughColor;
        }

        /// <summary>
        /// Creates a new text style.
        /// </summary>
        public static TextStyle Create(IFont font = null, double fontSize = 12, IColor color = null)
        {
            return new TextStyle(font, fontSize, color);
        }

        /// <summary>
        /// Gets the effective underline color.
        /// </summary>
        public IColor GetUnderlineColor()
        {
            return UnderlineColor ?? Color;
        }

        /// <summary>
        /// Gets the effective strikethrough color.
        /// </summary>
        public IColor GetStrikethroughColor()
        {
            return StrikethroughColor ?? Color;
        }

        // Fluent setters (return new instance for immutability)

        /// <summary>
        /// Returns a new style with the specified font.
        /// </summary>
        public TextStyle WithFont(IFont font)
        {
            var clone = new TextStyle(this);
            SetProperty(clone, "Font", font);
            return clone;
        }

        /// <summary>
        /// Returns a new style with the specified font size.
        /// </summary>
        public TextStyle WithFontSize(double size)
        {
            var clone = new TextStyle(this);
            SetProperty(clone, "FontSize", size);
            // Update leading to maintain ratio
            if (Math.Abs(clone.Leading - FontSize * 1.2) < 0.001)
            {
                SetProperty(clone, "Leading", size * 1.2);
            }
            return clone;
        }

        /// <summary>
        /// Returns a new style with the specified color.
        /// </summary>
        public TextStyle WithColor(IColor color)
        {
            var clone = new TextStyle(this);
            SetProperty(clone, "Color", color);
            return clone;
        }

        /// <summary>
        /// Returns a new style with the specified character spacing.
        /// </summary>
        public TextStyle WithCharacterSpacing(double spacing)
        {
            var clone = new TextStyle(this);
            SetProperty(clone, "CharacterSpacing", spacing);
            return clone;
        }

        /// <summary>
        /// Returns a new style with the specified word spacing.
        /// </summary>
        public TextStyle WithWordSpacing(double spacing)
        {
            var clone = new TextStyle(this);
            SetProperty(clone, "WordSpacing", spacing);
            return clone;
        }

        /// <summary>
        /// Returns a new style with the specified horizontal scaling.
        /// </summary>
        public TextStyle WithHorizontalScaling(double scaling)
        {
            var clone = new TextStyle(this);
            SetProperty(clone, "HorizontalScaling", scaling);
            return clone;
        }

        /// <summary>
        /// Returns a new style with the specified leading.
        /// </summary>
        public TextStyle WithLeading(double leading)
        {
            var clone = new TextStyle(this);
            SetProperty(clone, "Leading", leading);
            return clone;
        }

        /// <summary>
        /// Returns a new style with the specified text rise.
        /// </summary>
        public TextStyle WithRise(double rise)
        {
            var clone = new TextStyle(this);
            SetProperty(clone, "Rise", rise);
            return clone;
        }

        /// <summary>
        /// Returns a new style with the specified rendering mode.
        /// </summary>
        public TextStyle WithRenderingMode(int mode)
        {
            var clone = new TextStyle(this);
            SetProperty(clone, "RenderingMode", mode);
            return clone;
        }

        /// <summary>
        /// Returns a new style with underline enabled/disabled.
        /// </summary>
        public TextStyle WithUnderline(bool underline = true, IColor color = null)
        {
            var clone = new TextStyle(this);
            SetProperty(clone, "Underline", underline);
            SetProperty(clone, "UnderlineColor", color);
            return clone;
        }

        /// <summary>
        /// Returns a new style with strikethrough enabled/disabled.
        /// </summary>
        public TextStyle WithStrikethrough(bool strikethrough = true, IColor color = null)
        {
            var clone = new TextStyle(this);
            SetProperty(clone, "Strikethrough", strikethrough);
            SetProperty(clone, "StrikethroughColor", color);
            return clone;
        }

        // Helper method to set property on the copy
        private static void SetProperty<T>(TextStyle target, string propertyName, T value)
        {
            var field = typeof(TextStyle).GetProperty(propertyName);
            if (field != null)
            {
                // Use reflection to set the backing field
                var backingField = typeof(TextStyle).GetField("<" + propertyName + ">k__BackingField",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                backingField?.SetValue(target, value);
            }
        }

        /// <summary>
        /// Calculates the width of text with this style.
        /// </summary>
        public double GetTextWidth(string text)
        {
            var baseWidth = Font.GetTextWidth(text, FontSize);

            // Apply character spacing
            if (Math.Abs(CharacterSpacing) > 0.0001)
            {
                var numChars = text.Length;
                baseWidth += (numChars - 1) * CharacterSpacing;
            }

            // Apply word spacing
            if (Math.Abs(WordSpacing) > 0.0001)
            {
                var numSpaces = 0;
                foreach (var c in text)
                {
                    if (c == ' ') numSpaces++;
                }
                baseWidth += numSpaces * WordSpacing;
            }

            // Apply horizontal scaling
            if (Math.Abs(HorizontalScaling - 100) > 0.0001)
            {
                baseWidth *= HorizontalScaling / 100;
            }

            return baseWidth;
        }

        /// <summary>
        /// Gets the line height (ascender - descender scaled to font size).
        /// </summary>
        public double GetLineHeight()
        {
            return (Font.LineHeight * FontSize) / 1000.0;
        }

        /// <summary>
        /// Gets the ascender height scaled to font size.
        /// </summary>
        public double GetAscender()
        {
            return (Font.Ascender * FontSize) / 1000.0;
        }

        /// <summary>
        /// Gets the descender depth scaled to font size (usually negative).
        /// </summary>
        public double GetDescender()
        {
            return (Font.Descender * FontSize) / 1000.0;
        }

        /// <summary>
        /// Gets the cap height scaled to font size.
        /// </summary>
        public double GetCapHeight()
        {
            return (Font.CapHeight * FontSize) / 1000.0;
        }

        /// <summary>
        /// Gets the x-height scaled to font size.
        /// </summary>
        public double GetXHeight()
        {
            return (Font.XHeight * FontSize) / 1000.0;
        }
    }
}
