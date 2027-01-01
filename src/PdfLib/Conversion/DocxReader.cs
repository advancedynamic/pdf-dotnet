using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PdfLib.Content.Image;
using PdfLib.Exception;
using PdfLib.Html;

namespace PdfLib.Conversion
{
    /// <summary>Turns a DOCX file into elements for the layout engine.</summary>
    internal sealed class DocxReader
    {
        private const int MaxStyleDepth = 20;
        private const int MaxListLevel = 8;

        /// <summary>First character of names in a style that are not CSS.</summary>
        private const char Private = '-';

        private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private static readonly XNamespace MarkupCompatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";
        private static readonly XNamespace Formula = "http://schemas.openxmlformats.org/officeDocument/2006/math";

        private static readonly Dictionary<string, string> Highlights = new Dictionary<string, string>
        {
            ["darkYellow"] = "#808000", ["darkBlue"] = "#00008b", ["darkCyan"] = "#008b8b", ["darkGreen"] = "#006400",
            ["darkMagenta"] = "#8b008b", ["darkRed"] = "#8b0000", ["darkGray"] = "#a9a9a9", ["lightGray"] = "#d3d3d3",
            ["green"] = "#00ff00",
        };

        private static readonly Regex HeadingName = new Regex(@"^Heading([1-9])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private readonly OfficeFileReader _file;
        private readonly OfficeLimits _limits;
        private readonly OfficeNodes _nodes = new OfficeNodes();
        private readonly string _part;
        private readonly Dictionary<string, XElement> _styles = new Dictionary<string, XElement>(StringComparer.Ordinal);
        private readonly Dictionary<string, Style> _styleCache = new Dictionary<string, Style>(StringComparer.Ordinal);

        /// <summary>Levels of the lists by numbering ID.</summary>
        private readonly Dictionary<string, Dictionary<int, ListLevel>> _numbering =
            new Dictionary<string, Dictionary<int, ListLevel>>(StringComparer.Ordinal);

        private readonly Dictionary<string, Dictionary<int, int>> _counters = new Dictionary<string, Dictionary<int, int>>(StringComparer.Ordinal);
        private string? _defaultStyle;
        private XElement? _defaults;
        private long _textLength;

        /// <summary>Text boxes in the current paragraph.</summary>
        private List<HtmlElement> _textBoxes = new List<HtmlElement>();

        public DocxReader(OfficeFileReader file, OfficeLimits limits)
        {
            _file = file;
            _limits = limits;
            _part = file.FindTarget("", "officeDocument") ?? "word/document.xml";
        }

        public List<HtmlElement> Read()
        {
            var document = _file.GetDocument(_part) ?? throw new ConversionException("Invalid DOCX file: missing document.xml");
            ReadStyles();
            ReadNumbering();

            return ReadBlocks(document.DescendantsAndSelf(W + "body").FirstOrDefault());
        }

        /// <summary>Loads a picture by its relationship ID.</summary>
        public Image? LoadImage(string id) => _file.GetTarget(_part, id) is string target ? _file.GetImage(target) : null;

        private void ReadStyles()
        {
            var root = _file.GetDocument(_file.FindTarget(_part, "styles") ?? OfficeFileReader.GetSibling(_part, "styles.xml"));
            _defaults = _nodes.Child(root, "docDefaults");
            foreach (var style in _nodes.Children(root, "style"))
            {
                var id = Get(style, "styleId");
                if (id.Length == 0)
                    continue;
                _styles[id] = style;
                if (Get(style, "type") == "paragraph" && IsOn(Get(style, "default"), false))
                    _defaultStyle = id;
            }
        }

        private void ReadNumbering()
        {
            var root = _file.FindTarget(_part, "numbering") is string target ? _file.GetDocument(target) : null;
            var lists = new Dictionary<string, Dictionary<int, ListLevel>>(StringComparer.Ordinal);
            foreach (var node in _nodes.Children(root, "abstractNum"))
            {
                var levels = new Dictionary<int, ListLevel>();
                foreach (var level in _nodes.Children(node, "lvl"))
                {
                    var index = Css.ParseInteger(Get(level, "ilvl"));
                    if (index < 0 || index > MaxListLevel)
                        continue;
                    var indent = _nodes.Find(level, "pPr", "ind");
                    var left = Get(indent, "left") + Get(indent, "start");
                    levels[index] = new ListLevel(
                        GetValue(level, "numFmt") ?? "decimal", GetValue(level, "lvlText") ?? "",
                        GetStart(GetValue(level, "start")), left.Length == 0 ? 36.0 * (index + 1) : Css.ParseNumber(left) / 20);
                }
                lists[Get(node, "abstractNumId")] = levels;
            }

            foreach (var node in _nodes.Children(root, "num"))
            {
                if (!lists.TryGetValue(GetValue(node, "abstractNumId") ?? "", out var levels))
                    levels = new Dictionary<int, ListLevel>();
                var isCopy = false;
                foreach (var change in _nodes.Children(node, "lvlOverride"))
                {
                    var index = Css.ParseInteger(Get(change, "ilvl"));
                    if (!(GetValue(change, "startOverride") is string start) || !levels.TryGetValue(index, out var level))
                        continue;
                    if (!isCopy)
                        levels = new Dictionary<int, ListLevel>(levels);
                    isCopy = true;
                    levels[index] = new ListLevel(level.Format, level.Text, GetStart(start), level.Left);
                }
                _numbering[Get(node, "numId")] = levels;
            }
        }

        /// <summary>Reads paragraphs and tables.</summary>
        private List<HtmlElement> ReadBlocks(XElement? parent)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            var blocks = new List<HtmlElement>();
            foreach (var node in _nodes.Children(parent))
            {
                switch (node.Name.LocalName)
                {
                    case "p":
                        blocks.AddRange(ReadParagraph(node));
                        break;
                    case "tbl":
                        blocks.Add(ReadTable(node));
                        blocks.Add(CreateElement("div", ("margin-top", "6pt")));
                        break;
                    case "AlternateContent":
                        blocks.AddRange(ReadBlocks(Choose(node)));
                        break;
                    case "sdt":
                        blocks.AddRange(ReadBlocks(_nodes.Child(node, "sdtContent")));
                        break;
                    case "customXml":
                    case "ins":
                    case "moveTo":
                        blocks.AddRange(ReadBlocks(node));
                        break;
                }
            }
            return blocks;
        }

        /// <summary>Reads a paragraph. A page break in the text splits it.</summary>
        private List<HtmlElement> ReadParagraph(XElement node)
        {
            var properties = _nodes.Child(node, "pPr");
            var styleId = GetValue(properties, "pStyle") ?? _defaultStyle ?? "";
            var style = GetStyle(styleId);
            var paragraphStyle = new Dictionary<string, string>(style.Paragraph);
            ReadParagraphProperties(properties, paragraphStyle);
            var runStyle = new Dictionary<string, string>(style.Run);

            // Documents from simple writers use the built-in headings without defining them.
            var heading = HeadingName.Match(styleId);
            if (heading.Success)
            {
                AddMissing(runStyle, "font-size", Points(Math.Max(24 - (heading.Groups[1].Value[0] - '1') * 4, 12)));
                AddMissing(runStyle, "font-weight", "bold");
            }
            AddMissing(paragraphStyle, "margin-bottom", "0.5em");
            AddMissing(paragraphStyle, "line-height", "1.4");

            var outer = _textBoxes;
            _textBoxes = new List<HtmlElement>();
            // Inline content between page breaks.
            var parts = new List<List<HtmlElement>> { new List<HtmlElement>() };
            ReadInline(node, runStyle, parts);
            var textBoxes = _textBoxes;
            _textBoxes = outer;

            var marker = GetMarker(paragraphStyle);
            var blocks = new List<HtmlElement>();
            for (var i = 0; i < parts.Count; i++)
            {
                if (i > 0)
                    blocks.Add(CreatePageBreak());
                if (parts[i].Count == 0 && parts.Count > 1 && marker == null)
                    continue;

                var block = new HtmlElement(marker != null && i == 0 ? "li" : "p");
                if (marker != null && i == 0)
                    block.SetAttribute(HtmlElement.Marker, marker);
                // The background and the decoration of the text are set for each run.
                var css = runStyle.Where(item => item.Key != "background-color").Concat(paragraphStyle).Where(IsCss).ToList();
                if (paragraphStyle.TryGetValue("-background", out var background))
                    css.Add(new KeyValuePair<string, string>("background-color", background));
                css.Add(new KeyValuePair<string, string>("white-space", "pre-wrap"));
                css.Add(new KeyValuePair<string, string>("text-decoration", "none"));
                block.Styles = Css.Expand(css);

                if (parts[i].Count == 0)
                    block.Add(new HtmlElement(HtmlElement.Text, "\n"));
                foreach (var child in parts[i])
                    block.Add(child);
                blocks.Add(block);
            }
            blocks.AddRange(textBoxes);

            var section = _nodes.Child(properties, "sectPr");
            if (section != null && GetValue(section, "type") != "continuous")
                blocks.Add(CreatePageBreak());

            return blocks;
        }

        /// <summary>Reads runs, in the order of the document.</summary>
        /// <param name="parent">The paragraph, or a part of it.</param>
        /// <param name="style">Character format of the paragraph.</param>
        /// <param name="parts">The result, between page breaks.</param>
        private void ReadInline(XElement? parent, Dictionary<string, string> style, List<List<HtmlElement>> parts)
        {
            foreach (var node in _nodes.Children(parent))
            {
                switch (node.Name.LocalName)
                {
                    case "r":
                        ReadRun(node, style, parts);
                        break;
                    case "hyperlink":
                    case "ins":
                    case "moveTo":
                    case "smartTag":
                    case "customXml":
                    case "fldSimple":
                    case "dir":
                    case "bdo":
                    case "sdtContent":
                        ReadInline(node, style, parts);
                        break;
                    case "sdt":
                        ReadInline(_nodes.Child(node, "sdtContent"), style, parts);
                        break;
                    case "AlternateContent":
                        ReadInline(Choose(node), style, parts);
                        break;
                    case "oMath":
                    case "oMathPara":
                        // Formulas are shown as plain text.
                        foreach (var text in node.Descendants(Formula + "t"))
                            AddText(text.Value, style, parts);
                        break;
                }
            }
        }

        private void ReadRun(XElement run, Dictionary<string, string> style, List<List<HtmlElement>> parts)
        {
            if (_nodes.Child(run, "rPr") is XElement properties)
            {
                style = new Dictionary<string, string>(style);
                if (GetValue(properties, "rStyle") is string id)
                    Css.Replace(style, GetStyle(id).Own);
                ReadRunProperties(properties, style);
            }
            if (!style.ContainsKey("-hidden"))
                ReadRunContent(run, style, parts);
        }

        private void ReadRunContent(XElement? parent, Dictionary<string, string> style, List<List<HtmlElement>> parts)
        {
            var text = new StringBuilder();
            void Flush()
            {
                AddText(text.ToString(), style, parts);
                text.Clear();
            }

            foreach (var node in _nodes.Children(parent))
            {
                switch (node.Name.LocalName)
                {
                    case "t":
                        text.Append(node.Value);
                        break;
                    case "tab":
                    case "ptab":
                        text.Append('\t');
                        break;
                    case "cr":
                        text.Append('\n');
                        break;
                    case "noBreakHyphen":
                        text.Append('-');
                        break;
                    case "sym":
                        text.Append(GetSymbol(node));
                        break;
                    case "br":
                        if (Get(node, "type") != "page")
                        {
                            text.Append('\n');
                            break;
                        }
                        Flush();
                        parts.Add(new List<HtmlElement>());
                        break;
                    case "drawing":
                    case "pict":
                    case "object":
                        Flush();
                        ReadDrawing(node, parts);
                        break;
                    case "AlternateContent":
                        Flush();
                        ReadRunContent(Choose(node), style, parts);
                        break;
                }
            }
            Flush();
        }

        private void ReadDrawing(XElement drawing, List<List<HtmlElement>> parts)
        {
            // Nested text boxes are part of the first one.
            if (drawing.Descendants(W + "txbxContent").FirstOrDefault() is XElement content)
            {
                _textBoxes.AddRange(ReadBlocks(content));
                return;
            }

            XElement? Find(string name) => drawing.Descendants().FirstOrDefault(node => node.Name.LocalName == name);
            var id = (string?)Find("blip")?.Attribute(OfficeFileReader.Relationships + "embed") ?? "";
            if (id.Length == 0)
                id = (string?)Find("imagedata")?.Attribute(OfficeFileReader.Relationships + "id") ?? "";
            if (id.Length == 0)
                return;

            var image = new HtmlElement("img", id);
            if (Find("extent") is XElement extent)
            {
                // 12700 EMU are one point.
                string Size(string name) => Points(Css.ParseNumber((string?)extent.Attribute(name) ?? "") / 12700);
                image.Styles = new Dictionary<string, string> { ["width"] = Size("cx"), ["height"] = Size("cy") };
            }
            if (Find("docPr") is XElement description)
                image.SetAttribute("alt", (string?)description.Attribute("descr") ?? "");
            parts[parts.Count - 1].Add(image);
        }

        private void AddText(string text, Dictionary<string, string> style, List<List<HtmlElement>> parts)
        {
            if (text.Length == 0)
                return;
            CountText(text);

            var span = new HtmlElement("span") { Styles = Css.Expand(style.Where(IsCss)) };
            span.Add(new HtmlElement(HtmlElement.Text, text));
            parts[parts.Count - 1].Add(span);
        }

        private void CountText(string text)
        {
            _textLength += text.Length;
            if (_textLength > _limits.MaxTextLength)
                throw new ConversionException("The document has too much text, see OfficeLimits");
        }

        private HtmlElement ReadTable(XElement node)
        {
            // Offset of each column, and the whole width at the end.
            var offsets = new List<double> { 0 };
            foreach (var column in _nodes.Children(_nodes.Child(node, "tblGrid"), "gridCol"))
                offsets.Add(offsets[offsets.Count - 1] + Css.ParseNumber(Get(column, "w")) / 20);
            var total = offsets[offsets.Count - 1];

            // The style of the table decides about borders. It is not evaluated, so they are drawn unless the table turns
            // them off.
            var borders = _nodes.Find(node, "tblPr", "tblBorders");
            var inside = Get(_nodes.Child(borders, "insideH") ?? _nodes.Child(borders, "top"), "val");
            var hasBorders = inside != "nil" && inside != "none";

            var table = CreateElement("table", ("width", "100%"), ("border-collapse", "collapse"));
            foreach (var cells in ReadRows(node))
            {
                var row = new HtmlElement("tr");
                foreach (var cell in cells.Where(cell => !cell.IsMerged))
                {
                    var css = new List<(string, string)> { ("padding", "2pt 5pt") };
                    if (hasBorders && cell.Node != null)
                        css.Add(("border", "0.5pt solid #000000"));
                    var width = offsets[Math.Min(cell.Column + cell.Span, offsets.Count - 1)] -
                        offsets[Math.Min(cell.Column, offsets.Count - 1)];
                    if (width > 0 && total > 0)
                        css.Add(("width", Number(width / total * 100) + "%"));
                    if (GetColor(Get(_nodes.Child(cell.Properties, "shd"), "fill")) is string fill)
                        css.Add(("background-color", fill));
                    var align = GetValue(cell.Properties, "vAlign");
                    css.Add(("vertical-align", align == "center" ? "middle" : align == "bottom" ? "bottom" : "top"));

                    var element = CreateElement("td", css.ToArray());
                    element.SetAttribute("colspan", cell.Span.ToString(CultureInfo.InvariantCulture));
                    element.SetAttribute("rowspan", cell.Rows.ToString(CultureInfo.InvariantCulture));
                    foreach (var block in ReadBlocks(cell.Node))
                        element.Add(block);
                    row.Add(element);
                }
                table.Add(row);
            }

            return table;
        }

        private List<List<Cell>> ReadRows(XElement table)
        {
            var rows = new List<List<Cell>>();
            // Cells by column that continue in the rows below.
            var origins = new Dictionary<int, Cell>();
            foreach (var row in Unwrap(table, "tr"))
            {
                var cells = new List<Cell>();
                var column = Math.Max(0, Math.Min(1000, Css.ParseInteger(GetValue(_nodes.Child(row, "trPr"), "gridBefore"))));
                if (column > 0)
                    origins[0] = Add(new Cell(null, null, 0, column));
                foreach (var node in Unwrap(row, "tc"))
                {
                    var properties = _nodes.Child(node, "tcPr");
                    var span = Math.Max(1, Math.Min(1000, Css.ParseInteger(GetValue(properties, "gridSpan"))));
                    var cell = Add(new Cell(node, properties, column, span));
                    if (_nodes.Child(properties, "vMerge") is XElement merge && Get(merge, "val") != "restart" &&
                        origins.TryGetValue(column, out var origin))
                    {
                        origin.Rows++;
                        cell.IsMerged = true;
                    }
                    else
                    {
                        origins[column] = cell;
                    }
                    column += span;
                }
                rows.Add(cells);

                Cell Add(Cell cell)
                {
                    cells.Add(cell);
                    return cell;
                }
            }

            return rows;
        }

        /// <summary>Gets the combined format of a style and the ones it is based on.</summary>
        private Style GetStyle(string id)
        {
            if (_styleCache.TryGetValue(id, out var result))
                return result;

            var chain = new List<XElement>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var current = id; names.Count < MaxStyleDepth && _styles.TryGetValue(current, out var style) && names.Add(current);)
            {
                chain.Add(style);
                current = GetValue(style, "basedOn") ?? "";
            }

            result = new Style();
            if (_nodes.Find(_defaults, "rPrDefault", "rPr") is XElement runDefaults)
                ReadRunProperties(runDefaults, result.Run);
            ReadParagraphProperties(_nodes.Find(_defaults, "pPrDefault", "pPr"), result.Paragraph);
            foreach (var style in Enumerable.Reverse(chain))
            {
                if (_nodes.Child(style, "rPr") is XElement properties)
                    ReadRunProperties(properties, result.Own);
                ReadParagraphProperties(_nodes.Child(style, "pPr"), result.Paragraph);
            }
            Css.Replace(result.Run, result.Own);

            return _styleCache[id] = result;
        }

        private void ReadRunProperties(XElement properties, Dictionary<string, string> style)
        {
            style.TryGetValue("text-decoration", out var decoration);
            var isUnderlined = decoration?.Contains("underline") == true;
            var isStruck = decoration?.Contains("line-through") == true;

            foreach (var node in _nodes.Children(properties))
            {
                var value = Get(node, "val");
                switch (node.Name.LocalName)
                {
                    case "rFonts":
                        if (Get(node, "ascii") is string font && font.Length > 0)
                            style["font-family"] = font;
                        break;
                    case "sz":
                        // Half points, up to the largest size Word allows.
                        if (Css.IsNumber(value) && Css.ParseNumber(value) > 0)
                            style["font-size"] = Points(Math.Min(1638, Css.ParseNumber(value) / 2));
                        break;
                    case "b":
                        style["font-weight"] = IsOn(value) ? "bold" : "normal";
                        break;
                    case "i":
                        style["font-style"] = IsOn(value) ? "italic" : "normal";
                        break;
                    case "u":
                        isUnderlined = value != "none";
                        break;
                    case "strike":
                    case "dstrike":
                        isStruck = IsOn(value);
                        break;
                    case "caps":
                        style["text-transform"] = IsOn(value) ? "uppercase" : "none";
                        break;
                    case "vertAlign":
                        style["vertical-align"] = value == "superscript" ? "super" : value == "subscript" ? "sub" : "baseline";
                        break;
                    case "position":
                        if (Css.IsNumber(value))
                            style["vertical-align"] = Points(Css.ParseNumber(value) / 2);
                        break;
                    case "color":
                        style["color"] = GetColor(value) ?? "#000000";
                        break;
                    case "highlight":
                        style["background-color"] = value == "none" ? "transparent" : Highlights.TryGetValue(value, out var name) ? name : value;
                        break;
                    case "shd":
                        style["background-color"] = GetColor(Get(node, "fill")) ?? "transparent";
                        break;
                    case "vanish":
                        style.Remove("-hidden");
                        if (IsOn(value))
                            style["-hidden"] = "1";
                        break;
                }
            }
            style["text-decoration"] = isUnderlined && isStruck ? "underline line-through"
                : isUnderlined ? "underline" : isStruck ? "line-through" : "none";
        }

        private void ReadParagraphProperties(XElement? properties, Dictionary<string, string> style)
        {
            foreach (var node in _nodes.Children(properties))
            {
                void SetLength(string property, string name)
                {
                    if (Get(node, name) is string value && Css.IsNumber(value))
                        style[property] = Points(Css.ParseNumber(value) / 20);
                }

                switch (node.Name.LocalName)
                {
                    case "jc":
                        var align = Get(node, "val");
                        style["text-align"] = align == "center" ? "center" : align == "right" || align == "end" ? "right" : "left";
                        break;
                    case "ind":
                        foreach (var (property, name) in new[]
                        {
                            ("margin-left", "left"), ("margin-left", "start"), ("margin-right", "right"), ("margin-right", "end"),
                            ("text-indent", "firstLine"),
                        })
                        {
                            if (Css.IsNumber(Get(node, name)))
                                style["-indent"] = "1";
                            SetLength(property, name);
                        }
                        break;
                    case "spacing":
                        SetLength("margin-top", "before");
                        SetLength("margin-bottom", "after");
                        var line = Get(node, "line");
                        if (!Css.IsNumber(line) || Css.ParseNumber(line) <= 0)
                            break;
                        var rule = Get(node, "lineRule");
                        style["line-height"] = rule.Length == 0 || rule == "auto"
                            ? Number(Css.ParseNumber(line) / 240 * 1.2)
                            : Points(Css.ParseNumber(line) / 20);
                        break;
                    case "pageBreakBefore":
                        style["break-before"] = IsOn(Get(node, "val")) ? "page" : "auto";
                        break;
                    case "shd":
                        style["-background"] = GetColor(Get(node, "fill")) ?? "transparent";
                        break;
                    case "numPr":
                        if (GetValue(node, "numId") is string list)
                            style["-list"] = list;
                        if (GetValue(node, "ilvl") is string level)
                            style["-level"] = level;
                        break;
                }
            }
        }

        /// <summary>Gets the number or bullet of a paragraph and sets its indent.</summary>
        private string? GetMarker(Dictionary<string, string> style)
        {
            var level = style.TryGetValue("-level", out var text) ? Css.ParseInteger(text) : 0;
            if (!style.TryGetValue("-list", out var list) || list == "0" || !_numbering.TryGetValue(list, out var levels) ||
                !levels.TryGetValue(level, out var format))
                return null;

            if (!style.ContainsKey("-indent"))
                style["margin-left"] = Points(format.Left);
            style.Remove("text-indent");

            if (!_counters.TryGetValue(list, out var counters))
                _counters[list] = counters = new Dictionary<int, int>();
            counters[level] = counters.TryGetValue(level, out var count) ? count + 1 : format.Start;
            foreach (var key in counters.Keys.Where(key => key > level).ToList())
                counters.Remove(key);

            if (format.Format == "bullet")
                return "\u2022";

            // A long pattern is repeated in each paragraph, so it counts like text.
            CountText(format.Text);
            var marker = Regex.Replace(format.Text, "%([1-9])", match =>
            {
                var index = match.Groups[1].Value[0] - '1';
                levels.TryGetValue(index, out var other);
                var number = counters.TryGetValue(index, out var current) ? current : other?.Start ?? 1;
                return ListMarker.Format(GetListType(other?.Format), number).TrimEnd('.');
            });
            CountText(marker);
            return marker;
        }

        private static string GetListType(string? format)
        {
            switch (format)
            {
                case "lowerLetter": return "lower-alpha";
                case "upperLetter": return "upper-alpha";
                case "lowerRoman": return "lower-roman";
                case "upperRoman": return "upper-roman";
                case "none": return "none";
                default: return "decimal";
            }
        }

        /// <summary>Gets the first number of a list, without numbers that could overflow.</summary>
        private static int GetStart(string? value) =>
            value == null ? 1 : Math.Max(-1_000_000_000, Math.Min(1_000_000_000, Css.ParseInteger(value)));

        private static string GetSymbol(XElement node)
        {
            var text = Get(node, "char");
            if (text.Length > 6 || !int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code) ||
                code > 0x10FFFF || (code >= 0xD800 && code <= 0xDFFF))
                return "";
            // Symbol fonts use the private area. Their glyphs are not known here.
            return code >= 0xF000 && code <= 0xF0FF ? "\u2022" : char.ConvertFromUtf32(code);
        }

        private static HtmlElement CreatePageBreak() => CreateElement("div", ("break-before", "page"));

        private static HtmlElement CreateElement(string tag, params (string Name, string Value)[] css) => new HtmlElement(tag)
        {
            Styles = Css.Expand(css.Select(item => new KeyValuePair<string, string>(item.Name, item.Value)))
        };

        private static void AddMissing(Dictionary<string, string> style, string property, string value)
        {
            if (!style.ContainsKey(property))
                style[property] = value;
        }

        private static bool IsCss(KeyValuePair<string, string> item) => item.Key[0] != Private;

        private static string? GetColor(string value) =>
            value.Length == 6 && value.All(Uri.IsHexDigit) ? "#" + value : null;

        private static string Points(double value) => Number(value) + "pt";

        private static string Number(double value) =>
            Math.Max(-1e6, Math.Min(1e6, value)).ToString("0.######", CultureInfo.InvariantCulture);

        private static bool IsOn(string value, bool usual = true) =>
            value.Length == 0 ? usual : value != "0" && value != "false" && value != "off" && value != "none";

        /// <summary>Gets the content to use where a file offers alternatives.</summary>
        private XElement? Choose(XElement node) =>
            _nodes.Children(node).FirstOrDefault(child => child.Name == MarkupCompatibility + "Choice") ??
            _nodes.Children(node).FirstOrDefault(child => child.Name == MarkupCompatibility + "Fallback");

        /// <summary>Gets rows or cells, also if they are in a content control or an inserted change.</summary>
        private IEnumerable<XElement> Unwrap(XElement parent, string name)
        {
            foreach (var node in _nodes.Children(parent))
            {
                switch (node.Name.LocalName)
                {
                    case string other when other == name:
                        yield return node;
                        break;
                    case "sdt":
                    case "sdtContent":
                    case "customXml":
                    case "ins":
                        foreach (var child in Unwrap(node, name))
                            yield return child;
                        break;
                }
            }
        }

        private static string Get(XElement? node, string name) => (string?)node?.Attribute(W + name) ?? "";

        /// <summary>Gets the val attribute of a child element.</summary>
        private string? GetValue(XElement? parent, string name) =>
            _nodes.Child(parent, name) is XElement node ? Get(node, "val") : null;

        /// <summary>CSS of the text and of the paragraph. Names with a dash in front are for the reader only.</summary>
        private sealed class Style
        {
            public Dictionary<string, string> Run { get; } = new Dictionary<string, string>();

            public Dictionary<string, string> Paragraph { get; } = new Dictionary<string, string>();

            /// <summary>Gets the CSS of the text without the defaults of the document.</summary>
            public Dictionary<string, string> Own { get; } = new Dictionary<string, string>();
        }

        private sealed class ListLevel
        {
            public ListLevel(string format, string text, int start, double left)
            {
                Format = format;
                Text = text;
                Start = start;
                Left = left;
            }

            public string Format { get; }

            public string Text { get; }

            public int Start { get; }

            public double Left { get; }
        }

        private sealed class Cell
        {
            public Cell(XElement? node, XElement? properties, int column, int span)
            {
                Node = node;
                Properties = properties;
                Column = column;
                Span = span;
            }

            /// <summary>Gets the content, or null for the space in front of the first cell.</summary>
            public XElement? Node { get; }

            public XElement? Properties { get; }

            public int Column { get; }

            public int Span { get; }

            public int Rows { get; set; } = 1;

            /// <summary>Gets or sets whether the cell is part of the one above.</summary>
            public bool IsMerged { get; set; }
        }
    }
}
