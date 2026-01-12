using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Content.Graphics;

namespace PdfLib.Content.Table
{
    /// <summary>
    /// Table layout and rendering for PDF.
    /// </summary>
    public sealed class Table
    {
        private readonly List<Dictionary<int, TableCell>> _rows = new List<Dictionary<int, TableCell>>();
        private readonly List<double> _columnWidths = new List<double>();
        private readonly List<double> _rowHeights = new List<double>();
        private readonly Dictionary<int, Dictionary<int, bool>> _occupancy = new Dictionary<int, Dictionary<int, bool>>();
        private readonly List<int> _headerRows = new List<int>();

        private double _x;
        private double _y;
        private double _tableWidth;
        private int _numColumns;

        // Default styling
        private double _cellPadding = 2.0;
        private double _borderWidth = 0.2;
        private string _borderColor = "#000000";
        private double _fontSize = 10.0;
        private string _fontFamily = "Helvetica";

        // Header styling
        private string _headerBackgroundColor = "#E0E0E0";
        private string _headerTextColor = "#000000";
        private bool _headerBold = true;

        // Auto-sizing
        private bool _autoSize = true;

        /// <summary>
        /// Creates a new table.
        /// </summary>
        public static Table Create()
        {
            return new Table();
        }

        // Position methods

        /// <summary>
        /// Sets the position.
        /// </summary>
        public Table SetPosition(double x, double y)
        {
            _x = x;
            _y = y;
            return this;
        }

        /// <summary>
        /// Gets the X position.
        /// </summary>
        public double X => _x;

        /// <summary>
        /// Sets the X position.
        /// </summary>
        public Table SetX(double x)
        {
            _x = x;
            return this;
        }

        /// <summary>
        /// Gets the Y position.
        /// </summary>
        public double Y => _y;

        /// <summary>
        /// Sets the Y position.
        /// </summary>
        public Table SetY(double y)
        {
            _y = y;
            return this;
        }

        // Dimension methods

        /// <summary>
        /// Gets the width.
        /// </summary>
        public double Width => _tableWidth;

        /// <summary>
        /// Sets the width.
        /// </summary>
        public Table SetWidth(double width)
        {
            _tableWidth = width;
            return this;
        }

        /// <summary>
        /// Gets the row count.
        /// </summary>
        public int RowCount => _rows.Count;

        /// <summary>
        /// Gets the column count.
        /// </summary>
        public int ColumnCount => _numColumns;

        // Style methods

        /// <summary>
        /// Sets the cell padding.
        /// </summary>
        public Table SetCellPadding(double padding)
        {
            _cellPadding = padding;
            return this;
        }

        /// <summary>
        /// Sets the border width.
        /// </summary>
        public Table SetBorderWidth(double width)
        {
            _borderWidth = width;
            return this;
        }

        /// <summary>
        /// Sets the border color.
        /// </summary>
        public Table SetBorderColor(string color)
        {
            _borderColor = color;
            return this;
        }

        /// <summary>
        /// Sets the font size.
        /// </summary>
        public Table SetFontSize(double size)
        {
            _fontSize = size;
            return this;
        }

        /// <summary>
        /// Sets the font family.
        /// </summary>
        public Table SetFontFamily(string family)
        {
            _fontFamily = family;
            return this;
        }

        /// <summary>
        /// Sets the header background color.
        /// </summary>
        public Table SetHeaderBackgroundColor(string color)
        {
            _headerBackgroundColor = color;
            return this;
        }

        /// <summary>
        /// Sets the header text color.
        /// </summary>
        public Table SetHeaderTextColor(string color)
        {
            _headerTextColor = color;
            return this;
        }

        /// <summary>
        /// Sets whether headers are bold.
        /// </summary>
        public Table SetHeaderBold(bool bold)
        {
            _headerBold = bold;
            return this;
        }

        /// <summary>
        /// Sets whether to auto-size columns.
        /// </summary>
        public Table SetAutoSize(bool autoSize)
        {
            _autoSize = autoSize;
            return this;
        }

        /// <summary>
        /// Sets column widths manually.
        /// </summary>
        public Table SetColumnWidths(double[] widths)
        {
            _columnWidths.Clear();
            _columnWidths.AddRange(widths);
            _autoSize = false;
            return this;
        }

        // Row methods

        /// <summary>
        /// Adds a header row.
        /// </summary>
        public Table AddHeaderRow(object[] cells, IDictionary<string, object> style = null)
        {
            var rowIndex = _rows.Count;
            _headerRows.Add(rowIndex);
            return AddRow(cells, style, true);
        }

        /// <summary>
        /// Adds a data row.
        /// </summary>
        public Table AddRow(object[] cells, IDictionary<string, object> style = null, bool isHeader = false)
        {
            var rowIndex = _rows.Count;
            var row = new Dictionary<int, TableCell>();
            var colIndex = 0;

            foreach (var cellData in cells)
            {
                while (IsCellOccupied(rowIndex, colIndex))
                {
                    colIndex++;
                }

                TableCell cell;
                if (cellData is TableCell tc)
                {
                    cell = tc;
                }
                else
                {
                    cell = new TableCell(cellData?.ToString() ?? string.Empty);
                }

                if (style != null)
                {
                    cell.MergeStyle(style);
                }

                if (isHeader)
                {
                    cell.SetIsHeader(true);
                    cell.MergeStyle(new Dictionary<string, object>
                    {
                        { "backgroundColor", _headerBackgroundColor },
                        { "textColor", _headerTextColor }
                    });
                }

                cell.SetRowIndex(rowIndex);
                cell.SetColIndex(colIndex);

                MarkCellOccupied(rowIndex, colIndex, cell.Colspan, cell.Rowspan);

                row[colIndex] = cell;
                colIndex += cell.Colspan;
            }

            _rows.Add(row);
            _numColumns = Math.Max(_numColumns, colIndex);

            return this;
        }

        /// <summary>
        /// Gets a specific row.
        /// </summary>
        public Dictionary<int, TableCell> GetRow(int index)
        {
            return index >= 0 && index < _rows.Count ? _rows[index] : null;
        }

        /// <summary>
        /// Gets a specific cell.
        /// </summary>
        public TableCell GetCell(int row, int col)
        {
            if (row >= 0 && row < _rows.Count && _rows[row].ContainsKey(col))
            {
                return _rows[row][col];
            }
            return null;
        }

        // Calculation methods

        /// <summary>
        /// Calculates table layout.
        /// </summary>
        public void Calculate()
        {
            if (_autoSize)
            {
                CalculateColumnWidths();
            }
            CalculateRowHeights();
            CalculateCellPositions();
        }

        private void CalculateColumnWidths()
        {
            if (_tableWidth <= 0)
            {
                _tableWidth = 500;
            }

            var contentWidths = new double[_numColumns];

            foreach (var row in _rows)
            {
                foreach (var kvp in row)
                {
                    var cell = kvp.Value;
                    if (cell.Colspan == 1)
                    {
                        var colIndex = cell.ColIndex;
                        var textWidth = MeasureTextWidth(cell.Content);
                        var cellWidth = textWidth + cell.HorizontalPadding;
                        contentWidths[colIndex] = Math.Max(contentWidths[colIndex], cellWidth);
                    }
                }
            }

            var totalContent = contentWidths.Sum();

            _columnWidths.Clear();
            if (totalContent > 0)
            {
                var scale = _tableWidth / totalContent;
                foreach (var width in contentWidths)
                {
                    _columnWidths.Add(width * scale);
                }
            }
            else
            {
                var colWidth = _tableWidth / _numColumns;
                for (var i = 0; i < _numColumns; i++)
                {
                    _columnWidths.Add(colWidth);
                }
            }
        }

        private void CalculateRowHeights()
        {
            _rowHeights.Clear();

            for (var rowIndex = 0; rowIndex < _rows.Count; rowIndex++)
            {
                var row = _rows[rowIndex];
                var maxHeight = 0.0;

                foreach (var kvp in row)
                {
                    var cell = kvp.Value;
                    if (cell.Rowspan == 1)
                    {
                        var cellHeight = MeasureCellHeight(cell);
                        maxHeight = Math.Max(maxHeight, cellHeight);
                    }
                }

                _rowHeights.Add(Math.Max(maxHeight, _fontSize + _cellPadding * 2));
            }

            for (var rowIndex = 0; rowIndex < _rows.Count; rowIndex++)
            {
                var row = _rows[rowIndex];
                foreach (var kvp in row)
                {
                    var cell = kvp.Value;
                    if (cell.Rowspan > 1)
                    {
                        var cellHeight = MeasureCellHeight(cell);
                        var spanHeight = 0.0;

                        for (var i = 0; i < cell.Rowspan && rowIndex + i < _rowHeights.Count; i++)
                        {
                            spanHeight += _rowHeights[rowIndex + i];
                        }

                        if (cellHeight > spanHeight)
                        {
                            var extra = (cellHeight - spanHeight) / cell.Rowspan;
                            for (var i = 0; i < cell.Rowspan && rowIndex + i < _rowHeights.Count; i++)
                            {
                                _rowHeights[rowIndex + i] += extra;
                            }
                        }
                    }
                }
            }
        }

        private void CalculateCellPositions()
        {
            var currentY = _y;

            for (var rowIndex = 0; rowIndex < _rows.Count; rowIndex++)
            {
                var row = _rows[rowIndex];
                var currentX = _x;

                foreach (var kvp in row.OrderBy(k => k.Key))
                {
                    var colIndex = kvp.Key;
                    var cell = kvp.Value;

                    var cellWidth = 0.0;
                    for (var i = 0; i < cell.Colspan && colIndex + i < _columnWidths.Count; i++)
                    {
                        cellWidth += _columnWidths[colIndex + i];
                    }

                    var cellHeight = 0.0;
                    for (var i = 0; i < cell.Rowspan && rowIndex + i < _rowHeights.Count; i++)
                    {
                        cellHeight += _rowHeights[rowIndex + i];
                    }

                    cell.SetX(currentX);
                    cell.SetY(currentY);
                    cell.SetWidth(cellWidth);
                    cell.SetHeight(cellHeight);

                    currentX += cellWidth;
                }

                currentY -= _rowHeights[rowIndex];
            }
        }

        /// <summary>
        /// Renders the table to a canvas.
        /// </summary>
        public void Render(Canvas canvas)
        {
            Calculate();

            foreach (var row in _rows)
            {
                foreach (var kvp in row)
                {
                    RenderCell(canvas, kvp.Value);
                }
            }
        }

        private void RenderCell(Canvas canvas, TableCell cell)
        {
            var x = cell.X;
            var y = cell.Y;
            var width = cell.Width;
            var height = cell.Height;

            var bgColor = cell.BackgroundColor;
            if (bgColor != null)
            {
                var rgb = ParseColor(bgColor);
                canvas.SetFillColor(Color.RgbColor.FromDouble(rgb[0], rgb[1], rgb[2]));
                canvas.FillRect(x, y - height, width, height);
            }

            var borderWidth = cell.BorderWidth ?? _borderWidth;
            var borderColor = cell.BorderColor ?? _borderColor;

            if (borderWidth > 0)
            {
                var colorRgb = ParseColor(borderColor);
                canvas.SetStrokeColor(Color.RgbColor.FromDouble(colorRgb[0], colorRgb[1], colorRgb[2]));
                canvas.SetLineWidth(borderWidth);

                if (cell.HasBorderTop)
                {
                    canvas.Line(x, y, x + width, y);
                }
                if (cell.HasBorderBottom)
                {
                    canvas.Line(x, y - height, x + width, y - height);
                }
                if (cell.HasBorderLeft)
                {
                    canvas.Line(x, y, x, y - height);
                }
                if (cell.HasBorderRight)
                {
                    canvas.Line(x + width, y, x + width, y - height);
                }
            }

            var content = cell.Content;
            if (!string.IsNullOrEmpty(content))
            {
                var fontSize = cell.FontSize ?? _fontSize;
                var textColor = cell.TextColor;
                var textColorRgb = textColor != null ? ParseColor(textColor) : new[] { 0.0, 0.0, 0.0 };

                var textX = x + cell.PaddingLeft;
                var textY = y - cell.PaddingTop - fontSize;

                var textWidth = MeasureTextWidth(content);
                var availableWidth = width - cell.HorizontalPadding;

                switch (cell.HAlign)
                {
                    case TableCell.AlignCenter:
                        textX = x + (width - textWidth) / 2;
                        break;
                    case TableCell.AlignRight:
                        textX = x + width - cell.PaddingRight - textWidth;
                        break;
                }

                var textHeight = fontSize;
                switch (cell.VAlign)
                {
                    case TableCell.VAlignMiddle:
                        textY = y - (height + textHeight) / 2;
                        break;
                    case TableCell.VAlignBottom:
                        textY = y - height + cell.PaddingBottom;
                        break;
                }

                canvas.SetFillColor(Color.RgbColor.FromDouble(textColorRgb[0], textColorRgb[1], textColorRgb[2]));
                canvas.Text(content, textX, textY);
            }
        }

        /// <summary>
        /// Gets the total table height.
        /// </summary>
        public double TotalHeight
        {
            get
            {
                Calculate();
                return _rowHeights.Sum();
            }
        }

        private void MarkCellOccupied(int rowIndex, int colIndex, int colspan, int rowspan)
        {
            for (var r = 0; r < rowspan; r++)
            {
                for (var c = 0; c < colspan; c++)
                {
                    if (r == 0 && c == 0) continue;

                    var row = rowIndex + r;
                    if (!_occupancy.ContainsKey(row))
                    {
                        _occupancy[row] = new Dictionary<int, bool>();
                    }
                    _occupancy[row][colIndex + c] = true;
                }
            }
        }

        private bool IsCellOccupied(int rowIndex, int colIndex)
        {
            if (_occupancy.ContainsKey(rowIndex) && _occupancy[rowIndex].ContainsKey(colIndex))
            {
                return _occupancy[rowIndex][colIndex];
            }
            return false;
        }

        private double MeasureTextWidth(string text)
        {
            return text.Length * _fontSize * 0.5;
        }

        private double MeasureCellHeight(TableCell cell)
        {
            var fontSize = cell.FontSize ?? _fontSize;
            var lines = 1;
            foreach (var c in cell.Content)
            {
                if (c == '\n') lines++;
            }
            return (lines * fontSize * 1.2) + cell.VerticalPadding;
        }

        private static double[] ParseColor(string color)
        {
            color = color.TrimStart('#');

            if (color.Length == 6)
            {
                var r = Convert.ToInt32(color.Substring(0, 2), 16) / 255.0;
                var g = Convert.ToInt32(color.Substring(2, 2), 16) / 255.0;
                var b = Convert.ToInt32(color.Substring(4, 2), 16) / 255.0;
                return new[] { r, g, b };
            }

            if (color.Length == 3)
            {
                var r = Convert.ToInt32(new string(color[0], 2), 16) / 255.0;
                var g = Convert.ToInt32(new string(color[1], 2), 16) / 255.0;
                var b = Convert.ToInt32(new string(color[2], 2), 16) / 255.0;
                return new[] { r, g, b };
            }

            return new[] { 0.0, 0.0, 0.0 };
        }
    }
}
