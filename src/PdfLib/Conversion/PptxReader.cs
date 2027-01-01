using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using PdfLib.Content.Image;
using PdfLib.Exception;
using PdfLib.Html;

namespace PdfLib.Conversion
{
    /// <summary>
    /// Reads the slides of a PPTX file. Positions and formats that a slide does not set come from its layout, then from the
    /// slide master.
    /// </summary>
    internal sealed class PptxReader
    {
        private const double EmusPerPoint = 12700;
        private const double MaxSize = 14400;
        private const int MaxShapes = 100_000;
        private const int MaxTableColumns = 1000;

        private static readonly Dictionary<string, string> ColorMap = new Dictionary<string, string>
        {
            ["bg1"] = "lt1", ["tx1"] = "dk1", ["bg2"] = "lt2", ["tx2"] = "dk2",
        };

        private readonly OfficeFileReader _file;
        private readonly PptxToPdfOptions _options;
        private readonly FontResolver _fonts;
        private readonly OfficeNodes _nodes = new OfficeNodes();
        private readonly string _part;
        private readonly XElement _presentation;

        /// <summary>Placeholders of layouts and masters.</summary>
        private readonly Dictionary<string, Placeholders> _placeholders = new Dictionary<string, Placeholders>(StringComparer.Ordinal);

        /// <summary>Layouts, masters and themes.</summary>
        private readonly Dictionary<string, XElement?> _roots = new Dictionary<string, XElement?>(StringComparer.Ordinal);

        /// <summary>Theme colors by master.</summary>
        private readonly Dictionary<string, Dictionary<string, Rgba>> _themes =
            new Dictionary<string, Dictionary<string, Rgba>>(StringComparer.Ordinal);

        private long _textLength;
        private int _shapeCount;
        private string? _layoutPart;
        private string? _masterPart;
        private int _slideNumber;

        public PptxReader(OfficeFileReader file, PptxToPdfOptions options, FontResolver fonts)
        {
            _file = file;
            _options = options;
            _fonts = fonts;
            _part = file.FindTarget("", "officeDocument") ?? "ppt/presentation.xml";
            _presentation = file.GetDocument(_part) ?? throw new ConversionException("Invalid PPTX file: missing presentation.xml");

            var size = _nodes.Child(_presentation, "sldSz");
            var (width, height) = (GetPoints(size, "cx"), GetPoints(size, "cy"));
            SlideSize = width >= 1 && height >= 1 ? (width, height) : (720, 540);
        }

        /// <summary>Gets the size of the slides in points.</summary>
        public (double Width, double Height) SlideSize { get; }

        /// <summary>Reads slides in the order of the presentation.</summary>
        /// <param name="numbers">Slides to read, starting at 1, or null for all.</param>
        public IEnumerable<Slide> Read(IReadOnlyCollection<int>? numbers)
        {
            var number = 0;
            foreach (var node in _nodes.Children(_nodes.Child(_presentation, "sldIdLst"), "sldId"))
            {
                number++;
                if (numbers != null && !numbers.Contains(number))
                    continue;

                // Only the relationship tells which file belongs to the slide.
                var id = (string?)node.Attribute(OfficeFileReader.Relationships + "id") ?? "";
                var part = id.Length > 0
                    ? _file.GetTarget(_part, id)
                    : OfficeFileReader.GetSibling(_part, "slides/slide" + number.ToString(CultureInfo.InvariantCulture) + ".xml");
                var root = part == null ? null : _file.GetDocument(part);
                if (part == null || root == null)
                    throw new ConversionException("Slide " + number + " not found in the file");

                yield return ReadSlide(part, root, number);
            }
        }

        private Slide ReadSlide(string part, XElement slide, int number)
        {
            _slideNumber = number;
            _layoutPart = _file.FindTarget(part, "slideLayout");
            _masterPart = _layoutPart == null ? null : _file.FindTarget(_layoutPart, "slideMaster");
            var layout = GetRoot(_layoutPart);
            var master = GetRoot(_masterPart);

            Rgba? background = null;
            PptxShape? backgroundPicture = null;
            var shapes = new List<PptxShape>();
            foreach (var (root, rootPart) in new[] { (master, _masterPart), (layout, _layoutPart), (slide, part) })
            {
                if (root == null || rootPart == null)
                    continue;
                var content = _nodes.Child(root, "cSld");
                foreach (var node in _nodes.Children(_nodes.Child(content, "bg")))
                {
                    background = ReadFill(node) ?? ReadColor(node) ?? background;
                    if (ReadPicture(node, rootPart) is Image picture)
                        backgroundPicture = new PptxShape(0, 0, SlideSize.Width, SlideSize.Height) { Image = picture };
                }

                var isHidden = (root == master && Get(layout, "showMasterSp") == "0") ||
                    (root != slide && Get(slide, "showMasterSp") == "0");
                if (!isHidden)
                    ReadShapes(_nodes.Child(content, "spTree"), rootPart, Transformation.None, root == slide, shapes);
            }
            if (backgroundPicture != null)
                shapes.Insert(0, backgroundPicture);

            return new Slide(number, background, shapes);
        }

        /// <param name="parent">The shapes.</param>
        /// <param name="part">Name of the file they are in.</param>
        /// <param name="transformation">Scale and offset of the group they are in.</param>
        /// <param name="isSlide">False for layouts and masters, whose placeholders are not shown.</param>
        /// <param name="shapes">The result.</param>
        private void ReadShapes(XElement? parent, string part, Transformation transformation, bool isSlide, List<PptxShape> shapes)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            foreach (var node in _nodes.Children(parent))
            {
                CountShape();
                switch (node.Name.LocalName)
                {
                    case "sp":
                    case "cxnSp":
                    case "pic":
                        var placeholder = FindPlaceholder(node);
                        if ((isSlide || placeholder == null) && ReadShape(node, placeholder, part, transformation) is PptxShape shape)
                            shapes.Add(shape);
                        break;
                    case "grpSp":
                        ReadShapes(node, part, Combine(transformation, _nodes.Find(node, "grpSpPr", "xfrm")), isSlide, shapes);
                        break;
                    case "graphicFrame":
                        if (_nodes.Find(node, "graphic", "graphicData", "tbl") is XElement table && _nodes.Child(node, "xfrm") is XElement frame)
                            ReadTable(table, frame, transformation, shapes);
                        break;
                    case "AlternateContent":
                        ReadShapes(_nodes.Child(node, "Choice") ?? _nodes.Child(node, "Fallback"), part, transformation, isSlide, shapes);
                        break;
                }
            }
        }

        private PptxShape? ReadShape(XElement node, XElement? placeholder, string part, Transformation transformation)
        {
            var parents = placeholder == null ? new List<XElement>() : FindParents(placeholder);
            var sources = new[] { node }.Concat(parents).ToList();
            var frame = sources.Select(source => _nodes.Find(source, "spPr", "xfrm")).FirstOrDefault(source => source != null);
            var shape = CreateShape(frame, transformation);

            foreach (var source in sources.Select(source => _nodes.Child(source, "spPr")).Where(source => source != null))
            {
                var geometry = Get(_nodes.Child(source, "prstGeom"), "prst");
                if (geometry == "ellipse")
                {
                    shape.Geometry = PptxGeometry.Ellipse;
                }
                else if (geometry == "line" || geometry.Contains("Connector"))
                {
                    shape.Geometry = PptxGeometry.Line;
                    shape.IsRising = (Get(frame, "flipH") == "1") != (Get(frame, "flipV") == "1");
                }

                shape.Fill ??= ReadFill(source);
                if (shape.Stroke == null && _nodes.Child(source, "ln") is XElement line)
                {
                    shape.Stroke = ReadFill(line);
                    shape.StrokeWidth = line.Attribute("w") != null ? Limit(GetPoints(line, "w"), 0.1, 100) : 0.75;
                }
            }

            var properties = _nodes.Child(node, "spPr");
            Rgba? color = null;
            if (_nodes.Child(node, "style") is XElement style && properties != null)
            {
                if (_nodes.Child(style, "fillRef") is XElement fill && Get(fill, "idx") != "0" && !HasFill(properties))
                    shape.Fill = ReadColor(fill);
                if (_nodes.Child(style, "lnRef") is XElement line && Get(line, "idx") != "0" && !HasFill(_nodes.Child(properties, "ln")))
                    shape.Stroke = ReadColor(line);
                color = ReadColor(_nodes.Child(style, "fontRef"));
            }

            if (node.Name.LocalName == "pic")
                shape.Image = ReadPicture(node, part);
            if (_nodes.Child(node, "txBody") is XElement body)
                ReadText(shape, body, placeholder, parents, color);

            return shape.Paragraphs.Count == 0 && shape.Fill == null && shape.Stroke == null && shape.Image == null ? null : shape;
        }

        private XElement? FindPlaceholder(XElement shape) => _nodes.Find(shape, "*", "nvPr", "ph");

        /// <summary>Finds the placeholders a shape is based on, in the layout and in the master.</summary>
        private List<XElement> FindParents(XElement placeholder)
        {
            var result = new List<XElement>();
            var type = Get(placeholder, "type");
            var index = Get(placeholder, "idx");

            // The index connects a slide with its layout.
            var layout = GetPlaceholders(_layoutPart);
            XElement? best = null;
            if (index.Length > 0)
                layout.ByIndex.TryGetValue(index, out best);
            if (best == null && (index.Length == 0 || type.Length > 0))
                layout.ByType.TryGetValue(type, out best);
            if (best != null)
            {
                result.Add(best);
                // The master knows only the types, and the layout can be more precise.
                type = Get(FindPlaceholder(best), "type") is string other && other.Length > 0 ? other : type;
            }

            var master = GetPlaceholders(_masterPart);
            if (master.ByType.TryGetValue(type, out best) || master.ByKind.TryGetValue(GetKind(type), out best))
                result.Add(best);

            return result;
        }

        /// <summary>Gets the placeholders of a layout or master. The first one of each type counts.</summary>
        private Placeholders GetPlaceholders(string? part)
        {
            part ??= "";
            if (_placeholders.TryGetValue(part, out var result))
                return result;

            _placeholders[part] = result = new Placeholders();
            foreach (var shape in _nodes.Children(_nodes.Find(GetRoot(part), "cSld", "spTree"), "sp"))
            {
                if (!(FindPlaceholder(shape) is XElement placeholder))
                    continue;
                var type = Get(placeholder, "type");
                foreach (var (shapes, key) in new[]
                {
                    (result.ByIndex, Get(placeholder, "idx")), (result.ByType, type), (result.ByKind, GetKind(type)),
                })
                {
                    if (!shapes.ContainsKey(key))
                        shapes[key] = shape;
                }
            }

            return result;
        }

        private static string GetKind(string type)
        {
            switch (type)
            {
                case "title":
                case "ctrTitle":
                    return "title";
                case "dt":
                case "ftr":
                case "sldNum":
                case "hdr":
                    return type;
                default:
                    return "body";
            }
        }

        /// <param name="shape">The shape that gets the text.</param>
        /// <param name="body">The text.</param>
        /// <param name="placeholder">The placeholder that the shape fills.</param>
        /// <param name="parents">The placeholders the shape is based on.</param>
        /// <param name="color">Text color from the style of the shape.</param>
        private void ReadText(PptxShape shape, XElement body, XElement? placeholder, List<XElement> parents, Rgba? color)
        {
            // The most general one first.
            var bodies = parents.Select(parent => _nodes.Child(parent, "txBody")).Where(parent => parent != null).ToList();
            bodies.Insert(0, body);
            bodies.Reverse();

            var scale = 1.0;
            foreach (var properties in bodies.Select(source => _nodes.Child(source, "bodyPr")))
            {
                if (properties == null)
                    continue;
                if (Get(properties, "anchor") is string anchor && anchor.Length > 0)
                    shape.Anchor = anchor;
                if (properties.Attribute("anchorCtr") != null)
                    shape.IsCentered = IsTrue(Get(properties, "anchorCtr"));
                if (properties.Attribute("wrap") != null)
                    shape.Wraps = Get(properties, "wrap") != "none";
                var sides = new[] { "lIns", "tIns", "rIns", "bIns" };
                for (var i = 0; i < 4; i++)
                {
                    if (properties.Attribute(sides[i]) != null)
                        shape.Insets[i] = Limit(GetPoints(properties, sides[i]), 0, 1000);
                }
                var fontScale = Get(_nodes.Child(properties, "normAutofit"), "fontScale");
                scale = fontScale.Length > 0 ? GetPercent(fontScale) : 1;
            }
            scale = Limit(scale, 0.1, 1);

            // Formats by level, the most general one first.
            var kind = placeholder == null ? "other" : GetKind(Get(placeholder, "type"));
            var lists = new List<XElement?> { _nodes.Child(_presentation, "defaultTextStyle") };
            lists.Add(_nodes.Find(GetRoot(_masterPart), "txStyles", kind == "title" || kind == "body" ? kind + "Style" : "otherStyle"));
            lists.AddRange(bodies.Select(source => _nodes.Child(source, "lstStyle")));

            var counters = new Dictionary<int, int>();
            foreach (var node in _nodes.Children(body, "p"))
                shape.Paragraphs.Add(ReadParagraph(node, lists, color, scale, counters));

            // An empty text has no height.
            if (shape.Paragraphs.All(paragraph => paragraph.Runs.All(run => Css.Trim(run.Text).Length == 0)))
                shape.Paragraphs.Clear();
        }

        /// <param name="node">The paragraph.</param>
        /// <param name="lists">Formats by level, the most general one first.</param>
        /// <param name="color">Text color from the style of the shape.</param>
        /// <param name="scale">Factor for the font size.</param>
        /// <param name="counters">Numbers by level.</param>
        private PptxParagraph ReadParagraph(
            XElement node, List<XElement?> lists, Rgba? color, double scale, Dictionary<int, int> counters)
        {
            var own = _nodes.Child(node, "pPr");
            var level = Math.Max(0, Math.Min(8, Css.ParseInteger(Get(own, "lvl"))));
            var name = "lvl" + (level + 1).ToString(CultureInfo.InvariantCulture) + "pPr";

            var paragraph = new PptxParagraph();
            var format = new Format(_options.DefaultFontSize, _options.DefaultFontFamily, color ?? Rgba.Black);
            XElement? bullet = null;
            var lineHeight = 1.2;
            var (before, after) = ((Points: 0.0, Part: 0.0), (Points: 0.0, Part: 0.0));
            foreach (var source in lists.SelectMany(list => new[] { _nodes.Child(list, "defPPr"), _nodes.Child(list, name) }).Concat(new[] { own }))
            {
                if (source == null)
                    continue;
                var align = Get(source, "algn");
                if (align.Length > 0)
                    paragraph.Align = align == "ctr" ? "center" : align == "r" ? "right" : "left";
                if (source.Attribute("marL") != null)
                    paragraph.MarginLeft = Limit(GetPoints(source, "marL"), 0, MaxSize);
                if (source.Attribute("indent") != null)
                    paragraph.Indent = GetPoints(source, "indent");

                foreach (var child in _nodes.Children(source))
                {
                    switch (child.Name.LocalName)
                    {
                        case "buNone":
                        case "buChar":
                        case "buAutoNum":
                        case "buBlip":
                            bullet = child;
                            break;
                        case "lnSpc":
                            var percent = _nodes.Child(child, "spcPct");
                            lineHeight = percent == null ? 1.2 : 1.2 * Limit(GetPercent(Get(percent, "val")), 0.5, 5);
                            break;
                        case "spcBef":
                            before = ReadSpacing(child);
                            break;
                        case "spcAft":
                            after = ReadSpacing(child);
                            break;
                        case "defRPr":
                            format = ReadFormat(child, format);
                            // The style of the shape is more specific than the general formats.
                            format.Color = color ?? format.Color;
                            break;
                    }
                }
            }

            Format? first = null;
            var hasText = false;
            foreach (var child in _nodes.Children(node))
            {
                var type = child.Name.LocalName;
                if (type != "r" && type != "br" && type != "fld")
                    continue;
                var text = type == "br" ? "\n"
                    : Get(child, "type") == "slidenum" ? _slideNumber.ToString(CultureInfo.InvariantCulture)
                    : _nodes.Child(child, "t")?.Value ?? "";
                _textLength += text.Length;
                if (_textLength > _options.Limits.MaxTextLength)
                    throw new ConversionException("The presentation has too much text, see OfficeLimits");
                if (text.Length == 0)
                    continue;

                var runFormat = ReadFormat(_nodes.Child(child, "rPr"), format);
                if (!hasText)
                    first = runFormat;
                hasText |= type != "br";
                paragraph.Runs.Add(CreateRun(text, runFormat, scale, lineHeight));
            }
            if (paragraph.Runs.Count == 0)
                paragraph.Runs.Add(CreateRun("\n", ReadFormat(_nodes.Child(node, "endParaRPr"), format), scale, lineHeight));
            first ??= format;

            paragraph.SpaceBefore = (before.Points + before.Part * first.Size) * scale;
            paragraph.SpaceAfter = (after.Points + after.Part * first.Size) * scale;

            var isNumbered = bullet?.Name.LocalName == "buAutoNum";
            foreach (var key in counters.Keys.Where(key => key > level || (key == level && !isNumbered)).ToList())
                counters.Remove(key);
            if (hasText && bullet != null && bullet.Name.LocalName != "buNone")
            {
                var text = "\u2022";
                if (isNumbered)
                {
                    counters[level] = counters.TryGetValue(level, out var count)
                        ? count + 1
                        : Math.Max(1, Math.Min(32767, Css.ParseInteger(Get(bullet, "startAt"))));
                    text = FormatNumber(Get(bullet, "type"), counters[level]);
                }
                paragraph.Marker = CreateRun(text, first, scale, lineHeight);
            }

            return paragraph;
        }

        private static string FormatNumber(string type, int number)
        {
            bool Starts(string start) => type.StartsWith(start, StringComparison.Ordinal);
            var text = ListMarker.Format(
                Starts("alphaLc") ? "lower-alpha" : Starts("alphaUc") ? "upper-alpha"
                : Starts("romanLc") ? "lower-roman" : Starts("romanUc") ? "upper-roman" : "decimal", number);

            return type.EndsWith("ParenBoth", StringComparison.Ordinal) ? "(" + text.TrimEnd('.') + ")"
                : type.EndsWith("ParenR", StringComparison.Ordinal) ? text.TrimEnd('.') + ")" : text;
        }

        private Format ReadFormat(XElement? properties, Format format)
        {
            format = format.Clone();
            if (properties == null)
                return format;

            var size = Get(properties, "sz");
            // Hundredths of a point, up to the largest size PowerPoint allows.
            if (Css.IsNumber(size) && Css.ParseNumber(size) > 0)
                format.Size = Limit(Css.ParseNumber(size) / 100, 1, 4000);
            if (properties.Attribute("b") != null)
                format.Bold = IsTrue(Get(properties, "b"));
            if (properties.Attribute("i") != null)
                format.Italic = IsTrue(Get(properties, "i"));
            if (properties.Attribute("u") != null)
                format.Underline = Get(properties, "u") != "none";
            if (properties.Attribute("strike") != null)
                format.Strike = Get(properties, "strike") != "noStrike";
            if (properties.Attribute("cap") != null)
                format.IsUpperCase = Get(properties, "cap") == "all";
            if (properties.Attribute("baseline") != null)
                format.Rise = Limit(GetPercent(Get(properties, "baseline")), -1, 1);

            // A plus sign stands for a font of the theme.
            var font = Get(_nodes.Child(properties, "latin"), "typeface");
            if (font.Length > 0 && font[0] != '+')
                format.Family = font;
            format.Color = ReadFill(properties) ?? format.Color;

            return format;
        }

        private TextRun CreateRun(string text, Format format, double scale, double lineHeight)
        {
            var size = format.Size * scale;
            var style = new ComputedStyle
            {
                FontFamily = format.Family,
                FontSize = format.Rise == 0 ? size : size * 0.67,
                Bold = format.Bold,
                Italic = format.Italic,
                Underline = format.Underline,
                Strike = format.Strike,
                Color = format.Color,
                LineHeight = lineHeight,
                Rise = format.Rise * size,
            };
            return new TextRun(
                format.IsUpperCase ? LayoutEngine.ToUpper(text) : text, _fonts.Resolve(format.Family, format.Bold, format.Italic), style)
            {
                Preserve = true
            };
        }

        private void ReadTable(XElement table, XElement frame, Transformation transformation, List<PptxShape> shapes)
        {
            var (left, top) = (CreateShape(frame, transformation).X, CreateShape(frame, transformation).Y);
            // Places of the columns and rows, with the end of the last one.
            var columns = new List<double> { left };
            foreach (var column in _nodes.Children(_nodes.Child(table, "tblGrid"), "gridCol"))
            {
                columns.Add(columns[columns.Count - 1] + Limit(GetPoints(column, "w") * transformation.ScaleX, 1, MaxSize));
                if (columns.Count > MaxTableColumns + 1)
                    throw new ConversionException("A table has more than " + MaxTableColumns + " columns");
            }
            var rows = _nodes.Children(table, "tr").ToList();
            var offsets = new List<double> { top };
            foreach (var row in rows)
                offsets.Add(offsets[offsets.Count - 1] + Limit(GetPoints(row, "h") * transformation.ScaleY, 1, MaxSize));

            for (var i = 0; i < rows.Count; i++)
            {
                var column = -1;
                foreach (var cell in _nodes.Children(rows[i], "tc"))
                {
                    column++;
                    if (column >= columns.Count - 1)
                        break;
                    if (Get(cell, "hMerge") == "1" || Get(cell, "vMerge") == "1")
                        continue;
                    CountShape();
                    var right = column + Math.Max(1, Math.Min(Css.ParseInteger(Get(cell, "gridSpan")), columns.Count - 1 - column));
                    var bottom = i + Math.Max(1, Math.Min(Css.ParseInteger(Get(cell, "rowSpan")), rows.Count - i));
                    // The colors of the table style are not evaluated.
                    var shape = new PptxShape(columns[column], offsets[i], columns[right] - columns[column], offsets[bottom] - offsets[i])
                    {
                        Stroke = new Rgba(0.6, 0.6, 0.6, 1), StrokeWidth = 0.5,
                    };
                    if (_nodes.Child(cell, "txBody") is XElement body)
                        ReadText(shape, body, null, new List<XElement>(), null);
                    var properties = _nodes.Child(cell, "tcPr");
                    shape.Fill = ReadFill(properties);
                    shape.Anchor = Get(properties, "anchor");
                    shapes.Add(shape);
                }
            }
        }

        private Image? ReadPicture(XElement node, string part)
        {
            var id = (string?)_nodes.Find(node, "blipFill", "blip")?.Attribute(OfficeFileReader.Relationships + "embed") ?? "";
            return id.Length > 0 && _file.GetTarget(part, id) is string target ? _file.GetImage(target) : null;
        }

        private bool HasFill(XElement? properties) => _nodes.Children(properties).Any(node =>
        {
            switch (node.Name.LocalName)
            {
                case "solidFill":
                case "gradFill":
                case "noFill":
                case "blipFill":
                case "pattFill":
                case "grpFill":
                    return true;
                default:
                    return false;
            }
        });

        /// <summary>Gets the color of a solid fill, or the first color of a gradient.</summary>
        private Rgba? ReadFill(XElement? properties) => ReadColor(
            _nodes.Child(properties, "solidFill") ?? _nodes.Find(properties, "gradFill", "gsLst", "gs") ??
            _nodes.Find(properties, "pattFill", "fgClr"));

        private Rgba? ReadColor(XElement? parent)
        {
            foreach (var node in _nodes.Children(parent))
            {
                var value = Get(node, "val");
                Rgba? color;
                switch (node.Name.LocalName)
                {
                    case "srgbClr":
                        color = Rgba.Parse("#" + value);
                        break;
                    case "sysClr":
                        color = Rgba.Parse("#" + Get(node, "lastClr"));
                        break;
                    case "prstClr":
                        color = Rgba.Parse(value.Replace("dk", "dark").Replace("lt", "light").Replace("med", "medium"));
                        break;
                    case "schemeClr":
                        color = GetThemeColor(value);
                        break;
                    default:
                        color = null;
                        break;
                }
                if (!(color is Rgba result))
                    continue;

                foreach (var change in _nodes.Children(node))
                {
                    var amount = Limit(GetPercent(Get(change, "val")), 0, 10);
                    // Close to what Office does, which works on the luminance.
                    switch (change.Name.LocalName)
                    {
                        case "alpha":
                            if (amount == 0)
                                return null;
                            break;
                        case "lumMod":
                        case "shade":
                            result = Change(result, part => part * amount);
                            break;
                        case "lumOff":
                            result = Change(result, part => part + amount);
                            break;
                        case "tint":
                            result = Change(result, part => 1 - (1 - part) * amount);
                            break;
                    }
                }

                return result;
            }

            return null;
        }

        private static Rgba Change(Rgba color, Func<double, double> change) =>
            new Rgba(Limit(change(color.Red), 0, 1), Limit(change(color.Green), 0, 1), Limit(change(color.Blue), 0, 1), 1);

        private Rgba? GetThemeColor(string name)
        {
            var master = _masterPart ?? "";
            if (!_themes.TryGetValue(master, out var colors))
            {
                _themes[master] = colors = new Dictionary<string, Rgba>(StringComparer.Ordinal)
                {
                    ["dk1"] = Rgba.Black, ["lt1"] = new Rgba(1, 1, 1, 1),
                };
                var theme = _masterPart == null ? null : GetRoot(_file.FindTarget(_masterPart, "theme"));
                foreach (var node in _nodes.Children(_nodes.Find(theme, "themeElements", "clrScheme")))
                    colors[node.Name.LocalName] = ReadColor(node) ?? Rgba.Black;
            }

            var mapped = Get(_nodes.Child(GetRoot(_masterPart), "clrMap"), name);
            if (mapped.Length == 0)
                mapped = ColorMap.TryGetValue(name, out var usual) ? usual : name;
            return colors.TryGetValue(mapped, out var color) ? color : (Rgba?)null;
        }

        private XElement? GetRoot(string? part)
        {
            if (string.IsNullOrEmpty(part))
                return null;
            if (!_roots.TryGetValue(part!, out var root))
                _roots[part!] = root = _file.GetDocument(part!);
            return root;
        }

        private void CountShape()
        {
            if (++_shapeCount > MaxShapes)
                throw new ConversionException("The slides have more than " + MaxShapes + " shapes");
        }

        private PptxShape CreateShape(XElement? frame, Transformation transformation)
        {
            var offset = _nodes.Child(frame, "off");
            var size = _nodes.Child(frame, "ext");
            return new PptxShape(
                Limit(GetPoints(offset, "x") * transformation.ScaleX + transformation.X, -MaxSize, MaxSize),
                Limit(GetPoints(offset, "y") * transformation.ScaleY + transformation.Y, -MaxSize, MaxSize),
                Limit(GetPoints(size, "cx") * transformation.ScaleX, 0, MaxSize),
                Limit(GetPoints(size, "cy") * transformation.ScaleY, 0, MaxSize));
        }

        /// <summary>Applies the transformation of a group.</summary>
        private Transformation Combine(Transformation outer, XElement? frame)
        {
            var offset = _nodes.Child(frame, "off");
            var size = _nodes.Child(frame, "ext");
            var childOffset = _nodes.Child(frame, "chOff");
            var childSize = _nodes.Child(frame, "chExt");
            if (offset == null || size == null || childOffset == null || childSize == null)
                return outer;

            double GetScale(string name)
            {
                var length = GetPoints(childSize, name);
                return length > 0 ? Limit(GetPoints(size, name) / length, 0.001, 1000) : 1;
            }
            var scaleX = GetScale("cx");
            var scaleY = GetScale("cy");
            return new Transformation(
                outer.ScaleX * scaleX, outer.X + outer.ScaleX * (GetPoints(offset, "x") - GetPoints(childOffset, "x") * scaleX),
                outer.ScaleY * scaleY, outer.Y + outer.ScaleY * (GetPoints(offset, "y") - GetPoints(childOffset, "y") * scaleY));
        }

        /// <summary>Gets a distance in points, and as a part of the font size.</summary>
        private (double Points, double Part) ReadSpacing(XElement node)
        {
            if (_nodes.Child(node, "spcPts") is XElement points)
                return (Limit(Css.ParseNumber(Get(points, "val")) / 100, 0, 1000), 0);
            return (0, Limit(GetPercent(Get(_nodes.Child(node, "spcPct"), "val")), 0, 5));
        }

        private static double GetPercent(string value) => value.EndsWith("%", StringComparison.Ordinal)
            ? Css.ParseNumber(value.Substring(0, value.Length - 1)) / 100
            : Css.ParseNumber(value) / 100000;

        private static double GetPoints(XElement? node, string name) => Limit(Css.ParseNumber(Get(node, name)) / EmusPerPoint, -1e6, 1e6);

        private static double Limit(double value, double minimum, double maximum) => Math.Max(minimum, Math.Min(maximum, value));

        private static bool IsTrue(string value) => value == "1" || value == "true";

        private static string Get(XElement? node, string name) => (string?)node?.Attribute(name) ?? "";

        /// <summary>A slide with its shapes from back to front.</summary>
        internal sealed class Slide
        {
            public Slide(int number, Rgba? background, List<PptxShape> shapes)
            {
                Number = number;
                Background = background;
                Shapes = shapes;
            }

            public int Number { get; }

            public Rgba? Background { get; }

            public List<PptxShape> Shapes { get; }
        }

        private sealed class Placeholders
        {
            public Dictionary<string, XElement> ByIndex { get; } = new Dictionary<string, XElement>(StringComparer.Ordinal);

            public Dictionary<string, XElement> ByType { get; } = new Dictionary<string, XElement>(StringComparer.Ordinal);

            public Dictionary<string, XElement> ByKind { get; } = new Dictionary<string, XElement>(StringComparer.Ordinal);
        }

        private readonly struct Transformation
        {
            public static readonly Transformation None = new Transformation(1, 0, 1, 0);

            public Transformation(double scaleX, double x, double scaleY, double y)
            {
                ScaleX = scaleX;
                X = x;
                ScaleY = scaleY;
                Y = y;
            }

            public double ScaleX { get; }

            public double X { get; }

            public double ScaleY { get; }

            public double Y { get; }
        }

        /// <summary>Format of a text.</summary>
        private sealed class Format
        {
            public Format(double size, string family, Rgba color)
            {
                Size = size;
                Family = family;
                Color = color;
            }

            public double Size { get; set; }

            public string Family { get; set; }

            public Rgba Color { get; set; }

            public bool Bold { get; set; }

            public bool Italic { get; set; }

            public bool Underline { get; set; }

            public bool Strike { get; set; }

            public bool IsUpperCase { get; set; }

            /// <summary>Gets or sets the distance above the baseline as a part of the size.</summary>
            public double Rise { get; set; }

            public Format Clone() => (Format)MemberwiseClone();
        }
    }
}
