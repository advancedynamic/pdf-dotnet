using System;
using System.Collections.Generic;

namespace PdfLib.Html
{
    /// <summary>Inherited style of an element.</summary>
    internal sealed class ComputedStyle
    {
        private static readonly Dictionary<string, double> KeywordSizes = new Dictionary<string, double>
        {
            ["xx-small"] = 0.6, ["x-small"] = 0.75, ["small"] = 0.89, ["medium"] = 1, ["large"] = 1.2, ["x-large"] = 1.5,
            ["xx-large"] = 2,
        };

        public string FontFamily { get; set; } = "Helvetica";

        public double FontSize { get; set; } = 12;

        public double RootSize { get; set; } = 12;

        public bool Bold { get; set; }

        public bool Italic { get; set; }

        public bool Underline { get; set; }

        public bool Strike { get; set; }

        public Rgba Color { get; set; } = Rgba.Black;

        /// <summary>Gets or sets the background of inline text, not of the block.</summary>
        public Rgba? Background { get; set; }

        public string Align { get; set; } = "left";

        public double LineHeight { get; set; } = 1.4;

        public double Rise { get; set; }

        public double LetterSpacing { get; set; }

        public string WhiteSpace { get; set; } = "normal";

        public string Transform { get; set; } = "none";

        public string? ListType { get; set; }

        public string? Href { get; set; }

        /// <summary>Gets whether spaces and line feeds are kept.</summary>
        public bool PreservesSpaces => WhiteSpace == "pre" || WhiteSpace == "pre-wrap" || WhiteSpace == "break-spaces";

        public ComputedStyle Clone() => (ComputedStyle)MemberwiseClone();

        /// <summary>Gets the style of a child element.</summary>
        /// <param name="tag">Tag name of the child.</param>
        /// <param name="css">Declarations of the child, without shorthands.</param>
        /// <param name="href">Address, if the child is a link.</param>
        /// <param name="maxFontSize">Largest font size that fits on a page.</param>
        public ComputedStyle Derive(string tag, IReadOnlyDictionary<string, string> css, string? href, double maxFontSize)
        {
            var style = Clone();
            string? Get(string property) =>
                css.TryGetValue(property, out var value) && !value.Equals("inherit", StringComparison.OrdinalIgnoreCase) ? value : null;
            string? GetLower(string property) => Get(property)?.ToLowerInvariant();

            var hasSize = false;
            if (Get("font-size") is string sizeValue)
            {
                hasSize = true;
                sizeValue = Css.Trim(sizeValue).ToLowerInvariant();
                var size = KeywordSizes.TryGetValue(sizeValue, out var factor) ? factor * RootSize
                    : sizeValue == "smaller" ? FontSize / 1.2
                    : sizeValue == "larger" ? FontSize * 1.2
                    : Css.Length(sizeValue, FontSize, RootSize, FontSize);
                if (size > 0)
                    style.FontSize = size.Value;
            }
            else if (tag == "small")
            {
                style.FontSize = FontSize / 1.2;
            }
            else if (tag == "big")
            {
                style.FontSize = FontSize * 1.2;
            }

            var vertical = GetLower("vertical-align") ?? (tag == "sub" || tag == "sup" ? tag : "");
            if (vertical == "sub" || vertical == "super" || vertical == "sup")
            {
                style.Rise += FontSize * (vertical == "sub" ? -0.15 : 0.35);
                if (!hasSize)
                    style.FontSize = FontSize * 0.7;
            }
            else if (vertical.Length > 0)
            {
                style.Rise += Math.Max(-FontSize, Math.Min(FontSize, Css.Length(vertical, FontSize, RootSize) ?? 0));
            }
            style.FontSize = Math.Max(1, Math.Min(maxFontSize, style.FontSize));

            style.FontFamily = Get("font-family") ?? style.FontFamily;

            switch (tag)
            {
                case "b":
                case "strong":
                case "th":
                case "h1":
                case "h2":
                case "h3":
                case "h4":
                case "h5":
                case "h6":
                    style.Bold = true;
                    break;
                case "i":
                case "em":
                case "cite":
                case "var":
                case "dfn":
                case "address":
                    style.Italic = true;
                    break;
            }
            if (GetLower("font-weight") is string weight)
                style.Bold = weight == "bold" || weight == "bolder" || (Css.IsNumber(weight) && Css.ParseNumber(weight) >= 600);
            if (GetLower("font-style") is string fontStyle)
            {
                style.Italic = fontStyle.StartsWith("italic", StringComparison.Ordinal) ||
                    fontStyle.StartsWith("oblique", StringComparison.Ordinal);
            }

            // Decorations of the parent can not be removed by a child
            var decoration = GetLower("text-decoration") ?? "";
            if (decoration.Contains("underline") || (decoration.Length == 0 && (tag == "u" || tag == "ins")))
                style.Underline = true;
            if (decoration.Contains("line-through") ||
                (decoration.Length == 0 && (tag == "s" || tag == "strike" || tag == "del")))
                style.Strike = true;

            style.Color = Rgba.Parse(Get("color") ?? "") ?? style.Color;
            style.Align = GetLower("text-align") ?? style.Align;
            style.WhiteSpace = GetLower("white-space") ?? style.WhiteSpace;
            style.Transform = GetLower("text-transform") ?? style.Transform;
            style.ListType = GetLower("list-style-type") ?? style.ListType;
            style.Href = href ?? style.Href;

            if (Get("letter-spacing") is string letterSpacing)
            {
                var spacing = Css.Length(letterSpacing, style.FontSize, style.RootSize) ?? 0;
                style.LetterSpacing = Math.Max(-style.FontSize / 4, Math.Min(200, spacing));
            }

            if (Get("line-height") is string lineHeight)
            {
                lineHeight = Css.Trim(lineHeight);
                var factor = Css.IsNumber(lineHeight)
                    ? Css.ParseNumber(lineHeight)
                    : (Css.Length(lineHeight, style.FontSize, style.RootSize, style.FontSize) ?? 1.4 * style.FontSize) / style.FontSize;
                style.LineHeight = Math.Max(0.5, Math.Min(5, factor));
            }

            return style;
        }
    }
}
