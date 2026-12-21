using System;
using System.Collections.Generic;
using System.Globalization;

namespace PdfLib.Rdlc.Expressions
{
    /// <summary>Rows of one data set, with field values resolved by name.</summary>
    internal sealed class DataRows
    {
        public DataRows(string name, Dictionary<string, int> fields, List<object?[]> rows)
        {
            Name = name;
            Fields = fields;
            Rows = rows;
        }

        public string Name { get; }
        public Dictionary<string, int> Fields { get; }
        public List<object?[]> Rows { get; }

        /// <summary>The rows as supplied, before data set filters.</summary>
        public List<object?[]>? SourceRows { get; set; }

        private Dictionary<object?[], int>? _positions;

        public int? Position(object?[] row)
        {
            if (_positions == null)
            {
                var source = SourceRows ?? Rows;
                _positions = new Dictionary<object?[], int>(ReferenceEqualityComparer.Instance);
                for (int i = 0; i < source.Count; i++) _positions[source[i]] = i + 1;
            }

            return _positions.TryGetValue(row, out var position) ? position : null;
        }
    }

    /// <summary>A data set, group or detail scope: the rows an expression can see.</summary>
    internal sealed class Scope
    {
        private Dictionary<string, object?>? _cache;

        public Scope(DataRows data, List<object?[]> rows, string name, Scope? parent)
        {
            Data = data;
            Rows = rows;
            Name = name;
            Parent = parent;
        }

        public DataRows Data { get; }
        public List<object?[]> Rows { get; }
        public string Name { get; }
        public Scope? Parent { get; }

        /// <summary>Depth of the group instance in a recursive hierarchy; 0 for the top level.</summary>
        public int Level { get; set; }

        /// <summary>True for instances of a recursive group.</summary>
        public bool Recursive { get; set; }

        /// <summary>Caches results that are the same for the whole scope, such as sums.</summary>
        public Dictionary<string, object?> Cache => _cache ??= new Dictionary<string, object?>();
    }

    /// <summary>Everything that does not change during one rendering.</summary>
    internal sealed class Session
    {
        public Session(string reportName, CultureInfo culture)
        {
            ReportName = reportName;
            Culture = culture;
        }

        public string ReportName { get; }
        public CultureInfo Culture { get; }
        public DateTime ExecutionTime { get; } = DateTime.Now;
        public Dictionary<string, object?> Parameters { get; } = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, DataRows> DataSets { get; } = new Dictionary<string, DataRows>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, object> Lookups { get; } = new Dictionary<string, object>();
        /// <summary>Set when data problems are marked and recorded instead of thrown.</summary>
        public bool Mark { get; set; }

        public List<RdlcWarning> Warnings { get; } = new List<RdlcWarning>();
        private readonly HashSet<(string, string?, int?, string)> _seen = new HashSet<(string, string?, int?, string)>();
        public int WarningCount => _seen.Count;

        public void Warn(string element, Context context, string reason)
        {
            // Only a detail row can be named; a group or total covers several rows.
            string? dataSet = null;
            int? row = null;
            if (context.CurrentData is { } data && context.CurrentRow is { } current &&
                (context.Row != null || context.Scope?.Rows.Count == 1))
            {
                row = data.Position(current);
                if (row != null) dataSet = data.Name;
            }

            if (_seen.Count < 100000 && _seen.Add((element, dataSet, row, reason)) && Warnings.Count < 1000)
                Warnings.Add(new RdlcWarning(ReportName, element, dataSet, row, reason));
        }

        public int PageNumber { get; set; } = 1;
        public int TotalPages { get; set; } = 1;
    }

    internal sealed class Context
    {
        public Context(Session session, Scope? scope, int rowIndex = 0)
        {
            Session = session;
            Scope = scope;
            RowIndex = rowIndex;
        }

        public Session Session { get; }
        public Scope? Scope { get; }

        /// <summary>Current row within the scope.</summary>
        public int RowIndex { get; }

        /// <summary>Set when the context is a single row outside any scope, as in Lookup.</summary>
        public object?[]? Row { get; set; }

        public DataRows? Data { get; set; }

        /// <summary>Set in matrix cells: the row and column group the cell belongs to.</summary>
        public Scope? RowScope { get; set; }

        public Scope? ColumnScope { get; set; }

        public object?[]? CurrentRow =>
            Row ?? (Scope != null && RowIndex >= 0 && RowIndex < Scope.Rows.Count ? Scope.Rows[RowIndex] : null);

        public DataRows? CurrentData => Data ?? Scope?.Data;
    }
}
