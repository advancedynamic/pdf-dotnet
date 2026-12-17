using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PdfLib.Rdlc.Expressions
{
    /// <summary>
    /// Parses the VB expression subset used by reports. Only names listed here or in <see cref="Functions"/>
    /// are callable: nothing is looked up by reflection.
    /// </summary>
    internal sealed class Parser
    {
        private enum Kind { Number, String, Date, Name, Symbol, End }

        private readonly struct Token
        {
            public Token(Kind kind, string text)
            {
                Kind = kind;
                Text = text;
            }

            public readonly Kind Kind;
            public readonly string Text;
        }

        private readonly List<Token> _tokens;
        private readonly RdlcFunctions? _functions;
        private int _position;
        private int _depth;

        public Parser(string source, RdlcFunctions? functions)
        {
            _tokens = Tokenize(source);
            _functions = functions;
        }

        public Node ParseAll()
        {
            var node = Or();
            if (Peek.Kind != Kind.End) throw new FormatException("Unexpected '" + Peek.Text + "'.");
            return node;
        }

        private static List<Token> Tokenize(string s)
        {
            var tokens = new List<Token>();
            int i = 0;
            while (i < s.Length)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '\'') // comment to end of line
                {
                    while (i < s.Length && s[i] != '\n') i++;
                    continue;
                }

                if (c == '"' || c == '\u201C' || c == '\u201D')
                {
                    var text = new StringBuilder();
                    for (i++; ; i++)
                    {
                        if (i >= s.Length) throw new FormatException("Unterminated string.");
                        if (s[i] == '"' || s[i] == '\u201C' || s[i] == '\u201D')
                        {
                            if (i + 1 < s.Length && s[i + 1] == '"') { text.Append('"'); i++; continue; }
                            break;
                        }

                        text.Append(s[i]);
                    }

                    i++;
                    if (i < s.Length && (s[i] == 'c' || s[i] == 'C') && (i + 1 >= s.Length || !char.IsLetterOrDigit(s[i + 1]))) i++;
                    tokens.Add(new Token(Kind.String, text.ToString()));
                }
                else if (c == '#')
                {
                    int end = s.IndexOf('#', i + 1);
                    if (end < 0) throw new FormatException("Unterminated date literal.");
                    tokens.Add(new Token(Kind.Date, s.Substring(i + 1, end - i - 1)));
                    i = end + 1;
                }
                else if (char.IsDigit(c) || c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1]))
                {
                    int start = i;
                    while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1]))) i++;
                    tokens.Add(new Token(Kind.Number, s.Substring(start, i - start)));
                    if (i < s.Length && "DdMmRrLlSsIiFf".IndexOf(s[i]) >= 0 && (i + 1 >= s.Length || !char.IsLetterOrDigit(s[i + 1]))) i++;
                }
                else if (char.IsLetter(c) || c == '_')
                {
                    int start = i;
                    while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                    var name = s.Substring(start, i - start);
                    if (name != "_") tokens.Add(new Token(Kind.Name, name));
                }
                else
                {
                    var two = i + 1 < s.Length ? s.Substring(i, 2) : "";
                    if (two is "<>" or "<=" or ">=")
                    {
                        tokens.Add(new Token(Kind.Symbol, two));
                        i += 2;
                    }
                    else if ("+-*/\\^&=<>(),.!".IndexOf(c) >= 0)
                    {
                        tokens.Add(new Token(Kind.Symbol, c.ToString()));
                        i++;
                    }
                    else
                    {
                        throw new FormatException("Unexpected character '" + c + "'.");
                    }
                }
            }

            tokens.Add(new Token(Kind.End, ""));
            return tokens;
        }

        private Token Peek => _tokens[_position];
        private Token Next() => _tokens[_position++];

        private bool Accept(string text)
        {
            var t = Peek;
            if ((t.Kind == Kind.Symbol || t.Kind == Kind.Name) && string.Equals(t.Text, text, StringComparison.OrdinalIgnoreCase))
            {
                _position++;
                return true;
            }

            return false;
        }

        private void Expect(string text)
        {
            if (!Accept(text)) throw new FormatException("Expected '" + text + "' before '" + Peek.Text + "'.");
        }

        private string Name()
        {
            if (Peek.Kind != Kind.Name) throw new FormatException("Expected a name before '" + Peek.Text + "'.");
            return Next().Text;
        }

        private Node Or()
        {
            if (++_depth > 200) throw new FormatException("Expression is nested too deeply.");
            var left = And();
            while (true)
            {
                var l = left;
                if (Accept("OrElse"))
                {
                    var r = And();
                    left = c => Bool(l, c) || Bool(r, c);
                }
                else if (Accept("Or"))
                {
                    var r = And();
                    left = c => Bool(l, c) | Bool(r, c);
                }
                else if (Accept("Xor"))
                {
                    var r = And();
                    left = c => Bool(l, c) ^ Bool(r, c);
                }
                else
                {
                    break;
                }
            }

            _depth--;
            return left;
        }

        private Node And()
        {
            var left = Not();
            while (true)
            {
                var l = left;
                if (Accept("AndAlso"))
                {
                    var r = Not();
                    left = c => Bool(l, c) && Bool(r, c);
                }
                else if (Accept("And"))
                {
                    var r = Not();
                    left = c => Bool(l, c) & Bool(r, c);
                }
                else
                {
                    return left;
                }
            }
        }

        private Node Not()
        {
            if (!Accept("Not")) return Comparison();
            if (++_depth > 200) throw new FormatException("Expression is nested too deeply.");
            var inner = Not();
            _depth--;
            return c => !Bool(inner, c);
        }

        private Node Comparison()
        {
            var left = Concat();
            while (true)
            {
                var l = left;
                string? op = null;
                foreach (var candidate in new[] { "=", "<>", "<=", ">=", "<", ">", "IsNot", "Is", "Like" })
                {
                    if (Accept(candidate))
                    {
                        op = candidate;
                        break;
                    }
                }

                if (op == null) return left;
                var r = Concat();
                switch (op)
                {
                    case "=": left = c => Values.Compare(l(c), r(c), c.Session.Culture) == 0; break;
                    case "<>": left = c => Values.Compare(l(c), r(c), c.Session.Culture) != 0; break;
                    case "<": left = c => Values.Compare(l(c), r(c), c.Session.Culture) < 0; break;
                    case ">": left = c => Values.Compare(l(c), r(c), c.Session.Culture) > 0; break;
                    case "<=": left = c => Values.Compare(l(c), r(c), c.Session.Culture) <= 0; break;
                    case ">=": left = c => Values.Compare(l(c), r(c), c.Session.Culture) >= 0; break;
                    case "Is": left = c => Values.IsNothing(l(c)) && Values.IsNothing(r(c)) || ReferenceEquals(l(c), r(c)); break;
                    case "IsNot": left = c => !(Values.IsNothing(l(c)) && Values.IsNothing(r(c))) && !ReferenceEquals(l(c), r(c)); break;
                    default: left = c => Like(Values.Text(l(c), c.Session.Culture), Values.Text(r(c), c.Session.Culture)); break;
                }
            }
        }

        private static bool Like(string text, string pattern)
        {
            // VB wildcards: * any run, ? one character, # one digit, [..] and [!..] sets.
            var regex = new StringBuilder("^");
            for (int i = 0; i < pattern.Length; i++)
            {
                char c = pattern[i];
                int close = c == '[' ? pattern.IndexOf(']', i + 1) : -1;
                if (c == '*') regex.Append(".*");
                else if (c == '?') regex.Append('.');
                else if (c == '#') regex.Append("\\d");
                else if (close > i + 1)
                {
                    var set = pattern.Substring(i + 1, close - i - 1);
                    bool negated = set[0] == '!';
                    regex.Append(negated ? "[^" : "[").Append((negated ? set.Substring(1) : set).Replace("\\", "\\\\").Replace("^", "\\^")).Append(']');
                    i = close;
                }
                else regex.Append(System.Text.RegularExpressions.Regex.Escape(c.ToString()));
            }

            return System.Text.RegularExpressions.Regex.IsMatch(text, regex.Append('$').ToString(),
                System.Text.RegularExpressions.RegexOptions.Singleline, TimeSpan.FromSeconds(1));
        }

        private Node Concat()
        {
            var left = Additive();
            while (Accept("&"))
            {
                var l = left;
                var r = Additive();
                left = c => Values.Text(l(c), c.Session.Culture) + Values.Text(r(c), c.Session.Culture);
            }

            return left;
        }

        private Node Additive()
        {
            var left = Modulo();
            while (true)
            {
                var l = left;
                if (Accept("+"))
                {
                    var r = Modulo();
                    left = c =>
                    {
                        object? a = l(c), b = r(c);
                        if (a is string x && b is string y) return x + y;
                        return Values.Number(a, c.Session.Culture) + Values.Number(b, c.Session.Culture);
                    };
                }
                else if (Accept("-"))
                {
                    var r = Modulo();
                    left = c => Values.Number(l(c), c.Session.Culture) - Values.Number(r(c), c.Session.Culture);
                }
                else
                {
                    return left;
                }
            }
        }

        private Node Modulo()
        {
            var left = IntegerDivision();
            while (Accept("Mod"))
            {
                var l = left;
                var r = IntegerDivision();
                left = c => Values.Number(l(c), c.Session.Culture) % Values.Number(r(c), c.Session.Culture);
            }

            return left;
        }

        private Node IntegerDivision()
        {
            var left = Product();
            while (Accept("\\"))
            {
                var l = left;
                var r = Product();
                left = c => decimal.Truncate(Math.Round(Values.Number(l(c), c.Session.Culture)) /
                                             Math.Round(Values.Number(r(c), c.Session.Culture)));
            }

            return left;
        }

        private Node Product()
        {
            var left = Unary();
            while (true)
            {
                var l = left;
                if (Accept("*"))
                {
                    var r = Unary();
                    left = c => Values.Number(l(c), c.Session.Culture) * Values.Number(r(c), c.Session.Culture);
                }
                else if (Accept("/"))
                {
                    var r = Unary();
                    // Division is floating point in VB: dividing by zero gives Infinity or NaN.
                    left = c => (double)Values.Number(l(c), c.Session.Culture) / (double)Values.Number(r(c), c.Session.Culture);
                }
                else
                {
                    return left;
                }
            }
        }

        private Node Unary()
        {
            if (++_depth > 200) throw new FormatException("Expression is nested too deeply.");
            Node node;
            if (Accept("-"))
            {
                var inner = Unary();
                node = c => -Values.Number(inner(c), c.Session.Culture);
            }
            else if (Accept("+"))
            {
                node = Unary();
            }
            else
            {
                node = Power();
            }

            _depth--;
            return node;
        }

        private Node Power()
        {
            var left = Postfix();
            while (Accept("^"))
            {
                var l = left;
                var r = Accept("-") ? Negate(Postfix()) : Postfix();
                left = c => Math.Pow((double)Values.Number(l(c), c.Session.Culture), (double)Values.Number(r(c), c.Session.Culture));
            }

            return left;
        }

        private static Node Negate(Node inner) => c => -Values.Number(inner(c), c.Session.Culture);

        private Node Postfix()
        {
            var node = Primary();
            while (Accept("."))
            {
                var member = Name();
                var args = Accept("(") ? Arguments() : new List<Node>();
                node = Members.Instance(node, member, args);
            }

            return node;
        }

        private Node Primary()
        {
            var token = Next();
            switch (token.Kind)
            {
                case Kind.Number:
                {
                    object number = token.Text.IndexOf('.') < 0 && int.TryParse(token.Text, out var i)
                        ? i
                        : decimal.Parse(token.Text, CultureInfo.InvariantCulture);
                    return _ => number;
                }
                case Kind.String:
                {
                    var text = token.Text;
                    return _ => text;
                }
                case Kind.Date:
                {
                    object date = DateTime.Parse(token.Text, CultureInfo.InvariantCulture);
                    return _ => date;
                }
                case Kind.Symbol when token.Text == "(":
                {
                    var inner = Or();
                    Expect(")");
                    return inner;
                }
                case Kind.Name:
                    return Named(token.Text);
                default:
                    throw new FormatException("Unexpected '" + token.Text + "'.");
            }
        }

        private List<Node> Arguments()
        {
            var args = new List<Node>();
            if (Accept(")")) return args;
            do
            {
                args.Add(Peek.Kind == Kind.Symbol && Peek.Text is "," or ")" ? _ => null : Or());
            }
            while (Accept(","));
            Expect(")");
            return args;
        }

        private Node Named(string first)
        {
            switch (first.ToLowerInvariant())
            {
                case "true": return _ => true;
                case "false": return _ => false;
                case "nothing": return _ => null;
                case "vbcrlf":
                case "vbnewline": return _ => "\n";
                case "vblf": return _ => "\n";
                case "vbtab": return _ => " ";
                case "fields":
                    // Fields on its own is the whole collection, usually handed to a custom function.
                    return Peek.Kind == Kind.Symbol && Peek.Text is "!" or "(" or "." ? Field() : Row();
                case "parameters": return Parameter();
                case "globals": return Global();
                case "new": return NewObject();
                case "reportitems":
                case "variables":
                case "user":
                    throw new FormatException("The " + first + " collection is not supported.");
            }

            var path = new List<string> { first };
            while (Peek.Text == "." && Peek.Kind == Kind.Symbol && _tokens[_position + 1].Kind == Kind.Name)
            {
                _position++;
                path.Add(Name());
                if (Peek.Text == "(") break;
            }

            var args = Accept("(") ? Arguments() : null;

            if (path.Count > 1 && path[0].Equals("Code", StringComparison.OrdinalIgnoreCase))
            {
                if (_functions == null || !_functions.TryGet(path[1], out var custom))
                    throw new FormatException("Custom function Code." + path[1] + " is not registered in RdlcFunctions.");
                if (path.Count > 2) throw new FormatException("Unsupported use of Code." + path[1] + ".");
                var list = args?.ToArray() ?? Array.Empty<Node>();
                return c =>
                {
                    var values = new object?[list.Length];
                    for (int i = 0; i < list.Length; i++) values[i] = list[i](c);
                    return custom(values);
                };
            }

            return Members.Static(path, args);
        }

        private string Member()
        {
            if (Accept("!")) return Name();
            Expect("(");
            if (Peek.Kind != Kind.String) throw new FormatException("Only constant names are supported in collection lookups.");
            var name = Next().Text;
            Expect(")");
            return name;
        }

        private static Node Row() => c =>
        {
            var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            if (c.CurrentData is { } data && c.CurrentRow is { } row)
                foreach (var field in data.Fields)
                    values[field.Key] = row[field.Value];
            return values;
        };

        private Node Field()
        {
            var name = Member();
            string property = "Value";
            if (Accept(".")) property = Name();
            if (property.Equals("IsMissing", StringComparison.OrdinalIgnoreCase))
                return c => !(c.CurrentData?.Fields.ContainsKey(name) ?? false);
            if (!property.Equals("Value", StringComparison.OrdinalIgnoreCase))
                throw new FormatException("Field property '" + property + "' is not supported.");
            return c =>
            {
                var data = c.CurrentData ?? throw new RdlcException(c.Session.ReportName, "Field " + name, "The field is used outside a data set.");
                if (!data.Fields.TryGetValue(name, out var index))
                    throw new RdlcException(c.Session.ReportName, "Field " + name, "Data set '" + data.Name + "' has no field '" + name + "'.");
                return c.CurrentRow?[index];
            };
        }

        private Node Parameter()
        {
            var name = Member();
            if (Accept("."))
            {
                var property = Name();
                if (!property.Equals("Value", StringComparison.OrdinalIgnoreCase) &&
                    !property.Equals("Label", StringComparison.OrdinalIgnoreCase))
                    throw new FormatException("Parameter property '" + property + "' is not supported.");
            }

            return c => c.Session.Parameters.TryGetValue(name, out var value)
                ? value
                : throw new RdlcException(c.Session.ReportName, "Parameter " + name, "The report does not declare it.");
        }

        private Node Global()
        {
            var name = Member();
            switch (name.ToLowerInvariant())
            {
                case "pagenumber":
                case "overallpagenumber": return c => c.Session.PageNumber;
                case "totalpages":
                case "overalltotalpages": return c => c.Session.TotalPages;
                case "executiontime": return c => c.Session.ExecutionTime;
                case "reportname": return c => c.Session.ReportName;
                default: throw new FormatException("Globals!" + name + " is not supported.");
            }
        }

        private Node NewObject()
        {
            var path = new List<string> { Name() };
            while (Accept(".")) path.Add(Name());
            if (!path[path.Count - 1].Equals("CultureInfo", StringComparison.OrdinalIgnoreCase))
                throw new FormatException("Creating " + string.Join(".", path) + " is not supported.");
            Expect("(");
            var args = Arguments();
            if (args.Count < 1) throw new FormatException("CultureInfo needs a name.");
            return Members.Culture(args[0]);
        }

        private static bool Bool(Node node, Context c) => Values.Boolean(node(c), c.Session.Culture);
    }
}
