using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PdfLib.Rdlc.Expressions
{
    /// <summary>The report functions. Unknown names fail when the report is loaded.</summary>
    internal static class Functions
    {
        private delegate object? Body(Args a);

        private readonly struct Args
        {
            private readonly Node[] _nodes;
            public readonly Context Context;

            public Args(Node[] nodes, Context context)
            {
                _nodes = nodes;
                Context = context;
            }

            public int Count => _nodes.Length;
            public CultureInfo Culture => Context.Session.Culture;
            public object? this[int i] => _nodes[i](Context);
            public string Text(int i) => Values.Text(this[i], Culture);
            public decimal Number(int i) => Values.Number(this[i], Culture);
            public int Int(int i) => (int)Math.Round(Number(i), MidpointRounding.ToEven);
            public bool Bool(int i) => Values.Boolean(this[i], Culture);
            public DateTime Date(int i) => Values.Date(this[i], Culture);
        }

        private static readonly Dictionary<string, (int Min, int Max, Body Body)> Table = Build();

        public static bool Has(string name) => Table.ContainsKey(name);

        public static Node Create(string name, List<Node> args)
        {
            var nodes = args.ToArray();
            switch (name)
            {
                case "sum": case "avg": case "min": case "max": case "count": case "countdistinct":
                case "first": case "last": case "countrows":
                    return Aggregate(name, nodes);
                case "level":
                    if (nodes.Length > 1) throw new FormatException("Level with a scope argument is not supported.");
                    return c =>
                    {
                        var scope = c.Scope;
                        while (scope != null && scope.Level == 0 && scope.Parent != null && !scope.Recursive) scope = scope.Parent;
                        return scope?.Level ?? 0;
                    };
                case "rownumber": return RowNumber(nodes);
                case "previous": return Previous(nodes);
                case "lookup": return Lookup(nodes);
            }

            if (!Table.TryGetValue(name, out var function))
                throw new FormatException("Function '" + name + "' is not supported.");
            if (nodes.Length < function.Min || nodes.Length > function.Max)
                throw new FormatException("Wrong number of arguments for '" + name + "'.");
            var body = function.Body;
            return c => body(new Args(nodes, c));
        }

        private static Dictionary<string, (int, int, Body)> Build()
        {
            var t = new Dictionary<string, (int, int, Body)>(StringComparer.Ordinal);
            void Add(string name, int min, int max, Body body) => t[name] = (min, max, body);

            // VB evaluates every argument of IIf and Switch; only the chosen one is evaluated here.
            Add("iif", 3, 3, a => a.Bool(0) ? a[1] : a[2]);
            Add("switch", 2, 10000, a =>
            {
                for (int i = 0; i + 1 < a.Count; i += 2)
                    if (a.Bool(i)) return a[i + 1];
                return null;
            });
            Add("if", 3, 3, a => a.Bool(0) ? a[1] : a[2]);
            Add("ceiling", 1, 1, a => Math.Ceiling(a.Number(0)));
            Add("str", 1, 1, a => (a.Number(0) < 0 ? "" : " ") + a.Number(0).ToString(CultureInfo.InvariantCulture));
            Add("vbstrconv.propercase", 0, 0, _ => 3);
            Add("strconv", 2, 3, a =>
            {
                var text = a.Text(0);
                switch (a.Int(1))
                {
                    case 1: return text.ToUpper(a.Culture);
                    case 2: return text.ToLower(a.Culture);
                    case 3: return a.Culture.TextInfo.ToTitleCase(text.ToLower(a.Culture));
                    default: throw new ArgumentException("Unsupported StrConv conversion.");
                }
            });
            Add("choose", 2, 10000, a => a.Int(0) >= 1 && a.Int(0) < a.Count ? a[a.Int(0)] : null);
            Add("format", 1, 2, a => Values.Format(a[0], a.Count > 1 ? a.Text(1) : null, a.Culture));
            Add("string.format", 1, 50, a =>
            {
                var format = a[0] as CultureInfo;
                int first = format == null ? 0 : 1;
                var values = new object?[a.Count - first - 1];
                for (int i = 0; i < values.Length; i++) values[i] = a[first + 1 + i];
                return string.Format(format ?? a.Culture, a.Text(first), values);
            });
            Add("string.isnullorempty", 1, 1, a => a.Text(0).Length == 0);
            Add("string.isnullorwhitespace", 1, 1, a => string.IsNullOrWhiteSpace(a.Text(0)));
            Add("string.concat", 1, 50, a => string.Concat(Enumerable.Range(0, a.Count).Select(a.Text)));
            Add("isnothing", 1, 1, a => Values.IsNothing(a[0]));
            Add("isnumeric", 1, 1, a =>
            {
                var v = a[0];
                return !Values.IsNothing(v) && !(v is DateTime) && Values.TryNumber(v, a.Culture, out _);
            });
            Add("isdate", 1, 1, a =>
            {
                var v = a[0];
                return v is DateTime || v is string s && DateTime.TryParse(s, a.Culture, DateTimeStyles.None, out _);
            });

            Add("cstr", 1, 1, a => a.Text(0));
            Add("cbool", 1, 1, a => a.Bool(0));
            Add("cdate", 1, 1, a => a.Date(0));
            Add("cdbl", 1, 1, a => (double)a.Number(0));
            Add("csng", 1, 1, a => (float)a.Number(0));
            Add("cdec", 1, 1, a => a.Number(0));
            Add("cint", 1, 1, a => a.Int(0));
            Add("clng", 1, 1, a => (long)Math.Round(a.Number(0), MidpointRounding.ToEven));
            Add("int", 1, 1, a => Math.Floor(a.Number(0)));
            Add("fix", 1, 1, a => Math.Truncate(a.Number(0)));
            Add("val", 1, 1, a => Val(a.Text(0)));
            Add("convert.todecimal", 1, 2, a => a.Number(0));
            Add("convert.todouble", 1, 2, a => (double)a.Number(0));
            Add("convert.toint32", 1, 2, a => a.Int(0));
            Add("convert.tostring", 1, 2, a => a.Text(0));
            Add("convert.todatetime", 1, 2, a => a.Date(0));
            Add("decimal.parse", 1, 2, a => a.Number(0));
            Add("datetime.parse", 1, 2, a => a.Date(0));

            Add("round", 1, 2, a => Math.Round(a.Number(0), a.Count > 1 ? a.Int(1) : 0, MidpointRounding.ToEven));
            Add("math.round", 1, 3, a => Math.Round(a.Number(0), a.Count > 1 ? a.Int(1) : 0, MidpointRounding.ToEven));
            Add("abs", 1, 1, a => Math.Abs(a.Number(0)));
            Add("math.abs", 1, 1, a => Math.Abs(a.Number(0)));
            Add("math.floor", 1, 1, a => Math.Floor(a.Number(0)));
            Add("math.ceiling", 1, 1, a => Math.Ceiling(a.Number(0)));
            Add("math.max", 2, 2, a => Math.Max(a.Number(0), a.Number(1)));
            Add("math.min", 2, 2, a => Math.Min(a.Number(0), a.Number(1)));

            Add("year", 1, 1, a => a.Date(0).Year);
            Add("month", 1, 1, a => a.Date(0).Month);
            Add("day", 1, 1, a => a.Date(0).Day);
            Add("monthname", 1, 2, a => a.Count > 1 && a.Bool(1)
                ? a.Culture.DateTimeFormat.GetAbbreviatedMonthName(a.Int(0))
                : a.Culture.DateTimeFormat.GetMonthName(a.Int(0)));
            Add("dateserial", 3, 3, a => new DateTime(a.Int(0), 1, 1).AddMonths(a.Int(1) - 1).AddDays(a.Int(2) - 1));
            Add("dateadd", 3, 3, a =>
            {
                var date = a.Date(2);
                int n = (int)Math.Truncate(a.Number(1));
                switch (a[0] is string s ? s.ToLowerInvariant() : "")
                {
                    case "yyyy": return date.AddYears(n);
                    case "q": return date.AddMonths(n * 3);
                    case "m": return date.AddMonths(n);
                    case "d": case "y": case "w": return date.AddDays(n);
                    case "ww": return date.AddDays(n * 7);
                    case "h": return date.AddHours(n);
                    case "n": return date.AddMinutes(n);
                    case "s": return date.AddSeconds(n);
                    default: throw new ArgumentException("Unknown DateAdd interval.");
                }
            });

            Add("len", 1, 1, a => a.Text(0).Length);
            Add("trim", 1, 1, a => a.Text(0).Trim(' '));
            Add("ltrim", 1, 1, a => a.Text(0).TrimStart(' '));
            Add("rtrim", 1, 1, a => a.Text(0).TrimEnd(' '));
            Add("ucase", 1, 1, a => a.Text(0).ToUpper(a.Culture));
            Add("lcase", 1, 1, a => a.Text(0).ToLower(a.Culture));
            Add("left", 2, 2, a =>
            {
                var s = a.Text(0);
                return s.Substring(0, Math.Min(s.Length, a.Int(1)));
            });
            Add("right", 2, 2, a =>
            {
                var s = a.Text(0);
                return s.Substring(s.Length - Math.Min(s.Length, a.Int(1)));
            });
            Add("mid", 2, 3, a =>
            {
                var s = a.Text(0);
                int start = a.Int(1) - 1;
                if (start >= s.Length) return "";
                return s.Substring(start, a.Count > 2 ? Math.Min(a.Int(2), s.Length - start) : s.Length - start);
            });
            Add("instr", 2, 3, a =>
            {
                if (a.Count == 2) return a.Text(0).IndexOf(a.Text(1), StringComparison.Ordinal) + 1;
                var s = a.Text(1);
                int start = a.Int(0) - 1;
                return start >= s.Length ? 0 : s.IndexOf(a.Text(2), start, StringComparison.Ordinal) + 1;
            });
            // Recursive hierarchies are rejected at load, so every group is at level 0.
            Add("strcomp", 2, 3, a => Math.Sign(string.Compare(a.Text(0), a.Text(1),
                a.Count > 2 && a.Int(2) == 1 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)));
            Add("replace", 3, 3, a =>
            {
                string s = a.Text(0), find = a.Text(1);
                return find.Length == 0 ? s : s.Replace(find, a.Text(2), StringComparison.Ordinal);
            });
            Add("space", 1, 1, a => new string(' ', Math.Clamp(a.Int(0), 0, 10000)));
            Add("strdup", 2, 2, a => a.Text(1).Length == 0 ? "" : new string(a.Text(1)[0], Math.Clamp(a.Int(0), 0, 10000)));
            Add("chr", 1, 1, a => ((char)a.Int(0)).ToString());
            Add("chrw", 1, 1, a => ((char)a.Int(0)).ToString());
            Add("split", 1, 2, a => a.Text(0).Split(a.Count > 1 ? a.Text(1) : " "));
            Add("join", 1, 2, a => a[0] is string[] parts
                ? string.Join(a.Count > 1 ? a.Text(1) : " ", parts)
                : a.Text(0));

            Add("formatnumber", 1, 5, a => a.Number(0).ToString("N" + (a.Count > 1 && a.Int(1) >= 0 ? a.Int(1) : 2), a.Culture));
            Add("formatpercent", 1, 5, a => a.Number(0).ToString("P" + (a.Count > 1 && a.Int(1) >= 0 ? a.Int(1) : 2), a.Culture));
            Add("formatcurrency", 1, 5, a => a.Number(0).ToString("C" + (a.Count > 1 && a.Int(1) >= 0 ? a.Int(1) : 2), a.Culture));
            Add("formatdatetime", 1, 2, a =>
            {
                int kind = a.Count > 1 && a[1] is not string ? a.Int(1) : 0;
                return a.Date(0).ToString(kind == 1 ? "D" : kind == 2 ? "d" : kind == 3 ? "T" : kind == 4 ? "HH:mm" : "G", a.Culture);
            });
            return t;
        }

        private static object Val(string text)
        {
            var s = text.Replace(" ", "");
            int end = 0;
            bool dot = false;
            while (end < s.Length && (char.IsDigit(s[end]) || end == 0 && (s[end] == '-' || s[end] == '+') || s[end] == '.' && !dot))
            {
                dot |= s[end] == '.';
                end++;
            }

            return double.TryParse(s.Substring(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0d;
        }

        /// <summary>Finds the scope named by an aggregate's last argument.</summary>
        private static Scope Resolve(Context c, Node? name)
        {
            var scope = c.Scope;
            var wanted = name == null ? "" : Values.Text(name(c), c.Session.Culture);
            // Nothing means the whole data region, not the current group.
            if (name != null && wanted.Length == 0 && scope != null)
            {
                while (scope.Parent != null) scope = scope.Parent;
                return scope;
            }

            if (wanted.Length == 0)
                return scope ?? (c.Session.DataSets.Count == 1
                    ? DataSetScope(c.Session, c.Session.DataSets.Keys.First())
                    : throw new InvalidOperationException("An aggregate outside a data region needs a scope name."));

            for (var s = c.ColumnScope; s != null; s = s.Parent)
                if (s.Parent != null && string.Equals(s.Name, wanted, StringComparison.OrdinalIgnoreCase)) return Narrow(s, c.RowScope);
            for (var s = c.RowScope; s != null; s = s.Parent)
                if (s.Parent != null && string.Equals(s.Name, wanted, StringComparison.OrdinalIgnoreCase)) return Narrow(s, c.ColumnScope);
            for (var s = scope; s != null; s = s.Parent)
                if (string.Equals(s.Name, wanted, StringComparison.OrdinalIgnoreCase)) return s;
            return DataSetScope(c.Session, wanted);
        }

        /// <summary>In a matrix, a group total is limited to the rows of the crossing group.</summary>
        private static Scope Narrow(Scope group, Scope? crossing)
        {
            if (crossing?.Parent == null) return group;
            var allowed = new HashSet<object?[]>(crossing.Rows, ReferenceEqualityComparer.Instance);
            return new Scope(group.Data, group.Rows.Where(allowed.Contains).ToList(), group.Name, group.Parent);
        }

        internal static Scope DataSetScope(Session session, string name)
        {
            var key = "scope:" + name;
            if (session.Lookups.TryGetValue(key, out var cached)) return (Scope)cached;
            if (!session.DataSets.TryGetValue(name, out var data))
                throw new RdlcException(session.ReportName, "Scope " + name, "There is no such data set or group, or no data was supplied for it.");
            var scope = new Scope(data, data.Rows, data.Name, null);
            session.Lookups[key] = scope;
            return scope;
        }

        private static Node Aggregate(string name, Node[] nodes)
        {
            bool rowsOnly = name == "countrows";
            int expected = rowsOnly ? 0 : 1;
            if (nodes.Length < expected || nodes.Length > expected + 1)
                throw new FormatException("Wrong number of arguments for '" + name + "' (the Recursive option is not supported).");
            var value = rowsOnly ? null : nodes[0];
            var scopeName = nodes.Length > expected ? nodes[expected] : null;
            var id = Guid.NewGuid().ToString("N");

            return c =>
            {
                var scope = Resolve(c, scopeName);
                if (rowsOnly) return scope.Rows.Count;
                if (scope.Cache.TryGetValue(id, out var cached))
                {
                    if (cached is System.Runtime.ExceptionServices.ExceptionDispatchInfo failed) failed.Throw();
                    return cached;
                }

                try
                {
                    return scope.Cache[id] = Total(c, scope);
                }
                catch (System.Exception ex) when (ex is not RdlcException && c.Session.Mark)
                {
                    // Remembered so that a failing total is not recalculated for every row that shows it.
                    scope.Cache[id] = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
                    throw;
                }
            };

            object? Total(Context c, Scope scope)
            {
                var culture = c.Session.Culture;
                object? Row(int i) => value!(new Context(c.Session, scope, i));
                object? result = null;
                if (name == "first") result = scope.Rows.Count == 0 ? null : Row(0);
                else if (name == "last") result = scope.Rows.Count == 0 ? null : Row(scope.Rows.Count - 1);
                else
                {
                    var all = Enumerable.Range(0, scope.Rows.Count).Select(Row).Where(v => !Values.IsNothing(v));
                    if (name == "count") result = all.Count();
                    else if (name == "countdistinct") result = all.Select(v => Values.Text(v, culture)).Distinct().Count();
                    else
                    {
                        var list = all.ToList();
                        if (list.Count == 0) result = null;
                        else if (name == "sum") result = list.Sum(v => Values.Number(v, culture));
                        else if (name == "avg") result = list.Average(v => Values.Number(v, culture));
                        else
                        {
                            result = list[0];
                            foreach (var v in list)
                                if (Values.Compare(v, result, culture) * (name == "max" ? 1 : -1) > 0) result = v;
                        }
                    }
                }

                return result;
            }
        }

        private static Node RowNumber(Node[] nodes)
        {
            if (nodes.Length > 1) throw new FormatException("Wrong number of arguments for 'rownumber'.");
            var scopeName = nodes.Length == 1 ? nodes[0] : null;
            return c =>
            {
                var scope = Resolve(c, scopeName);
                var row = c.CurrentRow;
                if (row == null) return 0;
                var key = "rownumber";
                if (!scope.Cache.TryGetValue(key, out var map))
                {
                    var index = new Dictionary<object?[], int>(ReferenceEqualityComparer.Instance);
                    for (int i = 0; i < scope.Rows.Count; i++) index[scope.Rows[i]] = i + 1;
                    scope.Cache[key] = map = index;
                }

                return ((Dictionary<object?[], int>)map!).TryGetValue(row, out var n) ? n : 0;
            };
        }

        private static Node Previous(Node[] nodes)
        {
            if (nodes.Length != 1) throw new FormatException("Previous with a scope argument is not supported.");
            var value = nodes[0];
            return c =>
            {
                // Previous row of the outermost scope that shares the data, in display order.
                var row = c.CurrentRow;
                if (row == null || c.Scope == null) return null;
                var root = c.Scope;
                while (root.Parent != null) root = root.Parent;
                int i = root.Rows.FindIndex(r => ReferenceEquals(r, row));
                return i <= 0 ? null : value(new Context(c.Session, root, i - 1));
            };
        }

        private static Node Lookup(Node[] nodes)
        {
            if (nodes.Length != 4) throw new FormatException("Lookup needs four arguments.");
            var id = Guid.NewGuid().ToString("N");
            return c =>
            {
                var culture = c.Session.Culture;
                var dataSet = Values.Text(nodes[3](c), culture);
                var key = "lookup:" + id;
                if (!c.Session.Lookups.TryGetValue(key, out var cached))
                {
                    var scope = DataSetScope(c.Session, dataSet);
                    var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                    for (int i = 0; i < scope.Rows.Count; i++)
                    {
                        var row = new Context(c.Session, scope, i);
                        map.TryAdd(Values.Text(nodes[1](row), culture), nodes[2](row));
                    }

                    c.Session.Lookups[key] = cached = map;
                }

                return ((Dictionary<string, object?>)cached).TryGetValue(Values.Text(nodes[0](c), culture), out var found)
                    ? found
                    : null;
            };
        }
    }
}
