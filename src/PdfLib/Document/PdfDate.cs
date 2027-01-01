using System;
using System.Globalization;

namespace PdfLib.Document
{
    /// <summary>Writes dates in the formats of PDF and XMP.</summary>
    internal static class PdfDate
    {
        /// <summary>Gets the difference to UTC. Dates of an unknown kind are local time.</summary>
        public static TimeSpan GetOffset(DateTime date) =>
            date.Kind == DateTimeKind.Utc ? TimeSpan.Zero : TimeZoneInfo.Local.GetUtcOffset(date);

        public static string Format(DateTime date) => Format(date, GetOffset(date));

        public static string Format(DateTime date, TimeSpan offset) =>
            "D:" + date.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + FormatOffset(offset, "'") + "'";

        public static string FormatXmp(DateTime date) =>
            date.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + FormatOffset(GetOffset(date), ":");

        private static string FormatOffset(TimeSpan offset, string separator)
        {
            var sign = offset < TimeSpan.Zero ? "-" : "+";
            return sign + offset.ToString("hh", CultureInfo.InvariantCulture) + separator +
                offset.ToString("mm", CultureInfo.InvariantCulture);
        }
    }
}
