using System;
using System.Collections.Generic;
using System.Globalization;
using PdfLib.Layout;
using PdfLib.Rdlc.Expressions;

namespace PdfLib.Rdlc
{
    /// <summary>Turns style definitions, which may be expressions, into drawing values.</summary>
    internal sealed class StyleResolver
    {
        private readonly Dictionary<(string, double, bool, bool, bool, PdfColor), PdfTextStyle> _styles =
            new Dictionary<(string, double, bool, bool, bool, PdfColor), PdfTextStyle>();

        public static string? Value(StyleDef style, string name, Context context)
        {
            if (!style.Values.TryGetValue(name, out var expression)) return null;
            var value = expression.Evaluate(context);
            if (value is CellError) return null;
            var text = Values.Text(value, CultureInfo.InvariantCulture);
            return text.Length == 0 ? null : text;
        }

        public static double Length(string? text, double fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            try
            {
                return Units.Points(text!);
            }
            catch (FormatException)
            {
                return fallback;
            }
        }

        /// <summary>#rrggbb or a named colour; null for none or transparent.</summary>
        public static PdfColor? Color(string? text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            if (text![0] == '#')
            {
                var hex = text.Length == 9 ? text.Substring(3) : text.Substring(1);
                if (hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                    return new PdfColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                return null;
            }

            return Named.TryGetValue(text, out var named)
                ? new PdfColor((byte)(named >> 16), (byte)(named >> 8), (byte)named)
                : null;
        }

        /// <summary>The colour names a report definition may use.</summary>
        private static readonly Dictionary<string, int> Named = ParseNames(
            "aliceblue f0f8ff antiquewhite faebd7 aqua 00ffff aquamarine 7fffd4 azure f0ffff beige f5f5dc bisque ffe4c4 black 000000 blanchedalmond ffebcd blue 0000ff blueviolet 8a2be2 brown a52a2a burlywood deb887 cadetblue 5f9ea0 chartreuse 7fff00 chocolate d2691e coral ff7f50 cornflowerblue 6495ed cornsilk fff8dc crimson dc143c cyan 00ffff darkblue 00008b darkcyan 008b8b darkgoldenrod b8860b darkgray a9a9a9 darkgreen 006400 darkkhaki bdb76b darkmagenta 8b008b darkolivegreen 556b2f darkorange ff8c00 darkorchid 9932cc darkred 8b0000 darksalmon e9967a darkseagreen 8fbc8f darkslateblue 483d8b darkslategray 2f4f4f darkturquoise 00ced1 darkviolet 9400d3 deeppink ff1493 deepskyblue 00bfff dimgray 696969 dodgerblue 1e90ff firebrick b22222 floralwhite fffaf0 forestgreen 228b22 fuchsia ff00ff gainsboro dcdcdc ghostwhite f8f8ff gold ffd700 goldenrod daa520 gray 808080 green 008000 greenyellow adff2f honeydew f0fff0 hotpink ff69b4 indianred cd5c5c indigo 4b0082 ivory fffff0 khaki f0e68c lavender e6e6fa lavenderblush fff0f5 lawngreen 7cfc00 lemonchiffon fffacd lightblue add8e6 lightcoral f08080 lightcyan e0ffff lightgoldenrodyellow fafad2 lightgray d3d3d3 lightgrey d3d3d3 lightgreen 90ee90 lightpink ffb6c1 lightsalmon ffa07a lightseagreen 20b2aa lightskyblue 87cefa lightslategray 778899 lightsteelblue b0c4de lightyellow ffffe0 lime 00ff00 limegreen 32cd32 linen faf0e6 magenta ff00ff maroon 800000 mediumaquamarine 66cdaa mediumblue 0000cd mediumorchid ba55d3 mediumpurple 9370db mediumseagreen 3cb371 mediumslateblue 7b68ee mediumspringgreen 00fa9a mediumturquoise 48d1cc mediumvioletred c71585 midnightblue 191970 mintcream f5fffa mistyrose ffe4e1 moccasin ffe4b5 navajowhite ffdead navy 000080 oldlace fdf5e6 olive 808000 olivedrab 6b8e23 orange ffa500 orangered ff4500 orchid da70d6 palegoldenrod eee8aa palegreen 98fb98 paleturquoise afeeee palevioletred db7093 papayawhip ffefd5 peachpuff ffdab9 peru cd853f pink ffc0cb plum dda0dd powderblue b0e0e6 purple 800080 red ff0000 rosybrown bc8f8f royalblue 4169e1 saddlebrown 8b4513 salmon fa8072 sandybrown f4a460 seagreen 2e8b57 seashell fff5ee sienna a0522d silver c0c0c0 skyblue 87ceeb slateblue 6a5acd slategray 708090 snow fffafa springgreen 00ff7f steelblue 4682b4 tan d2b48c teal 008080 thistle d8bfd8 tomato ff6347 turquoise 40e0d0 violet ee82ee wheat f5deb3 white ffffff whitesmoke f5f5f5 yellow ffff00 yellowgreen 9acd32");

        private static Dictionary<string, int> ParseNames(string table)
        {
            var parts = table.Split(' ');
            var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i + 1 < parts.Length; i += 2)
                names[parts[i]] = int.Parse(parts[i + 1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return names;
        }

        public PdfTextStyle Intern(PdfTextStyle style)
        {
            var key = (style.Family, style.Size, style.Bold, style.Italic, style.Underline, style.Color);
            if (!_styles.TryGetValue(key, out var existing)) _styles[key] = existing = style;
            return existing;
        }

        public PdfTextStyle Text(StyleDef box, StyleDef run, Context context)
        {
            string? Get(string name) => Value(run, name, context) ?? Value(box, name, context);
            var weight = Get("FontWeight");
            return Intern(new PdfTextStyle
            {
                Family = Get("FontFamily") ?? "Arial",
                Size = Math.Clamp(Length(Get("FontSize"), 10), 1, 400),
                Bold = weight is "Bold" or "SemiBold" or "ExtraBold" or "Heavy" or "Bolder" or "700" or "800" or "900" or "600",
                Italic = Get("FontStyle") == "Italic",
                Underline = Get("TextDecoration") == "Underline",
                Color = Color(Get("Color")) ?? PdfColor.Black
            });
        }

        /// <summary>The pen of one side: 1 left, 2 right, 3 top, 4 bottom; null when there is no line.</summary>
        public static PdfPen? Border(StyleDef style, int side, Context context)
        {
            var all = style.Borders[0];
            var own = style.Borders[side];

            string? Get(Expression? specific, Expression? general)
            {
                var expression = specific ?? general;
                if (expression == null) return null;
                var value = expression.Evaluate(context);
                if (value is CellError) return null;
                var text = Values.Text(value, CultureInfo.InvariantCulture);
                return text.Length == 0 || text == "Default" ? null : text;
            }

            var kind = Get(own?.Style, all?.Style) ?? "None";
            if (kind == "None") return null;
            var line = kind switch
            {
                "Dashed" or "DashDot" or "DashDotDot" => PdfLineStyle.Dashed,
                "Dotted" => PdfLineStyle.Dotted,
                "Double" => PdfLineStyle.Double,
                _ => PdfLineStyle.Solid
            };
            var color = Color(Get(own?.Color, all?.Color)) ?? PdfColor.Black;
            return new PdfPen(color, Length(Get(own?.Width, all?.Width), 1), line);
        }
    }
}
