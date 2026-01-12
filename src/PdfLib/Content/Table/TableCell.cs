using System;
using System.Collections.Generic;

namespace PdfLib.Content.Table
{
    /// <summary>
    /// Represents a cell in a table.
    /// </summary>
    public sealed class TableCell
    {
        /// <summary>
        /// Left alignment.
        /// </summary>
        public const string AlignLeft = "L";

        /// <summary>
        /// Center alignment.
        /// </summary>
        public const string AlignCenter = "C";

        /// <summary>
        /// Right alignment.
        /// </summary>
        public const string AlignRight = "R";

        /// <summary>
        /// Justify alignment.
        /// </summary>
        public const string AlignJustify = "J";

        /// <summary>
        /// Top vertical alignment.
        /// </summary>
        public const string VAlignTop = "T";

        /// <summary>
        /// Middle vertical alignment.
        /// </summary>
        public const string VAlignMiddle = "M";

        /// <summary>
        /// Bottom vertical alignment.
        /// </summary>
        public const string VAlignBottom = "B";

        private string _content = string.Empty;
        private int _colspan = 1;
        private int _rowspan = 1;
        private string _halign = AlignLeft;
        private string _valign = VAlignTop;
        private bool _isHeader;
        private int _rowIndex = -1;
        private int _colIndex = -1;
        private double _width;
        private double _height;
        private double _x;
        private double _y;
        private readonly Dictionary<string, object> _style = new Dictionary<string, object>();

        /// <summary>
        /// Creates a new cell.
        /// </summary>
        public TableCell(string content = "")
        {
            _content = content ?? string.Empty;
        }

        /// <summary>
        /// Creates a cell with content.
        /// </summary>
        public static TableCell Create(string content = "")
        {
            return new TableCell(content);
        }

        /// <summary>
        /// Creates a header cell.
        /// </summary>
        public static TableCell Header(string content = "")
        {
            var cell = new TableCell(content);
            cell._isHeader = true;
            return cell;
        }

        // Content methods

        /// <summary>
        /// Gets the content.
        /// </summary>
        public string Content => _content;

        /// <summary>
        /// Sets the content.
        /// </summary>
        public TableCell SetContent(string content)
        {
            _content = content ?? string.Empty;
            return this;
        }

        // Span methods

        /// <summary>
        /// Gets the column span.
        /// </summary>
        public int Colspan => _colspan;

        /// <summary>
        /// Sets the column span.
        /// </summary>
        public TableCell SetColspan(int colspan)
        {
            _colspan = Math.Max(1, colspan);
            return this;
        }

        /// <summary>
        /// Gets the row span.
        /// </summary>
        public int Rowspan => _rowspan;

        /// <summary>
        /// Sets the row span.
        /// </summary>
        public TableCell SetRowspan(int rowspan)
        {
            _rowspan = Math.Max(1, rowspan);
            return this;
        }

        // Alignment methods

        /// <summary>
        /// Gets the horizontal alignment.
        /// </summary>
        public string HAlign => _halign;

        /// <summary>
        /// Sets the horizontal alignment.
        /// </summary>
        public TableCell SetHAlign(string align)
        {
            _halign = align;
            return this;
        }

        /// <summary>
        /// Sets alignment to left.
        /// </summary>
        public TableCell AlignCellLeft()
        {
            return SetHAlign(AlignLeft);
        }

        /// <summary>
        /// Sets alignment to center.
        /// </summary>
        public TableCell AlignCellCenter()
        {
            return SetHAlign(AlignCenter);
        }

        /// <summary>
        /// Sets alignment to right.
        /// </summary>
        public TableCell AlignCellRight()
        {
            return SetHAlign(AlignRight);
        }

        /// <summary>
        /// Sets alignment to justify.
        /// </summary>
        public TableCell AlignCellJustify()
        {
            return SetHAlign(AlignJustify);
        }

        /// <summary>
        /// Gets the vertical alignment.
        /// </summary>
        public string VAlign => _valign;

        /// <summary>
        /// Sets the vertical alignment.
        /// </summary>
        public TableCell SetVAlign(string valign)
        {
            _valign = valign;
            return this;
        }

        /// <summary>
        /// Sets vertical alignment to top.
        /// </summary>
        public TableCell VAlignCellTop()
        {
            return SetVAlign(VAlignTop);
        }

        /// <summary>
        /// Sets vertical alignment to middle.
        /// </summary>
        public TableCell VAlignCellMiddle()
        {
            return SetVAlign(VAlignMiddle);
        }

        /// <summary>
        /// Sets vertical alignment to bottom.
        /// </summary>
        public TableCell VAlignCellBottom()
        {
            return SetVAlign(VAlignBottom);
        }

        // Header methods

        /// <summary>
        /// Gets whether this is a header cell.
        /// </summary>
        public bool IsHeader => _isHeader;

        /// <summary>
        /// Sets whether this is a header cell.
        /// </summary>
        public TableCell SetIsHeader(bool isHeader)
        {
            _isHeader = isHeader;
            return this;
        }

        // Position methods

        /// <summary>
        /// Gets the row index.
        /// </summary>
        public int RowIndex => _rowIndex;

        /// <summary>
        /// Sets the row index.
        /// </summary>
        public TableCell SetRowIndex(int rowIndex)
        {
            _rowIndex = rowIndex;
            return this;
        }

        /// <summary>
        /// Gets the column index.
        /// </summary>
        public int ColIndex => _colIndex;

        /// <summary>
        /// Sets the column index.
        /// </summary>
        public TableCell SetColIndex(int colIndex)
        {
            _colIndex = colIndex;
            return this;
        }

        // Dimension methods

        /// <summary>
        /// Gets the width.
        /// </summary>
        public double Width => _width;

        /// <summary>
        /// Sets the width.
        /// </summary>
        public TableCell SetWidth(double width)
        {
            _width = width;
            return this;
        }

        /// <summary>
        /// Gets the height.
        /// </summary>
        public double Height => _height;

        /// <summary>
        /// Sets the height.
        /// </summary>
        public TableCell SetHeight(double height)
        {
            _height = height;
            return this;
        }

        /// <summary>
        /// Gets the X position.
        /// </summary>
        public double X => _x;

        /// <summary>
        /// Sets the X position.
        /// </summary>
        public TableCell SetX(double x)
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
        public TableCell SetY(double y)
        {
            _y = y;
            return this;
        }

        // Style methods

        /// <summary>
        /// Gets the style dictionary.
        /// </summary>
        public IDictionary<string, object> Style => _style;

        /// <summary>
        /// Sets the style dictionary.
        /// </summary>
        public TableCell SetStyle(IDictionary<string, object> style)
        {
            _style.Clear();
            foreach (var kvp in style)
            {
                _style[kvp.Key] = kvp.Value;
            }
            return this;
        }

        /// <summary>
        /// Merges style properties.
        /// </summary>
        public TableCell MergeStyle(IDictionary<string, object> style)
        {
            foreach (var kvp in style)
            {
                _style[kvp.Key] = kvp.Value;
            }
            return this;
        }

        /// <summary>
        /// Gets the background color.
        /// </summary>
        public string BackgroundColor
        {
            get { return _style.ContainsKey("backgroundColor") ? _style["backgroundColor"] as string : null; }
        }

        /// <summary>
        /// Sets the background color.
        /// </summary>
        public TableCell SetBackgroundColor(string color)
        {
            _style["backgroundColor"] = color;
            return this;
        }

        /// <summary>
        /// Gets the text color.
        /// </summary>
        public string TextColor
        {
            get { return _style.ContainsKey("textColor") ? _style["textColor"] as string : null; }
        }

        /// <summary>
        /// Sets the text color.
        /// </summary>
        public TableCell SetTextColor(string color)
        {
            _style["textColor"] = color;
            return this;
        }

        /// <summary>
        /// Gets the font size.
        /// </summary>
        public double? FontSize
        {
            get { return _style.ContainsKey("fontSize") ? (double?)_style["fontSize"] : null; }
        }

        /// <summary>
        /// Sets the font size.
        /// </summary>
        public TableCell SetFontSize(double size)
        {
            _style["fontSize"] = size;
            return this;
        }

        /// <summary>
        /// Gets the font family.
        /// </summary>
        public string FontFamily
        {
            get { return _style.ContainsKey("fontFamily") ? _style["fontFamily"] as string : null; }
        }

        /// <summary>
        /// Sets the font family.
        /// </summary>
        public TableCell SetFontFamily(string family)
        {
            _style["fontFamily"] = family;
            return this;
        }

        // Border methods

        /// <summary>
        /// Gets the border width.
        /// </summary>
        public double? BorderWidth
        {
            get { return _style.ContainsKey("borderWidth") ? (double?)_style["borderWidth"] : null; }
        }

        /// <summary>
        /// Sets the border width.
        /// </summary>
        public TableCell SetBorderWidth(double width)
        {
            _style["borderWidth"] = width;
            return this;
        }

        /// <summary>
        /// Gets the border color.
        /// </summary>
        public string BorderColor
        {
            get { return _style.ContainsKey("borderColor") ? _style["borderColor"] as string : null; }
        }

        /// <summary>
        /// Sets the border color.
        /// </summary>
        public TableCell SetBorderColor(string color)
        {
            _style["borderColor"] = color;
            return this;
        }

        /// <summary>
        /// Gets whether the top border is enabled.
        /// </summary>
        public bool HasBorderTop
        {
            get { return _style.ContainsKey("borderTop") ? (bool)_style["borderTop"] : true; }
        }

        /// <summary>
        /// Sets whether the top border is enabled.
        /// </summary>
        public TableCell SetBorderTop(bool enabled)
        {
            _style["borderTop"] = enabled;
            return this;
        }

        /// <summary>
        /// Gets whether the right border is enabled.
        /// </summary>
        public bool HasBorderRight
        {
            get { return _style.ContainsKey("borderRight") ? (bool)_style["borderRight"] : true; }
        }

        /// <summary>
        /// Sets whether the right border is enabled.
        /// </summary>
        public TableCell SetBorderRight(bool enabled)
        {
            _style["borderRight"] = enabled;
            return this;
        }

        /// <summary>
        /// Gets whether the bottom border is enabled.
        /// </summary>
        public bool HasBorderBottom
        {
            get { return _style.ContainsKey("borderBottom") ? (bool)_style["borderBottom"] : true; }
        }

        /// <summary>
        /// Sets whether the bottom border is enabled.
        /// </summary>
        public TableCell SetBorderBottom(bool enabled)
        {
            _style["borderBottom"] = enabled;
            return this;
        }

        /// <summary>
        /// Gets whether the left border is enabled.
        /// </summary>
        public bool HasBorderLeft
        {
            get { return _style.ContainsKey("borderLeft") ? (bool)_style["borderLeft"] : true; }
        }

        /// <summary>
        /// Sets whether the left border is enabled.
        /// </summary>
        public TableCell SetBorderLeft(bool enabled)
        {
            _style["borderLeft"] = enabled;
            return this;
        }

        /// <summary>
        /// Removes all borders.
        /// </summary>
        public TableCell RemoveBorders()
        {
            _style["borderTop"] = false;
            _style["borderRight"] = false;
            _style["borderBottom"] = false;
            _style["borderLeft"] = false;
            return this;
        }

        // Padding methods

        /// <summary>
        /// Gets the top padding.
        /// </summary>
        public double PaddingTop
        {
            get { return _style.ContainsKey("paddingTop") ? Convert.ToDouble(_style["paddingTop"]) : 2.0; }
        }

        /// <summary>
        /// Sets the top padding.
        /// </summary>
        public TableCell SetPaddingTop(double padding)
        {
            _style["paddingTop"] = padding;
            return this;
        }

        /// <summary>
        /// Gets the right padding.
        /// </summary>
        public double PaddingRight
        {
            get { return _style.ContainsKey("paddingRight") ? Convert.ToDouble(_style["paddingRight"]) : 2.0; }
        }

        /// <summary>
        /// Sets the right padding.
        /// </summary>
        public TableCell SetPaddingRight(double padding)
        {
            _style["paddingRight"] = padding;
            return this;
        }

        /// <summary>
        /// Gets the bottom padding.
        /// </summary>
        public double PaddingBottom
        {
            get { return _style.ContainsKey("paddingBottom") ? Convert.ToDouble(_style["paddingBottom"]) : 2.0; }
        }

        /// <summary>
        /// Sets the bottom padding.
        /// </summary>
        public TableCell SetPaddingBottom(double padding)
        {
            _style["paddingBottom"] = padding;
            return this;
        }

        /// <summary>
        /// Gets the left padding.
        /// </summary>
        public double PaddingLeft
        {
            get { return _style.ContainsKey("paddingLeft") ? Convert.ToDouble(_style["paddingLeft"]) : 2.0; }
        }

        /// <summary>
        /// Sets the left padding.
        /// </summary>
        public TableCell SetPaddingLeft(double padding)
        {
            _style["paddingLeft"] = padding;
            return this;
        }

        /// <summary>
        /// Sets all padding.
        /// </summary>
        public TableCell SetPadding(double padding)
        {
            _style["paddingTop"] = padding;
            _style["paddingRight"] = padding;
            _style["paddingBottom"] = padding;
            _style["paddingLeft"] = padding;
            return this;
        }

        /// <summary>
        /// Gets total horizontal padding.
        /// </summary>
        public double HorizontalPadding => PaddingLeft + PaddingRight;

        /// <summary>
        /// Gets total vertical padding.
        /// </summary>
        public double VerticalPadding => PaddingTop + PaddingBottom;

        /// <summary>
        /// Calculates minimum height based on content.
        /// </summary>
        public double GetMinimumHeight(double fontSize = 12.0)
        {
            var lines = 1;
            foreach (var c in _content)
            {
                if (c == '\n') lines++;
            }
            return (lines * fontSize * 1.2) + VerticalPadding;
        }
    }
}
