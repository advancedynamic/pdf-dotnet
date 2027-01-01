using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PdfLib.Html
{
    /// <summary>A transformation, and the CSS properties "transform" and "transform-origin".</summary>
    internal sealed class Matrix
    {
        private const int MaxFunctions = 20;
        private const double MaxFactor = 1000;
        private const double MaxNumber = 1_000_000;

        private static readonly Regex AnglePattern = new Regex(
            @"^([+-]?(?:[0-9]+\.?[0-9]*|\.[0-9]+))(deg|rad|grad|turn)?\z", RegexOptions.CultureInvariant);

        private Matrix(double a, double b, double c, double d, double e, double f)
        {
            A = a;
            B = b;
            C = c;
            D = d;
            E = e;
            F = f;
        }

        public double A { get; }

        public double B { get; }

        public double C { get; }

        public double D { get; }

        public double E { get; }

        public double F { get; }

        /// <summary>
        /// Gets the matrix of a transformation, for the PDF axes with Y upwards.
        /// </summary>
        /// <param name="value">The CSS functions.</param>
        /// <param name="width">Width of the box, for percentages.</param>
        /// <param name="height">Height of the box.</param>
        /// <param name="fontSize">Size of the unit em.</param>
        /// <param name="rootSize">Size of the unit rem.</param>
        /// <returns>Null if there is nothing to do, or a function is not known.</returns>
        public static Matrix? Parse(string value, double width, double height, double fontSize, double rootSize)
        {
            value = Css.Trim(value).ToLowerInvariant();
            var result = new Matrix(1, 0, 0, 1, 0, 0);
            var position = 0;
            for (var count = 0; position < value.Length; count++)
            {
                var open = value.IndexOf('(', position);
                var close = open < 0 ? -1 : value.IndexOf(')', open);
                if (close < 0 || open == position || count == MaxFunctions)
                    return null;
                for (var i = position; i < open; i++)
                {
                    if (value[i] < 'a' || value[i] > 'z')
                        return null;
                }

                var arguments = value.Substring(open + 1, close - open - 1);
                if (arguments.IndexOf('(') >= 0)
                    return null;
                var matrix = GetMatrix(value.Substring(position, open - position), SplitArguments(arguments),
                    width, height, fontSize, rootSize);
                if (matrix == null)
                    return null;
                result = result.Multiply(matrix);
                position = close + 1;
                while (position < value.Length && Css.IsSpace(value[position]))
                    position++;
            }

            // CSS has Y downwards.
            return position > 0 && result.IsUsable()
                ? new Matrix(result.A, -result.B, -result.C, result.D, result.E, -result.F)
                : null;
        }

        /// <summary>
        /// Applies a transformation around a point after another one. The result is the first one alone, if the
        /// numbers get too large.
        /// </summary>
        public static Matrix? Append(Matrix? first, Matrix matrix, double x, double y)
        {
            matrix = matrix.MoveTo(x, y);
            var result = first == null ? matrix : matrix.Multiply(first);
            return result.IsUsable() ? result : first;
        }

        /// <summary>Gets the same transformation around another point.</summary>
        public Matrix MoveTo(double x, double y) =>
            new Matrix(A, B, C, D, E + x - A * x - C * y, F + y - B * x - D * y);

        /// <summary>
        /// Gets the point that stays in place, from the left and upper edge of the box.
        /// </summary>
        public static (double X, double Y) ParseOrigin(
            string value, double width, double height, double fontSize, double rootSize)
        {
            double? x = null;
            double? y = null;
            var words = Css.Words(value.ToLowerInvariant());
            for (var i = 0; i < words.Length; i++)
            {
                if (words[i] == "left" || words[i] == "right")
                    x = words[i] == "left" ? 0 : width;
                else if (words[i] == "top" || words[i] == "bottom")
                    y = words[i] == "top" ? 0 : height;
                else if (i == 0)
                    x = Css.Length(words[i], fontSize, rootSize, width);
                else if (i == 1)
                    y = Css.Length(words[i], fontSize, rootSize, height);
            }

            return (x ?? width / 2, y ?? height / 2);
        }

        private bool IsUsable()
        {
            foreach (var number in new[] { A, B, C, D, E, F })
            {
                if (!(Math.Abs(number) <= MaxNumber))
                    return false;
            }

            return true;
        }

        /// <summary>Gets the matrix that applies another one first.</summary>
        private Matrix Multiply(Matrix first) => new Matrix(
            A * first.A + C * first.B,
            B * first.A + D * first.B,
            A * first.C + C * first.D,
            B * first.C + D * first.D,
            A * first.E + C * first.F + E,
            B * first.E + D * first.F + F);

        private static Matrix? GetMatrix(
            string name, List<string> arguments, double width, double height, double fontSize, double rootSize)
        {
            var first = arguments[0];
            double? Length(string value, double percentOf) => Css.Length(value, fontSize, rootSize, percentOf);

            switch (name)
            {
                case "rotate":
                    return ParseAngle(first) is double angle
                        ? new Matrix(Math.Cos(angle), Math.Sin(angle), -Math.Sin(angle), Math.Cos(angle), 0, 0)
                        : null;

                case "scale":
                case "scalex":
                case "scaley":
                    return ParseFactor(first) is double scaleX &&
                        ParseFactor(arguments.Count > 1 ? arguments[1] : first) is double scaleY
                        ? new Matrix(name == "scaley" ? 1 : scaleX, 0, 0, name == "scalex" ? 1 : scaleY, 0, 0)
                        : null;

                case "translate":
                case "translatex":
                case "translatey":
                    var x = name == "translatey" ? 0 : Length(first, width);
                    var y = name == "translatex" ? 0
                        : Length(name == "translatey" ? first : arguments.Count > 1 ? arguments[1] : "0", height);
                    return x == null || y == null ? null : new Matrix(1, 0, 0, 1, x.Value, y.Value);

                case "skewx":
                case "skewy":
                    return ParseAngle(first) is double skew && Math.Abs(Math.Cos(skew)) >= 0.001
                        ? new Matrix(1, name == "skewy" ? Math.Tan(skew) : 0, name == "skewx" ? Math.Tan(skew) : 0, 1, 0, 0)
                        : null;

                case "matrix":
                    if (arguments.Count < 6)
                        return null;
                    var numbers = new double[6];
                    for (var i = 0; i < 6; i++)
                    {
                        if (!(ParseFactor(arguments[i]) is double number))
                            return null;
                        numbers[i] = number;
                    }
                    return new Matrix(numbers[0], numbers[1], numbers[2], numbers[3], numbers[4] * 0.75, numbers[5] * 0.75);

                default:
                    return null;
            }
        }

        private static double? ParseFactor(string value) =>
            Css.IsNumber(value) ? Math.Max(-MaxFactor, Math.Min(MaxFactor, Css.ParseNumber(value))) : (double?)null;

        private static double? ParseAngle(string value)
        {
            var match = value.Length > 100 ? Match.Empty : AnglePattern.Match(value);
            if (!match.Success)
                return null;
            var number = Css.ParseNumber(match.Groups[1].Value);
            switch (match.Groups[2].Value)
            {
                case "deg": return number * Math.PI / 180;
                case "rad": return number;
                case "grad": return number * Math.PI / 200;
                case "turn": return number * 2 * Math.PI;
                default: return number == 0 ? 0 : (double?)null;
            }
        }

        /// <summary>Splits at a comma or at spaces. There is always one argument, which can be empty.</summary>
        private static List<string> SplitArguments(string list)
        {
            var result = new List<string>();
            foreach (var part in Css.Trim(list).Split(','))
            {
                var words = Css.Words(part);
                if (words.Length == 0)
                    result.Add("");
                result.AddRange(words);
            }

            return result;
        }
    }
}
