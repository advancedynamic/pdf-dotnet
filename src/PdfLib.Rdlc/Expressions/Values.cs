using System;
using System.Globalization;

namespace PdfLib.Rdlc.Expressions
{
    /// <summary>The result of an expression that failed while data errors are being marked.</summary>
    internal sealed class CellError
    {
        public static readonly CellError Value = new CellError();

        private CellError()
        {
        }

        public override string ToString() => "#Error";
    }

    /// <summary>VB style conversions between the loosely typed values of report expressions.</summary>
    internal static class Values
    {
        public static bool IsNothing(object? v) => v == null || v is DBNull;

        public static bool IsNumber(object? v) =>
            v is byte || v is sbyte || v is short || v is ushort || v is int || v is uint || v is long || v is ulong ||
            v is float || v is double || v is decimal;

        public static string Text(object? v, CultureInfo culture)
        {
            if (IsNothing(v)) return "";
            if (v is string s) return s;
            return v is IFormattable f ? f.ToString(null, culture) : v!.ToString() ?? "";
        }

        public static bool TryNumber(object? v, CultureInfo culture, out decimal number)
        {
            number = 0;
            if (IsNothing(v)) return true;
            if (v is bool b)
            {
                number = b ? -1 : 0;
                return true;
            }

            if (v is double d && (double.IsNaN(d) || double.IsInfinity(d))) return false;
            if (IsNumber(v))
            {
                number = Convert.ToDecimal(v, CultureInfo.InvariantCulture);
                return true;
            }

            return v is string s && decimal.TryParse(s, NumberStyles.Any, culture, out number);
        }

        public static decimal Number(object? v, CultureInfo culture) =>
            TryNumber(v, culture, out var n) ? n : throw new FormatException("'" + Text(v, culture) + "' is not a number.");

        public static bool Boolean(object? v, CultureInfo culture)
        {
            if (v is bool b) return b;
            if (IsNothing(v)) return false;
            if (v is string s)
                return bool.TryParse(s, out var parsed) ? parsed : Number(s, culture) != 0;
            return Number(v, culture) != 0;
        }

        public static DateTime Date(object? v, CultureInfo culture)
        {
            if (v is DateTime d) return d;
            if (IsNothing(v)) return DateTime.MinValue;
            if (v is DateTimeOffset o) return o.DateTime;
            if (v is DateOnly day) return day.ToDateTime(default);
            var text = Text(v, culture);
            if (DateTime.TryParseExact(text, new[] { "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss" },
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso)) return iso;
            return DateTime.Parse(text, culture);
        }

        public static new bool Equals(object? a, object? b, CultureInfo culture) => Compare(a, b, culture) == 0;

        public static int Compare(object? a, object? b, CultureInfo culture)
        {
            if (IsNothing(a) && IsNothing(b)) return 0;
            if (a is string || b is string)
            {
                // A string compares as a number only against a real number.
                if ((IsNumber(a) || IsNumber(b)) && TryNumber(a, culture, out var x) && TryNumber(b, culture, out var y))
                    return x.CompareTo(y);
                return string.CompareOrdinal(Text(a, culture), Text(b, culture));
            }

            if (a is DateTime || b is DateTime) return Date(a, culture).CompareTo(Date(b, culture));
            if (IsNothing(a)) return b is bool ? 0.CompareTo(Boolean(b, culture) ? 1 : 0) : 0m.CompareTo(Number(b, culture));
            if (IsNothing(b)) return -Compare(b, a, culture);
            if (a is bool || b is bool) return Boolean(a, culture).CompareTo(Boolean(b, culture));
            if (IsNumber(a) && IsNumber(b)) return Number(a, culture).CompareTo(Number(b, culture));
            return a is IComparable c && a.GetType() == b!.GetType()
                ? c.CompareTo(b)
                : string.CompareOrdinal(Text(a, culture), Text(b, culture));
        }

        /// <summary>The VB Format function.</summary>
        public static string Format(object? v, string? format, CultureInfo culture)
        {
            if (IsNothing(v)) return "";
            if (string.IsNullOrEmpty(format)) return Text(v, culture);
            switch (format.ToLowerInvariant())
            {
                case "general number": format = "G"; break;
                case "currency": format = "C"; break;
                case "fixed": format = "F2"; break;
                case "standard": format = "N2"; break;
                case "percent": format = "P2"; break;
                case "short date": format = "d"; break;
                case "long date": format = "D"; break;
                case "medium date": format = "dd-MMM-yy"; break;
            }

            // Integer-only formats do not accept decimals.
            if (v is decimal or double or float && (format[0] == 'D' || format[0] == 'd' || format[0] == 'X'))
                v = Convert.ToInt64(v, CultureInfo.InvariantCulture);
            return v is IFormattable f ? f.ToString(format, culture) : Text(v, culture);
        }
    }
}
