using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PdfLib.Html
{
    /// <summary>One line of text made by <see cref="LineBreaker"/>.</summary>
    internal sealed class TextLine
    {
        /// <summary>Height of the highest box that is aligned with the top or the bottom of the line.</summary>
        private double _minimumHeight;

        private bool _growsUp;

        public List<Segment> Segments { get; } = new List<Segment>();

        /// <summary>Gets or sets the width without spaces at the end.</summary>
        public double Width { get; set; }

        /// <summary>Gets or sets the distance from the top to the baseline.</summary>
        public double Ascent { get; set; }

        /// <summary>Gets or sets the distance from the baseline to the bottom.</summary>
        public double Descent { get; set; }

        /// <summary>Gets or sets the distance from the left, if there are floats.</summary>
        public double Shift { get; set; }

        /// <summary>Gets or sets the width that is available for the line, or null if it is the whole width.</summary>
        public double? Room { get; set; }

        /// <summary>Gets or sets the free space above the line.</summary>
        public double Gap { get; set; }

        public double Height => Ascent + Descent;

        public string Text => string.Concat(Segments.Select(segment => segment.Text));

        /// <summary>Grows the line so that a run fits.</summary>
        public void Include(TextRun run)
        {
            var box = run.Box;
            if (box != null && !box.IsText)
            {
                if (box.Align == "top" || box.Align == "bottom")
                {
                    if (box.Height > _minimumHeight)
                    {
                        _minimumHeight = box.Height;
                        _growsUp = box.Align == "bottom";
                    }
                    return;
                }
                var boxAscent = GetBoxAscent(run, box);
                Ascent = Math.Max(Ascent, boxAscent);
                Descent = Math.Max(Descent, box.Height - boxAscent);
                return;
            }

            var height = run.FontSize * run.LineHeight;
            var ascent = (height - run.FontSize) / 2 + run.FontSize * 0.8;
            Ascent = Math.Max(Math.Max(Ascent, ascent + run.Rise), run.Height);
            Descent = Math.Max(Descent, height - ascent - run.Rise);
        }

        /// <summary>Makes room for boxes whose place depends on the height of everything else.</summary>
        public void Finish()
        {
            var missing = _minimumHeight - Height;
            if (missing > 0 && _growsUp)
                Ascent += missing;
            else if (missing > 0)
                Descent += missing;
        }

        /// <summary>Gets the distance from the top of the line to the top of a box in it.</summary>
        public double GetBoxTop(TextRun run, InlineBox box)
        {
            if (box.IsText)
                return Ascent - box.Ascent - run.Rise;
            return box.Align == "top" ? 0 : box.Align == "bottom" ? Height - box.Height : Ascent - GetBoxAscent(run, box);
        }

        /// <summary>Gets the offset that aligns the line in a box.</summary>
        public double GetOffset(double boxWidth, string align)
        {
            switch (align)
            {
                case "right":
                case "end":
                    return Math.Max(0, boxWidth - Width);
                case "center":
                    return Math.Max(0, (boxWidth - Width) / 2);
                default:
                    return 0;
            }
        }

        // The middle of text is half the height of an "x" above the baseline.
        private static double GetBoxAscent(TextRun run, InlineBox box) =>
            box.Align == "middle" ? box.Height / 2 + run.FontSize * 0.25 : box.Ascent + run.Rise;

        /// <summary>Text of one run in a line.</summary>
        internal sealed class Segment
        {
            private readonly StringBuilder _text;

            public Segment(TextRun run, string text, double x, double width)
            {
                Run = run;
                _text = new StringBuilder(text);
                X = x;
                Width = width;
            }

            public TextRun Run { get; }

            public string Text => _text.ToString();

            public double X { get; }

            public double Width { get; set; }

            public void Append(string text) => _text.Append(text);
        }
    }
}
