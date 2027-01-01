using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using PdfLib.Exception;
using static PdfLib.Conversion.OfficeFileWriter;

namespace PdfLib.Conversion
{
    /// <summary>The cell formats of <see cref="XlsxWriter"/>.</summary>
    internal enum XlsxStyle
    {
        Normal,
        Bold,
        TwoDecimals,

        /// <summary>Text that stays text when somebody edits the cell.</summary>
        Text
    }

    /// <summary>A sheet with texts and numbers. Rows and columns start at 1.</summary>
    internal sealed class SheetWriter
    {
        private const int MaxRow = 1048576;
        private const int MaxColumn = 16384;
        private const int MaxTextLength = 32767;
        private const int MinWidth = 9;
        private const int MaxWidth = 60;

        private readonly SortedDictionary<int, SortedDictionary<int, (string Text, bool IsNumber, XlsxStyle Style)>> _rows =
            new SortedDictionary<int, SortedDictionary<int, (string, bool, XlsxStyle)>>();

        public SheetWriter(string name)
        {
            Name = name;
        }

        public string Name { get; }

        /// <summary>Gets or sets whether the columns are as wide as their text.</summary>
        public bool HasAutomaticWidths { get; set; }

        /// <summary>Sets a cell to text, which is never read as a formula or a number.</summary>
        public void SetText(int row, int column, string text, XlsxStyle style = XlsxStyle.Normal)
        {
            SetCell(row, column, text, false, style == XlsxStyle.Normal && IsLikeFormula(text) ? XlsxStyle.Text : style);
        }

        /// <summary>Checks if Excel reads a text as a formula when somebody types it.</summary>
        public static bool IsLikeFormula(string text) => text.Length > 0 && "=+-@".IndexOf(text[0]) >= 0;

        /// <summary>Sets a cell to a number, which is given as it is stored in the file.</summary>
        public void SetNumber(int row, int column, string number, XlsxStyle style = XlsxStyle.Normal) =>
            SetCell(row, column, number, true, style);

        private void SetCell(int row, int column, string text, bool isNumber, XlsxStyle style)
        {
            if (row > MaxRow || column > MaxColumn)
                throw new ConversionException("The text needs more rows or columns than a sheet can have");
            if (text.Length > MaxTextLength)
                throw new ConversionException($"A cell can not hold more than {MaxTextLength} characters");

            if (!_rows.TryGetValue(row, out var cells))
                _rows[row] = cells = new SortedDictionary<int, (string, bool, XlsxStyle)>();
            cells[column] = (text, isNumber, style);
        }

        /// <summary>Writes the sheet.</summary>
        /// <param name="writer">The writer.</param>
        /// <param name="isSelected">Whether this is the sheet that is shown first.</param>
        /// <param name="getStringIndex">Gets the index of a shared string.</param>
        public void Write(XmlWriter writer, bool isSelected, Func<string, int> getStringIndex)
        {
            writer.WriteStartElement("worksheet", XlsxWriter.Main);
            writer.WriteStartElement("sheetViews", XlsxWriter.Main);
            XlsxWriter.WriteElement(writer, "sheetView", ("tabSelected", isSelected ? "1" : "0"), ("workbookViewId", "0"));
            writer.WriteEndElement();
            WriteColumns(writer);
            writer.WriteStartElement("sheetData", XlsxWriter.Main);
            foreach (var row in _rows)
            {
                writer.WriteStartElement("row", XlsxWriter.Main);
                writer.WriteAttributeString("r", Number(row.Key));
                foreach (var cell in row.Value)
                {
                    writer.WriteStartElement("c", XlsxWriter.Main);
                    writer.WriteAttributeString("r", GetColumnName(cell.Key) + Number(row.Key));
                    if (cell.Value.Style != XlsxStyle.Normal)
                        writer.WriteAttributeString("s", Number((int)cell.Value.Style));
                    if (!cell.Value.IsNumber)
                        writer.WriteAttributeString("t", "s");
                    writer.WriteElementString(
                        "v", XlsxWriter.Main, cell.Value.IsNumber ? cell.Value.Text : Number(getStringIndex(cell.Value.Text)));
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        /// <summary>Fits the columns to the texts of all rows with more than one cell.</summary>
        private void WriteColumns(XmlWriter writer)
        {
            var widths = new SortedDictionary<int, int>();
            foreach (var cell in _rows.Values.Where(cells => HasAutomaticWidths && cells.Count > 1).SelectMany(cells => cells))
            {
                var length = cell.Value.Text.Count(c => !char.IsLowSurrogate(c));
                widths[cell.Key] = Math.Max(length, widths.TryGetValue(cell.Key, out var width) ? width : 0);
            }
            if (widths.Count == 0)
                return;

            writer.WriteStartElement("cols", XlsxWriter.Main);
            foreach (var column in widths)
                XlsxWriter.WriteElement(
                    writer, "col", ("min", Number(column.Key)), ("max", Number(column.Key)),
                    ("width", Number(Math.Max(MinWidth, Math.Min(MaxWidth, column.Value + 2)))), ("customWidth", "1"));
            writer.WriteEndElement();
        }

        private static string GetColumnName(int column)
        {
            var name = "";
            for (; column > 0; column = (column - 1) / 26)
                name = (char)('A' + (column - 1) % 26) + name;
            return name;
        }
    }

    /// <summary>Writes XLSX files.</summary>
    internal sealed class XlsxWriter
    {
        public const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        private readonly List<SheetWriter> _sheets = new List<SheetWriter>();

        public SheetWriter AddSheet(string name)
        {
            if (!Regex.IsMatch(name, @"^(?!')[^\[\]:*?/\\\x00-\x1F]{1,31}(?<!')\z"))
                throw new ArgumentException(
                    $"Invalid sheet name: {name} (1 to 31 characters, without [ ] : * ? / \\ and without an apostrophe at either end)");

            var sheet = new SheetWriter(name);
            _sheets.Add(sheet);
            return sheet;
        }

        public byte[] ToArray(string? title, string? author)
        {
            // A workbook needs a sheet.
            if (_sheets.Count == 0)
                AddSheet("Sheet1");

            using var file = new OfficeFileWriter();
            var names = Enumerable.Range(1, _sheets.Count).Select(number => $"worksheets/sheet{Number(number)}.xml").ToList();
            file.AddContentTypes(names.Select(name => ("xl/" + name, "spreadsheetml.worksheet")).Concat(new[]
            {
                ("xl/workbook.xml", "spreadsheetml.sheet.main"),
                ("xl/styles.xml", "spreadsheetml.styles"),
                ("xl/sharedStrings.xml", "spreadsheetml.sharedStrings")
            }).ToArray());
            file.AddProperties("xl/workbook.xml", title, author);
            file.AddRelationships("xl/_rels/workbook.xml.rels", names.Select(name => ("worksheet", name)).Concat(new[]
            {
                ("styles", "styles.xml"), ("sharedStrings", "sharedStrings.xml")
            }).ToArray());
            file.Add("xl/workbook.xml", WriteWorkbook);
            file.Add("xl/styles.xml", WriteStyles);

            // The sheets register their strings, so these come after them.
            var strings = new List<string>();
            var indexes = new Dictionary<string, int>(StringComparer.Ordinal);
            int GetIndex(string text)
            {
                if (!indexes.TryGetValue(text, out var index))
                {
                    indexes[text] = index = strings.Count;
                    strings.Add(text);
                }
                return index;
            }

            for (var i = 0; i < _sheets.Count; i++)
            {
                var (sheet, isFirst) = (_sheets[i], i == 0);
                file.Add("xl/" + names[i], writer => sheet.Write(writer, isFirst, GetIndex));
            }
            file.Add("xl/sharedStrings.xml", writer => WriteStrings(writer, strings));
            return file.ToArray();
        }

        public static void WriteElement(XmlWriter writer, string name, params (string Name, string Value)[] attributes)
        {
            writer.WriteStartElement(name, Main);
            foreach (var (key, value) in attributes)
                writer.WriteAttributeString(key, value);
            writer.WriteEndElement();
        }

        private void WriteWorkbook(XmlWriter writer)
        {
            writer.WriteStartElement("workbook", Main);
            writer.WriteStartElement("sheets", Main);
            for (var i = 0; i < _sheets.Count; i++)
            {
                writer.WriteStartElement("sheet", Main);
                writer.WriteAttributeString("name", Clean(_sheets[i].Name));
                writer.WriteAttributeString("sheetId", Number(i + 1));
                writer.WriteAttributeString("r", "id", Relations, "rId" + Number(i + 1));
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WriteStrings(XmlWriter writer, List<string> strings)
        {
            writer.WriteStartElement("sst", Main);
            writer.WriteAttributeString("uniqueCount", Number(strings.Count));
            foreach (var text in strings)
            {
                writer.WriteStartElement("si", Main);
                writer.WriteStartElement("t", Main);
                writer.WriteAttributeString("xml", "space", null, "preserve");
                // "_x0041_" is an escape sequence in this format, so its underscore is escaped.
                writer.WriteString(Clean(Regex.Replace(text, "_(?=x[0-9A-Fa-f]{4}_)", "_x005F_")));
                writer.WriteEndElement();
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }

        /// <summary>Writes the formats in the order of <see cref="XlsxStyle"/>.</summary>
        private static void WriteStyles(XmlWriter writer)
        {
            writer.WriteStartElement("styleSheet", Main);
            writer.WriteStartElement("fonts", Main);
            foreach (var isBold in new[] { false, true })
            {
                writer.WriteStartElement("font", Main);
                if (isBold)
                    WriteElement(writer, "b");
                WriteElement(writer, "sz", ("val", "11"));
                WriteElement(writer, "name", ("val", "Calibri"));
                WriteElement(writer, "family", ("val", "2"));
                writer.WriteEndElement();
            }
            writer.WriteEndElement();

            writer.WriteStartElement("fills", Main);
            foreach (var pattern in new[] { "none", "gray125" })
            {
                writer.WriteStartElement("fill", Main);
                WriteElement(writer, "patternFill", ("patternType", pattern));
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteStartElement("borders", Main);
            WriteElement(writer, "border");
            writer.WriteEndElement();

            var normal = new[] { ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0") };
            writer.WriteStartElement("cellStyleXfs", Main);
            WriteElement(writer, "xf", normal);
            writer.WriteEndElement();
            writer.WriteStartElement("cellXfs", Main);
            WriteElement(writer, "xf", normal);
            WriteElement(writer, "xf", ("numFmtId", "0"), ("fontId", "1"), ("fillId", "0"), ("borderId", "0"), ("applyFont", "1"));
            WriteElement(
                writer, "xf", ("numFmtId", "2"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0"), ("applyNumberFormat", "1"));
            WriteElement(writer, "xf", ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0"), ("quotePrefix", "1"));
            writer.WriteEndElement();
            writer.WriteEndElement();
        }
    }
}
