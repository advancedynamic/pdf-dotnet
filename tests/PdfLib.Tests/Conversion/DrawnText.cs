using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using PdfLib.Document;

namespace PdfLib.Tests.Conversion
{
    /// <summary>Text drawn on a page with a standard font, read from the content stream.</summary>
    internal sealed class DrawnText
    {
        public string Text { get; private set; } = "";

        public double X { get; private set; }

        public double Y { get; private set; }

        public double Size { get; private set; }

        public string Font { get; private set; } = "";

        public string Color { get; private set; } = "";

        public static List<List<DrawnText>> Read(PdfDocument pdf)
        {
            var pages = new List<List<DrawnText>>();
            foreach (var page in pdf.Pages)
            {
                var texts = new List<DrawnText>();
                var fonts = page.Graphics.GetFonts();
                var (color, font, size, x, y) = ("", "", 0.0, 0.0, 0.0);
                foreach (var line in page.GetContent().Split('\n'))
                {
                    Match match;
                    double Number(int group) => double.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
                    if ((match = Regex.Match(line, @"^([\d. ]+) rg$")).Success)
                        color = match.Groups[1].Value;
                    else if ((match = Regex.Match(line, @"^/(\S+) ([\d.]+) Tf$")).Success)
                        (font, size) = (fonts[match.Groups[1].Value].Name, Number(2));
                    else if ((match = Regex.Match(line, @" (-?[\d.]+) (-?[\d.]+) Tm$")).Success)
                        (x, y) = (Number(1), Number(2));
                    else if ((match = Regex.Match(line, @"^\((.*)\) Tj$")).Success)
                        texts.Add(new DrawnText { Text = Decode(match.Groups[1].Value), X = x, Y = y, Size = size, Font = font, Color = color });
                }
                pages.Add(texts);
            }
            return pages;
        }

        /// <summary>Gets one string for each page, with lines and segments separated by |.</summary>
        public static string[] ReadStrings(PdfDocument pdf) =>
            Read(pdf).Select(texts => string.Join("|", texts.Select(text => text.Text))).ToArray();

        /// <summary>Finds the first drawn text that contains a string.</summary>
        public static DrawnText Find(PdfDocument pdf, string text) => Read(pdf).SelectMany(page => page).First(drawn => drawn.Text.Contains(text));

        private static string Decode(string text)
        {
            text = Regex.Replace(text, @"\\([0-7]{3}|.)", match => match.Groups[1].Length == 3
                ? ((char)Convert.ToInt32(match.Groups[1].Value, 8)).ToString()
                : match.Groups[1].Value);
            return text.Replace('\u0095', '\u2022');
        }
    }
}
