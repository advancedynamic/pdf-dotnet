using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PdfLib.Manipulation
{
    /// <summary>Turns page numbers and ranges such as "1-3,5,8-" into the pages of a document.</summary>
    internal static class PageSelection
    {
        /// <summary>Gets the selected 1-based page numbers, without those that do not exist.</summary>
        public static int[] Resolve(object? pages, int totalPages)
        {
            switch (pages)
            {
                case null:
                case "all":
                    return Enumerable.Range(1, totalPages).ToArray();
                case int page:
                    return page >= 1 && page <= totalPages ? new[] { page } : new int[0];
                case IEnumerable<int> numbers:
                    return numbers.Where(page => page >= 1 && page <= totalPages).ToArray();
                case "first":
                    return totalPages > 0 ? new[] { 1 } : new int[0];
                case "last":
                    return totalPages > 0 ? new[] { totalPages } : new int[0];
                case "odd":
                    return Enumerable.Range(1, totalPages).Where(page => page % 2 == 1).ToArray();
                case "even":
                    return Enumerable.Range(1, totalPages).Where(page => page % 2 == 0).ToArray();
                case string range:
                    return ParseRange(range, totalPages);
                default:
                    throw new ArgumentException("Pages must be numbers or a string, not " + pages.GetType().Name);
            }
        }

        private static int[] ParseRange(string range, int totalPages)
        {
            var result = new List<int>();
            var known = new HashSet<int>();
            foreach (var part in range.Split(','))
            {
                var match = Regex.Match(part, @"^\s*([0-9]{1,9})\s*(?:(-)\s*([0-9]{1,9})?\s*)?\z");
                if (!match.Success)
                    throw new ArgumentException("Invalid page range: " + range);
                var first = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                var last = match.Groups[3].Success ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture)
                    : match.Groups[2].Success ? totalPages : first;
                if (match.Groups[3].Success && last < first)
                    throw new ArgumentException("Invalid page range: " + range);
                for (var page = Math.Max(1, first); page <= Math.Min(last, totalPages); page++)
                {
                    if (known.Add(page))
                        result.Add(page);
                }
            }

            return result.ToArray();
        }
    }
}
