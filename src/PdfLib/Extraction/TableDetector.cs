using System;
using System.Collections.Generic;
using System.Linq;

namespace PdfLib.Extraction
{
    /// <summary>
    /// Finds tables in lines of text. A column is the horizontal extent of all its cells, so cells may be aligned to the left,
    /// to the right or to the center.
    /// </summary>
    internal sealed class TableDetector
    {
        /// <summary>Largest distance between two rows, in parts of the font size.</summary>
        private const double RowDistance = 3.5;

        /// <summary>Overlap of two cells in different columns that is tolerated, in parts of the font size.</summary>
        private const double Overlap = 0.1;

        /// <summary>Largest distance between two parts of one column, in parts of the font size.</summary>
        private const double ColumnDistance = 4.0;

        private const int MaxColumns = 500;
        private const int MaxRows = 2000;

        private readonly List<TextBlock> _blocks = new List<TextBlock>();
        private List<(TextLine Line, List<List<PositionedText>> Cells)> _rows = new List<(TextLine, List<List<PositionedText>>)>();
        private List<Column> _columns = new List<Column>();

        private TableDetector()
        {
        }

        /// <summary>Replaces the lines that form tables.</summary>
        /// <param name="lines">Lines from top to bottom.</param>
        /// <param name="cellGap">Distance in points that separates two cells. By default it is the font size.</param>
        public static List<TextBlock> Detect(List<TextLine> lines, double? cellGap)
        {
            var detector = new TableDetector();
            var cells = lines.Select(line => SplitCells(line, cellGap)).ToList();
            for (var i = 0; i < lines.Count; i++)
                detector.Add(lines[i], cells[i], i + 1 < lines.Count ? cells[i + 1] : new List<List<PositionedText>>());
            detector.Finish();
            return detector._blocks;
        }

        /// <summary>Splits a line at its wide gaps.</summary>
        /// <param name="line">The line.</param>
        /// <param name="cellGap">Distance in points that separates two cells. By default it is the font size.</param>
        public static List<List<PositionedText>> SplitCells(TextLine line, double? cellGap)
        {
            var cells = new List<List<PositionedText>>();
            var end = double.NegativeInfinity;
            foreach (var run in line.Runs)
            {
                if (cells.Count == 0 || run.X - end >= (cellGap ?? TextLayout.WideGap * run.FontSize))
                    cells.Add(new List<PositionedText>());
                cells[cells.Count - 1].Add(run);
                end = Math.Max(end, run.X + run.Width);
            }

            return cells;
        }

        private void Add(TextLine line, List<List<PositionedText>> cells, List<List<PositionedText>> nextCells)
        {
            if (line.Angle != 0)
            {
                Finish();
                _blocks.Add(line);
                return;
            }

            if (_rows.Count > 0)
            {
                var previous = _rows[_rows.Count - 1].Line;
                var distance = previous.Y - line.Y;
                if (distance < 0 || distance > RowDistance * Math.Max(line.FontSize, previous.FontSize) || _rows.Count >= MaxRows)
                    Finish();
            }

            var tolerance = Overlap * line.FontSize;
            while (true)
            {
                var columns = Fit(cells, tolerance);
                if (columns != null && (_rows.Count > 0 || cells.Count > 1))
                {
                    _columns = columns;
                    _rows.Add((line, cells));
                    return;
                }

                // One row may reach over several columns, if the table goes on below it.
                if (cells.Count > 1 && _rows.Count > 1 && nextCells.Count > 1 && Fit(nextCells, tolerance) != null)
                {
                    _rows.Add((line, cells));
                    return;
                }

                if (_rows.Count == 0)
                {
                    _blocks.Add(line);
                    return;
                }
                Finish();
            }
        }

        /// <summary>
        /// Puts the cells of the next row into the columns found so far. The result is the extended columns, or null if the
        /// row does not belong to them.
        /// </summary>
        private List<Column>? Fit(List<List<PositionedText>> cells, double tolerance)
        {
            if (cells.Count > MaxColumns || _columns.Count > MaxColumns)
                return null;

            var columns = _columns;
            foreach (var cell in cells)
            {
                var (start, end) = GetExtent(cell);
                var merged = new Column(start, end, _rows.Count);
                var result = new List<Column>(columns.Count + 1);
                foreach (var column in columns)
                {
                    if (Math.Min(end, column.End) - Math.Max(start, column.Start) <= tolerance)
                        result.Add(column);
                    else if (merged.HasCommonRow(column))
                        return null; // Columns with text in the same row are different columns.
                    else
                        merged = merged.Join(column);
                }
                result.Add(merged);
                columns = result;
            }

            return columns.OrderBy(column => column.Start).ToList();
        }

        /// <summary>Emits the collected rows, as a table if at least two of them have several cells.</summary>
        private void Finish()
        {
            var (rows, columns) = (_rows, _columns);
            _rows = new List<(TextLine, List<List<PositionedText>>)>();
            _columns = new List<Column>();

            // Text below the table that happens to fit into a column is not a row.
            var count = rows.Count;
            while (count > 0 && rows[count - 1].Cells.Count < 2)
                count--;

            if (rows.Take(count).Count(row => row.Cells.Count > 1) < 2)
            {
                _blocks.AddRange(rows.Select(row => row.Line));
                return;
            }

            columns = JoinParts(columns, ColumnDistance * rows[0].Line.FontSize);
            var table = new List<Dictionary<int, List<PositionedText>>>();
            foreach (var (_, cells) in rows.Take(count))
            {
                var row = new Dictionary<int, List<PositionedText>>();
                foreach (var cell in cells)
                {
                    var column = FindColumn(cell, columns);
                    if (!row.TryGetValue(column, out var content))
                        row[column] = content = new List<PositionedText>();
                    content.AddRange(cell);
                }
                table.Add(row);
            }

            _blocks.Add(new TextTable(table, columns.Count));
            _blocks.AddRange(rows.Skip(count).Select(row => row.Line));
        }

        /// <summary>
        /// Joins neighbours that never have text in the same row, such as a heading and the numbers below it with another
        /// alignment.
        /// </summary>
        private static List<Column> JoinParts(List<Column> columns, double distance)
        {
            var result = new List<Column>();
            foreach (var column in columns)
            {
                var last = result.LastOrDefault();
                if (last != null && column.Start - last.End < distance && !last.HasCommonRow(column))
                    result[result.Count - 1] = last.Join(column);
                else
                    result.Add(column);
            }

            return result;
        }

        /// <summary>Finds the column that a cell starts in.</summary>
        private static int FindColumn(List<PositionedText> cell, List<Column> columns)
        {
            var (start, end) = GetExtent(cell);
            var point = Math.Min(end, start + cell[0].FontSize / 2);
            var index = columns.FindIndex(column => point <= column.End);
            return index >= 0 ? index : Math.Max(0, columns.Count - 1);
        }

        private static (double Start, double End) GetExtent(List<PositionedText> cell) =>
            (cell[0].X, cell.Max(run => run.X + run.Width));

        /// <summary>The extent of a column and the rows that have text in it.</summary>
        private sealed class Column
        {
            private readonly ulong[] _rows;

            public Column(double start, double end, int row)
                : this(start, end, new ulong[MaxRows / 64 + 1])
            {
                _rows[row / 64] = 1UL << (row % 64);
            }

            private Column(double start, double end, ulong[] rows)
            {
                Start = start;
                End = end;
                _rows = rows;
            }

            public double Start { get; }

            public double End { get; }

            public bool HasCommonRow(Column other)
            {
                for (var i = 0; i < _rows.Length; i++)
                {
                    if ((_rows[i] & other._rows[i]) != 0)
                        return true;
                }

                return false;
            }

            public Column Join(Column other)
            {
                var rows = new ulong[_rows.Length];
                for (var i = 0; i < rows.Length; i++)
                    rows[i] = _rows[i] | other._rows[i];
                return new Column(Math.Min(Start, other.Start), Math.Max(End, other.End), rows);
            }
        }
    }
}
