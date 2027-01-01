using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using PdfLib.Font;
using PdfLib.Parser.Objects;

namespace PdfLib.Form
{
    /// <summary>Draws text fields, combo boxes and list boxes with their values.</summary>
    internal sealed class FieldAppearance
    {
        // Vertical metrics of Helvetica, used to place text of any font.
        private const double Ascent = 0.718;
        private const double Descent = 0.207;
        private const double LineHeight = 1.15;
        private const double MinFontSize = 4;
        private const double MaxAutoFontSize = 12;
        private const int MaxDefaultsLength = 4096;
        private const string SelectionColor = "0.6 0.75686 0.8549 rg";
        private const string Number = @"-?(?:\d+(?:\.\d*)?|\.\d+)";

        private static readonly Regex FontOperator =
            new Regex(@"/([^\s/()<>\[\]{}%]+)\s+(" + Number + @")\s+Tf\b", RegexOptions.CultureInvariant);

        private static readonly Regex ColorOperator = new Regex(
            @"(?<![\d.])(?:" + Number + @"\s+g|(?:" + Number + @"\s+){3}rg|(?:" + Number + @"\s+){4}k)\b",
            RegexOptions.CultureInvariant);

        private readonly FieldTree _tree;

        public FieldAppearance(FieldTree tree)
        {
            _tree = tree;
        }

        /// <summary>Gets a form XObject with a text, or null if the text or the widget is not supported.</summary>
        public PdfStream? Build(FieldNode field, PdfDictionary widget, string text)
        {
            if (GetBox(widget) is not { } box)
                return null;

            var flags = _tree.GetFlags(field);
            var isText = _tree.GetFieldType(field) == "Tx";
            var isMultiline = isText && (flags & FieldFlags.Multiline) != 0;
            if (isText && (flags & FieldFlags.Password) != 0)
                text = new string('*', text.Length);
            text = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\t', ' ');
            if (!isMultiline)
                text = text.Replace('\n', ' ');

            var (fontName, size, color) = ReadDefaults(field, widget);
            if (SelectFont(fontName, text) is not { } font)
                return null;

            var border = GetBorderWidth(widget);
            var padding = Math.Max(1, border) * 2;
            var innerWidth = Math.Max(0, box.Width - 2 * border);
            var innerHeight = Math.Max(0, box.Height - 2 * border);
            var maxLength = _tree.GetInt(field, "MaxLen");
            var isComb = isText && !isMultiline && maxLength > 0 && (flags & FieldFlags.Comb) != 0;

            var content = new StringBuilder(DrawBox(box, border)).Append("/Tx BMC\n");
            if (text.Length > 0)
            {
                var lines = LayOut(font.Metrics, text, ref size, Math.Max(0, box.Width - 2 * padding), innerHeight, isMultiline, isComb);
                content.Append($"q\n{Format(border, border, innerWidth, innerHeight)} re W n\nBT\n{color}\n{font.Name.ToPdfString()} {Format(size)} Tf\n");
                if (isComb)
                {
                    var cell = box.Width / maxLength;
                    for (var i = 0; i < text.Length; i++)
                    {
                        var character = text.Substring(i, 1);
                        content.Append(ShowText(character, cell * i + (cell - font.Metrics.GetTextWidth(character, size)) / 2,
                            (box.Height - (Ascent - Descent) * size) / 2));
                    }
                }
                else
                {
                    var alignment = _tree.GetInt(field, "Q");
                    var y = isMultiline ? box.Height - padding - Ascent * size : (box.Height - (Ascent - Descent) * size) / 2;
                    foreach (var line in lines)
                    {
                        // Lines below the field are cut off anyway.
                        if (y < -size)
                            break;
                        content.Append(ShowText(line, Align(font.Metrics, line, size, box.Width, padding, alignment), y));
                        y -= size * LineHeight;
                    }
                }

                content.Append("ET\nQ\n");
            }

            return CreateStream(content.Append("EMC").ToString(), box, font);
        }

        /// <summary>Gets a form XObject for a list box, or null if the options or the widget are not supported.</summary>
        public PdfStream? BuildList(FieldNode field, PdfDictionary widget, IReadOnlyList<string> selected)
        {
            if (GetBox(widget) is not { } box)
                return null;

            // Values that are not among the options exist only if there are none.
            var options = _tree.GetOptions(field);
            if (options.Count == 0)
                options = selected.Select(value => (value, value)).ToList();
            var chosen = new HashSet<string>(selected);

            var border = GetBorderWidth(widget);
            var padding = Math.Max(1, border) * 2;
            var (fontName, size, color) = ReadDefaults(field, widget);
            if (size <= 0)
                size = MaxAutoFontSize;
            var lineHeight = size * LineHeight;
            var innerWidth = Math.Max(0, box.Width - 2 * border);
            var innerHeight = Math.Max(0, box.Height - 2 * border);

            options = GetVisibleOptions(options, chosen, _tree.GetInt(field, "TI"), innerHeight / lineHeight);
            var texts = options.Select(option => option.Display.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ')).ToList();
            if (SelectFont(fontName, string.Concat(texts)) is not { } font)
                return null;

            var content = new StringBuilder(DrawBox(box, border));
            content.Append($"/Tx BMC\nq\n{Format(border, border, innerWidth, innerHeight)} re W n\n");
            var top = box.Height - border;
            for (var i = 0; i < options.Count; i++)
            {
                if (chosen.Contains(options[i].Value))
                    content.Append($"{SelectionColor}\n{Format(border, top - (i + 1) * lineHeight, innerWidth, lineHeight)} re f\n");
            }

            if (texts.Count > 0)
            {
                content.Append($"BT\n{color}\n{font.Name.ToPdfString()} {Format(size)} Tf\n");
                // Centers the letters, from ascender to descender, in their line.
                var baseline = top - (lineHeight + (Ascent - Descent) * size) / 2;
                var alignment = _tree.GetInt(field, "Q");
                for (var i = 0; i < texts.Count; i++)
                {
                    content.Append(ShowText(texts[i], Align(font.Metrics, texts[i], size, box.Width, padding, alignment),
                        baseline - i * lineHeight));
                }

                content.Append("ET\n");
            }

            return CreateStream(content.Append("Q\nEMC").ToString(), box, font);
        }

        /// <summary>Uses other names for the fonts in a default appearance string.</summary>
        public static string RenameFonts(string appearance, IReadOnlyDictionary<string, string> names)
        {
            if (appearance.Length > MaxDefaultsLength)
                return appearance; // It is not used either.
            return FontOperator.Replace(appearance, match =>
                names.TryGetValue(PdfName.Parse("/" + match.Groups[1].Value).Value, out var name)
                    ? PdfName.Create(name).ToPdfString() + match.Value.Substring(match.Groups[1].Length + 1)
                    : match.Value);
        }

        private static List<(string Value, string Display)> GetVisibleOptions(List<(string Value, string Display)> options,
            HashSet<string> selected, int first, double lines)
        {
            var whole = (int)Math.Max(1, Math.Min(options.Count, Math.Floor(lines)));
            if (first < 0 || first >= options.Count)
                first = 0;
            var positions = Enumerable.Range(0, options.Count).Where(i => selected.Contains(options[i].Value)).ToList();
            if (positions.Count > 0 && !positions.Any(i => i >= first && i < first + whole))
                first = positions[0];
            return options.Skip(Math.Max(0, Math.Min(first, options.Count - whole)))
                .Take((int)Math.Min(options.Count, Math.Ceiling(lines))).ToList();
        }

        private (double Width, double Height, PdfDictionary Style)? GetBox(PdfDictionary widget)
        {
            var rectangle = _tree.GetNumbers(widget.Get("Rect"));
            var style = _tree.Resolve(widget.Get("MK")) as PdfDictionary ?? new PdfDictionary();
            var isRotated = _tree.Resolve(style.Get("R")) is PdfNumber rotation && rotation.IntValue % 360 != 0;
            return rectangle.Length != 4 || isRotated
                ? null
                : (Math.Abs(rectangle[2] - rectangle[0]), Math.Abs(rectangle[3] - rectangle[1]), style);
        }

        private static PdfStream CreateStream(string content, (double Width, double Height, PdfDictionary Style) box,
            (PdfName Name, PdfObject Font, IFont Metrics) font)
        {
            var dictionary = new PdfDictionary()
                .Set("Type", PdfName.Create("XObject"))
                .Set("Subtype", PdfName.Create("Form"))
                .Set("BBox", PdfArray.FromNumbers(0, 0, Math.Round(box.Width, 4), Math.Round(box.Height, 4)))
                .Set("Resources", new PdfDictionary().Set("Font", new PdfDictionary().Set(font.Name, font.Font)));
            return new PdfStream(dictionary, new byte[0]).SetData(Encoding.GetEncoding("ISO-8859-1").GetBytes(content));
        }

        /// <summary>
        /// Reads font, size and color from the default appearance. Only these are taken over, never the string
        /// itself, since it comes from the file and would end up in a content stream.
        /// </summary>
        private (string Font, double Size, string Color) ReadDefaults(FieldNode field, PdfDictionary widget)
        {
            var text = (_tree.Resolve(widget.Get("DA") ?? field.Get("DA") ?? _tree.Form?.Get("DA")) as PdfString)?.Value ?? "";
            if (text.Length > MaxDefaultsLength)
                text = "";
            var font = FontOperator.Matches(text).Cast<Match>().LastOrDefault();
            var color = ColorOperator.Matches(text).Cast<Match>().LastOrDefault();
            return (font == null ? "Helv" : PdfName.Parse("/" + font.Groups[1].Value).Value,
                font == null ? 0 : Math.Min(1000, Math.Abs(double.Parse(font.Groups[2].Value, CultureInfo.InvariantCulture))),
                color == null ? "0 g" : color.Value);
        }

        /// <summary>Gets a font that can show the text: the one of the field, or Helvetica.</summary>
        private (PdfName Name, PdfObject Font, IFont Metrics)? SelectFont(string name, string text)
        {
            if (WinAnsi.Encode(text.Replace("\n", "")) == null)
                return null;

            var resources = _tree.Resolve(_tree.Form?.Get("DR")) as PdfDictionary;
            var entry = (_tree.Resolve(resources?.Get("Font")) as PdfDictionary)?.Get(name);
            if (entry != null && _tree.Resolve(entry) is PdfDictionary font)
            {
                // Other fonts may lack glyphs or have widths that are unknown here.
                var encoding = _tree.Resolve(font.Get("Encoding"));
                var isReadable = (encoding as PdfName)?.Value == "WinAnsiEncoding" || text.All(c => c < 127);
                if ((_tree.Resolve(font.Get("Subtype")) as PdfName)?.Value == "Type1" && !(encoding is PdfDictionary) && isReadable &&
                    _tree.Resolve(font.Get("BaseFont")) is PdfName baseFont && Type1Font.IsStandard(baseFont.Value) &&
                    baseFont.Value != Type1Font.SYMBOL && baseFont.Value != Type1Font.ZAPF_DINGBATS)
                    return (PdfName.Create(name), entry, Type1Font.Create(baseFont.Value));
            }

            var helvetica = Type1Font.Helvetica();
            return (PdfName.Create("PdfLibHelv"), helvetica.ToDictionary(), helvetica);
        }

        private static List<string> LayOut(IFont font, string text, ref double size, double width, double height,
            bool isMultiline, bool isComb)
        {
            if (!isMultiline)
            {
                if (size <= 0)
                {
                    size = Math.Min(MaxAutoFontSize, height * 0.7);
                    var textWidth = font.GetTextWidth(text, size);
                    if (!isComb && textWidth > width)
                        size *= width / textWidth;
                    size = Math.Max(MinFontSize, size);
                }

                return new List<string> { text };
            }

            var isFixed = size > 0;
            if (!isFixed)
                size = MaxAutoFontSize;
            var lines = Wrap(font, text, size, width);
            while (!isFixed && size > MinFontSize && lines.Count * size * LineHeight > height)
                lines = Wrap(font, text, --size, width);
            return lines;
        }

        private static List<string> Wrap(IFont font, string text, double size, double width)
        {
            var lines = new List<string>();
            var space = font.GetTextWidth(" ", size);
            foreach (var paragraph in text.Split('\n'))
            {
                var line = new StringBuilder();
                var used = 0.0;
                var isFirst = true;
                foreach (var word in paragraph.Split(' '))
                {
                    var wordWidth = font.GetTextWidth(word, size);
                    if (!isFirst && used + space + wordWidth > width)
                    {
                        lines.Add(line.ToString());
                        line.Clear();
                        used = 0;
                        isFirst = true;
                    }

                    if (!isFirst)
                    {
                        line.Append(' ');
                        used += space;
                    }

                    line.Append(word);
                    used += wordWidth;
                    isFirst = false;
                }

                lines.Add(line.ToString());
            }

            return lines;
        }

        private static double Align(IFont font, string text, double size, double width, double padding, int alignment)
        {
            var free = width - font.GetTextWidth(text, size);
            return alignment == (int)TextAlignment.Center ? free / 2
                : alignment == (int)TextAlignment.Right ? free - padding
                : padding;
        }

        private static string ShowText(string text, double x, double y) =>
            $"1 0 0 1 {Format(x, y)} Tm\n{PdfString.FromBytes(WinAnsi.Encode(text)!).ToPdfString()} Tj\n";

        private string DrawBox((double Width, double Height, PdfDictionary Style) box, double border)
        {
            var content = "";
            if (GetColor(box.Style.Get("BG"), "g", "rg", "k") is { } background)
                content += $"q\n{background}\n{Format(0, 0, box.Width, box.Height)} re f\nQ\n";
            if (border > 0 && GetColor(box.Style.Get("BC"), "G", "RG", "K") is { } color)
            {
                content += $"q\n{color}\n{Format(border)} w\n" +
                           $"{Format(border / 2, border / 2, box.Width - border, box.Height - border)} re S\nQ\n";
            }

            return content;
        }

        private string? GetColor(PdfObject? value, string gray, string rgb, string cmyk)
        {
            var numbers = _tree.GetNumbers(value);
            var name = numbers.Length == 1 ? gray : numbers.Length == 3 ? rgb : numbers.Length == 4 ? cmyk : null;
            return name == null ? null : Format(numbers) + " " + name;
        }

        private double GetBorderWidth(PdfDictionary widget)
        {
            var style = _tree.Resolve(widget.Get("BS")) as PdfDictionary;
            return _tree.Resolve(style?.Get("W")) is PdfNumber width ? Math.Max(0, width.Value) : 1;
        }

        private static string Format(params double[] numbers) =>
            string.Join(" ", numbers.Select(number => number.ToString("0.####", CultureInfo.InvariantCulture)));
    }
}
