using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PdfLib.Content.Text
{
    /// <summary>
    /// Multi-line text paragraph with word wrapping.
    /// </summary>
    public sealed class Paragraph
    {
        /// <summary>
        /// Left alignment.
        /// </summary>
        public const string AlignLeft = "left";

        /// <summary>
        /// Center alignment.
        /// </summary>
        public const string AlignCenter = "center";

        /// <summary>
        /// Right alignment.
        /// </summary>
        public const string AlignRight = "right";

        /// <summary>
        /// Justified alignment.
        /// </summary>
        public const string AlignJustify = "justify";

        private string _text;
        private TextStyle _style;
        private double _x;
        private double _y;
        private double _maxWidth;
        private string _align = AlignLeft;
        private double _firstLineIndent;
        private double _paragraphSpacing;

        /// <summary>
        /// Creates a new paragraph.
        /// </summary>
        public Paragraph(string text, TextStyle style = null)
        {
            _text = text ?? string.Empty;
            _style = style ?? new TextStyle();
        }

        /// <summary>
        /// Creates a new paragraph.
        /// </summary>
        public static Paragraph Create(string text, TextStyle style = null)
        {
            return new Paragraph(text, style);
        }

        // Getters

        /// <summary>
        /// Gets the text.
        /// </summary>
        public string Text => _text;

        /// <summary>
        /// Gets the style.
        /// </summary>
        public TextStyle Style => _style;

        /// <summary>
        /// Gets the X position.
        /// </summary>
        public double X => _x;

        /// <summary>
        /// Gets the Y position.
        /// </summary>
        public double Y => _y;

        /// <summary>
        /// Gets the maximum width.
        /// </summary>
        public double MaxWidth => _maxWidth;

        /// <summary>
        /// Gets the alignment.
        /// </summary>
        public string Align => _align;

        /// <summary>
        /// Gets the first line indent.
        /// </summary>
        public double FirstLineIndent => _firstLineIndent;

        /// <summary>
        /// Gets the paragraph spacing.
        /// </summary>
        public double ParagraphSpacing => _paragraphSpacing;

        // Fluent setters

        /// <summary>
        /// Sets the text.
        /// </summary>
        public Paragraph SetText(string text)
        {
            _text = text ?? string.Empty;
            return this;
        }

        /// <summary>
        /// Sets the style.
        /// </summary>
        public Paragraph SetStyle(TextStyle style)
        {
            _style = style;
            return this;
        }

        /// <summary>
        /// Sets the position.
        /// </summary>
        public Paragraph SetPosition(double x, double y)
        {
            _x = x;
            _y = y;
            return this;
        }

        /// <summary>
        /// Sets the maximum width.
        /// </summary>
        public Paragraph SetMaxWidth(double width)
        {
            _maxWidth = width;
            return this;
        }

        /// <summary>
        /// Sets the alignment.
        /// </summary>
        public Paragraph SetAlign(string align)
        {
            _align = align;
            return this;
        }

        /// <summary>
        /// Sets the first line indent.
        /// </summary>
        public Paragraph SetFirstLineIndent(double indent)
        {
            _firstLineIndent = indent;
            return this;
        }

        /// <summary>
        /// Sets the paragraph spacing.
        /// </summary>
        public Paragraph SetParagraphSpacing(double spacing)
        {
            _paragraphSpacing = spacing;
            return this;
        }

        /// <summary>
        /// Gets the wrapped lines of text.
        /// </summary>
        public List<string> GetLines()
        {
            if (_maxWidth <= 0)
            {
                return new List<string>(_text.Split('\n'));
            }

            var lines = new List<string>();
            var paragraphs = _text.Split('\n');

            for (var paragraphIndex = 0; paragraphIndex < paragraphs.Length; paragraphIndex++)
            {
                var paragraph = paragraphs[paragraphIndex];
                var words = Regex.Split(paragraph, @"\s+");
                var nonEmptyWords = new List<string>();
                foreach (var w in words)
                {
                    if (!string.IsNullOrEmpty(w)) nonEmptyWords.Add(w);
                }

                if (nonEmptyWords.Count == 0)
                {
                    lines.Add(string.Empty);
                    continue;
                }

                var currentLine = string.Empty;
                var isFirstLine = paragraphIndex == 0 || lines.Count == 0;
                var availableWidth = isFirstLine ? _maxWidth - _firstLineIndent : _maxWidth;

                foreach (var word in nonEmptyWords)
                {
                    var testLine = string.IsNullOrEmpty(currentLine) ? word : currentLine + " " + word;
                    var testWidth = _style.GetTextWidth(testLine);

                    if (testWidth <= availableWidth)
                    {
                        currentLine = testLine;
                    }
                    else
                    {
                        if (!string.IsNullOrEmpty(currentLine))
                        {
                            lines.Add(currentLine);
                            availableWidth = _maxWidth;
                        }

                        if (_style.GetTextWidth(word) > availableWidth)
                        {
                            lines.AddRange(BreakWord(word, availableWidth));
                            currentLine = string.Empty;
                        }
                        else
                        {
                            currentLine = word;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(currentLine))
                {
                    lines.Add(currentLine);
                }
            }

            return lines;
        }

        private List<string> BreakWord(string word, double maxWidth)
        {
            var lines = new List<string>();
            var current = string.Empty;

            foreach (var c in word)
            {
                var test = current + c;
                if (_style.GetTextWidth(test) <= maxWidth)
                {
                    current = test;
                }
                else
                {
                    if (!string.IsNullOrEmpty(current))
                    {
                        lines.Add(current);
                    }
                    current = c.ToString();
                }
            }

            if (!string.IsNullOrEmpty(current))
            {
                lines.Add(current);
            }

            return lines;
        }

        /// <summary>
        /// Calculates the total height of the paragraph.
        /// </summary>
        public double GetHeight()
        {
            var lines = GetLines();
            var lineCount = lines.Count;

            if (lineCount == 0)
            {
                return 0;
            }

            var leading = _style.Leading;
            return _style.FontSize + (lineCount - 1) * leading;
        }

        /// <summary>
        /// Renders the paragraph to a content stream.
        /// </summary>
        public void Render(ContentStream stream)
        {
            var lines = GetLines();
            if (lines.Count == 0)
            {
                return;
            }

            var style = _style;
            var fontName = stream.RegisterFont(style.Font);
            var leading = style.Leading;
            var fontSize = style.FontSize;

            stream.SaveState();
            stream.SetFillColor(style.Color);
            stream.BeginText();
            stream.SetFont(fontName, fontSize);
            stream.SetTextLeading(leading);

            if (Math.Abs(style.CharacterSpacing) > 0.0001)
            {
                stream.SetCharacterSpacing(style.CharacterSpacing);
            }

            var y = _y;

            for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
            {
                var line = lines[lineIndex];
                var isFirstLine = lineIndex == 0;
                var isLastLine = lineIndex == lines.Count - 1;

                var lineWidth = style.GetTextWidth(line);
                var indent = isFirstLine ? _firstLineIndent : 0;

                double lineX;
                switch (_align)
                {
                    case AlignCenter:
                        lineX = _x + (_maxWidth - lineWidth) / 2;
                        break;
                    case AlignRight:
                        lineX = _x + _maxWidth - lineWidth;
                        break;
                    case AlignJustify:
                    default:
                        lineX = _x + indent;
                        break;
                }

                stream.SetTextMatrix(1, 0, 0, 1, lineX, y);

                if (_align == AlignJustify && !isLastLine && _maxWidth > 0)
                {
                    RenderJustifiedLine(stream, line, _maxWidth - indent, style);
                }
                else
                {
                    stream.ShowText(line);
                }

                y -= leading;
            }

            stream.EndText();
            stream.RestoreState();
        }

        private void RenderJustifiedLine(ContentStream stream, string line, double targetWidth, TextStyle style)
        {
            var words = Regex.Split(line, @"\s+");
            var nonEmptyWords = new List<string>();
            foreach (var w in words)
            {
                if (!string.IsNullOrEmpty(w)) nonEmptyWords.Add(w);
            }

            if (nonEmptyWords.Count <= 1)
            {
                stream.ShowText(line);
                return;
            }

            double totalWordWidth = 0;
            foreach (var word in nonEmptyWords)
            {
                totalWordWidth += style.GetTextWidth(word);
            }

            var extraSpace = targetWidth - totalWordWidth;
            var gaps = nonEmptyWords.Count - 1;
            var extraWordSpacing = gaps > 0 ? extraSpace / gaps : 0;

            stream.SetWordSpacing(extraWordSpacing + style.WordSpacing);
            stream.ShowText(string.Join(" ", nonEmptyWords));
            stream.SetWordSpacing(style.WordSpacing);
        }
    }
}
