using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using PdfLib.Exception;

namespace PdfLib.Html
{
    /// <summary>
    /// Rules from style elements. Supported are type, class, ID and universal selectors, ":nth-child()" and the like,
    /// ":not()", "::before" and "::after", combined with the descendant and child combinators. Rules with other
    /// selectors are ignored, so are all at-rules except "@page" and "@media" for the media type of the document.
    /// </summary>
    internal sealed class StyleSheet
    {
        private const int MaxRules = 20_000;
        private const int MaxSelectorLength = 2000;
        private const int MaxComparisons = 3_000_000;

        private static readonly Regex Comparison = new Regex(
            @"^([+-]?[0-9]{0,6})n([+-][0-9]{1,6})?\z", RegexOptions.CultureInvariant);

        private static readonly Regex MarginBox = new Regex(@"@[a-z0-9_-]+\s*\{[^}]*\}?",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Nothing in a PDF is pointed at, so these are not missed.</summary>
        private static readonly Regex Interactive = new Regex(@":(?:hover|focus|active|visited|focus-\w+)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex Pseudo = new Regex(@"::?(before|after)\s*\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.RightToLeft);

        /// <summary>Rules by the last part of the selector, for example "#id", ".class", "p" or "*".</summary>
        private readonly Dictionary<string, List<Rule>> _rules = new Dictionary<string, List<Rule>>(StringComparer.Ordinal);

        private readonly List<string> _ignored = new List<string>();
        private readonly string _media;
        private int _count;
        private int _comparisons;

        /// <param name="media">Media type, for example "print" or "screen".</param>
        public StyleSheet(string media = "print")
        {
            _media = media;
        }

        /// <summary>Gets the declarations of "@page".</summary>
        public Dictionary<string, string> PageStyles { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Gets selectors and at-rules that are not supported.</summary>
        public IReadOnlyList<string> Ignored => _ignored;

        public bool HasPseudoElements { get; private set; }

        /// <summary>Adds the rules of a style sheet.</summary>
        /// <param name="css">The rules.</param>
        /// <param name="media">Media queries of the whole style sheet.</param>
        public void Add(string css, string media = "")
        {
            if (Css.Trim(media).Length == 0 || AppliesTo(media))
                Parse(Css.RemoveComments(css, true), 0);
        }

        /// <summary>Gets the declarations that apply to an element.</summary>
        /// <param name="element">The element.</param>
        /// <param name="pseudo">"before" or "after" for the declarations of a pseudo-element.</param>
        public (Dictionary<string, string> Normal, Dictionary<string, string> Important) Match(
            MarkupNode element, string pseudo = "")
        {
            var matches = new List<Rule>();
            void Find(string key)
            {
                if (!_rules.TryGetValue(pseudo + key, out var rules))
                    return;
                foreach (var rule in rules)
                {
                    if (Matches(rule.Selector, element))
                        matches.Add(rule);
                }
            }

            Find("*");
            Find(element.Name);
            if (element.GetAttribute("id") is string id)
                Find("#" + id);
            var classes = element.Classes;
            for (var i = 0; i < classes.Length; i++)
            {
                if (Array.IndexOf(classes, classes[i]) == i)
                    Find("." + classes[i]);
            }
            matches.Sort((a, b) => a.Specificity != b.Specificity
                ? a.Specificity.CompareTo(b.Specificity)
                : a.Order.CompareTo(b.Order));

            var normal = new Dictionary<string, string>(StringComparer.Ordinal);
            var important = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var rule in matches)
            {
                Css.Replace(normal, rule.Normal);
                Css.Replace(important, rule.Important);
            }

            return (normal, important);
        }

        /// <summary>Shortens a text for a message.</summary>
        internal static string Shorten(string text, int length)
        {
            if (text.Length <= length)
                return text;
            var end = char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;
            return text.Substring(0, end);
        }

        private void Parse(string css, int depth)
        {
            var position = 0;
            while (position < css.Length)
            {
                var open = css.IndexOfAny(new[] { '{', ';' }, position);
                if (open < 0)
                    return;
                var prelude = Css.Trim(css.Substring(position, open - position));
                position = open + 1;
                if (css[open] == ';')
                    continue;

                for (var level = 1; level > 0 && position < css.Length; position++)
                {
                    position = css.IndexOfAny(new[] { '{', '}' }, position);
                    if (position < 0)
                    {
                        position = css.Length;
                        break;
                    }
                    level += css[position] == '{' ? 1 : -1;
                }
                var body = css.Substring(open + 1, position - open - 1).TrimEnd('}');

                if (!prelude.StartsWith("@", StringComparison.Ordinal))
                {
                    AddRule(prelude, body);
                    continue;
                }

                var end = 1;
                while (end < prelude.Length && (IsWord(prelude[end]) || prelude[end] == '-'))
                    end++;
                var name = prelude.Substring(1, end - 1).ToLowerInvariant();
                if (name == "media")
                {
                    if (depth < 3 && AppliesTo(prelude.Substring(end)))
                        Parse(body, depth + 1);
                }
                else if (name == "page" && end == prelude.Length)
                {
                    AddPageRule(body);
                }
                else if (name != "font-face" && name != "charset" && name != "import" && name != "keyframes" &&
                    !name.EndsWith("-keyframes", StringComparison.Ordinal))
                {
                    Ignore(prelude);
                }
            }
        }

        private void AddPageRule(string body)
        {
            // Boxes in the margins are at-rules inside of the rule.
            var plain = MarginBox.Replace(body, "");
            var (normal, important) = Css.ParseDeclarations(plain);
            Css.Replace(PageStyles, normal);
            Css.Replace(PageStyles, important);
            if (plain.Length != body.Length)
                Ignore("@page margin boxes");
        }

        /// <summary>
        /// Checks media queries. Conditions such as "(max-width: 600px)" are not evaluated: they are taken as met for
        /// print, where they have little use, and as not met for other media.
        /// </summary>
        private bool AppliesTo(string queries)
        {
            if (Regex.IsMatch(queries, @"\bnot\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                return false;
            if (_media == "print")
                return Regex.IsMatch(queries, @"\b(?:print|all)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            foreach (var query in queries.Split(','))
            {
                var words = Css.Words(query.ToLowerInvariant());
                var last = words.Length == 2 && words[0] == "only" ? 1 : 0;
                if (words.Length == last + 1 && (words[last] == "all" || words[last] == _media))
                    return true;
            }

            return false;
        }

        private void Ignore(string name)
        {
            name = TextRun.Clean(string.Join(" ", Css.Words(name.Length > 2000 ? name.Substring(0, 2000) : name)));
            if (name.Length > 80)
                name = Shorten(name, 77) + "...";
            if (_ignored.Count < 10 && !_ignored.Contains(name))
                _ignored.Add(name);
        }

        private void AddRule(string selectors, string body)
        {
            var (normal, important) = Css.ParseDeclarations(body);

            foreach (var selector in SplitSelectors(selectors))
            {
                if (selector.Length > MaxSelectorLength)
                {
                    Ignore(selector.Substring(0, 100));
                    continue;
                }

                var pseudo = "";
                var plain = selector;
                var match = Pseudo.Match(selector);
                if (match.Success)
                {
                    pseudo = match.Groups[1].Value.ToLowerInvariant();
                    plain = selector.Substring(0, match.Index);
                    if (plain.Length == 0 || Css.IsSpace(plain[plain.Length - 1]) || plain[plain.Length - 1] == '>')
                        plain += "*";
                }

                var parts = ParseSelector(plain);
                if (parts == null)
                {
                    if (Css.Trim(selector).Length > 0 && !Interactive.IsMatch(selector))
                        Ignore(selector);
                    continue;
                }
                HasPseudoElements |= pseudo.Length > 0;
                if (++_count > MaxRules)
                    throw new ConversionException("The style sheets have more than " + MaxRules + " rules");

                var last = parts[0].Simple;
                var key = pseudo + (last.Ids.Count > 0 ? "#" + last.Ids[0]
                    : last.Classes.Count > 0 ? "." + last.Classes[0] : last.Tag ?? "*");
                if (!_rules.TryGetValue(key, out var rules))
                    _rules[key] = rules = new List<Rule>();
                rules.Add(new Rule(parts, _count, normal, important));
            }
        }

        /// <summary>Splits at commas, but not at those inside of ":not()".</summary>
        private static List<string> SplitSelectors(string selectors)
        {
            if (selectors.IndexOf(":not(", StringComparison.OrdinalIgnoreCase) < 0)
                return Css.Split(selectors, ',');

            var result = new List<string>();
            var start = 0;
            var depth = 0;
            for (var i = 0; i < selectors.Length; i++)
            {
                if (selectors[i] == '(')
                {
                    depth++;
                }
                else if (selectors[i] == ')')
                {
                    depth = Math.Max(0, depth - 1);
                }
                else if (selectors[i] == ',' && depth == 0)
                {
                    result.Add(selectors.Substring(start, i - start));
                    start = i + 1;
                }
            }
            result.Add(selectors.Substring(start));

            return result;
        }

        /// <summary>Parses a selector, last compound first. The result is null if it is not supported.</summary>
        private static List<Compound>? ParseSelector(string selector)
        {
            var parts = new List<Compound>();
            var position = 0;
            while (true)
            {
                while (position < selector.Length && Css.IsSpace(selector[position]))
                    position++;
                if (position >= selector.Length)
                    break;
                if (selector[position] == '>')
                {
                    if (parts.Count > 0)
                        parts[parts.Count - 1].IsParent = true;
                    position++;
                    continue;
                }
                var compound = ParseCompound(selector, ref position, true);
                if (compound == null)
                    return null;
                parts.Add(compound);
            }
            parts.Reverse();

            return parts.Count == 0 || parts.Count > 20 ? null : parts;
        }

        private static Compound? ParseCompound(string selector, ref int position, bool allowsExcluded)
        {
            var result = new Compound();
            var start = position;
            if (selector[position] == '*')
            {
                position++;
            }
            else if (IsLetter(selector[position]))
            {
                while (position < selector.Length && (IsWord(selector[position]) || selector[position] == '-'))
                    position++;
                result.Simple.Tag = selector.Substring(start, position - start).ToLowerInvariant();
            }

            while (position < selector.Length && !Css.IsSpace(selector[position]) && selector[position] != '>')
            {
                var type = selector[position++];
                var nameStart = position;
                while (position < selector.Length &&
                    (IsWord(selector[position]) || selector[position] == '-' || selector[position] >= '\u0080'))
                    position++;
                var name = selector.Substring(nameStart, position - nameStart);
                if (name.Length == 0)
                    return null;
                if (type == '#')
                {
                    result.Simple.Ids.Add(name);
                }
                else if (type == '.')
                {
                    result.Simple.Classes.Add(name);
                }
                else if (type != ':' || !ParsePseudoClass(result, name.ToLowerInvariant(), selector, ref position, allowsExcluded))
                {
                    return null;
                }
            }

            return position == start ? null : result;
        }

        private static bool ParsePseudoClass(Compound result, string name, string selector, ref int position, bool allowsExcluded)
        {
            string? arguments = null;
            if (position < selector.Length && selector[position] == '(')
            {
                var start = position + 1;
                var depth = 0;
                for (; position < selector.Length; position++)
                {
                    if (selector[position] == '(')
                        depth++;
                    else if (selector[position] == ')' && --depth == 0)
                        break;
                }
                if (position >= selector.Length)
                    return false;
                arguments = selector.Substring(start, position++ - start);
            }

            if (name == "root" && arguments == null)
            {
                result.Simple.Tag = result.Simple.Tag == null || result.Simple.Tag == "html" ? "html" : "";
                return true;
            }
            if (name != "not")
                return ParsePosition(result.Simple.Positions, name, arguments);
            if (!allowsExcluded || arguments == null)
                return false;

            foreach (var excluded in arguments.Split(','))
            {
                var trimmed = Css.Trim(excluded);
                var match = Interactive.Match(trimmed);
                // Nothing in a PDF is pointed at, so these exclude nothing.
                if (match.Success && match.Length == trimmed.Length)
                    continue;
                var end = 0;
                var compound = trimmed.Length == 0 ? null : ParseCompound(trimmed, ref end, false);
                if (compound == null || end < trimmed.Length)
                    return false;
                result.Excluded.Add(compound.Simple);
            }
            return true;
        }

        /// <summary>Parses a pseudo-class that depends on the place among the siblings.</summary>
        private static bool ParsePosition(List<Position> positions, string name, string? arguments)
        {
            var isType = name.EndsWith("-of-type", StringComparison.Ordinal);
            if (!isType && !name.EndsWith("-child", StringComparison.Ordinal))
                return false;
            var kind = name.Substring(0, name.Length - (isType ? 8 : 6));

            if (arguments == null)
            {
                if (kind != "first" && kind != "last" && kind != "only")
                    return false;
                if (kind != "last")
                    positions.Add(new Position(false, isType, 0, 1));
                if (kind != "first")
                    positions.Add(new Position(true, isType, 0, 1));
                return true;
            }
            if (kind != "nth" && kind != "nth-last")
                return false;

            var formula = string.Concat(Css.Words(arguments.ToLowerInvariant()));
            formula = formula == "odd" ? "2n+1" : formula == "even" ? "2n" : formula;
            var step = 0;
            int start;
            var match = Comparison.Match(formula);
            if (match.Success)
            {
                var number = match.Groups[1].Value;
                step = number.Length == 0 || number == "+" ? 1 : number == "-" ? -1 : ParseInt(number);
                start = match.Groups[2].Success ? ParseInt(match.Groups[2].Value) : 0;
            }
            else if (Regex.IsMatch(formula, @"^[+-]?[0-9]{1,6}\z"))
            {
                start = ParseInt(formula);
            }
            else
            {
                return false;
            }
            positions.Add(new Position(kind == "nth-last", isType, step, start));
            return true;
        }

        private static int ParseInt(string value) => int.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

        private bool Matches(List<Compound> parts, MarkupNode element)
        {
            if (!MatchesCompound(parts[0], element))
                return false;

            // Taking the nearest ancestor first finds all matches, except for some selectors that mix both combinators
            var current = element.Parent;
            for (var i = 1; i < parts.Count; i++)
            {
                while (current != null && !MatchesCompound(parts[i], current))
                {
                    if (parts[i].IsParent)
                        return false;
                    current = current.Parent;
                }
                if (current == null)
                    return false;
                current = current.Parent;
            }

            return true;
        }

        private bool MatchesCompound(Compound part, MarkupNode element)
        {
            if (!MatchesSimple(part.Simple, element))
                return false;
            foreach (var excluded in part.Excluded)
            {
                if (MatchesSimple(excluded, element))
                    return false;
            }

            return true;
        }

        private bool MatchesSimple(Simple simple, MarkupNode element)
        {
            if (++_comparisons > MaxComparisons)
                throw new ConversionException("The style sheets are too complex");

            if (simple.Tag != null && simple.Tag != element.Name)
                return false;
            foreach (var id in simple.Ids)
            {
                if (element.GetAttribute("id") != id)
                    return false;
            }
            foreach (var name in simple.Classes)
            {
                if (Array.IndexOf(element.Classes, name) < 0)
                    return false;
            }
            foreach (var position in simple.Positions)
            {
                if (!MatchesPosition(position, element))
                    return false;
            }

            return true;
        }

        private static bool MatchesPosition(Position position, MarkupNode element)
        {
            if (element.Positions == null)
                CountSiblings(element);
            var distance = element.Positions![(position.IsType ? 2 : 0) + (position.FromEnd ? 1 : 0)] - position.Start;
            return position.Step == 0 ? distance == 0 : distance % position.Step == 0 && distance / position.Step >= 0;
        }

        /// <summary>Counts all siblings at once, since a table can have thousands of rows.</summary>
        private static void CountSiblings(MarkupNode element)
        {
            var siblings = element.Parent == null
                ? new List<MarkupNode> { element }
                : element.Parent.Children.Where(child => !child.IsText).ToList();
            var types = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < siblings.Count; i++)
            {
                types.TryGetValue(siblings[i].Name, out var number);
                types[siblings[i].Name] = ++number;
                siblings[i].Positions = new[] { i + 1, siblings.Count - i, number, 0 };
            }
            foreach (var sibling in siblings)
                sibling.Positions![3] = types[sibling.Name] - sibling.Positions[2] + 1;
        }

        private static bool IsLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

        private static bool IsWord(char c) => IsLetter(c) || (c >= '0' && c <= '9') || c == '_';

        /// <summary>A place counted from one end, of the form "an+b".</summary>
        private readonly struct Position
        {
            public Position(bool fromEnd, bool isType, int step, int start)
            {
                FromEnd = fromEnd;
                IsType = isType;
                Step = step;
                Start = start;
            }

            public bool FromEnd { get; }

            /// <summary>Gets whether only siblings of the same type count.</summary>
            public bool IsType { get; }

            public int Step { get; }

            public int Start { get; }
        }

        private sealed class Simple
        {
            public string? Tag { get; set; }

            public List<string> Ids { get; } = new List<string>();

            public List<string> Classes { get; } = new List<string>();

            public List<Position> Positions { get; } = new List<Position>();

            public int Specificity =>
                Ids.Count * 1_000_000 + (Classes.Count + Positions.Count) * 1000 + (Tag != null ? 1 : 0);
        }

        /// <summary>The conditions for one element.</summary>
        private sealed class Compound
        {
            /// <summary>Gets or sets whether the element must be the parent of the next one.</summary>
            public bool IsParent { get; set; }

            public Simple Simple { get; } = new Simple();

            /// <summary>Gets what ":not()" excludes.</summary>
            public List<Simple> Excluded { get; } = new List<Simple>();
        }

        private sealed class Rule
        {
            public Rule(List<Compound> selector, int order,
                Dictionary<string, string> normal, Dictionary<string, string> important)
            {
                Selector = selector;
                Order = order;
                Normal = normal;
                Important = important;
                Specificity = selector.Sum(part => part.Simple.Specificity + part.Excluded.Sum(simple => simple.Specificity));
            }

            public List<Compound> Selector { get; }

            public int Specificity { get; }

            public int Order { get; }

            public Dictionary<string, string> Normal { get; }

            public Dictionary<string, string> Important { get; }
        }
    }
}
