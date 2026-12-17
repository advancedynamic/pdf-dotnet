using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PdfLib.Rdlc.Expressions
{
    /// <summary>Whitelisted .NET members: properties and methods of values, and static methods.</summary>
    internal static class Members
    {
        public static Node Culture(Node name) => c => CultureInfo.GetCultureInfo(Values.Text(name(c), c.Session.Culture));

        public static Node Instance(Node target, string member, List<Node> args)
        {
            var key = member.ToLowerInvariant();
            int min, max;
            switch (key)
            {
                case "length": case "toupper": case "tolower": case "year": case "month": case "day":
                    min = max = 0; break;
                case "tostring": case "trim": case "trimstart": case "trimend":
                    min = 0; max = 2; break;
                case "contains": case "startswith": case "endswith": case "indexof": case "split":
                case "adddays": case "addmonths": case "addyears":
                    min = max = 1; break;
                case "replace": min = max = 2; break;
                case "getvalue": min = max = 1; break;
                case "substring": case "padleft": case "padright": min = 1; max = 2; break;
                default: throw new FormatException("Member '" + member + "' is not supported.");
            }

            if (args.Count < min || args.Count > max) throw new FormatException("Wrong number of arguments for '" + member + "'.");

            return c =>
            {
                var culture = c.Session.Culture;
                var value = target(c);
                var a = args.Select(x => x(c)).ToArray();
                string S() => Values.Text(value, culture);
                string A(int i) => Values.Text(a[i], culture);
                int I(int i) => (int)Values.Number(a[i], culture);
                switch (key)
                {
                    case "tostring":
                        if (a.Length == 0) return S();
                        if (a.Length == 1 && a[0] is CultureInfo only) return Values.Text(value, only);
                        var format = A(0);
                        return Values.Format(value, format, a.Length > 1 && a[1] is CultureInfo ci ? ci : culture);
                    case "length": return S().Length;
                    case "toupper": return S().ToUpper(culture);
                    case "tolower": return S().ToLower(culture);
                    case "trim": return S().Trim();
                    case "trimstart": return a.Length == 0 ? S().TrimStart() : S().TrimStart(A(0).ToCharArray());
                    case "trimend": return a.Length == 0 ? S().TrimEnd() : S().TrimEnd(A(0).ToCharArray());
                    case "contains": return S().Contains(A(0), StringComparison.Ordinal);
                    case "startswith": return S().StartsWith(A(0), StringComparison.Ordinal);
                    case "endswith": return S().EndsWith(A(0), StringComparison.Ordinal);
                    case "indexof": return S().IndexOf(A(0), StringComparison.Ordinal);
                    case "split": return S().Split(A(0));
                    case "replace": return A(0).Length == 0 ? S() : S().Replace(A(0), A(1));
                    case "substring": return a.Length == 1 ? S().Substring(I(0)) : S().Substring(I(0), I(1));
                    case "padleft": return S().PadLeft(Math.Min(I(0), 1000), a.Length > 1 ? A(1)[0] : ' ');
                    case "padright": return S().PadRight(Math.Min(I(0), 1000), a.Length > 1 ? A(1)[0] : ' ');
                    case "getvalue": return value is string[] items ? items[I(0)] : throw new InvalidOperationException("GetValue needs an array.");
                    case "year": return Values.Date(value, culture).Year;
                    case "month": return Values.Date(value, culture).Month;
                    case "day": return Values.Date(value, culture).Day;
                    case "adddays": return Values.Date(value, culture).AddDays((double)Values.Number(a[0], culture));
                    case "addmonths": return Values.Date(value, culture).AddMonths(I(0));
                    default: return Values.Date(value, culture).AddYears(I(0));
                }
            };
        }

        public static Node Static(List<string> path, List<Node>? args)
        {
            var full = string.Join(".", path).ToLowerInvariant();
            foreach (var prefix in new[] { "system.", "microsoft.visualbasic.", "strings.", "conversion.", "information.", "dateandtime.", "interaction.", "financial." })
            {
                if (full.StartsWith(prefix, StringComparison.Ordinal)) full = full.Substring(prefix.Length);
            }

            switch (full)
            {
                case "environment.newline": return _ => "\n";
                case "string.empty": return _ => "";
                case "datetime.now": case "now": return c => c.Session.ExecutionTime;
                case "datetime.today": case "today": return c => c.Session.ExecutionTime.Date;
                case "globalization.cultureinfo.invariantculture": case "cultureinfo.invariantculture":
                    return _ => CultureInfo.InvariantCulture;
                case "globalization.cultureinfo.getcultureinfo": case "cultureinfo.getcultureinfo":
                case "cultureinfo.createspecificculture": case "globalization.cultureinfo.createspecificculture":
                    if (args is { Count: 1 }) return Culture(args[0]);
                    break;
            }

            if (Functions.Has(full)) return Functions.Create(full, args ?? new List<Node>());

            if (path.Count > 1 && full.EndsWith(".tostring", StringComparison.Ordinal))
                return Instance(Static(path.GetRange(0, path.Count - 1), null), "ToString", args ?? new List<Node>());

            return Functions.Create(full, args ?? new List<Node>());
        }
    }
}
