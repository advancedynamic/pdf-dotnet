using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using PdfLib.Layout;
using PdfLib.Rdlc.Expressions;

namespace PdfLib.Rdlc
{
    /// <summary>What to do with a report that is wider than its page.</summary>
    public enum RdlcOverflow
    {
        /// <summary>Continue on extra pages to the right, as RDLC PDF export does.</summary>
        Split,

        /// <summary>Scale the page down until the content fits.</summary>
        ShrinkToFit
    }

    /// <summary>Settings of one rendering.</summary>
    public sealed class RdlcRenderOptions
    {
        /// <summary>Creates options that use the given fonts.</summary>
        public RdlcRenderOptions(FontLibrary fonts) => Fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));

        /// <summary>Fonts for the families the report names, ideally with a fallback.</summary>
        public FontLibrary Fonts { get; }

        /// <summary>Behaviour for content wider than the page.</summary>
        public RdlcOverflow Overflow { get; set; } = RdlcOverflow.Split;

        /// <summary>
        /// Behaviour for values that cannot be evaluated and characters without a glyph. Problems with the report
        /// itself, such as a missing data set or field, always throw.
        /// </summary>
        public RdlcDataErrorHandling DataErrors { get; set; } = RdlcDataErrorHandling.Throw;

        /// <summary>Overrides the page width, in points.</summary>
        public double? PageWidth { get; set; }

        /// <summary>Overrides the page height, in points.</summary>
        public double? PageHeight { get; set; }
    }

    /// <summary>
    /// A loaded report definition. It does not change after loading and can render on several threads at once.
    /// </summary>
    public sealed class RdlcReport
    {
        private readonly ReportDefinition _definition;

        private RdlcReport(ReportDefinition definition) => _definition = definition;

        /// <summary>Names of the data sets the report expects.</summary>
        public IReadOnlyList<string> DataSetNames => _definition.DataSets.Select(d => d.Name).ToList();

        /// <summary>Names of the report parameters.</summary>
        public IReadOnlyList<string> ParameterNames => _definition.Parameters.Select(p => p.Name).ToList();

        /// <summary>
        /// Loads a definition. Unsupported elements and functions are reported here.
        /// </summary>
        /// <param name="rdlc">The RDLC XML.</param>
        /// <param name="name">Name used in error messages, usually the file name.</param>
        /// <param name="functions">Replacements for the functions of the report's code block.</param>
        public static RdlcReport Load(Stream rdlc, string name, RdlcFunctions? functions = null)
        {
            if (rdlc == null) throw new ArgumentNullException(nameof(rdlc));
            return new RdlcReport(Loader.Load(rdlc, name ?? "report.rdlc", functions));
        }

        /// <summary>Renders the report as a PDF.</summary>
        /// <param name="output">Receives the PDF; it is left open.</param>
        /// <param name="dataSources">For each data set name a DataTable, or an IEnumerable of objects or dictionaries.</param>
        /// <param name="parameters">Parameter values by name.</param>
        /// <param name="options">Fonts and page settings.</param>
        public RdlcRenderResult Render(Stream output, IReadOnlyDictionary<string, object> dataSources,
            IReadOnlyDictionary<string, object?>? parameters, RdlcRenderOptions options)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (dataSources == null) throw new ArgumentNullException(nameof(dataSources));
            if (options == null) throw new ArgumentNullException(nameof(options));
            try
            {
                return Write(output, dataSources, parameters, options);
            }
            catch (System.Exception ex) when (ex is not RdlcException)
            {
                throw new RdlcException(_definition.Name, "Report", ex.Message, ex);
            }
        }

        private RdlcRenderResult Write(Stream output, IReadOnlyDictionary<string, object> dataSources,
            IReadOnlyDictionary<string, object?>? parameters, RdlcRenderOptions options)
        {
            var report = _definition;
            var session = CreateSession(parameters, options.DataErrors == RdlcDataErrorHandling.Mark);
            foreach (var set in report.DataSets)
            {
                var source = dataSources.FirstOrDefault(d => string.Equals(d.Key, set.Name, StringComparison.OrdinalIgnoreCase)).Value;
                if (source != null) session.DataSets[set.Name] = Read(set, source, session);
            }

            var layouter = new Layouter(report, options.Fonts);
            // Fields used outside a data region refer to the only data set, if there is just one.
            var global = new Context(session, session.DataSets.Count == 1
                ? Functions.DataSetScope(session, session.DataSets.Keys.First())
                : null);
            var body = layouter.Container(report.Body.Items, 0, report.Body.Height, global);

            double pageWidth = options.PageWidth ?? report.PageWidth;
            double pageHeight = options.PageHeight ?? report.PageHeight;
            double usableWidth = pageWidth - report.Left - report.Right;
            double contentWidth = body.Elements.Count == 0 ? 0 : body.Elements.Max(e => e.X + e.Width);
            foreach (var item in (report.Header?.Items ?? Enumerable.Empty<Item>()).Concat(report.Footer?.Items ?? Enumerable.Empty<Item>()))
                contentWidth = Math.Max(contentWidth, item.Left + item.Width);

            double scale = 1;
            if (options.Overflow == RdlcOverflow.ShrinkToFit && contentWidth > usableWidth && usableWidth > 0)
                scale = usableWidth / contentWidth;
            usableWidth /= scale;
            double usableHeight = (pageHeight - report.Top - report.Bottom) / scale;
            double headerHeight = report.Header?.Height ?? 0, footerHeight = report.Footer?.Height ?? 0;
            double bodyHeight = usableHeight - headerHeight - footerHeight;
            if (usableWidth < 36 || bodyHeight < 36)
                throw new RdlcException(report.Name, "Page", "Margins, header and footer leave no room for the body.");

            var rows = Paginator.Rows(body, bodyHeight);
            var columns = Paginator.Columns(contentWidth, body.Elements, usableWidth, body.Sides);
            var lastSide = Paginator.Side(body.Sides, columns[columns.Count - 1], usableWidth);
            if (contentWidth - columns[columns.Count - 1] > usableWidth - (lastSide == null ? 0 : lastSide.Right - lastSide.Left) + 0.5)
                throw new RdlcException(report.Name, "Body", "The content needs more than " + columns.Count +
                    " pages across. Use RdlcOverflow.ShrinkToFit or a wider page.");
            var pages = new List<(Paginator.Slice Slice, double Left, double Right)>();
            foreach (var slice in rows)
            {
                var onSlice = new List<(Paginator.Slice, double, double)>();
                for (int i = 0; i < columns.Count; i++)
                {
                    double left = columns[i];
                    var side = Paginator.Side(body.Sides, left, usableWidth);
                    double right = i + 1 < columns.Count ? columns[i + 1] : left + usableWidth - (side == null ? 0 : side.Right - side.Left);
                    if (slice.Elements.Any(e => e.X < right - 0.5 && e.X + e.Width > left + 0.5))
                        onSlice.Add((slice, left, right));
                }

                if (onSlice.Count == 0) onSlice.Add((slice, 0, usableWidth));
                pages.AddRange(onSlice);
            }

            session.TotalPages = pages.Count;
            using (var document = new PdfDocumentStream(output, options.Fonts))
            {
                document.Title = Path.GetFileNameWithoutExtension(report.Name);
                for (int i = 0; i < pages.Count; i++)
                {
                    var (slice, left, right) = pages[i];
                    session.PageNumber = i + 1;
                    var canvas = document.NewPage(pageWidth, pageHeight);
                    if (scale < 1) canvas.BeginScale(scale);
                    double x = report.Left / scale, y = report.Top / scale;
                    bool first = i == 0, last = i == pages.Count - 1;

                    DrawBand(layouter, canvas, report.Header, global, x, y, left, right, first, last);

                    double top = y + headerHeight;
                    var side = Paginator.Side(body.Sides, left, usableWidth);
                    double shift = side == null ? 0 : side.Right - side.Left;
                    if (side != null)
                    {
                        // The row header cells of this page's rows, to the left of the continued columns.
                        canvas.BeginClip(x - 1, top - 1, shift + 1, bodyHeight + 2);
                        double at = top;
                        foreach (var region in slice.Repeats)
                        {
                            foreach (var e in region.Header)
                                if (side.Header.Contains(e)) e.Draw(canvas, x - side.Left, at - region.HeaderTop);
                            at += region.HeaderBottom - region.HeaderTop;
                        }

                        var shown = new HashSet<Element>(side.Header);
                        foreach (var e in slice.Elements)
                            if (shown.Contains(e)) e.Draw(canvas, x - side.Left, at - slice.Top);
                        canvas.EndClip();
                    }

                    double bodyX = x + shift;
                    canvas.BeginClip(bodyX - (side == null ? 1 : 0), top - 1, right - left + 2, bodyHeight + 2);
                    double offset = top;
                    foreach (var region in slice.Repeats)
                    {
                        foreach (var e in region.Header)
                            if (e.X < right && e.X + e.Width >= left) e.Draw(canvas, bodyX - left, offset - region.HeaderTop);
                        offset += region.HeaderBottom - region.HeaderTop;
                    }

                    canvas.BeginClip(bodyX - (side == null ? 1 : 0), offset - (slice.Repeats.Count == 0 ? 1 : 0), right - left + 2,
                        slice.Bottom - slice.Top + (slice.Repeats.Count == 0 ? 2 : 1));
                    foreach (var e in slice.Elements)
                        if (e.X < right - 0.01 && e.X + e.Width >= left) e.Draw(canvas, bodyX - left, offset - slice.Top);
                    canvas.EndClip();
                    canvas.EndClip();

                    // The footer sits at the bottom of the page.
                    DrawBand(layouter, canvas, report.Footer, global, x, y + usableHeight - footerHeight, left, right, first, last);
                    if (scale < 1) canvas.EndClip();
                }
            }

            return new RdlcRenderResult(pages.Count, session.Warnings, session.WarningCount);
        }

        private static void DrawBand(Layouter layouter, PdfPageCanvas canvas, Band? band, Context context,
            double x, double y, double left, double right, bool first, bool last)
        {
            if (band == null || first && !band.OnFirstPage || last && !first && !band.OnLastPage) return;
            var fragment = layouter.Container(band.Items, 0, band.Height, context);
            canvas.BeginClip(x - 1, y - 1, right - left + 2, band.Height + 2);
            foreach (var e in fragment.Elements)
                if (e.X < right && e.X + e.Width >= left) e.Draw(canvas, x - left, y);
            canvas.EndClip();
        }

        private Session CreateSession(IReadOnlyDictionary<string, object?>? parameters, bool mark)
        {
            var report = _definition;
            var culture = CultureInfo.GetCultureInfo("en-US");
            var bootstrap = new Session(report.Name, culture) { Mark = mark };
            var supplied = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            if (parameters != null)
                foreach (var p in parameters) supplied[p.Key] = p.Value;
            var unknown = supplied.Keys.FirstOrDefault(k => !report.Parameters.Any(p => p.Name.Equals(k, StringComparison.OrdinalIgnoreCase)));
            if (unknown != null) throw new RdlcException(report.Name, "Parameter " + unknown, "The report has no such parameter.");

            // The report language may itself refer to a parameter.
            foreach (var p in supplied) bootstrap.Parameters[p.Key] = p.Value;
            if (report.Language != null)
            {
                var name = Values.Text(report.Language.Evaluate(new Context(bootstrap, null)), culture);
                if (name.Length > 0 && name != "#Error") culture = CultureInfo.GetCultureInfo(name);
            }

            var session = new Session(report.Name, culture) { Mark = mark };
            foreach (var p in report.Parameters)
            {
                object? value;
                if (!supplied.TryGetValue(p.Name, out value))
                {
                    if (p.Defaults.Count > 0)
                        value = p.Defaults[0].Evaluate(new Context(session, null));
                    else if (!p.Nullable)
                        throw new RdlcException(report.Name, "Parameter " + p.Name, "No value was supplied.");
                }

                if (value is string text && p.DataType != "String")
                {
                    value = p.DataType switch
                    {
                        "DateTime" => Values.Date(text, culture),
                        "Integer" => int.Parse(text, culture),
                        "Float" => double.Parse(text, culture),
                        "Boolean" => bool.Parse(text),
                        _ => text
                    };
                }

                session.Parameters[p.Name] = value;
            }

            return session;
        }

        private static DataRows Read(DataSetDef set, object source, Session session)
        {
            var fields = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var rows = new List<object?[]>();
            int count = set.Fields.Count;

            if (source is DataTable table)
            {
                var columns = set.Fields.Select(f => f.Column == null ? -1 : table.Columns.IndexOf(f.Column)).ToArray();
                for (int i = 0; i < count; i++)
                    if (columns[i] >= 0 || set.Fields[i].Calculated != null) fields[set.Fields[i].Name] = i;
                foreach (DataRow row in table.Rows)
                {
                    var values = new object?[count];
                    for (int i = 0; i < count; i++)
                        if (columns[i] >= 0 && !row.IsNull(columns[i])) values[i] = row[columns[i]];
                    rows.Add(values);
                }
            }
            else if (source is IEnumerable sequence)
            {
                var properties = new Dictionary<Type, PropertyInfo?[]>();
                var seen = new bool[count];
                foreach (var item in sequence)
                {
                    var values = new object?[count];
                    if (item is IDictionary<string, object?> map)
                    {
                        for (int i = 0; i < count; i++)
                        {
                            if (set.Fields[i].Column is { } column && map.TryGetValue(column, out var v))
                            {
                                values[i] = v is DBNull ? null : v;
                                seen[i] = true;
                            }
                        }
                    }
                    else if (item != null)
                    {
                        if (!properties.TryGetValue(item.GetType(), out var found))
                        {
                            properties[item.GetType()] = found = set.Fields
                                .Select(f => f.Column == null ? null : item.GetType().GetProperty(f.Column,
                                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase))
                                .ToArray();
                        }

                        for (int i = 0; i < count; i++)
                        {
                            if (found[i] == null) continue;
                            values[i] = found[i]!.GetValue(item);
                            seen[i] = true;
                        }
                    }

                    rows.Add(values);
                }

                for (int i = 0; i < count; i++)
                    if (seen[i] || rows.Count == 0 || set.Fields[i].Calculated != null) fields[set.Fields[i].Name] = i;
            }
            else
            {
                throw new ArgumentException("Data set '" + set.Name + "' needs a DataTable or an IEnumerable.");
            }

            var data = new DataRows(set.Name, fields, rows);
            var all = new Scope(data, rows, set.Name, null);
            for (int r = 0; r < rows.Count; r++)
            {
                for (int i = 0; i < count; i++)
                    if (set.Fields[i].Calculated is { } calculated)
                        rows[r][i] = calculated.Evaluate(new Context(session, all, r));
            }

            var filtered = Layouter.Filter(rows, set.Filters, all, session);
            return ReferenceEquals(filtered, rows) ? data : new DataRows(set.Name, fields, filtered) { SourceRows = rows };
        }
    }
}
