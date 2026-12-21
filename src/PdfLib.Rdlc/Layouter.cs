using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PdfLib.Layout;
using PdfLib.Rdlc.Expressions;

namespace PdfLib.Rdlc
{
    /// <summary>Evaluates report items and positions them. One instance per rendering.</summary>
    internal sealed partial class Layouter
    {
        private const int MaxElements = 3_000_000;

        private readonly ReportDefinition _report;
        private readonly FontLibrary _fonts;
        private readonly StyleResolver _styles = new StyleResolver();
        private int _elements;

        public Layouter(ReportDefinition report, FontLibrary fonts)
        {
            _report = report;
            _fonts = fonts;
        }

        private bool IsHidden(Expression? hidden, bool byToggle, Context context)
        {
            if (hidden == null) return byToggle;
            var value = hidden.Evaluate(context);
            // An item whose visibility cannot be decided is shown.
            if (value is CellError) return false;
            try
            {
                return Values.Boolean(value, context.Session.Culture);
            }
            catch (FormatException ex) when (context.Session.Mark)
            {
                context.Session.Warn(hidden.Element, context, Expression.Describe(ex));
                return false;
            }
        }

        private void Count(int added)
        {
            _elements += added;
            if (_elements > MaxElements) throw new RdlcException(_report.Name, "Report", "The output is too large.");
        }

        /// <summary>Lays out the items of a body, header, footer or rectangle.</summary>
        public Fragment Container(IReadOnlyList<Item> items, double width, double height, Context context)
        {
            var result = new Fragment { Width = width, Height = height };
            var placed = new List<(Item Item, Fragment Fragment, double Top, double Growth)>();
            var drawn = new List<(int Z, Fragment Fragment, double X, double Y)>();
            foreach (var item in items.OrderBy(i => i.Top))
            {
                if (IsHidden(item.Hidden, item.HiddenByToggle, context)) continue;

                // An item moves down by as much as anything that ended above it has grown.
                double push = 0;
                foreach (var above in placed)
                {
                    if (above.Item.Top + above.Item.Height <= item.Top + 0.5)
                        push = Math.Max(push, above.Growth);
                }

                var fragment = Arrange(item, item.Width, item.Height, context);
                if (item.KeepTogether) fragment.Keep.Add((0, fragment.Height));
                double top = item.Top + push;
                double growth = top + fragment.Height - (item.Top + item.Height);
                placed.Add((item, fragment, top, growth));
                drawn.Add((item.ZIndex, fragment, item.Left, top));
            }

            foreach (var d in drawn.OrderBy(d => d.Z))
            {
                result.Append(d.Fragment, d.X, d.Y);
                result.Width = Math.Max(result.Width, d.X + d.Fragment.Width);
            }

            if (placed.Count > 0)
            {
                double declared = placed.Max(p => p.Item.Top + p.Item.Height);
                double actual = placed.Max(p => p.Top + p.Fragment.Height);
                // Trailing blank space is kept unless the report asks to consume it.
                double trailing = _report.ConsumeContainerWhitespace ? 0 : Math.Max(0, height - declared);
                result.Height = actual + trailing;
            }

            return result;
        }

        /// <summary>Lays out one item in the given space; the result may be taller.</summary>
        private Fragment Arrange(Item item, double width, double height, Context context)
        {
            switch (item)
            {
                case TextboxItem box:
                    return Textbox(box, width, height, context);
                case TablixItem tablix:
                {
                    var table = Tablix(tablix, context);
                    Decorate(table, tablix.Style, table.Width, table.Height, context);
                    return table;
                }
                case RectangleItem rectangle:
                {
                    var inner = Container(rectangle.Items, width, height, context);
                    inner.Width = Math.Max(width, inner.Width);
                    inner.Height = Math.Max(height, inner.Height);
                    Decorate(inner, rectangle.Style, inner.Width, inner.Height, context);
                    return inner;
                }
                case ImageItem image:
                {
                    var result = new Fragment { Width = width, Height = height };
                    var chosen = image.Value.Evaluate(context);
                    var name = chosen is CellError ? "" : Values.Text(chosen, context.Session.Culture);
                    if (name.Length > 0)
                    {
                        if (!_report.Images.TryGetValue(name, out var png))
                            throw new RdlcException(_report.Name, "Image " + image.Name, "There is no embedded image '" + name + "'.");
                        result.Elements.Add(new Picture { Image = png, Sizing = image.Sizing, Width = width, Height = height });
                        result.Keep.Add((0, height));
                    }

                    Decorate(result, image.Style, width, height, context);
                    return result;
                }
                case LineItem line:
                {
                    var result = new Fragment { Width = Math.Max(0, width), Height = Math.Max(0, height) };
                    if (StyleResolver.Border(line.Style, 1, context) is { } pen)
                        result.Elements.Add(new Stroke { Pen = pen, Width = width, Height = height });
                    return result;
                }
                default:
                    throw new RdlcException(_report.Name, item.Name, "Unsupported report item.");
            }
        }

        /// <summary>Adds background and border lines around a laid out item.</summary>
        private void Decorate(Fragment fragment, StyleDef style, double width, double height, Context context)
        {
            if (StyleResolver.Color(StyleResolver.Value(style, "BackgroundColor", context)) is { } background)
                fragment.Elements.Insert(0, new Fill { Color = background, Width = width, Height = height });

            void Side(int side, double x, double y, double w, double h)
            {
                if (StyleResolver.Border(style, side, context) is { } pen)
                    fragment.Elements.Add(new Stroke { Pen = pen, X = x, Y = y, Width = w, Height = h });
            }

            Side(1, 0, 0, 0, height);
            Side(2, width, 0, 0, height);
            Side(3, 0, 0, width, 0);
            Side(4, 0, height, width, 0);
        }

        private Fragment Textbox(TextboxItem box, double width, double height, Context context)
        {
            var culture = context.Session.Culture;
            if (StyleResolver.Value(box.Style, "Language", context) is { } language)
                culture = CultureInfo.GetCultureInfo(language);

            double Pad(string name) => StyleResolver.Length(StyleResolver.Value(box.Style, name, context), 0);
            var element = new TextElement
            {
                Fonts = _fonts,
                Width = width,
                PadLeft = Pad("PaddingLeft"),
                PadRight = Pad("PaddingRight"),
                PadTop = Pad("PaddingTop"),
                PadBottom = Pad("PaddingBottom"),
                Align = StyleResolver.Value(box.Style, "VerticalAlign", context) switch
                {
                    "Middle" => PdfVerticalAlign.Middle,
                    "Bottom" => PdfVerticalAlign.Bottom,
                    _ => PdfVerticalAlign.Top
                }
            };

            var paragraphs = new List<PdfParagraph>();
            foreach (var p in box.Paragraphs)
            {
                var values = p.Runs.Select(r => (Run: r, Value: r.Value.Evaluate(context))).ToList();
                var alignment = StyleResolver.Value(p.Style, "TextAlign", context) ?? StyleResolver.Value(box.Style, "TextAlign", context);
                var align = alignment switch
                {
                    "Center" => PdfAlign.Center,
                    "Right" => PdfAlign.Right,
                    "Left" => PdfAlign.Left,
                    // General alignment puts numbers and dates on the right.
                    _ => values.Count == 1 && (Values.IsNumber(values[0].Value) || values[0].Value is DateTime)
                        ? PdfAlign.Right
                        : PdfAlign.Left
                };

                double Spacing(Expression? expression) => expression == null
                    ? 0
                    : StyleResolver.Length(Values.Text(expression.Evaluate(context), CultureInfo.InvariantCulture), 0);
                var paragraph = new PdfParagraph
                {
                    Align = align, SpaceBefore = Spacing(p.SpaceBefore), SpaceAfter = Spacing(p.SpaceAfter),
                    LeftIndent = Spacing(p.LeftIndent)
                };
                foreach (var (run, value) in values)
                {
                    var style = _styles.Text(box.Style, run.Style, context);
                    var format = StyleResolver.Value(run.Style, "Format", context) ?? StyleResolver.Value(box.Style, "Format", context);
                    var runCulture = StyleResolver.Value(run.Style, "Language", context) is { } own
                        ? CultureInfo.GetCultureInfo(own)
                        : culture;
                    string text;
                    try
                    {
                        text = value is CellError ? "#Error" : Values.Format(value, format, runCulture);
                    }
                    catch (FormatException ex) when (context.Session.Mark)
                    {
                        context.Session.Warn("Textbox " + box.Name, context, Expression.Describe(ex));
                        text = "#Error";
                    }

                    if (!run.Html)
                    {
                        paragraph.Runs.Add(new PdfTextRun(text, style));
                        continue;
                    }

                    if (paragraph.Runs.Count > 0)
                    {
                        paragraphs.Add(paragraph);
                        paragraph = new PdfParagraph { Align = align, LeftIndent = paragraph.LeftIndent };
                    }

                    paragraphs.AddRange(Html.Parse(text, style, align, StyleResolver.Color, _styles.Intern));
                }

                if (paragraph.Runs.Count > 0) paragraphs.Add(paragraph);
            }

            element.Paragraphs = paragraphs.ToArray();
            element.MarkMissing = context.Session.Mark;
            Action<int>? missing = context.Session.Mark
                ? code => context.Session.Warn("Textbox " + box.Name, context,
                    "No registered font has the character U+" + code.ToString("X4", CultureInfo.InvariantCulture) + ".")
                : null;
            var block = PdfTextBlock.Create(_fonts, element.Paragraphs, width - element.PadLeft - element.PadRight, missing);
            element.TextHeight = block.Height;
            double needed = block.Height + element.PadTop + element.PadBottom;
            if (box.CanGrow && needed > height) height = needed;
            else if (box.CanShrink && needed < height) height = needed;
            element.Height = height;

            var fragment = new Fragment { Width = width, Height = height };
            fragment.Elements.Add(element);
            fragment.Keep.Add((0, height));
            Decorate(fragment, box.Style, width, height, context);
            Count(fragment.Elements.Count);
            return fragment;
        }
    }
}
