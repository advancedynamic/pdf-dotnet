using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using PdfLib.Exception;
using PdfLib.Html;

namespace PdfLib.Conversion
{
    /// <summary>
    /// Reads the values of the sheets in an XLSX file. Only cells with content are stored, so a far cell costs nothing.
    /// </summary>
    internal sealed class XlsxReader
    {
        private const int MaxRow = 1_048_576;
        private const int MaxColumn = 16_384;

        /// <summary>The day 9999-12-31.</summary>
        private const int LastDay = 2_958_465;

        private static readonly Regex Reference = new Regex(
            @"^\$?([A-Z]{1,3})\$?([1-9][0-9]{0,6})\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Quoted text, escapes, spaces, colors and currencies in a number format.</summary>
        private static readonly Regex FormatText = new Regex(
            @"""[^""]*""|\\.|_.|\*.|\[(?!h+\]|m+\]|s+\])[^\]]*\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private readonly OfficeFileReader _file;
        private readonly OfficeLimits _limits;
        private readonly string _part;
        private List<string>? _sharedStrings;

        /// <summary>Formats by style index, with the number of decimal places of percentages.</summary>
        private List<(Kind Kind, int Decimals)>? _formats;

        private bool _uses1904;
        private int _cells;
        private long _textLength;

        public XlsxReader(OfficeFileReader file, OfficeLimits limits)
        {
            _file = file;
            _limits = limits;
            _part = file.FindTarget("", "officeDocument") ?? "xl/workbook.xml";
        }

        private enum Kind
        {
            Number,
            Date,
            Time,
            DateTime,
            Percent
        }

        /// <summary>Reads sheets in the order of the workbook.</summary>
        /// <param name="numbers">Sheets to read, starting at 1, or null for all.</param>
        public List<Sheet> Read(IReadOnlyCollection<int>? numbers)
        {
            var workbook = _file.GetDocument(_part) ?? throw new ConversionException("Invalid XLSX file: missing workbook.xml");
            _uses1904 = workbook.Descendants().Where(node => node.Name.LocalName == "workbookPr")
                .Select(node => (string?)node.Attribute("date1904")).LastOrDefault() is string value && (value == "1" || value == "true");

            var sheets = new List<Sheet>();
            var number = 0;
            foreach (var node in workbook.Descendants().Where(node => node.Name.LocalName == "sheet"))
            {
                number++;
                if (numbers != null && !numbers.Contains(number))
                    continue;
                // Chart sheets have no cells.
                var name = (string?)node.Attribute("name") ?? "";
                if (GetSheetPart(node, name, number) is string part)
                    sheets.Add(new Sheet(name, ReadSheet(part)));
            }

            return sheets;
        }

        /// <summary>Gets the path of a sheet. Only its relationship tells which file it is.</summary>
        private string? GetSheetPart(XElement sheet, string name, int number)
        {
            var id = (string?)sheet.Attribute(OfficeFileReader.Relationships + "id") ?? "";
            if (id.Length == 0)
                return OfficeFileReader.GetSibling(_part, "worksheets/sheet" + number.ToString(CultureInfo.InvariantCulture) + ".xml");
            if (!_file.GetRelationships(_part).TryGetValue(id, out var relationship) || !_file.Has(relationship.Target))
                throw new ConversionException("Sheet not found in the file: " + StyleSheet.Shorten(TextRun.Clean(name), 100));

            return relationship.Type == "worksheet" || relationship.Type.Length == 0 ? relationship.Target : null;
        }

        private SortedDictionary<int, Dictionary<int, Cell>> ReadSheet(string part)
        {
            var rows = new SortedDictionary<int, Dictionary<int, Cell>>();
            var (row, column) = (0, 0);
            var (type, style, element) = ("", "", "");
            var (value, formula, inline) = (new StringBuilder(), new StringBuilder(), new StringBuilder());
            var (isInCell, isPhonetic) = (false, false);

            foreach (var reader in _file.Stream(part))
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    var reference = reader.GetAttribute("r") ?? "";
                    switch (reader.LocalName)
                    {
                        case "row":
                            row = reference.Length == 0 ? row + 1 : ParseRow(reference);
                            column = 0;
                            break;
                        case "c":
                            if (reference.Length == 0)
                                column++;
                            else
                                (column, row) = ParseReference(reference);
                            row = Math.Max(row, 1);
                            if (column > MaxColumn || row > MaxRow)
                                throw new ConversionException("Invalid cell position in " + part);
                            type = reader.GetAttribute("t") ?? "n";
                            style = reader.GetAttribute("s") ?? "";
                            element = "";
                            value.Clear();
                            formula.Clear();
                            inline.Clear();
                            isInCell = !reader.IsEmptyElement;
                            break;
                        case "v":
                        case "f":
                        case "t":
                            element = isInCell && !isPhonetic && !reader.IsEmptyElement ? reader.LocalName : "";
                            break;
                        case "rPh":
                            isPhonetic = !reader.IsEmptyElement;
                            break;
                    }
                }
                else if (reader.NodeType == XmlNodeType.EndElement)
                {
                    element = "";
                    if (reader.LocalName == "rPh")
                    {
                        isPhonetic = false;
                    }
                    else if (reader.LocalName == "c" && isInCell)
                    {
                        isInCell = false;
                        var cell = CreateCell(type, style, value.ToString(), formula.ToString(), inline.ToString());
                        if (cell.Text.Length == 0)
                            continue;
                        if (!rows.TryGetValue(row, out var cells))
                            rows[row] = cells = new Dictionary<int, Cell>();
                        cells[column] = cell;
                        Count(cell.Text);
                    }
                }
                else if (element.Length > 0 && IsText(reader.NodeType))
                {
                    (element == "v" ? value : element == "f" ? formula : inline).Append(reader.Value);
                }
            }

            return rows;
        }

        private Cell CreateCell(string type, string style, string value, string formula, string inline)
        {
            var isNumber = false;
            string text;
            switch (type)
            {
                case "s":
                    _sharedStrings ??= ReadSharedStrings();
                    var index = Css.ParseInteger(value);
                    text = index >= 0 && index < _sharedStrings.Count ? _sharedStrings[index] : "";
                    break;
                case "b":
                    var flag = Css.Trim(value);
                    text = value.Length == 0 ? "" : flag == "1" || flag == "true" ? "TRUE" : "FALSE";
                    break;
                case "inlineStr":
                    text = inline;
                    break;
                case "str":
                case "e":
                case "d":
                    text = value;
                    break;
                default:
                    isNumber = Css.IsNumber(value);
                    text = isNumber ? FormatNumber(Css.Trim(value), style) : value;
                    break;
            }

            // A formula that was never calculated is shown itself.
            return new Cell(text.Length == 0 && formula.Length > 0 ? "=" + formula : text, isNumber);
        }

        private List<string> ReadSharedStrings()
        {
            var strings = new List<string>();
            var text = new StringBuilder();
            var (isInText, isPhonetic) = (false, false);
            var part = _file.FindTarget(_part, "sharedStrings") ?? OfficeFileReader.GetSibling(_part, "sharedStrings.xml");
            foreach (var reader in _file.Stream(part))
            {
                var isStart = reader.NodeType == XmlNodeType.Element;
                if (!isStart && reader.NodeType != XmlNodeType.EndElement)
                {
                    if (isInText && IsText(reader.NodeType))
                        text.Append(reader.Value);
                    continue;
                }

                var hasContent = isStart && !reader.IsEmptyElement;
                switch (reader.LocalName)
                {
                    case "si":
                        if (!hasContent)
                            strings.Add(isStart ? "" : text.ToString());
                        if (strings.Count > _limits.MaxXmlNodes)
                            throw new ConversionException("The file has too many texts, see OfficeLimits");
                        text.Clear();
                        break;
                    case "t":
                        isInText = hasContent && !isPhonetic;
                        break;
                    case "rPh":
                        isPhonetic = hasContent;
                        break;
                }
            }

            return strings;
        }

        /// <summary>
        /// Shows a number like a spreadsheet does, for dates, times and percentages. Other formats are not applied.
        /// </summary>
        private string FormatNumber(string value, string style)
        {
            _formats ??= ReadFormats();
            var number = Css.ParseNumber(value);
            var index = style.Length == 0 ? -1 : Css.ParseInteger(style);
            var (kind, decimals) = index >= 0 && index < _formats.Count ? _formats[index] : (Kind.Number, 0);

            if (kind == Kind.Percent)
                return FormatDecimals(number * 100, decimals) + "%";
            if (kind != Kind.Number && number >= 0 && number <= LastDay + 1 && FormatDate(number, kind) is string date)
                return date;

            // Binary fractions like 0.30000000000000004 are written in full.
            return value.All(c => (c >= '0' && c <= '9') || c == '-') ? value : number.ToString("G15", CultureInfo.InvariantCulture);
        }

        private static string FormatDecimals(double number, int decimals)
        {
            var format = "F" + decimals.ToString(CultureInfo.InvariantCulture);
            if (!(Math.Abs(number) < 1e15))
                return number.ToString(format, CultureInfo.InvariantCulture);

            // With the 15 digits that a spreadsheet keeps, 1.005 is rounded to 1.01. A cast keeps more of them since .NET 11.
            var value = decimal.Parse(number.ToString("G15", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
            var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
            return (rounded == 0 ? 0m : rounded).ToString(format, CultureInfo.InvariantCulture);
        }

        private string? FormatDate(double number, Kind kind)
        {
            var days = (int)Math.Floor(number);
            var seconds = (int)Math.Round((number - days) * 86400, MidpointRounding.AwayFromZero);
            if (seconds == 86400)
            {
                days++;
                seconds = 0;
            }
            var time = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", seconds / 3600, seconds / 60 % 60) +
                (seconds % 60 > 0 ? string.Format(CultureInfo.InvariantCulture, ":{0:00}", seconds % 60) : "");
            if (kind == Kind.Time && days == 0)
                return time;

            // Excel counts a day that did not exist, 1900-02-29.
            days += _uses1904 ? 1462 : days < 60 ? 1 : 0;
            if (days > LastDay)
                return null;
            var date = new DateTime(1899, 12, 30).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return kind == Kind.Date && seconds == 0 ? date : date + " " + time;
        }

        private List<(Kind, int)> ReadFormats()
        {
            var document = _file.GetDocument(_file.FindTarget(_part, "styles") ?? OfficeFileReader.GetSibling(_part, "styles.xml"));
            var nodes = document?.Descendants() ?? Enumerable.Empty<XElement>();
            var custom = new Dictionary<int, (Kind, int)>();
            foreach (var node in nodes.Where(node => node.Name.LocalName == "numFmt"))
                custom[Css.ParseInteger((string?)node.Attribute("numFmtId"))] = ClassifyFormat((string?)node.Attribute("formatCode") ?? "");

            var formats = new List<(Kind, int)>();
            var styles = nodes.FirstOrDefault(node => node.Name.LocalName == "cellXfs")?.Elements() ?? Enumerable.Empty<XElement>();
            foreach (var node in styles.Where(node => node.Name.LocalName == "xf"))
            {
                var id = Css.ParseInteger((string?)node.Attribute("numFmtId"));
                formats.Add(
                    id == 9 ? (Kind.Percent, 0)
                    : id == 10 ? (Kind.Percent, 2)
                    : id >= 14 && id <= 17 ? (Kind.Date, 0)
                    : id == 22 ? (Kind.DateTime, 0)
                    : (id >= 18 && id <= 21) || (id >= 45 && id <= 47) ? (Kind.Time, 0)
                    : custom.TryGetValue(id, out var format) ? format : (Kind.Number, 0));
            }

            return formats;
        }

        private static (Kind, int) ClassifyFormat(string code)
        {
            // Excel allows 255 characters.
            if (code.Length > 1000)
                return (Kind.Number, 0);
            // Only the first section counts.
            code = FormatText.Replace(code, "").ToLowerInvariant().Split(';')[0];
            if (code.Contains("general"))
                return (Kind.Number, 0);

            var hasTime = code.IndexOfAny(new[] { 'h', 's' }) >= 0;
            var hasDate = code.IndexOfAny(new[] { 'y', 'd' }) >= 0 || (code.Contains("m") && !hasTime && !code.Contains(":"));
            if (hasDate || hasTime)
                return (hasDate && hasTime ? Kind.DateTime : hasDate ? Kind.Date : Kind.Time, 0);
            if (code.Contains("%"))
                return (Kind.Percent, Math.Min(10, Regex.Match(code, @"\.([0#?]+)").Groups[1].Length));

            return (Kind.Number, 0);
        }

        private void Count(string text)
        {
            _textLength += text.Length;
            if (++_cells > _limits.MaxCells)
                throw new ConversionException("The workbook has more than " + _limits.MaxCells + " cells");
            if (_textLength > _limits.MaxTextLength)
                throw new ConversionException("The workbook has too much text, see OfficeLimits");
        }

        private static (int Column, int Row) ParseReference(string reference)
        {
            var match = Reference.Match(reference);
            if (!match.Success)
                throw new ConversionException("Invalid cell reference: " + StyleSheet.Shorten(TextRun.Clean(reference), 50));

            var column = match.Groups[1].Value.ToUpperInvariant().Aggregate(0, (sum, letter) => sum * 26 + letter - 'A' + 1);
            return (column, int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
        }

        private static int ParseRow(string value)
        {
            if (value.Length > 7 || value[0] == '0' || !value.All(c => c >= '0' && c <= '9') || Css.ParseInteger(value) > MaxRow)
                throw new ConversionException("Invalid row number: " + StyleSheet.Shorten(TextRun.Clean(value), 50));
            return Css.ParseInteger(value);
        }

        private static bool IsText(XmlNodeType type) => type == XmlNodeType.Text || type == XmlNodeType.CDATA ||
            type == XmlNodeType.SignificantWhitespace || type == XmlNodeType.Whitespace;

        /// <summary>The cells of a sheet by row and column, starting at 1.</summary>
        internal sealed class Sheet
        {
            public Sheet(string name, SortedDictionary<int, Dictionary<int, Cell>> rows)
            {
                Name = name;
                Rows = rows;
            }

            public string Name { get; }

            public SortedDictionary<int, Dictionary<int, Cell>> Rows { get; }
        }

        internal readonly struct Cell
        {
            public Cell(string text, bool isNumber)
            {
                Text = text;
                IsNumber = isNumber;
            }

            public string Text { get; }

            public bool IsNumber { get; }
        }
    }
}
