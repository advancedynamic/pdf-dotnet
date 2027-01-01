using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FluentAssertions;
using PdfLib.Html;
using PdfLib.Page;
using Xunit;

namespace PdfLib.Tests.Html
{
    /// <summary>
    /// Compares the place and look of everything on the pages with HtmlCases.txt, which the PHP version of this library
    /// made from the documents of its tests and from random ones. Places may differ by 0.03 points.
    /// </summary>
    public class HtmlLayoutTests
    {
        private static readonly Lazy<List<Case>> Cases = new Lazy<List<Case>>(ReadCases);

        [Theory]
        [InlineData("")]
        [InlineData("tr-TR")]
        [InlineData("de-DE")]
        public void LayoutIsTheSameAsInThePhpVersion(string culture)
        {
            var errors = new List<string>();
            var before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                foreach (var item in Cases.Value)
                {
                    var actual = Layout(item);
                    var line = 0;
                    while (line < actual.Count && line < item.Expected.Count && IsSame(item.Expected[line], actual[line]))
                        line++;
                    if (line < Math.Max(actual.Count, item.Expected.Count))
                    {
                        errors.Add(item.Html.Substring(0, Math.Min(300, item.Html.Length)) + "\n  expected " +
                            item.Expected.ElementAtOrDefault(line) + "\n  actual   " + actual.ElementAtOrDefault(line));
                    }
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }

            Cases.Value.Count.Should().BeGreaterThan(300);
            errors.Should().BeEmpty();
        }

        [Fact]
        public void ImagesAreNeverPartsOfATable()
        {
            foreach (var display in new[] { "table", "table-row", "table-cell", "table-caption", "inline-table" })
            {
                var page = new HtmlConverter().Layout(
                    "a<img style='display:" + display + "' src='" + HtmlImageTests.DataUri + "'>b", null, Array.Empty<string>()).Pages[0];
                page.Elements.Select(element => element.Type).Should().Equal(
                    LayoutElementType.Text, LayoutElementType.Image, LayoutElementType.Text);
            }
        }

        [Fact]
        public void DeepNestingEndsWithAnExceptionOnASmallStack()
        {
            var html = string.Concat(Enumerable.Repeat("<table><tr><td>", 20)) + string.Concat(Enumerable.Repeat("<div><span>", 90)) + "x";
            System.Exception? error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    new HtmlConverter().Convert(html);
                }
                catch (System.Exception e)
                {
                    error = e;
                }
            }, 256 * 1024);
            thread.Start();
            thread.Join();

            (error == null || error is PdfLib.Exception.ConversionException).Should().BeTrue();
        }

        private static List<string> Layout(Case item)
        {
            var parts = item.Settings;
            var size = ParseNumbers(parts[0]);
            var margins = ParseNumbers(parts[1]);
            var converter = new HtmlConverter()
                .SetPageSize(PageSize.FromPoints(size[0], size[1]))
                .SetMargins(margins[0], margins[1], margins[2], margins[3])
                .SetDefaultFont(parts[2], ParseNumbers(parts[3])[0])
                .SetMediaType(parts[4])
                .EnableImages(parts[5] == "1")
                .EnableLinks(parts[6] == "1");
            var pages = converter.Layout(item.Html, parts[7].Length > 0 ? parts[7] : null, Array.Empty<string>()).Pages;

            var result = converter.Warnings.Select(warning => "W|" + Escape(warning)).ToList();
            foreach (var page in pages)
            {
                result.Add("PAGE");
                result.AddRange(page.Elements.Select(Describe));
            }

            return result;
        }

        private static string Describe(LayoutElement element)
        {
            var matrix = element.Transform;
            var clip = element.Clip;
            var start = string.Join("|",
                Format(element.X, element.Y, element.Width, element.Height),
                Format(element.Opacity),
                matrix == null ? "-" : Format(matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F),
                clip == null ? "-" : Format(new[] { clip.X, clip.Y, clip.Width, clip.Height }.Concat(clip.Radii).ToArray()));
            var link = Escape(element.Href ?? "").Replace("|", "%7C");
            switch (element.Type)
            {
                case LayoutElementType.Text:
                    var run = element.Run!;
                    return string.Join("|", "T", start, Format(run.Color), Format(run.FontSize), run.Font.Name, Format(run.LetterSpacing),
                        (run.Underline ? "u" : "") + (run.Strike ? "s" : ""), link, Escape(element.Text));
                case LayoutElementType.Image:
                    return string.Join("|", "I", start, link);
                default:
                    return string.Join("|", "R", start, Format(element.Color), element.LineWidth is double width ? Format(width) : "-",
                        element.Radii.Sum() > 0 ? Format(element.Radii) : "-", element.Dash == null ? "-"
                            : element.Dash + (element.IsVertical ? " vertical" : "") + (element.AlignsDashes ? " aligned" : ""));
            }
        }

        private static string Format(Rgba color)
        {
            var rgb = color.ToRgbColor();
            return Format(Math.Round(rgb.Red * 255), Math.Round(rgb.Green * 255), Math.Round(rgb.Blue * 255));
        }

        private static string Format(params double[] numbers) =>
            string.Join(" ", numbers.Select(number => number.ToString("0.###", CultureInfo.InvariantCulture)));

        private static bool IsSame(string expected, string actual)
        {
            if (expected == actual)
                return true;
            var left = expected.Split('|');
            var right = actual.Split('|');
            if (left[0] != right[0] || left[0] == "W" || left.Length != right.Length)
                return false;
            for (var i = 1; i < left.Length; i++)
            {
                if (left[i] == right[i])
                    continue;
                // The text itself is last, and everything before it is made of numbers or words.
                if ((left[0] == "T" && i >= 7 && i != 8) || (left[0] == "R" && i == 8))
                    return false;
                if (left[i] == "-" || right[i] == "-")
                    return false;
                var tolerance = i == 5 && left[0] != "I" ? 1 : 0.03;
                var a = ParseNumbers(left[i]);
                var b = ParseNumbers(right[i]);
                if (a.Length != b.Length || a.Where((number, index) => Math.Abs(number - b[index]) > tolerance).Any())
                    return false;
            }

            return true;
        }

        private static double[] ParseNumbers(string text) =>
            text.Split(' ').Select(number => double.Parse(number, CultureInfo.InvariantCulture)).ToArray();

        private static string Escape(string text) =>
            text.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");

        private static string Unescape(string text)
        {
            var result = new StringBuilder();
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] != '\\')
                    result.Append(text[i]);
                else
                    result.Append(text[++i] == 'n' ? '\n' : text[i] == 'r' ? '\r' : text[i] == 't' ? '\t' : '\\');
            }

            return result.ToString();
        }

        private static List<Case> ReadCases()
        {
            var cases = new List<Case>();
            using (var reader = new StreamReader(typeof(HtmlLayoutTests).Assembly.GetManifestResourceStream("HtmlCases")!))
            {
                while (reader.ReadLine() is string line)
                {
                    if (line.StartsWith("CASE ", StringComparison.Ordinal))
                        cases.Add(new Case(line.Substring(5).Split('|'), Unescape(reader.ReadLine()!)));
                    else
                        cases[cases.Count - 1].Expected.Add(line);
                }
            }

            return cases;
        }

        private sealed class Case
        {
            public Case(string[] settings, string html)
            {
                Settings = settings;
                Html = html;
            }

            public string[] Settings { get; }

            public string Html { get; }

            public List<string> Expected { get; } = new List<string>();
        }
    }
}
