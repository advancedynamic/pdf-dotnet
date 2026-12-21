using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Rdlc.Expressions;

namespace PdfLib.Rdlc
{
    internal sealed partial class Layouter
    {
        private const int MaxInstances = 200_000;

        /// <summary>One generated row or column.</summary>
        private sealed class Track
        {
            public int Leaf;
            public Scope? Scope;
            public bool Repeat, KeepWithNext, KeepWithPrevious;
        }

        /// <summary>A header cell of a group or static member, spanning the tracks it produced.</summary>
        private sealed class Heading
        {
            public Item? Item;
            public Scope? Scope;
            public int First, Count;
            public double Offset, Size;
        }

        private sealed class Axis
        {
            public readonly List<Track> Tracks = new List<Track>();
            public readonly List<Heading> Headings = new List<Heading>();
            public double HeaderSize;

            /// <summary>Track ranges that should stay on one page.</summary>
            public readonly List<(int First, int Count)> Together = new List<(int, int)>();
        }

        private sealed class PlacedCell
        {
            public int Row, RowSpan;
            public double X, Width;
            public Fragment Fragment = null!;
            public Item Item = null!;
            public Context Context = null!;
        }

        private Fragment Tablix(TablixItem tablix, Context outer)
        {
            var session = outer.Session;
            Scope? root = outer.Scope;
            if (root == null && tablix.DataSetName == null && session.DataSets.Count == 1)
                root = Functions.DataSetScope(session, session.DataSets.Keys.First());
            if (tablix.DataSetName != null && (root == null || !string.Equals(root.Data.Name, tablix.DataSetName, StringComparison.OrdinalIgnoreCase)))
            {
                if (!session.DataSets.TryGetValue(tablix.DataSetName, out var data))
                    throw new RdlcException(_report.Name, "Tablix " + tablix.Name, "No data was supplied for data set '" + tablix.DataSetName + "'.");
                root = new Scope(data, data.Rows, data.Name, null);
            }

            if (root != null && (tablix.Filters.Count > 0 || tablix.Sort.Count > 0))
            {
                var rows = Filter(root.Rows, tablix.Filters, root, session);
                rows = Sort(rows.Select(r => new Scope(root.Data, new List<object?[]> { r }, root.Name, null)).ToList(), tablix.Sort, session)
                    .Select(s => s.Rows[0]).ToList();
                root = new Scope(root.Data, rows, root.Name, null);
            }

            if (root != null && root.Rows.Count == 0 && tablix.NoRowsMessage != null)
            {
                var box = new TextboxItem { Name = tablix.Name, Style = tablix.Style, CanGrow = true };
                var paragraph = new Paragraph();
                paragraph.Runs.Add(new Run { Value = tablix.NoRowsMessage });
                box.Paragraphs.Add(paragraph);
                return Textbox(box, tablix.Width, tablix.Height, new Context(session, root));
            }

            var rowAxis = new Axis();
            var columnAxis = new Axis();
            Expand(tablix, tablix.RowMembers, root, session, rowAxis, 0, false);
            Expand(tablix, tablix.ColumnMembers, root, session, columnAxis, 0, false);

            // Column header levels become rows above the body.
            var levels = new SortedSet<double> { 0, columnAxis.HeaderSize };
            foreach (var h in columnAxis.Headings)
            {
                levels.Add(h.Offset);
                levels.Add(h.Offset + h.Size);
            }

            var edges = levels.ToList();
            int headerRows = columnAxis.HeaderSize > 0 ? edges.Count - 1 : 0;
            int rowCount = headerRows + rowAxis.Tracks.Count;

            var x = new double[columnAxis.Tracks.Count + 1];
            x[0] = rowAxis.HeaderSize;
            for (int i = 0; i < columnAxis.Tracks.Count; i++)
                x[i + 1] = x[i] + tablix.Columns[columnAxis.Tracks[i].Leaf];

            var heights = new double[rowCount];
            for (int i = 0; i < headerRows; i++) heights[i] = edges[i + 1] - edges[i];
            for (int i = 0; i < rowAxis.Tracks.Count; i++) heights[headerRows + i] = tablix.RowHeights[rowAxis.Tracks[i].Leaf];

            var cells = new List<PlacedCell>();
            void Place(Item? item, Context context, int row, int rowSpan, double left, double width)
            {
                if (item == null || rowSpan <= 0 || width <= 0) return;
                if (IsHidden(item.Hidden, item.HiddenByToggle, context)) return;
                cells.Add(new PlacedCell { Item = item, Context = context, Row = row, RowSpan = rowSpan, X = left, Width = width });
                if (cells.Count > MaxInstances)
                    throw new RdlcException(_report.Name, "Tablix " + tablix.Name, "The tablix is too large.");
            }

            var corner = new Context(session, root);
            foreach (var c in tablix.Corner)
            {
                // Corner columns and rows follow the header sizes of the two hierarchies.
                var across = HeaderEdges(rowAxis);
                if (c.Column >= across.Count - 1 || c.Row >= headerRows) continue;
                double left = across[c.Column];
                double right = across[Math.Min(across.Count - 1, c.Column + c.ColSpan)];
                Place(c.Content, corner, c.Row, Math.Min(c.RowSpan, headerRows - c.Row), left, right - left);
            }

            foreach (var h in columnAxis.Headings)
            {
                int first = edges.IndexOf(h.Offset), last = edges.IndexOf(h.Offset + h.Size);
                Place(h.Item, new Context(session, h.Scope), first, last - first, x[h.First], x[h.First + h.Count] - x[h.First]);
            }

            foreach (var h in rowAxis.Headings)
                Place(h.Item, new Context(session, h.Scope), headerRows + h.First, h.Count, h.Offset, h.Size);

            for (int r = 0; r < rowAxis.Tracks.Count; r++)
            {
                var row = rowAxis.Tracks[r];
                for (int c = 0; c < columnAxis.Tracks.Count; c++)
                {
                    var column = columnAxis.Tracks[c];
                    var cell = tablix.Rows[row.Leaf][column.Leaf];
                    if (cell.Content == null) continue;
                    int lastColumn = c + 1;
                    while (lastColumn < columnAxis.Tracks.Count && columnAxis.Tracks[lastColumn].Leaf > column.Leaf &&
                           columnAxis.Tracks[lastColumn].Leaf < column.Leaf + cell.ColSpan)
                        lastColumn++;
                    int lastRow = r + 1;
                    while (lastRow < rowAxis.Tracks.Count && rowAxis.Tracks[lastRow].Leaf > row.Leaf &&
                           rowAxis.Tracks[lastRow].Leaf < row.Leaf + cell.RowSpan)
                        lastRow++;
                    var context = new Context(session, Intersect(row.Scope, column.Scope)) { ColumnScope = column.Scope, RowScope = row.Scope };
                    Place(cell.Content, context, headerRows + r, lastRow - r, x[c], x[lastColumn] - x[c]);
                }
            }

            // Measure; single row cells set the row heights, spanning cells then stretch their last row.
            var shrink = Enumerable.Repeat(true, rowCount).ToArray();
            var natural = new double[rowCount];
            foreach (var cell in cells)
            {
                double declared = 0;
                for (int i = 0; i < cell.RowSpan; i++) declared += heights[cell.Row + i];
                bool canShrink = cell.Item is TextboxItem { CanShrink: true };
                cell.Fragment = Arrange(cell.Item, cell.Width, canShrink ? 0 : declared, cell.Context);
                if (cell.RowSpan == 1)
                {
                    natural[cell.Row] = Math.Max(natural[cell.Row], cell.Fragment.Height);
                    shrink[cell.Row] &= canShrink;
                }
            }

            for (int i = 0; i < rowCount; i++)
            {
                if (natural[i] > heights[i] || shrink[i] && natural[i] > 0) heights[i] = natural[i];
            }

            foreach (var cell in cells.Where(c => c.RowSpan > 1).OrderBy(c => c.Row + c.RowSpan))
            {
                double total = 0;
                for (int i = 0; i < cell.RowSpan; i++) total += heights[cell.Row + i];
                if (cell.Fragment.Height > total) heights[cell.Row + cell.RowSpan - 1] += cell.Fragment.Height - total;
            }

            var y = new double[rowCount + 1];
            for (int i = 0; i < rowCount; i++) y[i + 1] = y[i] + heights[i];

            var table = new Fragment { Width = x[x.Length - 1], Height = y[rowCount] };
            // Each block of repeated rows applies to the group it belongs to; column headers to the whole tablix.
            var repeated = new List<(int Row, Scope? Owner)>();
            if (tablix.RepeatColumnHeaders)
                for (int i = 0; i < headerRows; i++) repeated.Add((i, root));
            for (int i = 0; i < rowAxis.Tracks.Count; i++)
                if (rowAxis.Tracks[i].Repeat) repeated.Add((headerRows + i, rowAxis.Tracks[i].Scope));

            var regionOfRow = new Dictionary<int, RepeatRegion>();
            for (int i = 0; i < repeated.Count;)
            {
                int end = i + 1;
                while (end < repeated.Count && repeated[end].Row == repeated[end - 1].Row + 1 &&
                       ReferenceEquals(repeated[end].Owner, repeated[i].Owner))
                    end++;
                int first = repeated[i].Row, last = repeated[end - 1].Row;
                var owner = repeated[i].Owner;
                int bottom = rowCount;
                if (!ReferenceEquals(owner, root))
                {
                    bottom = last + 1;
                    while (bottom < rowCount && Within(rowAxis.Tracks[bottom - headerRows].Scope, owner)) bottom++;
                }

                var region = new RepeatRegion { Top = y[first], Bottom = y[bottom], HeaderTop = y[first], HeaderBottom = y[last + 1] };
                for (int r = first; r <= last; r++) regionOfRow[r] = region;
                table.Repeats.Add(region);
                i = end;
            }

            var side = tablix.RepeatRowHeaders && rowAxis.HeaderSize > 0
                ? new SideRegion { Left = 0, Right = rowAxis.HeaderSize, End = x[x.Length - 1] }
                : null;
            if (side != null) table.Sides.Add(side);

            foreach (var cell in cells)
            {
                if (side != null && cell.X + cell.Width <= side.Right + 0.01)
                    side.Header.AddRange(cell.Fragment.Elements);
                double height = y[cell.Row + cell.RowSpan] - y[cell.Row];
                Stretch(cell.Fragment, cell.Item, cell.Width, height);
                if (regionOfRow.TryGetValue(cell.Row, out var region))
                    region.Header.AddRange(cell.Fragment.Elements);
                cell.Fragment.Keep.Clear();
                table.Append(cell.Fragment, cell.X, y[cell.Row]);
            }

            foreach (var (first, count) in rowAxis.Together)
                table.Keep.Add((y[headerRows + first], y[headerRows + first + count]));

            // Rows stay whole, together with the header rows that must accompany them.
            for (int i = 0; i < rowCount; i++)
            {
                int end = i + 1;
                while (end < rowCount && KeepsNext(rowAxis, end - 1 - headerRows)) end++;
                table.Keep.Add((y[i], y[end]));
            }

            return table;
        }

        private static bool Within(Scope? scope, Scope? owner)
        {
            for (; scope != null; scope = scope.Parent)
                if (ReferenceEquals(scope, owner)) return true;
            return false;
        }

        private static bool KeepsNext(Axis rows, int index)
        {
            // Column header rows stay with the first body row.
            if (index < 0) return true;
            return rows.Tracks[index].KeepWithNext || index + 1 < rows.Tracks.Count && rows.Tracks[index + 1].KeepWithPrevious;
        }

        /// <summary>Gives an already measured cell its final height.</summary>
        private static void Stretch(Fragment fragment, Item item, double width, double height)
        {
            if (item is TextboxItem || item is RectangleItem || item is ImageItem)
            {
                double old = fragment.Height;
                foreach (var e in fragment.Elements)
                {
                    if (e is TextElement or Fill && e.Y == 0 && Math.Abs(e.Height - old) < 0.01) e.Height = height;
                    else if (e is Stroke && e.Width == 0 && e.Y == 0 && Math.Abs(e.Height - old) < 0.01) e.Height = height;
                    else if (e is Stroke && e.Height == 0 && Math.Abs(e.Y - old) < 0.01) e.Y = height;
                }

                fragment.Height = height;
            }
        }

        private static List<double> HeaderEdges(Axis axis)
        {
            var edges = new SortedSet<double> { 0, axis.HeaderSize };
            foreach (var h in axis.Headings)
            {
                edges.Add(h.Offset);
                edges.Add(h.Offset + h.Size);
            }

            return edges.ToList();
        }

        private static Scope? Intersect(Scope? row, Scope? column)
        {
            if (row == null || column == null || ReferenceEquals(row.Rows, column.Rows) || column.Parent == null) return row ?? column;
            var allowed = new HashSet<object?[]>(column.Rows, ReferenceEqualityComparer.Instance);
            return new Scope(row.Data, row.Rows.Where(allowed.Contains).ToList(), row.Name, row.Parent);
        }

        private void Expand(TablixItem tablix, List<Member> members, Scope? scope, Session session, Axis axis, double offset, bool repeat)
        {
            foreach (var member in members)
            {
                if (member.HasGroup && scope != null)
                {
                    foreach (var instance in Groups(member, scope, session))
                        Emit(tablix, member, instance, session, axis, offset, repeat);
                }
                else
                {
                    Emit(tablix, member, scope, session, axis, offset, repeat);
                }
            }
        }

        private void Emit(TablixItem tablix, Member member, Scope? scope, Session session, Axis axis, double offset, bool repeat)
        {
            if (IsHidden(member.Hidden, member.HiddenByToggle, new Context(session, scope))) return;
            int first = axis.Tracks.Count;
            double size = member.HeaderSize;
            axis.HeaderSize = Math.Max(axis.HeaderSize, offset + size);
            repeat |= member.RepeatOnNewPage;

            if (member.Members.Count == 0)
            {
                axis.Tracks.Add(new Track
                {
                    Leaf = member.Leaf,
                    Scope = scope,
                    Repeat = repeat,
                    KeepWithNext = !member.HasGroup && member.KeepWithGroup == "After",
                    KeepWithPrevious = !member.HasGroup && member.KeepWithGroup == "Before"
                });
                if (axis.Tracks.Count > MaxInstances)
                    throw new RdlcException(_report.Name, "Tablix " + tablix.Name, "The tablix is too large.");
            }
            else
            {
                Expand(tablix, member.Members, scope, session, axis, offset + size, repeat);
            }

            if (member.KeepTogether && axis.Tracks.Count > first) axis.Together.Add((first, axis.Tracks.Count - first));

            if (size > 0 && axis.Tracks.Count > first)
            {
                axis.Headings.Add(new Heading
                {
                    Item = member.Header, Scope = scope, First = first, Count = axis.Tracks.Count - first,
                    Offset = offset, Size = size
                });
            }
        }

        private IEnumerable<Scope> Groups(Member member, Scope parent, Session session)
        {
            var rows = Filter(parent.Rows, member.Filters, parent, session);
            var name = member.GroupName ?? "";
            List<Scope> scopes;
            if (member.GroupBy.Count == 0)
            {
                scopes = rows.Select(r => new Scope(parent.Data, new List<object?[]> { r }, name, parent)).ToList();
            }
            else
            {
                var all = new Scope(parent.Data, rows, name, parent);
                var groups = new Dictionary<string, List<object?[]>>(StringComparer.Ordinal);
                var order = new List<List<object?[]>>();
                for (int i = 0; i < rows.Count; i++)
                {
                    var context = new Context(session, all, i);
                    var key = string.Join("\u0001", member.GroupBy.Select(g => Values.Text(g.Evaluate(context), session.Culture)));
                    if (!groups.TryGetValue(key, out var list))
                    {
                        groups[key] = list = new List<object?[]>();
                        order.Add(list);
                    }

                    list.Add(rows[i]);
                }

                scopes = order.Select(l => new Scope(parent.Data, l, name, parent)).ToList();
            }

            scopes = Sort(scopes, member.Sort, session);
            return member.ParentKey == null ? scopes : Tree(member, scopes, parent, session);
        }

        /// <summary>Orders the instances of a recursive group depth first and records each one's level.</summary>
        private static List<Scope> Tree(Member member, List<Scope> scopes, Scope parent, Session session)
        {
            string Key(Expression e, Scope s) => Values.Text(e.Evaluate(new Context(session, s, 0)), session.Culture);
            var ids = scopes.Select(s => Key(member.GroupBy[0], s)).ToList();
            var byId = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < scopes.Count; i++) byId.TryAdd(ids[i], i);
            var children = new List<int>[scopes.Count + 1];
            for (int i = 0; i <= scopes.Count; i++) children[i] = new List<int>();
            for (int i = 0; i < scopes.Count; i++)
            {
                var up = Key(member.ParentKey!, scopes[i]);
                // A missing or unknown parent, or a parent that is itself, makes a top level instance.
                children[byId.TryGetValue(up, out var p) && p != i ? p : scopes.Count].Add(i);
            }

            var result = new List<Scope>();
            var seen = new bool[scopes.Count];
            void Visit(int index, int level)
            {
                if (seen[index]) return;
                seen[index] = true;
                var scope = scopes[index];
                scope.Level = level;
                scope.Recursive = true;
                result.Add(scope);
                foreach (var child in children[index]) Visit(child, level + 1);
            }

            foreach (var root in children[scopes.Count]) Visit(root, 0);
            // Instances in a cycle are not reachable from a root; keep them at the top level.
            for (int i = 0; i < scopes.Count; i++) Visit(i, 0);
            return result;
        }

        private static List<Scope> Sort(List<Scope> scopes, List<SortRule> rules, Session session)
        {
            if (rules.Count == 0 || scopes.Count < 2) return scopes;
            var keys = scopes.Select(s => rules.Select(r => r.Value.Evaluate(new Context(session, s))).ToArray()).ToList();
            var order = Enumerable.Range(0, scopes.Count).ToList();
            order.Sort((a, b) =>
            {
                for (int i = 0; i < rules.Count; i++)
                {
                    int c = Values.Compare(keys[a][i], keys[b][i], session.Culture);
                    if (c != 0) return rules[i].Descending ? -c : c;
                }

                return a.CompareTo(b);
            });
            return order.Select(i => scopes[i]).ToList();
        }

        internal static List<object?[]> Filter(List<object?[]> rows, List<FilterRule> rules, Scope scope, Session session)
        {
            if (rules.Count == 0) return rows;
            var all = new Scope(scope.Data, rows, scope.Name, scope.Parent);
            var culture = session.Culture;
            return Enumerable.Range(0, rows.Count).Where(i =>
            {
                var context = new Context(session, all, i);
                return rules.All(rule =>
                {
                    var value = rule.Value.Evaluate(context);
                    var operands = rule.Operands.Select(o => o.Evaluate(context)).ToList();
                    // A row is never dropped just because the filter could not be evaluated for it.
                    if (value is CellError || operands.Contains(CellError.Value)) return true;
                    if (rule.Operator == "In")
                    {
                        return operands.SelectMany(o => o is System.Collections.IEnumerable many and not string
                            ? many.Cast<object?>()
                            : new[] { o }).Any(o => Values.Equals(value, o, culture));
                    }

                    if (operands.Count == 0) return false;
                    int c = Values.Compare(value, operands[0], culture);
                    return rule.Operator switch
                    {
                        "Equal" => c == 0,
                        "NotEqual" => c != 0,
                        "GreaterThan" => c > 0,
                        "GreaterThanOrEqual" => c >= 0,
                        "LessThan" => c < 0,
                        "LessThanOrEqual" => c <= 0,
                        _ => operands.Count > 1 && c >= 0 && Values.Compare(value, operands[1], culture) <= 0
                    };
                });
            }).Select(i => rows[i]).ToList();
        }
    }
}
