using System;
using System.Collections.Generic;

namespace PdfLib.Layout
{
    /// <summary>A cell of a <see cref="PdfTable"/>.</summary>
    public sealed class PdfTableCell
    {
        /// <summary>The text of the cell.</summary>
        public List<PdfParagraph> Paragraphs { get; } = new List<PdfParagraph>();

        /// <summary>Number of columns the cell covers.</summary>
        public int ColSpan { get; set; } = 1;

        /// <summary>Number of rows the cell covers.</summary>
        public int RowSpan { get; set; } = 1;

        /// <summary>Background colour.</summary>
        public PdfColor? Background { get; set; }

        /// <summary>Left border.</summary>
        public PdfPen? LeftBorder { get; set; }

        /// <summary>Right border.</summary>
        public PdfPen? RightBorder { get; set; }

        /// <summary>Top border.</summary>
        public PdfPen? TopBorder { get; set; }

        /// <summary>Bottom border.</summary>
        public PdfPen? BottomBorder { get; set; }

        /// <summary>Vertical position of the text.</summary>
        public PdfVerticalAlign VerticalAlign { get; set; }

        /// <summary>Space between the border and the text, in points.</summary>
        public double Padding { get; set; }

        /// <summary>Sets all four borders.</summary>
        public PdfTableCell SetBorder(PdfPen? pen)
        {
            LeftBorder = RightBorder = TopBorder = BottomBorder = pen;
            return this;
        }
    }

    /// <summary>A row of a <see cref="PdfTable"/>. Columns covered by a row span from above are skipped.</summary>
    public sealed class PdfTableRow
    {
        private readonly PdfTable _table;

        internal PdfTableRow(PdfTable table) => _table = table;

        /// <summary>The cells of the row.</summary>
        public List<PdfTableCell> Cells { get; } = new List<PdfTableCell>();

        /// <summary>Smallest height of the row, in points. Text makes rows taller.</summary>
        public double MinHeight { get; set; }

        /// <summary>Adds a cell with one paragraph.</summary>
        public PdfTableCell Add(string text, PdfTextStyle style, PdfAlign align = PdfAlign.Left)
        {
            var cell = new PdfTableCell { Padding = _table.Padding }.SetBorder(_table.Border);
            cell.Paragraphs.Add(new PdfParagraph(text, style, align));
            Cells.Add(cell);
            return cell;
        }
    }

    /// <summary>A table with wrapped text, spans and header rows that repeat on every page.</summary>
    public sealed class PdfTable
    {
        /// <summary>Creates a table with the given column widths in points.</summary>
        public PdfTable(params double[] columnWidths)
        {
            if (columnWidths == null || columnWidths.Length == 0)
                throw new ArgumentException("A table needs at least one column.", nameof(columnWidths));
            ColumnWidths = (double[])columnWidths.Clone();
        }

        /// <summary>Column widths in points.</summary>
        public IReadOnlyList<double> ColumnWidths { get; }

        /// <summary>Number of leading rows repeated on every page the table continues on.</summary>
        public int HeaderRows { get; set; }

        /// <summary>Border given to cells added afterwards.</summary>
        public PdfPen? Border { get; set; } = new PdfPen(PdfColor.Black, 0.5);

        /// <summary>Padding given to cells added afterwards.</summary>
        public double Padding { get; set; } = 2;

        /// <summary>The rows.</summary>
        public List<PdfTableRow> Rows { get; } = new List<PdfTableRow>();

        /// <summary>Adds an empty row.</summary>
        public PdfTableRow AddRow()
        {
            var row = new PdfTableRow(this);
            Rows.Add(row);
            return row;
        }
    }
}
