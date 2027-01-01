using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Exception;

namespace PdfLib.Html
{
    /// <content>Tables.</content>
    internal sealed partial class LayoutEngine
    {
        private const int MaxColumns = 1000;
        private const int MaxNestedTables = 20;
        private const int MaxSharedBorders = 200_000;

        private int _tableDepth;

        /// <summary>The part that an element plays in a table.</summary>
        private enum TableRole
        {
            Header,
            Body,
            Footer,
            Row,
            Cell,
            Caption,
            None,
            Other,
        }

        private void LayoutTable(
            HtmlElement element, TableGrid grid, ComputedStyle style, double x, double width, Rgba? background,
            Dictionary<Side, (double Width, Rgba Color, string? Dash)> borders, (double, bool)[] radii)
        {
            if (++_tableDepth > MaxNestedTables)
                throw new ConversionException("More than " + MaxNestedTables + " tables are nested");

            foreach (var child in element.Children)
            {
                if (GetTableRole(child) == TableRole.Caption)
                    LayoutBlock(child, style, x, width);
            }
            if (grid.Rows.All(row => row.Cells.Count == 0))
            {
                _tableDepth--;
                return;
            }

            ApplyMargin();
            var (columns, scale) = GetColumnWidths(grid, width);
            var gap = grid.HorizontalSpacing * scale;
            var offsets = new double[columns.Count + 1];
            offsets[0] = grid.Left * scale + gap;
            for (var i = 0; i < columns.Count; i++)
                offsets[i + 1] = offsets[i] + columns[i] + gap;

            // Borders are drawn on the edge of a box. Separate ones belong inside of it.
            var isSeparate = grid.IsSeparate;
            double GetInset(Dictionary<Side, (double Width, Rgba Color, string? Dash)> sides, Side side) => isSeparate ? GetWidth(sides, side) / 2 : 0;
            if (!isSeparate)
                borders = RemoveCoveredBorders(borders, grid);
            var start = _y;
            BoxDecoration? box = null;
            if (background != null || borders.Count > 0)
            {
                var inset = GetInset(borders, Side.Left);
                var tableWidth = offsets[columns.Count] + grid.Right * scale;
                box = new BoxDecoration(x + inset, start + GetInset(borders, Side.Top),
                    Math.Max(0, tableWidth - inset - GetInset(borders, Side.Right)), background, borders,
                    isSeparate ? radii : null) { AlignsDashes = !isSeparate };
                _canvas.AddDecoration(box);
            }
            _y += grid.Top + grid.VerticalSpacing;

            // Cells by the row they end in
            var open = new Dictionary<int, List<OpenCell>>();
            var markers = _markers;
            _markers = new List<(TextRun, double)>();
            var keepFrom = _keepFrom;

            var headerCount = grid.HeaderCount;
            for (var index = 0; index < headerCount; index++)
            {
                // The header is not complete without the rows below it.
                if (grid.Rows[index].Cells.Any(cell => index + cell.Rows > headerCount))
                    headerCount = 0;
            }
            var headerStart = _canvas.End;
            var headerEnd = headerStart;
            var headerTop = _y;
            var headerBottom = _y;
            var lastBottom = _y;

            var places = isSeparate ? null : GetTransparentBorders(grid);
            for (var index = 0; index < grid.Rows.Count; index++)
            {
                var row = grid.Rows[index];
                var isLast = index == grid.Rows.Count - 1;
                var top = _y;
                if (index == headerCount)
                {
                    headerEnd = _canvas.End;
                    headerBottom = top;
                }
                var bottom = top + row.MinimumHeight;

                foreach (var cell in row.Cells)
                {
                    var end = index + cell.Rows - 1;
                    if (!open.TryGetValue(end, out var cells))
                        open[end] = cells = new List<OpenCell>();
                    cells.Add(LayoutCell(cell, x + offsets[cell.Column], offsets[cell.Column + cell.Columns] - offsets[cell.Column] - gap,
                        top, index, places));
                    if (cell.Rows == 1)
                        bottom = Math.Max(bottom, top + cell.Height);
                }

                if (open.TryGetValue(index, out var ending))
                {
                    open.Remove(index);
                    bottom = Math.Max(bottom, ending.Max(cell => cell.ContentBottom));
                    foreach (var cell in ending)
                    {
                        cell.Decoration.Bottom = Math.Max(cell.Decoration.Top, bottom - GetInset(cell.Decoration.Borders, Side.Bottom));
                        var free = bottom - cell.ContentBottom;
                        if (free > 0 && cell.Align != "top")
                            _canvas.Shift(cell.From, cell.To, cell.Align == "middle" ? free / 2 : free);
                        if (cell.Absolute?.Count > 0)
                        {
                            _absolute.Add(cell.Absolute);
                            PlaceAbsoluteElements(cell.X, cell.Top, cell.Width, bottom - cell.Top);
                            _absolute.RemoveAt(_absolute.Count - 1);
                        }
                    }
                }

                lastBottom = bottom;
                _y = bottom + grid.VerticalSpacing + (isLast ? grid.Bottom : 0);
                // The frame of the table stays with its first and last row.
                _canvas.KeepTogether(
                    index == 0 || index == headerCount ? keepFrom ?? start : top,
                    box != null && isLast ? _y : bottom);
            }

            if (headerCount > 0 && headerCount < grid.Rows.Count)
                _canvas.RepeatHeader(headerStart, headerEnd, headerTop, headerBottom, lastBottom);
            if (box != null)
                box.Bottom = Math.Max(box.Top, _y - GetInset(borders, Side.Bottom));
            _markers = markers;
            _pendingMargin = 0;
            _keepFrom = null;
            _tableDepth--;
        }

        private OpenCell LayoutCell(
            TableCell cell, double x, double width, double top, int row, Dictionary<(int, int), HashSet<Side>>? places)
        {
            var isSeparate = places == null;
            double GetInset(Side side) => isSeparate ? GetWidth(cell.Borders, side) / 2 : 0;
            var shared = places == null ? new Dictionary<Side, double>() : GetSharedBorders(cell, row, places);
            var borders = cell.Borders;
            if (shared.Count > 0)
                borders = borders.Where(border => !shared.ContainsKey(border.Key)).ToDictionary(border => border.Key, border => border.Value);

            var inset = GetInset(Side.Left);
            var decoration = new BoxDecoration(x + inset, top + GetInset(Side.Top),
                Math.Max(0, width - inset - GetInset(Side.Right)), cell.Background, borders, isSeparate ? cell.Radii : null) { AlignsDashes = !isSeparate };
            foreach (var side in shared)
                decoration.Shared[side.Key] = side.Value;
            _canvas.AddDecoration(decoration);

            _y = top + cell.Padding[(int)Side.Top];
            _pendingMargin = 0;
            _keepFrom = null;
            var from = _canvas.End;
            var left = Math.Min(cell.Padding[(int)Side.Left], width / 4);
            var right = Math.Min(cell.Padding[(int)Side.Right], width / 4);
            var (floats, outerPlace) = (_floats, _outerPlace);
            _floats = new FloatArea();
            var absolute = cell.IsPositioned ? new List<Positioned>() : null;
            if (absolute != null)
            {
                _absolute.Add(absolute);
                _outerPlace = null;
            }
            LayoutChildren(cell.Children, cell.Style, x + left, width - left - right);
            ClearFloats("both");
            (_floats, _outerPlace) = (floats, outerPlace);
            if (absolute != null)
                _absolute.RemoveAt(_absolute.Count - 1);
            var contentBottom = Math.Max(_y, top + cell.Padding[(int)Side.Top] + cell.Style.FontSize) + cell.Padding[(int)Side.Bottom];

            return new OpenCell(contentBottom, cell.Align, decoration, from, _canvas.End)
            {
                Absolute = absolute, X = x, Top = top, Width = width,
            };
        }

        /// <summary>
        /// Gets the rows of a table in the order in which they are shown, with their cells. Parts that are missing between
        /// "display: table" and its content are added.
        /// </summary>
        /// <returns>The rows, and the number of them in the header.</returns>
        private (List<RowSource> Rows, int HeaderCount) CollectRows(HtmlElement table, ComputedStyle tableStyle)
        {
            var sections = new[] { new List<RowSource>(), new List<RowSource>(), new List<RowSource>() };
            var loose = new List<HtmlElement>();
            void AddLoose()
            {
                var cells = CollectCells(loose, true);
                if (cells.Count > 0)
                    sections[1].Add(new RowSource(null, cells, tableStyle, null, "top"));
                loose.Clear();
            }

            foreach (var child in table.Children)
            {
                var role = GetTableRole(child);
                if (role == TableRole.Row)
                {
                    AddLoose();
                    sections[1].Add(new RowSource(child, CollectCells(child.Children, child.Tag != "tr"), tableStyle, null, "middle"));
                }
                else if (role <= TableRole.Footer)
                {
                    AddLoose();
                    var css = GetCss(child);
                    var style = tableStyle.Derive(child.Tag, css, child.Href, MaxFontSize);
                    var background = Rgba.Parse(Get(css, "background-color"));
                    var align = css.TryGetValue("vertical-align", out var value) ? value : "middle";
                    foreach (var row in child.Children)
                    {
                        if (GetTableRole(row) == TableRole.Row)
                            sections[(int)role].Add(new RowSource(row, CollectCells(row.Children, row.Tag != "tr"), style, background, align));
                    }
                }
                else if (role == TableRole.Cell || (role == TableRole.Other && table.Tag != "table"))
                {
                    loose.Add(child);
                }
            }
            AddLoose();

            return (sections.SelectMany(section => section).ToList(), sections[0].Count);
        }

        /// <param name="children">Children of a row.</param>
        /// <param name="wrap">Whether to put other content into cells of its own.</param>
        private List<(HtmlElement? Cell, List<HtmlElement> Content)> CollectCells(List<HtmlElement> children, bool wrap)
        {
            var cells = new List<(HtmlElement?, List<HtmlElement>)>();
            var content = new List<HtmlElement>();
            var isEmpty = true;
            void AddContent()
            {
                if (wrap && !isEmpty)
                    cells.Add((null, content));
                content = new List<HtmlElement>();
                isEmpty = true;
            }

            foreach (var child in children)
            {
                var role = GetTableRole(child);
                if (role == TableRole.Other)
                {
                    content.Add(child);
                    isEmpty &= child.IsText && Css.Trim(child.Content).Length == 0;
                }
                else if (role == TableRole.Cell)
                {
                    AddContent();
                    cells.Add((child, child.Children));
                }
            }
            AddContent();

            return cells;
        }

        private TableRole GetTableRole(HtmlElement element)
        {
            var display = GetLower(GetCss(element), "display");
            // An image is never a part of a table, whatever its style says.
            if (element.IsImage)
                return display == "none" ? TableRole.None : TableRole.Other;
            switch (display)
            {
                case "none":
                case "table-column":
                case "table-column-group": return TableRole.None;
                case "table-row": return TableRole.Row;
                case "table-cell": return TableRole.Cell;
                case "table-caption": return TableRole.Caption;
                case "table-header-group": return TableRole.Header;
                case "table-row-group": return TableRole.Body;
                case "table-footer-group": return TableRole.Footer;
            }
            switch (element.Tag)
            {
                case "tr": return TableRole.Row;
                case "td":
                case "th": return TableRole.Cell;
                case "thead": return TableRole.Header;
                case "tbody": return TableRole.Body;
                case "tfoot": return TableRole.Footer;
                case "caption": return TableRole.Caption;
                case "col":
                case "colgroup": return TableRole.None;
                default: return TableRole.Other;
            }
        }

        /// <summary>Puts rows and cells that are not in a table into one.</summary>
        private List<HtmlElement> CompleteTables(List<HtmlElement> children)
        {
            bool IsPart(HtmlElement child) => !child.IsText && !child.IsImage &&
                GetLower(GetCss(child), "display").StartsWith("table-", StringComparison.Ordinal);
            if (!children.Any(IsPart))
                return children;

            var result = new List<HtmlElement>();
            var spaces = new List<HtmlElement>();
            HtmlElement? table = null;
            foreach (var child in children)
            {
                if (IsPart(child))
                {
                    if (table == null)
                    {
                        result.AddRange(spaces);
                        table = new HtmlElement("div") { Styles = new Dictionary<string, string> { ["display"] = "table" } };
                        result.Add(table);
                    }
                    table.Add(child);
                    spaces.Clear();
                }
                else if (child.IsText && Css.Trim(child.Content).Length == 0)
                {
                    spaces.Add(child);
                }
                else
                {
                    result.AddRange(spaces);
                    result.Add(child);
                    spaces.Clear();
                    table = null;
                }
            }
            result.AddRange(spaces);

            return result;
        }

        /// <summary>Assigns table cells to rows and columns.</summary>
        private TableGrid BuildGrid(HtmlElement table, ComputedStyle tableStyle)
        {
            var (rows, headerCount) = CollectRows(table, tableStyle);
            var grid = CreateGrid(GetCss(table), tableStyle);
            grid.HeaderCount = headerCount;

            // Row in which a column is free again
            var occupied = new Dictionary<int, int>();
            var starts = new SortedSet<int>();
            var tablePadding = table.GetAttribute("cellpadding");

            // A row that fills the page has to fit together with the space around it.
            var largestHeight = _contentHeight - grid.Top - grid.Bottom - 2 * grid.VerticalSpacing;
            double LimitHeight(double? height) => Math.Max(0, Math.Min(largestHeight, height ?? 0));
            var nothing = new Dictionary<string, string>();

            for (var index = 0; index < rows.Count; index++)
            {
                var source = rows[index];
                var css = source.Element == null ? nothing : GetCss(source.Element);
                var rowStyle = source.SectionStyle.Derive("tr", css, source.Element?.Href, MaxFontSize);
                var rowBackground = Rgba.Over(Rgba.Parse(Get(css, "background-color")), source.SectionBackground);
                var rowAlign = css.TryGetValue("vertical-align", out var value) ? value : source.SectionAlign;
                var row = new TableRow(LimitHeight(Css.Length(Get(css, "height"), rowStyle.FontSize, rowStyle.RootSize)));
                grid.Rows.Add(row);
                var column = 0;

                foreach (var (element, content) in source.Cells)
                {
                    while (occupied.TryGetValue(column, out var free) && free > index)
                        column++;
                    var columns = element?.Colspan ?? 1;
                    var rowspan = Math.Min(element?.Rowspan ?? 1, rows.Count - index);
                    if (element?.GetAttribute("rowspan") == "0")
                        rowspan = rows.Count - index;
                    for (var i = column; rowspan > 1 && i < column + columns; i++)
                        occupied[i] = index + rowspan;

                    css = element == null ? nothing : GetCss(element);
                    var style = rowStyle.Derive(element?.Tag ?? "", css, element?.Href, MaxFontSize);
                    var borders = GetBorders(css, style);
                    var align = css.TryGetValue("vertical-align", out value) ? value : element?.IsTableCell == true ? rowAlign : "top";
                    align = align.ToLowerInvariant();

                    row.Cells.Add(new TableCell(style, element != null ? GetChildren(element, style) : CompleteTables(content))
                    {
                        Column = column,
                        Columns = columns,
                        IsPositioned = GetLower(css, "position") == "relative",
                        Rows = rowspan,
                        Background = Rgba.Over(Rgba.Parse(Get(css, "background-color")), rowBackground),
                        Borders = borders,
                        Radii = GetRadii(css, style),
                        Padding = GetCellPadding(element, css, style, tablePadding, grid.IsSeparate ? borders : null),
                        Align = align == "middle" || align == "bottom" ? align : "top",
                        Width = Css.Trim(GetValueOrAttribute(element, css, "width")),
                        Height = LimitHeight(Css.Length(
                            GetValueOrAttribute(element, css, "height"), style.FontSize, style.RootSize)),
                    });
                    starts.Add(column);
                    if (starts.Count > MaxColumns)
                        throw new ConversionException("A table has more than " + MaxColumns + " columns");
                    column += columns;
                }
            }

            // A column in which no cell starts has no content. Merge it with the one before.
            var numbers = starts.ToArray();
            grid.ColumnCount = numbers.Length;
            foreach (var cell in grid.Rows.SelectMany(row => row.Cells))
            {
                var first = Array.BinarySearch(numbers, cell.Column);
                var last = Array.BinarySearch(numbers, cell.Column + cell.Columns);
                cell.Column = first;
                cell.Columns = (last < 0 ? ~last : last) - first;
            }

            return grid;
        }

        /// <param name="element">The cell.</param>
        /// <param name="css">Its declarations.</param>
        /// <param name="style">Its style.</param>
        /// <param name="tablePadding">Value of the attribute cellpadding.</param>
        /// <param name="borders">Borders that are inside of the cell.</param>
        private double[] GetCellPadding(HtmlElement? element, Dictionary<string, string> css, ComputedStyle style, string? tablePadding,
            Dictionary<Side, (double Width, Rgba Color, string? Dash)>? borders)
        {
            var padding = new double[4];
            _defaultStyles.TryGetValue(element?.Tag ?? "", out var defaults);
            for (var i = 0; i < 4; i++)
            {
                var property = "padding-" + SideNames[i];
                var value = css.TryGetValue(property, out var own) ? own : "0";
                if (tablePadding != null && value == (defaults != null && defaults.TryGetValue(property, out var usual) ? usual : "0"))
                    value = tablePadding + "px";
                padding[i] = LimitSpace(value, style) + (borders == null ? 0 : GetWidth(borders, Sides[i]));
            }

            return padding;
        }

        private static double LimitSpace(string value, ComputedStyle style) =>
            Math.Max(0, Math.Min(200, Css.Length(value, style.FontSize, style.RootSize, 0) ?? 0));

        /// <summary>Gets a table without cells, with the space between them and around them.</summary>
        private static TableGrid CreateGrid(Dictionary<string, string> css, ComputedStyle style)
        {
            var grid = new TableGrid { IsSeparate = Css.Trim(GetLower(css, "border-collapse")) != "collapse" };
            if (!grid.IsSeparate)
                return grid;

            var values = Css.Words(Get(css, "border-spacing"));
            if (values.Length > 0)
            {
                grid.HorizontalSpacing = LimitSpace(values[0], style);
                grid.VerticalSpacing = LimitSpace(values[values.Length > 1 ? 1 : 0], style);
            }
            var borders = GetBorders(css, style);
            grid.Top = LimitSpace(Get(css, "padding-top"), style) + GetWidth(borders, Side.Top);
            grid.Right = LimitSpace(Get(css, "padding-right"), style) + GetWidth(borders, Side.Right);
            grid.Bottom = LimitSpace(Get(css, "padding-bottom"), style) + GetWidth(borders, Side.Bottom);
            grid.Left = LimitSpace(Get(css, "padding-left"), style) + GetWidth(borders, Side.Left);

            return grid;
        }

        /// <summary>
        /// Gets the places by row and column where a cell starts with a transparent border on its left or upper side.
        /// </summary>
        private static Dictionary<(int Row, int Column), HashSet<Side>> GetTransparentBorders(TableGrid grid)
        {
            var places = new Dictionary<(int, int), HashSet<Side>>();
            void Add(int row, int column, Side side)
            {
                if (!places.TryGetValue((row, column), out var sides))
                    places[(row, column)] = sides = new HashSet<Side>();
                sides.Add(side);
            }

            long count = 0;
            for (var index = 0; index < grid.Rows.Count; index++)
            {
                foreach (var cell in grid.Rows[index].Cells)
                {
                    // Cells can span any number of places. Without the list, both borders are drawn.
                    count += cell.Rows + cell.Columns;
                    if (count > MaxSharedBorders)
                        return new Dictionary<(int, int), HashSet<Side>>();
                    for (var i = 0; IsTransparent(cell.Borders, Side.Left) && i < cell.Rows; i++)
                        Add(index + i, cell.Column, Side.Left);
                    for (var i = 0; IsTransparent(cell.Borders, Side.Top) && i < cell.Columns; i++)
                        Add(index, cell.Column + i, Side.Top);
                }
            }

            return places;
        }

        private static bool IsTransparent(Dictionary<Side, (double Width, Rgba Color, string? Dash)> borders, Side side) =>
            borders.TryGetValue(side, out var border) && border.Color.Alpha < 1;

        /// <summary>Removes transparent borders of a table where all cells along them have their own.</summary>
        private static Dictionary<Side, (double Width, Rgba Color, string? Dash)> RemoveCoveredBorders(
            Dictionary<Side, (double Width, Rgba Color, string? Dash)> borders, TableGrid grid)
        {
            if (!Sides.Any(side => IsTransparent(borders, side)))
                return borders;

            var open = new HashSet<Side>();
            for (var index = 0; index < grid.Rows.Count; index++)
            {
                foreach (var cell in grid.Rows[index].Cells)
                {
                    void Check(bool isEdge, Side side)
                    {
                        if (isEdge && !cell.Borders.ContainsKey(side))
                            open.Add(side);
                    }

                    Check(index == 0, Side.Top);
                    Check(cell.Column + cell.Columns >= grid.ColumnCount, Side.Right);
                    Check(index + cell.Rows >= grid.Rows.Count, Side.Bottom);
                    Check(cell.Column == 0, Side.Left);
                }
            }

            return borders.Where(border => border.Value.Color.Alpha >= 1 || open.Contains(border.Key))
                .ToDictionary(border => border.Key, border => border.Value);
        }

        /// <summary>
        /// Gets the widths of the transparent borders that the next cells draw too. Drawn twice, they would be darker.
        /// </summary>
        private static Dictionary<Side, double> GetSharedBorders(
            TableCell cell, int index, Dictionary<(int Row, int Column), HashSet<Side>> places)
        {
            var shared = new Dictionary<Side, double>();
            bool Has(int row, int column, Side side) => places.TryGetValue((row, column), out var sides) && sides.Contains(side);

            if (IsTransparent(cell.Borders, Side.Right) &&
                Enumerable.Range(index, cell.Rows).All(row => Has(row, cell.Column + cell.Columns, Side.Left)))
                shared[Side.Right] = cell.Borders[Side.Right].Width;
            if (IsTransparent(cell.Borders, Side.Bottom) &&
                Enumerable.Range(cell.Column, cell.Columns).All(column => Has(index + cell.Rows, column, Side.Top)))
                shared[Side.Bottom] = cell.Borders[Side.Bottom].Width;

            return shared;
        }

        /// <summary>Gets the width of a table that does not have one: as wide as its content, if there is room.</summary>
        private double GetNaturalWidth(TableGrid grid, double width)
        {
            var available = Math.Max(1, width - grid.UnusedWidth);
            var limits = GetColumnLimits(grid, available, false);
            // Without some room to spare, rounding could break a line.
            var wanted = Sum(limits.Maximum) + 0.01;
            double rest = 0;
            for (var column = 0; column < limits.Maximum.Count; column++)
            {
                if (limits.Shares.TryGetValue(column, out var share))
                    wanted = Math.Max(wanted, limits.Maximum[column] / share);
                else
                    rest += limits.Maximum[column];
            }
            var free = 1 - Sum(limits.Shares.Values);
            if (limits.Shares.Count > 0 && rest > 0)
                wanted = free > 0.001 ? Math.Max(wanted, rest / free) : available;

            return Math.Min(width, wanted + grid.UnusedWidth);
        }

        /// <summary>Gets the narrowest and the preferred width of each column.</summary>
        /// <param name="grid">The table.</param>
        /// <param name="width">Width that is available to the columns.</param>
        /// <param name="usePercentages">Whether it is the width of the table, so that percentages have a meaning.</param>
        private ColumnLimits GetColumnLimits(TableGrid grid, double width, bool usePercentages)
        {
            var result = new ColumnLimits(Math.Max(1, grid.ColumnCount));
            var spanning = new List<(TableCell Cell, double Minimum, double Maximum)>();

            foreach (var cell in grid.Rows.SelectMany(row => row.Cells))
            {
                var (minimum, maximum) = Measure(cell.Children, cell.Style, width);
                var padding = cell.Padding[(int)Side.Left] + cell.Padding[(int)Side.Right];
                if (cell.Columns > 1)
                {
                    padding -= grid.HorizontalSpacing * (cell.Columns - 1);
                    spanning.Add((cell, minimum + padding, maximum + padding));
                    continue;
                }

                var column = cell.Column;
                result.Minimum[column] = Math.Max(result.Minimum[column], minimum + padding);
                result.Maximum[column] = Math.Max(result.Maximum[column], maximum + padding);
                if (!usePercentages && cell.Width.EndsWith("%", StringComparison.Ordinal))
                {
                    if (Css.Length(cell.Width, 0, 0, 1) is double share && share > 0)
                        result.Shares[column] = Math.Min(1, Math.Max(result.Shares.TryGetValue(column, out var other) ? other : 0, share));
                }
                else if (Css.Length(cell.Width, cell.Style.FontSize, cell.Style.RootSize, width) is double wanted && wanted > 0)
                {
                    result.Fixed[column] = Math.Min(width, Math.Max(result.Fixed.TryGetValue(column, out var other) ? other : 0, wanted));
                }
            }

            foreach (var column in result.Fixed)
                result.Maximum[column.Key] = Math.Max(result.Minimum[column.Key], column.Value);
            foreach (var (cell, minimum, maximum) in spanning)
            {
                var missingMinimum = minimum - Sum(result.Minimum.GetRange(cell.Column, cell.Columns));
                var missingMaximum = maximum - Sum(result.Maximum.GetRange(cell.Column, cell.Columns));
                for (var i = cell.Column; i < cell.Column + cell.Columns; i++)
                {
                    result.Minimum[i] += Math.Max(0, missingMinimum / cell.Columns);
                    result.Maximum[i] = Math.Max(result.Minimum[i], result.Maximum[i] + Math.Max(0, missingMaximum / cell.Columns));
                }
            }

            return result;
        }

        /// <summary>Distributes the width of a table over its columns.</summary>
        /// <returns>Widths, and the part of the spacing that there is room for.</returns>
        private (List<double> Widths, double Scale) GetColumnWidths(TableGrid grid, double tableWidth)
        {
            var unused = grid.UnusedWidth;
            var width = Math.Max(1, tableWidth - unused);
            var limits = GetColumnLimits(grid, width, true);
            var minimumSum = Sum(limits.Minimum);
            // Rather give up the space between the cells than break words.
            width = Math.Max(width, Math.Min(tableWidth, minimumSum));
            var scale = unused > 0 ? Math.Max(0, Math.Min(1, (tableWidth - width) / unused)) : 1;
            var maximumSum = Sum(limits.Maximum);
            var flexible = maximumSum - Sum(limits.Fixed.Keys.Select(column => limits.Maximum[column]));
            var limit = minimumSum > width ? GetLimit(limits.Minimum, width) : double.PositiveInfinity;

            var result = new List<double>();
            for (var column = 0; column < limits.Minimum.Count; column++)
            {
                var minimum = limits.Minimum[column];
                var maximum = limits.Maximum[column];
                if (minimumSum >= width)
                    result.Add(Math.Min(minimum, limit));
                else if (maximumSum > width)
                    result.Add(minimum + (width - minimumSum) * (maximum - minimum) / (maximumSum - minimumSum));
                else if (limits.Fixed.Count == limits.Minimum.Count)
                    result.Add(maximum * width / maximumSum);
                else if (limits.Fixed.ContainsKey(column))
                    result.Add(maximum);
                else
                    // Columns without a width of their own share the free space
                    result.Add(maximum + (width - maximumSum) * maximum / flexible);
            }

            return (result, scale);
        }

        /// <summary>
        /// Gets the largest width with which columns that are too wide fit next to the others. Only the columns with the
        /// longest words get less than they need.
        /// </summary>
        private static double GetLimit(List<double> widths, double available)
        {
            var sorted = widths.OrderBy(width => width).ToList();
            for (var i = 0; i < sorted.Count; i++)
            {
                if (sorted[i] * (sorted.Count - i) >= available)
                    return available / (sorted.Count - i);
                available -= sorted[i];
            }

            return double.PositiveInfinity;
        }

        private sealed class TableGrid
        {
            public List<TableRow> Rows { get; } = new List<TableRow>();

            public int ColumnCount { get; set; }

            public int HeaderCount { get; set; }

            /// <summary>Gets or sets whether each cell has its own borders.</summary>
            public bool IsSeparate { get; set; }

            public double HorizontalSpacing { get; set; }

            public double VerticalSpacing { get; set; }

            /// <summary>Gets or sets the space between the edge and the cells. The same goes for the other sides.</summary>
            public double Top { get; set; }

            public double Right { get; set; }

            public double Bottom { get; set; }

            public double Left { get; set; }

            /// <summary>Gets the width that is not available to the columns.</summary>
            public double UnusedWidth => Left + Right + HorizontalSpacing * (Math.Max(1, ColumnCount) + 1);
        }

        private sealed class TableRow
        {
            public TableRow(double minimumHeight)
            {
                MinimumHeight = minimumHeight;
            }

            public double MinimumHeight { get; }

            public List<TableCell> Cells { get; } = new List<TableCell>();
        }

        private sealed class TableCell
        {
            public TableCell(ComputedStyle style, List<HtmlElement> children)
            {
                Style = style;
                Children = children;
            }

            public ComputedStyle Style { get; }

            public List<HtmlElement> Children { get; }

            public int Column { get; set; }

            public int Columns { get; set; }

            public int Rows { get; set; }

            public Rgba? Background { get; set; }

            public Dictionary<Side, (double Width, Rgba Color, string? Dash)> Borders { get; set; } = new Dictionary<Side, (double, Rgba, string?)>();

            public (double Radius, bool IsPart)[] Radii { get; set; } = Array.Empty<(double, bool)>();

            /// <summary>Gets or sets the padding by <see cref="Side"/>.</summary>
            public double[] Padding { get; set; } = new double[4];

            public string Align { get; set; } = "top";

            public string Width { get; set; } = "";

            public double Height { get; set; }

            /// <summary>Gets or sets whether elements with "position: absolute" refer to the cell.</summary>
            public bool IsPositioned { get; set; }
        }

        /// <summary>A cell whose height is not known yet.</summary>
        private sealed class OpenCell
        {
            public OpenCell(double contentBottom, string align, BoxDecoration decoration, Canvas.Mark from, Canvas.Mark to)
            {
                ContentBottom = contentBottom;
                Align = align;
                Decoration = decoration;
                From = from;
                To = to;
            }

            public double ContentBottom { get; }

            public string Align { get; }

            public BoxDecoration Decoration { get; }

            public Canvas.Mark From { get; }

            public Canvas.Mark To { get; }

            public List<Positioned>? Absolute { get; set; }

            public double X { get; set; }

            public double Top { get; set; }

            public double Width { get; set; }
        }

        /// <summary>A row before its cells have a place. It has no element if the document lacks it.</summary>
        private sealed class RowSource
        {
            public RowSource(HtmlElement? element, List<(HtmlElement? Cell, List<HtmlElement> Content)> cells,
                ComputedStyle sectionStyle, Rgba? sectionBackground, string sectionAlign)
            {
                Element = element;
                Cells = cells;
                SectionStyle = sectionStyle;
                SectionBackground = sectionBackground;
                SectionAlign = sectionAlign;
            }

            public HtmlElement? Element { get; }

            public List<(HtmlElement? Cell, List<HtmlElement> Content)> Cells { get; }

            public ComputedStyle SectionStyle { get; }

            public Rgba? SectionBackground { get; }

            public string SectionAlign { get; }
        }

        private sealed class ColumnLimits
        {
            public ColumnLimits(int count)
            {
                Minimum = Enumerable.Repeat(1.0, count).ToList();
                Maximum = Enumerable.Repeat(1.0, count).ToList();
            }

            public List<double> Minimum { get; }

            public List<double> Maximum { get; }

            /// <summary>Gets the widths given by the document.</summary>
            public Dictionary<int, double> Fixed { get; } = new Dictionary<int, double>();

            /// <summary>Gets the percentages from 0 to 1 that were not used.</summary>
            public Dictionary<int, double> Shares { get; } = new Dictionary<int, double>();
        }
    }
}
