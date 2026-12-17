using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using PdfLib.Layout;
using PdfLib.Rdlc.Expressions;

namespace PdfLib.Rdlc
{
    /// <summary>Reads the 2008/01, 2010/01 and 2016/01 report definition schemas.</summary>
    internal sealed class Loader
    {
        private const long MaxBytes = 20 * 1024 * 1024;
        private const int MaxDepth = 120;

        private readonly string _name;
        private readonly RdlcFunctions? _functions;
        private XNamespace _ns = XNamespace.None;

        private Loader(string name, RdlcFunctions? functions)
        {
            _name = name;
            _functions = functions;
        }

        public static ReportDefinition Load(Stream stream, string name, RdlcFunctions? functions)
        {
            var loader = new Loader(name, functions);
            try
            {
                return loader.Report(loader.ReadXml(stream));
            }
            catch (System.Exception ex) when (ex is not RdlcException)
            {
                throw new RdlcException(name, "Report", ex.Message, ex);
            }
        }

        private XElement ReadXml(Stream stream)
        {
            var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxBytes) throw Fail("Report", "The definition is larger than 20 MB.");
            }

            // No DTD, no external entities, no resolver: nothing outside the stream is ever read.
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxBytes
            };

            buffer.Position = 0;
            using (var reader = XmlReader.Create(buffer, settings))
            {
                while (reader.Read())
                {
                    if (reader.Depth > MaxDepth) throw Fail("Report", "XML is nested too deeply.");
                }
            }

            buffer.Position = 0;
            using (var reader = XmlReader.Create(buffer, settings))
                return XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root!;
        }

        private RdlcException Fail(string element, string problem) => new RdlcException(_name, element, problem);

        private XElement? Child(XElement e, string name) => e.Element(_ns + name);
        private IEnumerable<XElement> Children(XElement e, string name) => e.Elements(_ns + name);
        private string? Text(XElement e, string name) => Child(e, name)?.Value;

        private IEnumerable<XElement> List(XElement e, string container, string item) =>
            Child(e, container)?.Elements(_ns + item) ?? Enumerable.Empty<XElement>();

        private bool Flag(XElement e, string name, bool fallback = false) =>
            Child(e, name) is { } child ? child.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) : fallback;

        private Expression Expr(string source, string element) => Expression.Parse(source, _name, element, _functions);

        private Expression? Optional(XElement e, string name, string element) =>
            Child(e, name) is { } child ? Expr(child.Value, element) : null;

        private double Size(XElement e, string name, double fallback = 0)
        {
            var text = Text(e, name);
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            try
            {
                return Units.Points(text!);
            }
            catch (FormatException)
            {
                throw Fail(e.Name.LocalName, "Invalid size '" + text + "' in " + name + ".");
            }
        }

        private ReportDefinition Report(XElement root)
        {
            _ns = root.Name.Namespace;
            var schema = _ns.NamespaceName;
            if (root.Name.LocalName != "Report" ||
                !(schema.Contains("/2008/01/") || schema.Contains("/2010/01/") || schema.Contains("/2016/01/")) ||
                !schema.EndsWith("reportdefinition", StringComparison.Ordinal))
                throw Fail("Report", "Not an RDLC 2008/01, 2010/01 or 2016/01 report definition.");

            var report = new ReportDefinition { Name = _name };

            // Data sources and query text are deliberately never read.
            foreach (var ds in List(root, "DataSets", "DataSet"))
            {
                var set = new DataSetDef { Name = (string?)ds.Attribute("Name") ?? "" };
                foreach (var f in List(ds, "Fields", "Field"))
                {
                    var field = new FieldDef { Name = (string?)f.Attribute("Name") ?? "", Column = Text(f, "DataField") };
                    if (Text(f, "Value") is { } value) field.Calculated = Expr(value, "Field " + field.Name);
                    set.Fields.Add(field);
                }

                set.Filters.AddRange(Filters(ds, "DataSet " + set.Name));
                report.DataSets.Add(set);
            }

            foreach (var p in List(root, "ReportParameters", "ReportParameter"))
            {
                var parameter = new ParameterDef
                {
                    Name = (string?)p.Attribute("Name") ?? "",
                    DataType = Text(p, "DataType") ?? "String",
                    Nullable = Flag(p, "Nullable"),
                    MultiValue = Flag(p, "MultiValue")
                };
                if (Child(p, "DefaultValue") is { } def)
                {
                    foreach (var v in List(def, "Values", "Value"))
                        parameter.Defaults.Add(Expr(v.Value, "Parameter " + parameter.Name));
                }

                report.Parameters.Add(parameter);
            }

            foreach (var image in List(root, "EmbeddedImages", "EmbeddedImage"))
            {
                var id = (string?)image.Attribute("Name") ?? "";
                try
                {
                    report.Images[id] = PngImage.Load(Convert.FromBase64String(Text(image, "ImageData") ?? ""));
                }
                catch (System.Exception ex)
                {
                    throw Fail("EmbeddedImage " + id, "Only embedded PNG images are supported: " + ex.Message);
                }
            }

            report.Language = Optional(root, "Language", "Language");
            report.ConsumeContainerWhitespace = Flag(root, "ConsumeContainerWhitespace");

            var section = root;
            if (Child(root, "ReportSections") is { } sections)
            {
                var all = Children(sections, "ReportSection").ToList();
                if (all.Count != 1) throw Fail("ReportSections", "Exactly one report section is supported.");
                section = all[0];
            }

            var body = Child(section, "Body") ?? throw Fail("Report", "Body is missing.");
            report.Body = Band(body, "Body");
            var page = Child(section, "Page") ?? section;
            report.PageWidth = Size(page, "PageWidth", Units.Points("8.5in"));
            report.PageHeight = Size(page, "PageHeight", Units.Points("11in"));
            report.Left = Size(page, "LeftMargin");
            report.Right = Size(page, "RightMargin");
            report.Top = Size(page, "TopMargin");
            report.Bottom = Size(page, "BottomMargin");
            if (Child(page, "Columns") is { } columns && columns.Value.Trim() != "1")
                throw Fail("Page", "Multiple page columns are not supported.");
            if (Child(page, "Style") is { } pageStyle) report.PageStyle = Style(pageStyle, "Page");
            if (Child(page, "PageHeader") is { } header) report.Header = Band(header, "PageHeader");
            if (Child(page, "PageFooter") is { } footer) report.Footer = Band(footer, "PageFooter");
            return report;
        }

        private Band Band(XElement e, string element)
        {
            var band = new Band
            {
                Height = Size(e, "Height"),
                Items = Items(e),
                OnFirstPage = Flag(e, "PrintOnFirstPage"),
                OnLastPage = Flag(e, "PrintOnLastPage")
            };
            if (Child(e, "Style") is { } style) band.Style = Style(style, element);
            return band;
        }

        private List<Item> Items(XElement parent)
        {
            var items = new List<Item>();
            if (Child(parent, "ReportItems") is { } container)
            {
                foreach (var e in container.Elements())
                    items.Add(Item(e));
            }

            return items;
        }

        private Item Item(XElement e)
        {
            var kind = e.Name.LocalName;
            var name = (string?)e.Attribute("Name") ?? "";
            var element = kind + " " + name;
            Item item;
            switch (kind)
            {
                case "Textbox": item = Textbox(e, element); break;
                case "Image":
                    if ((Text(e, "Source") ?? "") != "Embedded") throw Fail(element, "Only embedded images are supported.");
                    item = new ImageItem
                    {
                        Value = Expr(Text(e, "Value") ?? "", element),
                        Sizing = Text(e, "Sizing") ?? "AutoSize"
                    };
                    break;
                case "Line": item = new LineItem(); break;
                case "Rectangle": item = new RectangleItem { Items = Items(e) }; break;
                case "Tablix": item = Tablix(e, element); break;
                default: throw Fail(element, "Report item '" + kind + "' is not supported.");
            }

            item.Name = name;
            item.Top = Size(e, "Top");
            item.Left = Size(e, "Left");
            item.Width = Size(e, "Width", item.Width);
            item.Height = Size(e, "Height", item.Height);
            item.KeepTogether = Flag(e, "KeepTogether");
            item.ZIndex = int.TryParse(Text(e, "ZIndex"), out var z) ? z : 0;
            if (Child(e, "Style") is { } style) item.Style = Style(style, element);
            if (Child(e, "PageBreak") is { } pageBreak && (Text(pageBreak, "BreakLocation") ?? "None") != "None")
                throw Fail(element, "Page breaks are not supported.");
            Visibility(e, element, out item.Hidden, out item.HiddenByToggle);
            return item;
        }

        private void Visibility(XElement e, string element, out Expression? hidden, out bool byToggle)
        {
            hidden = null;
            byToggle = false;
            if (Child(e, "Visibility") is not { } visibility) return;
            hidden = Optional(visibility, "Hidden", element);
            byToggle = Child(visibility, "ToggleItem") != null;
        }

        private TextboxItem Textbox(XElement e, string element)
        {
            var box = new TextboxItem { CanGrow = Flag(e, "CanGrow"), CanShrink = Flag(e, "CanShrink") };
            foreach (var p in List(e, "Paragraphs", "Paragraph"))
            {
                var paragraph = new Paragraph
                {
                    SpaceBefore = Optional(p, "SpaceBefore", element),
                    SpaceAfter = Optional(p, "SpaceAfter", element),
                    LeftIndent = Optional(p, "LeftIndent", element)
                };
                if (Child(p, "Style") is { } ps) paragraph.Style = Style(ps, element);
                if ((Text(p, "ListStyle") ?? "None") != "None") throw Fail(element, "List paragraphs are not supported.");
                foreach (var r in List(p, "TextRuns", "TextRun"))
                {
                    var markup = Text(r, "MarkupType") ?? "None";
                    if (markup != "None" && markup != "HTML") throw Fail(element, "MarkupType '" + markup + "' is not supported.");
                    var run = new Run { Value = Expr(Text(r, "Value") ?? "", element), Html = markup == "HTML" };
                    if (Child(r, "Style") is { } rs) run.Style = Style(rs, element);
                    paragraph.Runs.Add(run);
                }

                box.Paragraphs.Add(paragraph);
            }

            return box;
        }

        private StyleDef Style(XElement e, string element)
        {
            var style = new StyleDef();
            foreach (var child in e.Elements())
            {
                var name = child.Name.LocalName;
                if (child.Name.Namespace != _ns) continue;
                int side = name switch
                {
                    "Border" => 0, "LeftBorder" => 1, "RightBorder" => 2, "TopBorder" => 3, "BottomBorder" => 4, _ => -1
                };
                if (side >= 0)
                {
                    style.Borders[side] = new BorderSide
                    {
                        Color = Optional(child, "Color", element),
                        Style = Optional(child, "Style", element),
                        Width = Optional(child, "Width", element)
                    };
                    continue;
                }

                switch (name)
                {
                    case "BackgroundImage":
                        throw Fail(element, "Background images are not supported.");
                    case "BackgroundGradientType":
                        if (child.Value != "None") throw Fail(element, "Background gradients are not supported.");
                        break;
                    case "WritingMode":
                        if (child.Value != "Horizontal" && child.Value != "Default")
                            throw Fail(element, "WritingMode '" + child.Value + "' is not supported.");
                        break;
                    default:
                        style.Values[name] = Expr(child.Value, element);
                        break;
                }
            }

            return style;
        }

        private IEnumerable<FilterRule> Filters(XElement e, string element)
        {
            foreach (var f in List(e, "Filters", "Filter"))
            {
                var rule = new FilterRule
                {
                    Value = Expr(Text(f, "FilterExpression") ?? "", element),
                    Operator = Text(f, "Operator") ?? "Equal"
                };
                if (!new[] { "Equal", "NotEqual", "GreaterThan", "GreaterThanOrEqual", "LessThan", "LessThanOrEqual", "In", "Between" }
                        .Contains(rule.Operator))
                    throw Fail(element, "Filter operator '" + rule.Operator + "' is not supported.");
                foreach (var v in List(f, "FilterValues", "FilterValue"))
                    rule.Operands.Add(Expr(v.Value, element));
                yield return rule;
            }
        }

        private IEnumerable<SortRule> Sorts(XElement e, string element) =>
            List(e, "SortExpressions", "SortExpression").Select(s => new SortRule
            {
                Value = Expr(Text(s, "Value") ?? "", element),
                Descending = Text(s, "Direction") == "Descending"
            });

        private TablixItem Tablix(XElement e, string element)
        {
            var tablix = new TablixItem
            {
                DataSetName = Text(e, "DataSetName"),
                RepeatColumnHeaders = Flag(e, "RepeatColumnHeaders"),
                RepeatRowHeaders = Flag(e, "RepeatRowHeaders"),
                NoRowsMessage = Optional(e, "NoRowsMessage", element)
            };
            var body = Child(e, "TablixBody") ?? throw Fail(element, "TablixBody is missing.");
            foreach (var column in List(body, "TablixColumns", "TablixColumn"))
                tablix.Columns.Add(Size(column, "Width"));
            foreach (var row in List(body, "TablixRows", "TablixRow"))
            {
                tablix.RowHeights.Add(Size(row, "Height"));
                var cells = new List<Cell>();
                foreach (var c in List(row, "TablixCells", "TablixCell"))
                {
                    var cell = new Cell();
                    if (Child(c, "CellContents") is { } contents)
                    {
                        cell.Content = Contents(contents);
                        cell.ColSpan = Span(contents, "ColSpan");
                        cell.RowSpan = Span(contents, "RowSpan");
                    }

                    cells.Add(cell);
                }

                tablix.Rows.Add(cells);
            }

            tablix.ColumnMembers.AddRange(Members(Child(e, "TablixColumnHierarchy"), element));
            tablix.RowMembers.AddRange(Members(Child(e, "TablixRowHierarchy"), element));
            int columns = 0, rows = 0;
            NumberLeaves(tablix.ColumnMembers, ref columns);
            NumberLeaves(tablix.RowMembers, ref rows);
            if (columns != tablix.Columns.Count || rows != tablix.Rows.Count ||
                tablix.Rows.Any(r => r.Count != tablix.Columns.Count))
                throw Fail(element, "The hierarchy does not match the rows and columns of the body.");

            if (Child(e, "TablixCorner") is { } corner)
            {
                int r = 0;
                foreach (var row in List(corner, "TablixCornerRows", "TablixCornerRow"))
                {
                    int c = 0;
                    foreach (var cell in Children(row, "TablixCornerCell"))
                    {
                        if (Child(cell, "CellContents") is { } contents)
                        {
                            tablix.Corner.Add(new CornerCell
                            {
                                Content = Contents(contents), Row = r, Column = c,
                                RowSpan = Span(contents, "RowSpan"), ColSpan = Span(contents, "ColSpan")
                            });
                        }

                        c++;
                    }

                    r++;
                }
            }

            tablix.Filters.AddRange(Filters(e, element));
            tablix.Sort.AddRange(Sorts(e, element));
            tablix.Width = tablix.Columns.Sum();
            tablix.Height = tablix.RowHeights.Sum();
            return tablix;
        }

        private int Span(XElement contents, string name) =>
            int.TryParse(Text(contents, name), out var n) && n > 0 ? Math.Min(n, 10000) : 1;

        private Item? Contents(XElement contents)
        {
            var e = contents.Elements().FirstOrDefault(c => c.Name.LocalName != "ColSpan" && c.Name.LocalName != "RowSpan");
            return e == null ? null : Item(e);
        }

        private List<Member> Members(XElement? hierarchy, string element)
        {
            var members = new List<Member>();
            if (hierarchy == null) return members;
            foreach (var m in List(hierarchy, "TablixMembers", "TablixMember"))
            {
                var member = new Member
                {
                    RepeatOnNewPage = Flag(m, "RepeatOnNewPage"),
                    KeepTogether = Flag(m, "KeepTogether"),
                    KeepWithGroup = Text(m, "KeepWithGroup") ?? "None"
                };
                Visibility(m, element, out member.Hidden, out member.HiddenByToggle);
                if (Child(m, "Group") is { } group)
                {
                    member.HasGroup = true;
                    member.GroupName = (string?)group.Attribute("Name");
                    foreach (var g in List(group, "GroupExpressions", "GroupExpression"))
                        member.GroupBy.Add(Expr(g.Value, element));
                    member.Filters.AddRange(Filters(group, element));
                    if (Child(group, "Parent") != null) throw Fail(element, "Recursive hierarchy groups are not supported.");
                    if (Child(group, "PageBreak") is { } pb && (Text(pb, "BreakLocation") ?? "None") != "None")
                        throw Fail(element, "Page breaks are not supported.");
                }

                member.Sort.AddRange(Sorts(m, element));
                if (Child(m, "TablixHeader") is { } header)
                {
                    member.HeaderSize = Size(header, "Size");
                    if (Child(header, "CellContents") is { } contents) member.Header = Contents(contents);
                }

                member.Members.AddRange(Members(m, element));
                members.Add(member);
            }

            return members;
        }

        private static void NumberLeaves(List<Member> members, ref int next)
        {
            foreach (var m in members)
            {
                if (m.Members.Count == 0) m.Leaf = next++;
                else NumberLeaves(m.Members, ref next);
            }
        }
    }

    internal static class Units
    {
        public static double Points(string text)
        {
            text = text.Trim();
            if (text.Length < 2) throw new FormatException("Invalid size.");
            double factor = text.Substring(text.Length - 2).ToLowerInvariant() switch
            {
                "in" => 72, "cm" => 72 / 2.54, "mm" => 72 / 25.4, "pt" => 1, "pc" => 12,
                _ => throw new FormatException("Invalid size.")
            };
            var value = double.Parse(text.Substring(0, text.Length - 2), NumberStyles.Float, CultureInfo.InvariantCulture) * factor;
            if (!(value >= -100000 && value <= 100000)) throw new FormatException("Size out of range.");
            return value;
        }
    }
}
