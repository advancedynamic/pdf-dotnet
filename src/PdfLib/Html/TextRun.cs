using System.Text;
using PdfLib.Content.Image;
using PdfLib.Font;

namespace PdfLib.Html
{
    /// <summary>Text with one style, or an image or box placed like a word.</summary>
    internal sealed class TextRun
    {
        /// <param name="text">The text.</param>
        /// <param name="font">The font.</param>
        /// <param name="style">Everything else that is known about the text.</param>
        public TextRun(string text, IFont font, ComputedStyle style)
        {
            Text = Clean(text);
            Font = font;
            FontFamily = style.FontFamily;
            FontSize = style.FontSize;
            Bold = style.Bold;
            Italic = style.Italic;
            Underline = style.Underline;
            Strike = style.Strike;
            Color = style.Color;
            Background = style.Background;
            Href = style.Href;
            LineHeight = style.LineHeight;
            Rise = style.Rise;
            LetterSpacing = style.LetterSpacing;
        }

        public string Text { get; }

        public IFont Font { get; }

        public string FontFamily { get; }

        public double FontSize { get; }

        public bool Bold { get; }

        public bool Italic { get; }

        public bool Underline { get; }

        public bool Strike { get; }

        public Rgba Color { get; }

        public Rgba? Background { get; }

        public string? Href { get; }

        /// <summary>Gets or sets the line height as a multiple of the font size.</summary>
        public double LineHeight { get; set; }

        /// <summary>Gets the distance above the baseline.</summary>
        public double Rise { get; }

        /// <summary>Gets the space after each character.</summary>
        public double LetterSpacing { get; }

        /// <summary>Gets or sets whether spaces at the start of a line are kept.</summary>
        public bool Preserve { get; set; }

        /// <summary>Gets or sets whether lines should not end inside of the text.</summary>
        public bool IsUnbroken { get; set; }

        public Image? Image { get; set; }

        /// <summary>Gets or sets the width of the image.</summary>
        public double Width { get; set; }

        /// <summary>Gets or sets the height of the image.</summary>
        public double Height { get; set; }

        /// <summary>Gets or sets a box that is shown instead of the text.</summary>
        public InlineBox? Box { get; set; }

        /// <summary>Gets whether this is an image or a box, which can not be split.</summary>
        public bool IsAtomic => Image != null || Box != null;

        /// <summary>
        /// Removes control and invisible formatting characters. Line feeds and tabs stay, other line separators
        /// become line feeds.
        /// </summary>
        public static string Clean(string text)
        {
            var isClean = true;
            foreach (var c in text)
                isClean &= (c >= ' ' && c <= '~') || c == '\n' || c == '\t';
            if (isClean)
                return text;

            var result = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '\r' || c == '\u2028' || c == '\u2029' || c == '\v')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                        i++;
                    result.Append('\n');
                }
                else if (c == '\u2011')
                {
                    result.Append('-');
                }
                else if ((c >= '\u2000' && c <= '\u200A') || c == '\u202F' || c == '\u205F')
                {
                    result.Append(' ');
                }
                else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    result.Append(c).Append(text[++i]);
                }
                else if (char.IsSurrogate(c))
                {
                    result.Append('?');
                }
                else if (!IsInvisible(c))
                {
                    result.Append(c);
                }
            }

            return result.ToString();
        }

        private static bool IsInvisible(char c) =>
            (c < ' ' && c != '\n' && c != '\t') || (c >= '\u007F' && c <= '\u009F') || c == '\u00AD' ||
            (c >= '\u200B' && c <= '\u200F') || (c >= '\u202A' && c <= '\u202E') || (c >= '\u2060' && c <= '\u206F') ||
            (c >= '\uFE00' && c <= '\uFE0F') || c == '\uFEFF' || c >= '\uFFFE';
    }
}
