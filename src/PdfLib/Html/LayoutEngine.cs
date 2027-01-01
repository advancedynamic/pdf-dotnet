using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using PdfLib.Content.Image;
using PdfLib.Exception;
using PdfLib.Page;

namespace PdfLib.Html
{
    /// <summary>
    /// Calculates the place of elements and handles page breaks. Blocks are placed below each other and text is wrapped
    /// with the widths of the fonts. Blocks with "display: inline-block" are placed in lines like words. Blocks with
    /// "position: fixed" are repeated on each page. Floats, other positioning, flexbox and grid are not supported: their
    /// content is laid out as normal blocks.
    /// </summary>
    internal sealed partial class LayoutEngine
    {
        private const double MinimumWidth = 24;
        private const int MaxRepeated = 500_000;

        private static readonly Side[] Sides = { Side.Top, Side.Right, Side.Bottom, Side.Left };
        private static readonly string[] SideNames = { "top", "right", "bottom", "left" };
        private static readonly string[] Corners = { "top-left", "top-right", "bottom-right", "bottom-left" };

        private readonly PageSize _pageSize;
        private readonly double _marginTop;
        private readonly double _marginLeft;
        private readonly double _contentWidth;
        private double _contentHeight;
        private Dictionary<string, Dictionary<string, string>> _defaultStyles =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        private LineBreaker _breaker = new LineBreaker();
        private Canvas _canvas = new Canvas();

        /// <summary>Current position, downwards from the top of the canvas.</summary>
        private double _y;

        private double _pendingMargin;

        /// <summary>Start of the content that has to stay with the next line.</summary>
        private double? _keepFrom;

        /// <summary>List markers waiting for the next line, with their right edge.</summary>
        private List<(TextRun Run, double Right)> _markers = new List<(TextRun, double)>();

        /// <summary>Baselines of the first and the last line, to align a box with the text around it.</summary>
        private double? _firstBaseline;

        private double? _lastBaseline;

        /// <summary>Elements for each page, with the style around them and their place.</summary>
        private List<(HtmlElement Element, ComputedStyle Style, double Y)> _fixed = new List<(HtmlElement, ComputedStyle, double)>();

        private readonly HashSet<HtmlElement> _fixedElements = new HashSet<HtmlElement>();

        /// <summary>The fixed element that is placed right now.</summary>
        private HtmlElement? _placed;

        /// <summary>Numbers for page counters, null if they are not known.</summary>
        private int? _pageNumber;

        private int _pageCount;
        private bool _hasLostCounter;

        private readonly Dictionary<HtmlElement, Dictionary<string, string>> _cssCache =
            new Dictionary<HtmlElement, Dictionary<string, string>>();

        private readonly Dictionary<HtmlElement, bool> _blockCache = new Dictionary<HtmlElement, bool>();

        private readonly Dictionary<(HtmlElement, double), (double, double)> _measureCache =
            new Dictionary<(HtmlElement, double), (double, double)>();

        /// <summary>Children with complete tables, by their parent.</summary>
        private readonly Dictionary<HtmlElement, List<HtmlElement>> _childrenCache = new Dictionary<HtmlElement, List<HtmlElement>>();

        /// <exception cref="ArgumentException">The margins leave no space for content.</exception>
        public LayoutEngine(PageSize pageSize, double marginTop = 50, double marginRight = 50, double marginBottom = 50, double marginLeft = 50)
        {
            _pageSize = pageSize;
            _marginTop = marginTop;
            _marginLeft = marginLeft;
            _contentWidth = pageSize.Width - marginLeft - marginRight;
            _contentHeight = pageSize.Height - marginTop - marginBottom;
            if (!(_contentWidth >= MinimumWidth && _contentHeight >= MinimumWidth))
                throw new ArgumentException("The margins leave no space for content");
        }

        public string DefaultFontFamily { get; set; } = "Helvetica";

        public double DefaultFontSize { get; set; } = 12;

        /// <summary>Gets or sets the styles of the document, which all elements inherit.</summary>
        public Dictionary<string, string> RootStyles { get; set; } = new Dictionary<string, string>();

        public FontResolver Fonts { get; set; } = new FontResolver();

        /// <summary>
        /// Gets or sets the function that loads images. Without it, or if it returns null, the alternative text is shown
        /// instead of an image.
        /// </summary>
        public Func<string, Image?>? ImageLoader { get; set; }

        /// <summary>Gets or sets the number of pages after which layout stops with an exception.</summary>
        public int MaxPages { get; set; } = 2000;

        /// <summary>Gets the characters of the last document that the fonts can not show.</summary>
        public IReadOnlyList<int> MissingCharacters => _breaker.MissingCharacters;

        /// <summary>Gets a message if a page number of the last document could not be shown.</summary>
        public string? Warning => _hasLostCounter
            ? "CSS without effect: counter(page) outside of \"position: fixed\""
            : null;

        /// <summary>Sets default styles by tag name.</summary>
        public void SetDefaultStyles(IEnumerable<KeyValuePair<string, Dictionary<string, string>>> styles)
        {
            _defaultStyles = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            foreach (var style in styles)
                _defaultStyles[style.Key] = Css.Expand(style.Value);
        }

        /// <summary>Places elements on pages.</summary>
        /// <exception cref="ConversionException">The document exceeds a limit.</exception>
        public List<LayoutPage> Layout(List<HtmlElement> elements)
        {
            _canvas = new Canvas();
            _breaker = new LineBreaker();
            _y = _pendingMargin = 0;
            _keepFrom = null;
            _markers.Clear();
            _tableDepth = 0;
            ClearCaches();
            _placed = null;
            _pageNumber = null;
            _hasLostCounter = false;

            var style = new ComputedStyle
            {
                FontFamily = DefaultFontFamily, FontSize = DefaultFontSize, RootSize = DefaultFontSize,
            };
            var css = new Dictionary<string, string>(StringComparer.Ordinal);
            if (_defaultStyles.TryGetValue("body", out var defaults))
                Css.Replace(css, defaults);
            Css.Replace(css, Css.Expand(RootStyles));
            style = style.Derive("body", css, null, MaxFontSize);

            var left = GetSpace(css, style, _contentWidth, "margin-left", "padding-left");
            var right = GetSpace(css, style, _contentWidth, "margin-right", "padding-right");
            if (_contentWidth - left - right < MinimumWidth)
                left = right = 0;
            var top = Math.Min(_contentHeight / 2, GetSpace(css, style, _contentWidth, "padding-top"));
            var margin = Math.Min(_contentHeight / 2, GetSpace(css, style, _contentWidth, "margin-top"));
            if (top > 0)
                _y = margin + top;
            else
                _pendingMargin = margin;

            LayoutChildren(CompleteTables(elements), style, left, _contentWidth - left - right);

            var pages = _canvas.Paginate(_marginLeft, _pageSize.Height - _marginTop, _contentHeight, MaxPages);
            AddFixedElements(pages, left);
            ClearCaches();

            return pages;
        }

        private double MaxFontSize => _contentHeight / 2;

        private void ClearCaches()
        {
            _cssCache.Clear();
            _blockCache.Clear();
            _measureCache.Clear();
            _childrenCache.Clear();
            _fixed.Clear();
            _fixedElements.Clear();
        }

        /// <summary>Draws the elements with "position: fixed" on all pages.</summary>
        private void AddFixedElements(List<LayoutPage> pages, double left)
        {
            _pageCount = pages.Count;
            var contentHeight = _contentHeight;
            long count = 0;
            // More can be found inside of the ones that are placed.
            for (var index = 0; index < _fixed.Count; index++)
            {
                var (element, style, y) = _fixed[index];
                var hasCounter = HasCounter(element);
                var isBehind = Css.ParseInteger(Get(GetCss(element), "z-index")) < 0;
                List<LayoutElement>? drawn = null;

                foreach (var page in pages)
                {
                    if (drawn == null || hasCounter)
                    {
                        _pageNumber = page.Number;
                        // The space for page numbers depends on their digits.
                        _measureCache.Clear();
                        _contentHeight = _pageSize.Height;
                        drawn = LayoutFixed(element, style, left, y, contentHeight);
                        _contentHeight = contentHeight;
                    }
                    count += drawn.Count;
                    if (count > MaxRepeated)
                        throw new ConversionException("The elements with \"position: fixed\" are repeated too often");
                    page.Elements.InsertRange(isBehind ? 0 : page.Elements.Count, drawn);
                }
            }
            _placed = null;
            _pageNumber = null;
        }

        /// <param name="element">The element.</param>
        /// <param name="parent">Style around it.</param>
        /// <param name="left">Place if the element has no "left" or "right".</param>
        /// <param name="top">Place if the element has no "top" or "bottom".</param>
        /// <param name="height">Height of the area that positions refer to.</param>
        private List<LayoutElement> LayoutFixed(HtmlElement element, ComputedStyle parent, double left, double top, double height)
        {
            _placed = element;
            _blockCache.Remove(element);
            var css = GetCss(element);
            var style = parent.Derive(element.Tag, css, element.Href, MaxFontSize);
            var width = _contentWidth;
            double? GetPosition(string side, double percentOf) => Css.Length(Get(css, side), style.FontSize, style.RootSize, percentOf);
            var fromLeft = GetPosition("left", width);
            var fromRight = GetPosition("right", width);
            var fromTop = GetPosition("top", height);
            var fromBottom = GetPosition("bottom", height);

            var (minimum, maximum) = MeasureBlock(element, parent, width);
            var margins = GetSpace(css, style, width, "margin-left", "margin-right");
            var room = width - (fromLeft ?? 0) - (fromRight ?? 0);
            double outer;
            if (element.IsImage)
                outer = maximum + margins;
            else if (GetGivenWidth(element, css, style, width) is double wanted)
                outer = wanted + margins;
            else if (fromLeft != null && fromRight != null)
                outer = room;
            else
                outer = Math.Min(Math.Max(minimum, room), maximum + 0.01);
            outer = Math.Max(1, Math.Min(outer, _pageSize.Width));

            // Percentages refer to the page here, not to the box around the element.
            if (element.IsImage)
                css["width"] = ToPoints(maximum);
            if (GetPosition("height", height) is double given)
            {
                css["height"] = ToPoints(given);
            }
            else if (!element.IsImage && fromTop != null && fromBottom != null)
            {
                css["height"] = ToPoints(Math.Max(0,
                    height - fromTop.Value - fromBottom.Value - GetSpace(css, style, width, "margin-top", "margin-bottom")));
            }

            var (canvas, boxHeight, _) = LayoutSeparately(element, parent, outer, outer - margins);
            var x = fromLeft ?? (fromRight != null ? width - fromRight.Value - outer : left);
            if (fromLeft != null && fromRight != null && IsAuto(css, "margin-left") && IsAuto(css, "margin-right"))
                x += (room - outer) / 2;
            var y = fromTop ?? (fromBottom != null ? height - fromBottom.Value - boxHeight : top);

            return canvas.GetElements(_marginLeft + x, _pageSize.Height - _marginTop - y);
        }

        private static string ToPoints(double length) => length.ToString("0.######", CultureInfo.InvariantCulture) + "pt";

        private static bool HasCounter(HtmlElement element)
        {
            if (element.Tag == HtmlElement.Counter)
                return true;
            foreach (var child in element.Children)
            {
                if (HasCounter(child))
                    return true;
            }

            return false;
        }

        /// <summary>Checks if an element is taken out of the text and placed on each page.</summary>
        private bool IsFixed(HtmlElement element) => element != _placed && GetLower(GetCss(element), "position") == "fixed";

        /// <summary>Places children: text and inline elements in lines, everything else as blocks.</summary>
        private void LayoutChildren(List<HtmlElement> children, ComputedStyle style, double x, double width, double indent = 0)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            var inline = new List<HtmlElement>();
            var itemNumber = children.Count > 0 && ParseNumber(children[0].Parent?.GetAttribute("start")) is int start ? start : 1;

            foreach (var child in children)
            {
                if (!IsBlockLevel(child))
                {
                    inline.Add(child);
                    continue;
                }

                if (inline.Count > 0)
                {
                    LayoutInline(inline, style, x, width, indent);
                    inline.Clear();
                }

                if (child.Tag == "li")
                    itemNumber = ParseNumber(child.GetAttribute("value")) ?? itemNumber;
                LayoutBlock(child, style, x, width, itemNumber);
                if (child.Tag == "li")
                    itemNumber++;
            }

            if (inline.Count > 0)
                LayoutInline(inline, style, x, width, indent);
        }

        /// <summary>Places a block with its margins, borders, padding and background.</summary>
        private void LayoutBlock(
            HtmlElement element, ComputedStyle parent, double x, double width, int itemNumber = 1, double? fixedWidth = null)
        {
            var css = GetCss(element);
            if (GetLower(css, "display") == "none")
                return;

            var style = parent.Derive(element.Tag, css, element.Href, MaxFontSize);
            if (IsForcedBreak(Get(css, "break-before")))
                AddPageBreak();

            double GetLength(string property) => GetSpace(css, style, width, property);
            var borders = GetBorders(css, style);
            var background = Rgba.Parse(Get(css, "background-color"));
            var left = GetLength("margin-left");
            var paddingLeft = GetLength("padding-left") + GetWidth(borders, Side.Left);
            var paddingRight = GetLength("padding-right") + GetWidth(borders, Side.Right);

            var wanted = fixedWidth ?? GetLengthOrAttribute(element, css, "width", style, width);
            var available = width - left - GetLength("margin-right");
            var room = available;
            var grid = IsTable(element) ? BuildGrid(element, style) : null;
            if (grid != null && !(wanted > 0))
                wanted = GetNaturalWidth(grid, Math.Max(1, available));
            if (wanted > 0 && wanted < available && element.Tag != "hr")
            {
                var free = available - wanted.Value;
                if (IsAuto(css, "margin-left"))
                    left += IsAuto(css, "margin-right") ? free / 2 : free;
                available = wanted.Value;
            }
            // A table may be narrow because of its content.
            if (grid == null)
                room = available - paddingLeft - paddingRight;
            if (room < (fixedWidth != null ? 0 : Math.Min(MinimumWidth, width)))
            {
                // Too many nested margins: use all there is
                left = paddingLeft = paddingRight = 0;
                available = width;
            }

            _pendingMargin = Math.Max(_pendingMargin, GetLength("margin-top"));
            var opacity = ParseOpacity(Get(css, "opacity"));
            var transform = Css.Trim(Get(css, "transform"));
            var isTransformed = transform.Length > 0 && !transform.Equals("none", StringComparison.OrdinalIgnoreCase);
            if (isTransformed)
                ApplyMargin();
            var effectStart = _canvas.End;
            var effectTop = _y;
            var radii = GetRadii(css, style);

            if (grid != null)
            {
                LayoutTable(element, grid, style, x + left, available, background, borders, radii);
            }
            else
            {
                BoxDecoration? box = null;
                var paddingTop = GetLength("padding-top") + GetWidth(borders, Side.Top);
                var paddingBottom = GetLength("padding-bottom") + GetWidth(borders, Side.Bottom);
                var isDecorated = background != null || borders.Count > 0;
                var height = Math.Min(_contentHeight,
                    Math.Max(0, Css.Length(Get(css, "height"), style.FontSize, style.RootSize) ?? 0));

                if (isDecorated || paddingTop > 0 || height > 0)
                    ApplyMargin();
                var top = _y;
                if (isDecorated)
                {
                    box = new BoxDecoration(x + left, top, available, background, borders, radii);
                    _canvas.AddDecoration(box);
                    _keepFrom ??= top;
                }
                _y += paddingTop;

                var innerLeft = x + left + paddingLeft;
                var innerWidth = available - paddingLeft - paddingRight;
                if (element.IsImage)
                {
                    LayoutInline(new List<HtmlElement> { element }, style, innerLeft, innerWidth, 0);
                }
                else if (element.Tag == "li")
                {
                    LayoutListItem(element, style, innerLeft, innerWidth, itemNumber);
                }
                else
                {
                    var indent = Css.Length(Get(css, "text-indent"), style.FontSize, style.RootSize, width) ?? 0;
                    LayoutChildren(GetChildren(element, style), style, innerLeft, innerWidth, indent);
                }

                if (isDecorated || paddingBottom > 0)
                    ApplyMargin();
                _y += paddingBottom;
                if (height > 0 && _y < top + height)
                {
                    _canvas.AddAtom(top, top + height, new List<LayoutElement>());
                    _y = top + height;
                }
                if (box != null)
                {
                    box.Bottom = _y;
                    if (_keepFrom == top)
                        _keepFrom = null;
                }
                if (element.IsHeading)
                    _keepFrom = top;
            }

            if (isTransformed || opacity < 1)
            {
                var boxHeight = _y - effectTop;
                var matrix = isTransformed ? Matrix.Parse(transform, available, boxHeight, style.FontSize, style.RootSize) : null;
                var (originX, originY) = Matrix.ParseOrigin(
                    Get(css, "transform-origin"), available, boxHeight, style.FontSize, style.RootSize);
                _canvas.AddEffect(effectStart, _canvas.End, opacity, matrix, x + left + originX, effectTop + originY);
                if (matrix != null)
                    _canvas.KeepTogether(effectTop, _y);
            }

            _pendingMargin = Math.Max(_pendingMargin, GetLength("margin-bottom"));
            if (IsForcedBreak(Get(css, "break-after")))
                AddPageBreak();
        }

        /// <summary>Places a list item. The marker is drawn next to the first line.</summary>
        private void LayoutListItem(HtmlElement element, ComputedStyle style, double x, double width, int number)
        {
            var marker = ListMarker.Format(style.ListType ?? (element.Parent?.Tag == "ol" ? "decimal" : "disc"), number);
            var before = _markers.Count;
            if (marker.Length > 0)
                _markers.Add((CreateRun(marker, style), x - 5));

            LayoutChildren(GetChildren(element, style), style, x, width);

            if (_markers.Count > before)
                LayoutRuns(new List<TextRun> { CreateRun("\n", style) }, style, x, width);
        }

        /// <summary>Places an element on a canvas of its own.</summary>
        /// <param name="element">The element.</param>
        /// <param name="parent">Style around it.</param>
        /// <param name="outer">Width with margins.</param>
        /// <param name="width">Width without margins.</param>
        /// <returns>Content, height, and the baseline of the text.</returns>
        private (Canvas Canvas, double Height, double Baseline) LayoutSeparately(
            HtmlElement element, ComputedStyle parent, double outer, double width)
        {
            var (oldCanvas, y, pendingMargin, keepFrom) = (_canvas, _y, _pendingMargin, _keepFrom);
            var (markers, firstBaseline, lastBaseline) = (_markers, _firstBaseline, _lastBaseline);
            var canvas = _canvas = new Canvas();
            _y = _pendingMargin = 0;
            _keepFrom = _firstBaseline = _lastBaseline = null;
            _markers = new List<(TextRun, double)>();

            LayoutBlock(element, parent, 0, outer, 1, width);
            ApplyMargin();
            var height = _y;
            var baseline = (IsTable(element) ? _firstBaseline : _lastBaseline) ?? height;

            (_canvas, _y, _pendingMargin, _keepFrom) = (oldCanvas, y, pendingMargin, keepFrom);
            (_markers, _firstBaseline, _lastBaseline) = (markers, firstBaseline, lastBaseline);
            return (canvas, height, baseline);
        }

        /// <summary>Gets the width that the document gives a box, without its margins.</summary>
        /// <param name="element">The box.</param>
        /// <param name="css">Its declarations.</param>
        /// <param name="style">Its style.</param>
        /// <param name="percentOf">Width that 100% stands for, null if it is not known.</param>
        private double? GetGivenWidth(HtmlElement element, Dictionary<string, string> css, ComputedStyle style, double? percentOf)
        {
            var width = GetLengthOrAttribute(element, css, "width", style, percentOf);
            if (!(width > 0))
                return null;
            // Blocks and tables include their padding and borders in the width.
            var isContent = (IsInlineBox(element) || element == _placed) && !IsTable(element) &&
                Css.Trim(GetLower(css, "box-sizing")) != "border-box";

            return isContent ? width + GetFrameWidth(css, style) : width;
        }

        /// <summary>Gets the narrowest and the preferred width of content.</summary>
        private (double Minimum, double Maximum) Measure(List<HtmlElement> children, ComputedStyle style, double width)
        {
            double minimum = 0, maximum = 0;
            var inline = new List<HtmlElement>();

            void Include((double Minimum, double Maximum) size)
            {
                minimum = Math.Max(minimum, size.Minimum);
                maximum = Math.Max(maximum, size.Maximum);
            }

            for (var i = 0; i <= children.Count; i++)
            {
                var child = i < children.Count ? children[i] : null;
                if (child != null && !IsBlockLevel(child))
                {
                    inline.Add(child);
                    continue;
                }
                if (inline.Count > 0)
                {
                    var runs = new List<TextRun>();
                    var endsWithSpace = true;
                    CollectRuns(inline, style, width, runs, ref endsWithSpace, true);
                    Include(_breaker.Measure(runs));
                    inline.Clear();
                }
                if (child != null)
                    Include(MeasureBlock(child, style, width));
            }

            return (minimum, maximum);
        }

        private (double Minimum, double Maximum) MeasureBlock(HtmlElement element, ComputedStyle parent, double width)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            var key = (element, Math.Round(width, MidpointRounding.AwayFromZero));
            if (_measureCache.TryGetValue(key, out var cached))
                return cached;

            var css = GetCss(element);
            if (GetLower(css, "display") == "none")
                return (0, 0);
            var style = parent.Derive(element.Tag, css, null, MaxFontSize);

            double minimum, maximum;
            if (element.IsImage)
            {
                var runs = new List<TextRun>();
                var endsWithSpace = true;
                CollectRuns(new List<HtmlElement> { element }, parent, width, runs, ref endsWithSpace, false);
                (minimum, maximum) = _breaker.Measure(runs);
            }
            else
            {
                if (IsTable(element))
                {
                    var grid = BuildGrid(element, style);
                    var limits = GetColumnLimits(grid, Math.Max(1, width - grid.UnusedWidth), false);
                    minimum = Sum(limits.Minimum) + grid.UnusedWidth;
                    maximum = Math.Max(minimum, GetNaturalWidth(grid, width));
                }
                else
                {
                    (minimum, maximum) = Measure(GetChildren(element, style), style, width);
                    var frame = GetFrameWidth(css, style);
                    minimum += frame;
                    maximum += frame;
                }

                // A percentage depends on the width that is looked for here.
                if (GetGivenWidth(element, css, style, null) is double wanted)
                    minimum = maximum = Math.Max(minimum, Math.Min(width, wanted));
                var margins = GetSpace(css, style, 0, "margin-left", "margin-right");
                minimum += margins;
                maximum += margins;
            }

            return _measureCache[key] = (minimum, maximum);
        }

        private List<HtmlElement> GetChildren(HtmlElement element, ComputedStyle style)
        {
            if (!_childrenCache.TryGetValue(element, out var children))
                _childrenCache[element] = children = CompleteTables(element.Children);

            // The first line feed after <pre> is not part of the text
            if (element.Tag == "pre" && style.PreservesSpaces && children.Count > 0 && children[0].IsText)
            {
                var text = children[0].Content;
                var start = text.StartsWith("\r\n", StringComparison.Ordinal) ? 2 : text.StartsWith("\n", StringComparison.Ordinal) ? 1 : 0;
                children = new List<HtmlElement>(children)
                {
                    [0] = new HtmlElement(HtmlElement.Text, ExpandTabs(text.Substring(start))),
                };
            }

            return children;
        }

        /// <summary>Checks if an element starts on a new line, or contains one that does.</summary>
        private bool IsBlockLevel(HtmlElement element)
        {
            if (element.IsText || element.Tag == "br")
                return false;
            if (_blockCache.TryGetValue(element, out var result))
                return result;

            RuntimeHelpers.EnsureSufficientExecutionStack();
            var display = GetLower(GetCss(element), "display");
            if (display == "none" || IsFixed(element) || IsInlineBox(element))
                return _blockCache[element] = false;

            switch (display)
            {
                case "block":
                case "list-item":
                case "flex":
                case "grid":
                case "table":
                case "flow-root":
                    result = true;
                    break;
                default:
                    if (display.StartsWith("table-", StringComparison.Ordinal))
                        result = !element.IsImage;
                    else if (!display.StartsWith("inline", StringComparison.Ordinal) || element.Tag == "table")
                        result = element.IsBlock;
                    break;
            }
            if (!result && !element.IsImage)
            {
                foreach (var child in element.Children)
                {
                    if (IsBlockLevel(child))
                    {
                        result = true;
                        break;
                    }
                }
            }

            return _blockCache[element] = result;
        }

        /// <summary>Checks if an element is laid out as a table, including "display: table".</summary>
        private bool IsTable(HtmlElement element)
        {
            if (element.Tag == "table" || element.IsImage)
                return !element.IsImage;
            var display = GetLower(GetCss(element), "display");
            return display == "table" || display == "inline-table";
        }

        /// <summary>Checks if an element is a block that is placed in a line.</summary>
        private bool IsInlineBox(HtmlElement element)
        {
            if (element.IsImage)
                return false;
            var display = GetLower(GetCss(element), "display");
            return display == "inline-block" || display == "inline-table" || display == "inline-flex" || display == "inline-grid";
        }

        /// <summary>Gets the declarations of an element, without shorthands.</summary>
        private Dictionary<string, string> GetCss(HtmlElement element)
        {
            if (!_cssCache.TryGetValue(element, out var css))
            {
                css = new Dictionary<string, string>(StringComparer.Ordinal);
                if (_defaultStyles.TryGetValue(element.Tag, out var defaults))
                    Css.Replace(css, defaults);
                Css.Replace(css, element.Styles);
                _cssCache[element] = css;
            }

            return css;
        }

        private static string Get(Dictionary<string, string> css, string property) =>
            css.TryGetValue(property, out var value) ? value : "";

        private static string GetLower(Dictionary<string, string> css, string property) =>
            css.TryGetValue(property, out var value) ? value.ToLowerInvariant() : "";

        private static bool IsAuto(Dictionary<string, string> css, string property) =>
            Get(css, property).Equals("auto", StringComparison.OrdinalIgnoreCase);

        /// <summary>Gets a length from the styles or an attribute, where numbers are pixels.</summary>
        private static double? GetLengthOrAttribute(
            HtmlElement? element, Dictionary<string, string> css, string name, ComputedStyle style, double? percentOf) =>
            Css.Length(GetValueOrAttribute(element, css, name), style.FontSize, style.RootSize, percentOf);

        private static string GetValueOrAttribute(HtmlElement? element, Dictionary<string, string> css, string name)
        {
            if (css.TryGetValue(name, out var value))
                return value;
            value = Css.Trim(element?.GetAttribute(name) ?? "");
            return Css.IsNumber(value) ? value + "px" : value;
        }

        private static double GetWidth(Dictionary<Side, (double Width, Rgba Color)> borders, Side side) =>
            borders.TryGetValue(side, out var border) ? border.Width : 0;

        private static Dictionary<Side, (double Width, Rgba Color)> GetBorders(Dictionary<string, string> css, ComputedStyle style)
        {
            var borders = new Dictionary<Side, (double, Rgba)>();
            for (var i = 0; i < 4; i++)
            {
                var name = "border-" + SideNames[i];
                var type = GetLower(css, name + "-style");
                if (type.Length == 0 || type == "none" || type == "hidden")
                    continue;

                double width;
                var value = GetLower(css, name + "-width");
                switch (value)
                {
                    case "thin": width = 0.75; break;
                    case "":
                    case "medium": width = 2.25; break;
                    case "thick": width = 3.75; break;
                    default: width = Css.Length(value, style.FontSize, style.RootSize) ?? 0; break;
                }
                value = GetLower(css, name + "-color");
                var color = value.Length == 0 || value == "currentcolor" ? style.Color : Rgba.Parse(value);
                if (width > 0 && color != null)
                    borders[Sides[i]] = (Math.Min(width, 100), color.Value);
            }

            return borders;
        }

        private static double ParseOpacity(string value)
        {
            value = Css.Trim(value);
            var isPercentage = value.EndsWith("%", StringComparison.Ordinal);
            var number = isPercentage ? value.Substring(0, value.Length - 1) : value;
            return Css.IsNumber(number) ? Math.Max(0, Math.Min(1, Css.ParseNumber(number) / (isPercentage ? 100 : 1))) : 1;
        }

        /// <summary>Gets the radii by corner and whether they are a part of the size, or nothing without round corners.</summary>
        private static (double Radius, bool IsPart)[] GetRadii(Dictionary<string, string> css, ComputedStyle style)
        {
            (double Radius, bool IsPart)[]? radii = null;
            for (var i = 0; i < 4; i++)
            {
                var words = Css.Words(Get(css, "border-" + Corners[i] + "-radius"));
                var radius = words.Length == 0 ? 0 : Css.Length(words[0], style.FontSize, style.RootSize, 1) ?? 0;
                if (radius > 0)
                    (radii ??= new (double, bool)[4])[i] = (radius, words[0].EndsWith("%", StringComparison.Ordinal));
            }

            return radii ?? Array.Empty<(double, bool)>();
        }

        /// <summary>Gets the width of the left and right padding and borders.</summary>
        private static double GetFrameWidth(Dictionary<string, string> css, ComputedStyle style)
        {
            var borders = GetBorders(css, style);
            return GetSpace(css, style, 0, "padding-left", "padding-right") + GetWidth(borders, Side.Left) + GetWidth(borders, Side.Right);
        }

        /// <summary>Adds up lengths that are not negative.</summary>
        private static double GetSpace(Dictionary<string, string> css, ComputedStyle style, double percentOf, params string[] properties)
        {
            double sum = 0;
            foreach (var property in properties)
            {
                if (css.TryGetValue(property, out var value))
                    sum += Math.Max(0, Css.Length(value, style.FontSize, style.RootSize, percentOf) ?? 0);
            }

            return sum;
        }

        private static double Sum(IEnumerable<double> numbers)
        {
            double sum = 0;
            foreach (var number in numbers)
                sum += number;
            return sum;
        }

        private void ApplyMargin()
        {
            _y += _pendingMargin;
            _pendingMargin = 0;
        }

        private void AddPageBreak()
        {
            ApplyMargin();
            _canvas.AddPageBreak(_y);
            // Content after the break starts below it, even if it has no height
            _y += 0.01;
            _keepFrom = null;
        }

        /// <summary>Keeps a heading or the start of a box on the same page as the line just added.</summary>
        private void Keep()
        {
            if (_keepFrom is double start)
            {
                _canvas.KeepTogether(start, _y);
                _keepFrom = null;
            }
        }

        private static bool IsForcedBreak(string value)
        {
            switch (Css.Trim(value).ToLowerInvariant())
            {
                case "always":
                case "page":
                case "left":
                case "right":
                case "recto":
                case "verso":
                    return true;
                default:
                    return false;
            }
        }

        private static int? ParseNumber(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return null;
            var digits = value![0] == '-' ? 1 : 0;
            if (value.Length == digits || value.Length > digits + 9)
                return null;
            for (var i = digits; i < value.Length; i++)
            {
                if (value[i] < '0' || value[i] > '9')
                    return null;
            }

            return Css.ParseInteger(value);
        }

        private static string ExpandTabs(string text)
        {
            if (text.IndexOf('\t') < 0)
                return text;

            var result = new StringBuilder(text.Length);
            var column = 0;
            foreach (var c in text)
            {
                if (c == '\t')
                {
                    result.Append(' ', 8 - column % 8);
                    column += 8 - column % 8;
                    continue;
                }
                result.Append(c);
                column = c == '\n' ? 0 : char.IsLowSurrogate(c) ? column : column + 1;
            }

            return result.ToString();
        }
    }
}
