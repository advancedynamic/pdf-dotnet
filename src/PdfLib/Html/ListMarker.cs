using System.Globalization;
using System.Text;

namespace PdfLib.Html
{
    /// <summary>Formats the markers of list items.</summary>
    internal static class ListMarker
    {
        private static readonly (string Digit, int Value)[] RomanDigits =
        {
            ("m", 1000), ("cm", 900), ("d", 500), ("cd", 400), ("c", 100), ("xc", 90), ("l", 50), ("xl", 40), ("x", 10), ("ix", 9),
            ("v", 5), ("iv", 4), ("i", 1),
        };

        /// <param name="type">Value of the CSS property "list-style-type".</param>
        /// <param name="number">Number of the item.</param>
        public static string Format(string type, int number)
        {
            switch (type)
            {
                case "none":
                    return "";
                case "disc":
                case "circle":
                case "square":
                    return "\u2022";
                case "lower-alpha":
                case "lower-latin":
                case "upper-alpha":
                case "upper-latin":
                    if (number < 1)
                        break;
                    return GetLetters(number, type[0] == 'u' ? 'A' : 'a') + ".";
                case "lower-roman":
                    if (number < 1 || number >= 4000)
                        break;
                    return GetRoman(number) + ".";
                case "upper-roman":
                    if (number < 1 || number >= 4000)
                        break;
                    return GetRoman(number).ToUpperInvariant() + ".";
            }

            return number.ToString(CultureInfo.InvariantCulture) + ".";
        }

        private static string GetLetters(int number, char first)
        {
            var text = "";
            for (; number > 0; number = (number - 1) / 26)
                text = (char)(first + (number - 1) % 26) + text;
            return text;
        }

        private static string GetRoman(int number)
        {
            var text = new StringBuilder();
            foreach (var (digit, value) in RomanDigits)
            {
                for (; number >= value; number -= value)
                    text.Append(digit);
            }
            return text.ToString();
        }
    }
}
