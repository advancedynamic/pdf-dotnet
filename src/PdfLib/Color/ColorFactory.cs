using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PdfLib.Color
{
    /// <summary>
    /// Factory for creating colors from various formats.
    /// </summary>
    public static class ColorFactory
    {
        /// <summary>
        /// CSS named colors (lowercase).
        /// </summary>
        private static readonly Dictionary<string, string> NamedColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Basic colors
            { "black", "#000000" },
            { "white", "#FFFFFF" },
            { "red", "#FF0000" },
            { "green", "#008000" },
            { "blue", "#0000FF" },
            { "yellow", "#FFFF00" },
            { "cyan", "#00FFFF" },
            { "magenta", "#FF00FF" },

            // Extended colors
            { "silver", "#C0C0C0" },
            { "gray", "#808080" },
            { "grey", "#808080" },
            { "maroon", "#800000" },
            { "olive", "#808000" },
            { "lime", "#00FF00" },
            { "aqua", "#00FFFF" },
            { "teal", "#008080" },
            { "navy", "#000080" },
            { "fuchsia", "#FF00FF" },
            { "purple", "#800080" },

            // Additional web colors
            { "orange", "#FFA500" },
            { "pink", "#FFC0CB" },
            { "brown", "#A52A2A" },
            { "coral", "#FF7F50" },
            { "crimson", "#DC143C" },
            { "darkblue", "#00008B" },
            { "darkcyan", "#008B8B" },
            { "darkgray", "#A9A9A9" },
            { "darkgrey", "#A9A9A9" },
            { "darkgreen", "#006400" },
            { "darkmagenta", "#8B008B" },
            { "darkorange", "#FF8C00" },
            { "darkred", "#8B0000" },
            { "darkviolet", "#9400D3" },
            { "deeppink", "#FF1493" },
            { "deepskyblue", "#00BFFF" },
            { "dimgray", "#696969" },
            { "dimgrey", "#696969" },
            { "dodgerblue", "#1E90FF" },
            { "firebrick", "#B22222" },
            { "forestgreen", "#228B22" },
            { "gold", "#FFD700" },
            { "goldenrod", "#DAA520" },
            { "greenyellow", "#ADFF2F" },
            { "honeydew", "#F0FFF0" },
            { "hotpink", "#FF69B4" },
            { "indianred", "#CD5C5C" },
            { "indigo", "#4B0082" },
            { "ivory", "#FFFFF0" },
            { "khaki", "#F0E68C" },
            { "lavender", "#E6E6FA" },
            { "lawngreen", "#7CFC00" },
            { "lemonchiffon", "#FFFACD" },
            { "lightblue", "#ADD8E6" },
            { "lightcoral", "#F08080" },
            { "lightcyan", "#E0FFFF" },
            { "lightgray", "#D3D3D3" },
            { "lightgrey", "#D3D3D3" },
            { "lightgreen", "#90EE90" },
            { "lightpink", "#FFB6C1" },
            { "lightsalmon", "#FFA07A" },
            { "lightseagreen", "#20B2AA" },
            { "lightskyblue", "#87CEFA" },
            { "lightslategray", "#778899" },
            { "lightslategrey", "#778899" },
            { "lightsteelblue", "#B0C4DE" },
            { "lightyellow", "#FFFFE0" },
            { "limegreen", "#32CD32" },
            { "linen", "#FAF0E6" },
            { "mediumaquamarine", "#66CDAA" },
            { "mediumblue", "#0000CD" },
            { "mediumorchid", "#BA55D3" },
            { "mediumpurple", "#9370DB" },
            { "mediumseagreen", "#3CB371" },
            { "mediumslateblue", "#7B68EE" },
            { "mediumspringgreen", "#00FA9A" },
            { "mediumturquoise", "#48D1CC" },
            { "mediumvioletred", "#C71585" },
            { "midnightblue", "#191970" },
            { "mintcream", "#F5FFFA" },
            { "mistyrose", "#FFE4E1" },
            { "moccasin", "#FFE4B5" },
            { "navajowhite", "#FFDEAD" },
            { "oldlace", "#FDF5E6" },
            { "olivedrab", "#6B8E23" },
            { "orangered", "#FF4500" },
            { "orchid", "#DA70D6" },
            { "palegoldenrod", "#EEE8AA" },
            { "palegreen", "#98FB98" },
            { "paleturquoise", "#AFEEEE" },
            { "palevioletred", "#DB7093" },
            { "papayawhip", "#FFEFD5" },
            { "peachpuff", "#FFDAB9" },
            { "peru", "#CD853F" },
            { "plum", "#DDA0DD" },
            { "powderblue", "#B0E0E6" },
            { "rosybrown", "#BC8F8F" },
            { "royalblue", "#4169E1" },
            { "saddlebrown", "#8B4513" },
            { "salmon", "#FA8072" },
            { "sandybrown", "#F4A460" },
            { "seagreen", "#2E8B57" },
            { "seashell", "#FFF5EE" },
            { "sienna", "#A0522D" },
            { "skyblue", "#87CEEB" },
            { "slateblue", "#6A5ACD" },
            { "slategray", "#708090" },
            { "slategrey", "#708090" },
            { "snow", "#FFFAFA" },
            { "springgreen", "#00FF7F" },
            { "steelblue", "#4682B4" },
            { "tan", "#D2B48C" },
            { "thistle", "#D8BFD8" },
            { "tomato", "#FF6347" },
            { "turquoise", "#40E0D0" },
            { "violet", "#EE82EE" },
            { "wheat", "#F5DEB3" },
            { "whitesmoke", "#F5F5F5" },
            { "yellowgreen", "#9ACD32" },
        };

        /// <summary>
        /// Creates a color from various input formats.
        /// Supported formats:
        /// - Hex: "#FF0000", "FF0000", "#F00"
        /// - RGB: "rgb(255, 0, 0)", "rgb(100%, 0%, 0%)"
        /// - HSL: "hsl(0, 100%, 50%)"
        /// - CMYK: "cmyk(0, 100, 100, 0)"
        /// - Named: "red", "blue", "darkgreen"
        /// - Gray: "gray(50%)", "gray(128)"
        /// </summary>
        public static IColor Parse(string color)
        {
            color = color.Trim();

            // Named color
            if (NamedColors.TryGetValue(color, out var hex))
            {
                return RgbColor.FromHex(hex);
            }

            // Hex color
            if (color.StartsWith("#") || Regex.IsMatch(color, "^[0-9A-Fa-f]{3,6}$"))
            {
                return RgbColor.FromHex(color);
            }

            // RGB
            var rgbMatch = Regex.Match(color, @"^rgb\s*\(\s*(.+)\s*\)$", RegexOptions.IgnoreCase);
            if (rgbMatch.Success)
            {
                return ParseRgb(rgbMatch.Groups[1].Value);
            }

            // HSL
            var hslMatch = Regex.Match(color, @"^hsl\s*\(\s*(.+)\s*\)$", RegexOptions.IgnoreCase);
            if (hslMatch.Success)
            {
                return ParseHsl(hslMatch.Groups[1].Value);
            }

            // CMYK
            var cmykMatch = Regex.Match(color, @"^cmyk\s*\(\s*(.+)\s*\)$", RegexOptions.IgnoreCase);
            if (cmykMatch.Success)
            {
                return ParseCmyk(cmykMatch.Groups[1].Value);
            }

            // Gray
            var grayMatch = Regex.Match(color, @"^gray\s*\(\s*(.+)\s*\)$", RegexOptions.IgnoreCase);
            if (grayMatch.Success)
            {
                return ParseGray(grayMatch.Groups[1].Value);
            }

            throw new ArgumentException($"Unable to parse color: {color}");
        }

        /// <summary>
        /// Creates RGB color from hex string.
        /// </summary>
        public static RgbColor Hex(string hex)
        {
            return RgbColor.FromHex(hex);
        }

        /// <summary>
        /// Creates RGB color from 0-255 integer values.
        /// </summary>
        public static RgbColor Rgb(int red, int green, int blue)
        {
            return RgbColor.FromInt(red, green, blue);
        }

        /// <summary>
        /// Creates RGB color from 0-1 float values.
        /// </summary>
        public static RgbColor RgbFloat(double red, double green, double blue)
        {
            return new RgbColor(red, green, blue);
        }

        /// <summary>
        /// Creates HSL color.
        /// </summary>
        public static RgbColor Hsl(double hue, double saturation, double lightness)
        {
            return RgbColor.FromHsl(hue, saturation, lightness);
        }

        /// <summary>
        /// Creates CMYK color from 0-100 percentage values.
        /// </summary>
        public static CmykColor Cmyk(double cyan, double magenta, double yellow, double black)
        {
            return CmykColor.FromPercent(cyan, magenta, yellow, black);
        }

        /// <summary>
        /// Creates CMYK color from 0-1 float values.
        /// </summary>
        public static CmykColor CmykFloat(double cyan, double magenta, double yellow, double black)
        {
            return new CmykColor(cyan, magenta, yellow, black);
        }

        /// <summary>
        /// Creates grayscale color from 0-100 percentage.
        /// </summary>
        public static GrayColor Gray(double percent)
        {
            return GrayColor.FromPercent(percent);
        }

        /// <summary>
        /// Creates grayscale color from 0-1 float value.
        /// </summary>
        public static GrayColor GrayFloat(double value)
        {
            return new GrayColor(value);
        }

        /// <summary>
        /// Gets a named color.
        /// </summary>
        public static RgbColor Named(string name)
        {
            if (!NamedColors.TryGetValue(name, out var hex))
            {
                throw new ArgumentException($"Unknown color name: {name}");
            }

            return RgbColor.FromHex(hex);
        }

        /// <summary>
        /// Checks if a color name exists.
        /// </summary>
        public static bool IsNamedColor(string name)
        {
            return NamedColors.ContainsKey(name);
        }

        /// <summary>
        /// Gets all named color names.
        /// </summary>
        public static IEnumerable<string> GetNamedColors()
        {
            return NamedColors.Keys;
        }

        private static RgbColor ParseRgb(string values)
        {
            var parts = values.Split(',');

            if (parts.Length != 3)
            {
                throw new ArgumentException($"Invalid RGB format: rgb({values})");
            }

            var r = ParseColorValue(parts[0].Trim(), 255);
            var g = ParseColorValue(parts[1].Trim(), 255);
            var b = ParseColorValue(parts[2].Trim(), 255);

            return new RgbColor(r, g, b);
        }

        private static RgbColor ParseHsl(string values)
        {
            var parts = values.Split(',');

            if (parts.Length != 3)
            {
                throw new ArgumentException($"Invalid HSL format: hsl({values})");
            }

            var h = double.Parse(parts[0].Trim());
            var s = ParsePercentage(parts[1].Trim());
            var l = ParsePercentage(parts[2].Trim());

            return RgbColor.FromHsl(h, s, l);
        }

        private static CmykColor ParseCmyk(string values)
        {
            var parts = values.Split(',');

            if (parts.Length != 4)
            {
                throw new ArgumentException($"Invalid CMYK format: cmyk({values})");
            }

            var c = ParsePercentage(parts[0].Trim());
            var m = ParsePercentage(parts[1].Trim());
            var y = ParsePercentage(parts[2].Trim());
            var k = ParsePercentage(parts[3].Trim());

            return CmykColor.FromPercent(c, m, y, k);
        }

        private static GrayColor ParseGray(string value)
        {
            value = value.Trim();

            if (value.EndsWith("%"))
            {
                return GrayColor.FromPercent(double.Parse(value.TrimEnd('%')));
            }

            return GrayColor.FromInt(int.Parse(value));
        }

        private static double ParseColorValue(string value, int max)
        {
            if (value.EndsWith("%"))
            {
                return double.Parse(value.TrimEnd('%')) / 100;
            }

            return double.Parse(value) / max;
        }

        private static double ParsePercentage(string value)
        {
            return double.Parse(value.TrimEnd('%'));
        }
    }
}
