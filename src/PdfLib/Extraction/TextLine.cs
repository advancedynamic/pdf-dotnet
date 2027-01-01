using System.Collections.Generic;
using System.Text;

namespace PdfLib.Extraction
{
    /// <summary>A line of text on a page.</summary>
    public sealed class TextLine : TextBlock
    {
        internal TextLine(
            IReadOnlyList<PositionedText> runs, double x, double y, double width, double fontSize, double angle, int blockNumber)
        {
            Runs = runs;
            X = x;
            Y = y;
            Width = width;
            FontSize = fontSize;
            Angle = angle;
            BlockNumber = blockNumber;
        }

        /// <summary>Gets the stretches of text, at least one.</summary>
        public IReadOnlyList<PositionedText> Runs { get; }

        /// <summary>Gets the start of the line.</summary>
        public double X { get; }

        /// <summary>Gets the height of the baseline.</summary>
        public double Y { get; }

        /// <summary>Gets the length along the baseline.</summary>
        public double Width { get; }

        /// <summary>Gets the size of the largest text.</summary>
        public double FontSize { get; }

        /// <summary>Gets the writing direction in degrees, counter-clockwise.</summary>
        public double Angle { get; }

        /// <summary>Gets the number of the text block on the page. Each column of an article is a block of its own.</summary>
        public int BlockNumber { get; }

        /// <summary>Gets the text, with a single space between separate stretches.</summary>
        public override string GetText() => Join(Runs);

        /// <summary>Joins stretches of text that follow each other.</summary>
        internal static string Join(IReadOnlyList<PositionedText> runs)
        {
            if (runs.Count == 1)
                return runs[0].Text;

            var text = new StringBuilder();
            foreach (var run in runs)
            {
                if (text.Length > 0 && run.HasSpaceBefore)
                    text.Append(' ');
                text.Append(run.Text);
            }

            return text.ToString();
        }
    }
}
