using System;
using System.Collections.Generic;
using System.Linq;

namespace PdfLib.Extraction
{
    /// <summary>A table that was recognized from the positions of the text.</summary>
    public sealed class TextTable : TextBlock
    {
        private readonly List<Dictionary<int, List<PositionedText>>> _rows;

        internal TextTable(List<Dictionary<int, List<PositionedText>>> rows, int columnCount)
        {
            _rows = rows;
            ColumnCount = columnCount;
        }

        /// <summary>Gets the number of rows.</summary>
        public int RowCount => _rows.Count;

        /// <summary>Gets the number of columns.</summary>
        public int ColumnCount { get; }

        /// <summary>Gets the text of a cell with its positions and fonts. The list is empty for a cell without text.</summary>
        /// <param name="row">The 0-based row.</param>
        /// <param name="column">The 0-based column.</param>
        public IReadOnlyList<PositionedText> GetCell(int row, int column)
        {
            if (row < 0 || row >= RowCount)
                throw new ArgumentOutOfRangeException(nameof(row));
            if (column < 0 || column >= ColumnCount)
                throw new ArgumentOutOfRangeException(nameof(column));

            return _rows[row].TryGetValue(column, out var cell) ? cell : new List<PositionedText>();
        }

        /// <summary>Gets the text of a cell.</summary>
        /// <param name="row">The 0-based row.</param>
        /// <param name="column">The 0-based column.</param>
        public string GetCellText(int row, int column) => TextLine.Join(GetCell(row, column));

        /// <summary>Gets the texts of all cells by row.</summary>
        public string[][] ToArray()
        {
            return Enumerable.Range(0, RowCount)
                .Select(row => Enumerable.Range(0, ColumnCount).Select(column => GetCellText(row, column)).ToArray())
                .ToArray();
        }

        /// <inheritdoc />
        public override string GetText() => string.Join("\n", ToArray().Select(row => string.Join("\t", row)));
    }
}
