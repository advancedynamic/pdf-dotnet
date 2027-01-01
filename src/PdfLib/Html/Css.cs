using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfLib.Html
{
    /// <summary>Parses CSS declarations and lengths.</summary>
    internal static class Css
    {
        /// <summary>The largest length, which is the size of the largest page that PDF allows.</summary>
        private const double Maximum = 14400;

        /// <summary>
        /// Values are searched for each element they apply to, so longer ones are ignored.
        /// </summary>
        private const int MaxValueLength = 4000;

        private static readonly string[] Sides = { "top", "right", "bottom", "left" };

        private static readonly char[] TrimmedCharacters = { ' ', '\t', '\n', '\r', '\0', '\v' };

        private static readonly Regex LengthPattern = new Regex(
            @"^([+-]?(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:e[+-]?[0-9]+)?)[ \t\r\n\f\v]*([a-z]+|%)?\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex NumberPattern = new Regex(
            @"^[ \t\r\n\f\v]*[+-]?(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:e[+-]?[0-9]+)?[ \t\r\n\f\v]*\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex FontPattern = new Regex(
            @"^(.*?)\s*\b([0-9.]+(?:px|pt|em|rem|%|in|cm|mm|pc)|(?:xx?-)?small|medium|(?:xx?-)?large)" +
            @"(?:\s*/\s*([a-z0-9_.%]+))?\s+(.+)\z",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

        /// <summary>
        /// Parses "property: value; ...", with shorthands replaced by single properties.
        /// </summary>
        public static (Dictionary<string, string> Normal, Dictionary<string, string> Important) ParseDeclarations(string css)
        {
            var normal = new Dictionary<string, string>(StringComparer.Ordinal);
            var important = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var declaration in Split(RemoveComments(css, false), ';'))
            {
                var colon = declaration.IndexOf(':');
                if (colon < 0)
                    continue;
                var property = Trim(declaration.Substring(0, colon)).ToLowerInvariant();
                var value = Trim(declaration.Substring(colon + 1));
                if (property.Length == 0 || value.Length == 0)
                    continue;

                var target = normal;
                if (value.EndsWith("important", StringComparison.OrdinalIgnoreCase))
                {
                    var rest = TrimEndSpaces(value.Substring(0, value.Length - 9));
                    if (rest.EndsWith("!", StringComparison.Ordinal))
                    {
                        value = TrimEndSpaces(rest.Substring(0, rest.Length - 1));
                        target = important;
                    }
                }
                foreach (var style in Expand(new[] { new KeyValuePair<string, string>(property, value) }))
                {
                    if (style.Value.Length <= MaxValueLength)
                        target[style.Key] = style.Value;
                }
            }

            return (normal, important);
        }

        /// <summary>Overwrites declarations with others.</summary>
        public static void Replace(Dictionary<string, string> target, IEnumerable<KeyValuePair<string, string>> styles)
        {
            foreach (var style in styles)
                target[style.Key] = style.Value;
        }

        /// <summary>Removes comments in linear time.</summary>
        /// <param name="css">The style sheet.</param>
        /// <param name="isSheet">Whether a comment without an end goes to the end, and HTML comment marks are dropped.</param>
        public static string RemoveComments(string css, bool isSheet)
        {
            if (css.IndexOf("/*", StringComparison.Ordinal) < 0 && (!isSheet || css.IndexOf("--", StringComparison.Ordinal) < 0))
                return css;

            var result = new StringBuilder(css.Length);
            var position = 0;
            while (position < css.Length)
            {
                if (css[position] == '/' && position + 1 < css.Length && css[position + 1] == '*')
                {
                    var end = css.IndexOf("*/", position + 2, StringComparison.Ordinal);
                    if (end >= 0)
                    {
                        position = end + 2;
                        continue;
                    }
                    if (!isSheet)
                        result.Append(css, position, css.Length - position);
                    break;
                }
                if (isSheet && string.CompareOrdinal(css, position, "<!--", 0, 4) == 0)
                {
                    position += 4;
                    continue;
                }
                if (isSheet && string.CompareOrdinal(css, position, "-->", 0, 3) == 0)
                {
                    position += 3;
                    continue;
                }
                result.Append(css[position++]);
            }

            return result.ToString();
        }

        /// <summary>Splits at a character that is not inside of a string or brackets.</summary>
        public static List<string> Split(string css, char separator)
        {
            var result = new List<string>();
            var special = new[] { separator, '"', '\'', '(' };
            var start = 0;
            var position = 0;

            // Characters that are never closed again. Looking for the end each time would take quadratic time.
            var open = "";

            while ((position = css.IndexOfAny(special, position)) >= 0)
            {
                var c = css[position];
                if (c == separator)
                {
                    result.Add(css.Substring(start, position - start));
                    start = ++position;
                    continue;
                }

                var end = -1;
                if (open.IndexOf(c) < 0)
                    end = c == '(' ? css.IndexOf(')', position + 1) : FindQuote(css, c, position + 1);
                if (end < 0)
                {
                    open += c;
                    position++;
                }
                else
                {
                    position = end + 1;
                }
            }
            result.Add(css.Substring(start));

            return result;
        }

        /// <summary>
        /// Replaces shorthands. Single properties win over shorthands in the same list.
        /// </summary>
        public static Dictionary<string, string> Expand(IEnumerable<KeyValuePair<string, string>> styles)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            var single = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var style in styles)
            {
                var property = style.Key;
                var value = style.Value;
                switch (property)
                {
                    case "margin":
                    case "padding":
                        SetSides(result, property + "-{0}", Tokens(value), Sides);
                        break;

                    case "border":
                        foreach (var side in Sides)
                            ExpandBorder(result, "border-" + side, value);
                        break;

                    case "border-top":
                    case "border-right":
                    case "border-bottom":
                    case "border-left":
                        ExpandBorder(single, property, value);
                        break;

                    case "border-width":
                    case "border-style":
                    case "border-color":
                        SetSides(result, "border-{0}-" + property.Substring(7), Tokens(value), Sides);
                        break;

                    case "border-radius":
                        // Corners with two different radii get the horizontal one.
                        SetSides(result, "border-{0}-radius", Tokens(value.Split('/')[0]),
                            new[] { "top-left", "top-right", "bottom-right", "bottom-left" });
                        break;

                    case "background":
                        result["background-color"] = "transparent";
                        foreach (var token in Tokens(value))
                        {
                            if (Rgba.Parse(token) != null)
                                result["background-color"] = token;
                        }
                        break;

                    case "font":
                        ExpandFont(result, value);
                        break;

                    case "list-style":
                        foreach (var token in Tokens(value))
                        {
                            var lower = token.ToLowerInvariant();
                            if (lower != "inside" && lower != "outside" && !token.StartsWith("url(", StringComparison.Ordinal))
                                result["list-style-type"] = token;
                        }
                        break;

                    case "text-decoration-line":
                        result["text-decoration"] = value;
                        break;

                    case "page-break-before":
                    case "page-break-after":
                        single[property.Substring(5)] = value;
                        break;

                    default:
                        single[property] = value;
                        break;
                }
            }

            Replace(result, single);
            return result;
        }

        /// <summary>
        /// Converts a length to points, or returns null if the value is not a length. Numbers without a unit are points.
        /// </summary>
        /// <param name="value">The length.</param>
        /// <param name="fontSize">Size of the unit em.</param>
        /// <param name="rootSize">Size of the unit rem.</param>
        /// <param name="percentOf">Size that 100% stands for, null if percentages are not allowed.</param>
        public static double? Length(string value, double fontSize, double rootSize, double? percentOf = null)
        {
            value = Trim(value);
            if (value.Length == 0 || value.Length > 200)
                return null;
            var match = LengthPattern.Match(value);
            if (!match.Success)
                return null;

            double? factor;
            switch (match.Groups[2].Value.ToLowerInvariant())
            {
                case "":
                case "pt": factor = 1; break;
                case "px": factor = 0.75; break;
                case "em": factor = fontSize; break;
                case "rem": factor = rootSize; break;
                case "ex":
                case "ch": factor = fontSize / 2; break;
                case "in": factor = 72; break;
                case "cm": factor = 72 / 2.54; break;
                case "mm": factor = 72 / 25.4; break;
                case "pc": factor = 12; break;
                case "%": factor = percentOf / 100; break;
                default: factor = null; break;
            }

            var result = ParseNumber(match.Groups[1].Value) * factor;
            return result is double length && !double.IsNaN(length) ? Math.Max(-Maximum, Math.Min(Maximum, length))
                : factor == null ? (double?)null : 0;
        }

        /// <summary>Checks if a value is a number without a unit.</summary>
        public static bool IsNumber(string value) => value.Length <= 200 && NumberPattern.IsMatch(value);

        /// <summary>Gets the number at the start of digits. Numbers out of range become infinite.</summary>
        public static double ParseNumber(string value)
        {
            value = value.Trim();
            // "1.2.3" counts as 1.2
            var dot = value.IndexOf('.');
            if (dot >= 0 && value.IndexOf('.', dot + 1) is var second && second >= 0)
                value = value.Substring(0, second);
            try
            {
                return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;
            }
            catch (OverflowException)
            {
                return value.StartsWith("-", StringComparison.Ordinal) ? double.NegativeInfinity : double.PositiveInfinity;
            }
        }

        /// <summary>Gets the integer at the start of a text, or 0.</summary>
        public static int ParseInteger(string? value)
        {
            value = Trim(value ?? "");
            var position = value.Length > 0 && (value[0] == '-' || value[0] == '+') ? 1 : 0;
            var result = 0L;
            for (; position < value.Length && value[position] >= '0' && value[position] <= '9'; position++)
                result = Math.Min(int.MaxValue, result * 10 + value[position] - '0');
            return (int)(value.Length > 0 && value[0] == '-' ? -result : result);
        }

        /// <summary>Removes ASCII spaces at both ends. Other spaces, such as U+00A0, have a meaning in HTML.</summary>
        public static string Trim(string value) => value.Trim(TrimmedCharacters);

        public static bool IsSpace(char c) => c == ' ' || (c >= '\t' && c <= '\r');

        /// <summary>Splits at ASCII spaces, without empty parts.</summary>
        public static string[] Words(string value) =>
            value.Split(new[] { ' ', '\t', '\n', '\r', '\f', '\v' }, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>Splits at spaces that are not inside brackets.</summary>
        private static List<string> Tokens(string value)
        {
            var result = new List<string>();
            var position = 0;
            var hasEnd = true;
            while (position < value.Length)
            {
                if (IsSpace(value[position]) || value[position] == '(')
                {
                    position++;
                    continue;
                }

                var start = position;
                while (position < value.Length && !IsSpace(value[position]) && value[position] != '(')
                    position++;
                if (position < value.Length && value[position] == '(' && hasEnd)
                {
                    var end = value.IndexOf(')', position);
                    if (end >= 0)
                        position = end + 1;
                    else
                        hasEnd = false;
                }
                result.Add(value.Substring(start, position - start));
            }

            return result;
        }

        private static void SetSides(Dictionary<string, string> target, string format, List<string> parts, string[] sides)
        {
            if (parts.Count == 0)
                return;
            string Get(int index) => index < parts.Count ? parts[index] : index == 0 ? parts[0] : Get(index == 3 ? 1 : 0);
            for (var i = 0; i < 4; i++)
                target[string.Format(CultureInfo.InvariantCulture, format, sides[i])] = Get(i);
        }

        private static void ExpandFont(Dictionary<string, string> target, string value)
        {
            // Matching needs quadratic time
            if (value.Length > 300)
                return;
            var match = FontPattern.Match(value);
            if (!match.Success)
                return;

            var style = match.Groups[1].Value.ToLowerInvariant();
            target["font-style"] = style.Contains("italic") || style.Contains("oblique") ? "italic" : "normal";
            target["font-weight"] = style.Contains("bold") || Regex.IsMatch(style, "[6-9]00") ? "bold" : "normal";
            target["font-size"] = match.Groups[2].Value;
            target["line-height"] = match.Groups[3].Success ? match.Groups[3].Value : "normal";
            target["font-family"] = match.Groups[4].Value;
        }

        private static void ExpandBorder(Dictionary<string, string> target, string property, string value)
        {
            target[property + "-width"] = "medium";
            target[property + "-style"] = "none";
            target[property + "-color"] = "currentcolor";

            foreach (var token in Tokens(value))
            {
                var lower = token.ToLowerInvariant();
                switch (lower)
                {
                    case "thin":
                    case "medium":
                    case "thick":
                        target[property + "-width"] = lower;
                        break;
                    case "none":
                    case "hidden":
                    case "solid":
                    case "dashed":
                    case "dotted":
                    case "double":
                    case "groove":
                    case "ridge":
                    case "inset":
                    case "outset":
                        target[property + "-style"] = lower;
                        break;
                    default:
                        var isWidth = (token[0] >= '0' && token[0] <= '9') || token[0] == '.';
                        target[property + (isWidth ? "-width" : "-color")] = isWidth ? lower : token;
                        break;
                }
            }
        }

        private static int FindQuote(string css, char quote, int position)
        {
            while ((position = css.IndexOfAny(new[] { quote, '\\' }, position)) >= 0)
            {
                if (css[position] == quote)
                    return position;
                position += 2;
                if (position >= css.Length)
                    return -1;
            }

            return -1;
        }

        private static string TrimEndSpaces(string value) => value.TrimEnd(' ', '\t', '\n', '\r', '\f', '\v');
    }
}
