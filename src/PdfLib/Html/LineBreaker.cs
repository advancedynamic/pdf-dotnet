using System;
using System.Collections.Generic;
using System.Globalization;
using PdfLib.Font;

namespace PdfLib.Html
{
    /// <summary>
    /// Breaks styled text into lines, using the widths of the fonts. A word that does not fit on a line of its own is
    /// split between characters, so text never leaves its box and breaking always ends.
    /// </summary>
    internal sealed class LineBreaker
    {
        private const double TabWidth = 36;
        private const double Epsilon = 0.001;

        private static readonly string[] AtomicParts = { "", "\uFFFC", "" };

        /// <summary>Character widths at size 1, by font.</summary>
        private readonly Dictionary<IFont, Dictionary<int, double>> _widths = new Dictionary<IFont, Dictionary<int, double>>();

        private readonly HashSet<int> _missingSet = new HashSet<int>();
        private readonly List<int> _missing = new List<int>();

        private List<TextLine> _lines = new List<TextLine>();
        private TextLine _line = new TextLine();
        private double _x;
        private double _limit;
        private bool _hasContent;
        private List<(TextRun Run, string Text)> _word = new List<(TextRun, string)>();
        private List<(TextRun Run, string Text)> _spaces = new List<(TextRun, string)>();

        /// <summary>Gets the characters that the fonts could not show so far.</summary>
        public IReadOnlyList<int> MissingCharacters => _missing;

        /// <summary>Breaks runs into lines. A line feed in the text ends a line.</summary>
        /// <param name="runs">The text.</param>
        /// <param name="width">Width of the lines.</param>
        /// <param name="indent">Indent of the first line.</param>
        public List<TextLine> Break(List<TextRun> runs, double width, double indent = 0)
        {
            _lines = new List<TextLine>();
            _word.Clear();
            _spaces.Clear();
            _limit = Math.Max(width, 1);
            StartLine();
            _x = Math.Min(Math.Max(indent, 0), _limit / 2);
            var isOpen = false;

            foreach (var run in runs)
            {
                foreach (var part in Split(run))
                {
                    isOpen = true;
                    if (part == "\n")
                    {
                        PlaceWord();
                        _line.Include(run);
                        FinishLine();
                        isOpen = false;
                    }
                    else if (part == "\t")
                    {
                        PlaceWord();
                        PlaceTab(run);
                    }
                    else if (part.Length == 0)
                    {
                        PlaceWord();
                    }
                    else if (part[0] == ' ')
                    {
                        PlaceWord();
                        AddSpaces(run, part);
                    }
                    else
                    {
                        _word.Add((run, part));
                    }
                }
            }

            PlaceWord();
            if (isOpen)
            {
                if (!_hasContent && runs.Count > 0)
                    _line.Include(runs[runs.Count - 1]);
                FinishLine();
            }

            return _lines;
        }

        /// <summary>Gets the width of the longest word and of the longest unbroken line.</summary>
        public (double Minimum, double Maximum) Measure(List<TextRun> runs)
        {
            double minimum = 0, maximum = 0, line = 0, spaces = 0, word = 0;

            foreach (var run in runs)
            {
                foreach (var part in Split(run))
                {
                    if (part == "\n")
                    {
                        line = spaces = word = 0;
                    }
                    else if (part == "\t")
                    {
                        spaces += TabWidth;
                        word = 0;
                    }
                    else if (part.Length == 0)
                    {
                        word = 0;
                    }
                    else if (part[0] == ' ')
                    {
                        spaces += GetWidth(run, part);
                        word = 0;
                    }
                    else
                    {
                        var width = GetWidth(run, part);
                        word += run.Box != null ? run.Box.MinimumWidth : width;
                        line += spaces + width;
                        spaces = 0;
                        minimum = Math.Max(minimum, word);
                        maximum = Math.Max(maximum, line);
                    }
                }
            }

            return (minimum, maximum);
        }

        /// <summary>Gets the width of text on one line.</summary>
        public double GetWidth(TextRun run, string text)
        {
            if (run.IsAtomic)
                return run.Box != null ? run.Box.Width : run.Width;

            if (!_widths.TryGetValue(run.Font, out var widths))
                _widths[run.Font] = widths = new Dictionary<int, double>();

            double width = 0;
            var count = 0;
            for (var i = 0; i < text.Length; i++, count++)
            {
                var codePoint = GetCodePoint(text, ref i);
                if (!widths.TryGetValue(codePoint, out var characterWidth))
                    widths[codePoint] = characterWidth = MeasureCharacter(run.Font, codePoint);
                width += characterWidth;
            }

            return Math.Max(0, width * run.FontSize + count * run.LetterSpacing);
        }

        private double MeasureCharacter(IFont font, int codePoint)
        {
            if (!CodePoints.HasCharacter(font, codePoint) && _missingSet.Add(codePoint))
                _missing.Add(codePoint);

            return font.GetTextWidth(char.ConvertFromUtf32(codePoint), 1000) / 1000;
        }

        private static int GetCodePoint(string text, ref int index) =>
            char.IsHighSurrogate(text[index]) && index + 1 < text.Length
                ? char.ConvertToUtf32(text[index], text[++index])
                : text[index];

        /// <summary>
        /// Splits a run into words, groups of spaces, tabs and line feeds. An empty string marks a place inside a word
        /// where the line may end.
        /// </summary>
        private static IReadOnlyList<string> Split(TextRun run)
        {
            if (run.IsAtomic)
                return AtomicParts;

            var text = run.Text;
            var result = new List<string>();
            for (var position = 0; position < text.Length;)
            {
                var start = position;
                if (text[position] == '\n' || text[position] == '\t')
                {
                    position++;
                }
                else if (text[position] == ' ')
                {
                    while (position < text.Length && text[position] == ' ')
                        position++;
                }
                else
                {
                    while (position < text.Length && text[position] != ' ' && text[position] != '\n' && text[position] != '\t')
                        position++;
                    SplitWord(text.Substring(start, position - start), result);
                    continue;
                }
                result.Add(text.Substring(start, position - start));
            }

            return result;
        }

        /// <summary>Divides a word where a line may end: after a hyphen and around CJK characters.</summary>
        private static void SplitWord(string word, List<string> result)
        {
            var isSimple = true;
            foreach (var c in word)
                isSimple &= c != '-' && c <= '\u00FF';
            if (isSimple)
            {
                result.Add(word);
                return;
            }

            var start = 0;
            var beforePrevious = Kind.Other;
            var previous = Kind.Other;
            var previousCodePoint = 0;
            for (var i = 0; i < word.Length; i++)
            {
                var index = i;
                var codePoint = GetCodePoint(word, ref i);
                var kind = GetKind(codePoint);
                var canBreak = (previousCodePoint == '-' && (beforePrevious & (Kind.Letter | Kind.Number)) != 0 && (kind & Kind.Letter) != 0) ||
                    ((previous & Kind.Cjk) != 0 && (kind & (Kind.Letter | Kind.Number)) != 0) ||
                    ((previous & (Kind.Letter | Kind.Number | Kind.Punctuation)) != 0 && (kind & Kind.Cjk) != 0);
                if (canBreak)
                {
                    result.Add(word.Substring(start, index - start));
                    result.Add("");
                    start = index;
                }
                beforePrevious = previous;
                previous = kind;
                previousCodePoint = codePoint;
            }
            result.Add(word.Substring(start));
        }

        private static Kind GetKind(int codePoint)
        {
            var kind = Kind.Other;
            switch (CharUnicodeInfo.GetUnicodeCategory(char.ConvertFromUtf32(codePoint), 0))
            {
                case UnicodeCategory.UppercaseLetter:
                case UnicodeCategory.LowercaseLetter:
                case UnicodeCategory.TitlecaseLetter:
                case UnicodeCategory.ModifierLetter:
                case UnicodeCategory.OtherLetter:
                    kind = Kind.Letter;
                    break;
                case UnicodeCategory.DecimalDigitNumber:
                case UnicodeCategory.LetterNumber:
                case UnicodeCategory.OtherNumber:
                    kind = Kind.Number;
                    break;
                case UnicodeCategory.ConnectorPunctuation:
                case UnicodeCategory.DashPunctuation:
                case UnicodeCategory.OpenPunctuation:
                case UnicodeCategory.ClosePunctuation:
                case UnicodeCategory.InitialQuotePunctuation:
                case UnicodeCategory.FinalQuotePunctuation:
                case UnicodeCategory.OtherPunctuation:
                    kind = Kind.Punctuation;
                    break;
            }

            var isCjk = (codePoint >= 0x2E80 && codePoint <= 0x2FD5) || codePoint == 0x3005 || codePoint == 0x3007 ||
                (codePoint >= 0x3021 && codePoint <= 0x3029) || (codePoint >= 0x3038 && codePoint <= 0x303B) ||
                (codePoint >= 0x3041 && codePoint <= 0x3096) || (codePoint >= 0x309D && codePoint <= 0x309F) ||
                (codePoint >= 0x30A1 && codePoint <= 0x30FA) || (codePoint >= 0x30FD && codePoint <= 0x30FF) ||
                (codePoint >= 0x31F0 && codePoint <= 0x31FF) || (codePoint >= 0x3400 && codePoint <= 0x4DBF) ||
                (codePoint >= 0x4E00 && codePoint <= 0x9FFF) || (codePoint >= 0xF900 && codePoint <= 0xFAFF) ||
                (codePoint >= 0xFF66 && codePoint <= 0xFF9D && codePoint != 0xFF70) ||
                (codePoint >= 0x1AFF0 && codePoint <= 0x1B16F) || (codePoint >= 0x20000 && codePoint <= 0x323AF);
            return isCjk ? kind | Kind.Cjk : kind;
        }

        private void AddSpaces(TextRun run, string spaces)
        {
            if (run.Preserve)
                _spaces.Add((run, spaces));
            else if (_hasContent && _spaces.Count == 0)
                _spaces.Add((run, " "));
        }

        private void PlaceWord()
        {
            if (_word.Count == 0)
                return;

            var word = _word;
            _word = new List<(TextRun, string)>();
            double width = 0;
            foreach (var (run, text) in word)
                width += GetWidth(run, text);
            double spaceWidth = 0;
            foreach (var (run, text) in _spaces)
                spaceWidth += GetWidth(run, text);

            if (_hasContent && _x + spaceWidth + width > _limit + Epsilon)
                FinishLine();
            PlaceSpaces();

            if (_x + width <= _limit + Epsilon)
            {
                foreach (var (run, text) in word)
                    Append(run, text);
                return;
            }

            foreach (var (run, text) in word)
            {
                for (var i = 0; i < text.Length; i++)
                {
                    var start = i;
                    if (run.IsAtomic)
                        i = text.Length - 1;
                    else
                        GetCodePoint(text, ref i);
                    var part = text.Substring(start, i - start + 1);
                    if (_hasContent && _x + GetWidth(run, part) > _limit + Epsilon)
                        FinishLine();
                    Append(run, part);
                }
            }
        }

        private void PlaceSpaces()
        {
            var spaces = _spaces;
            _spaces = new List<(TextRun, string)>();
            foreach (var (run, text) in spaces)
                Append(run, text);
        }

        private void PlaceTab(TextRun run)
        {
            PlaceSpaces();
            var x = (Math.Floor(_x / TabWidth + Epsilon) + 1) * TabWidth;
            if (x > _limit)
            {
                FinishLine();
                return;
            }

            _x = x;
            _hasContent = true;
            _line.Include(run);
        }

        private void Append(TextRun run, string text)
        {
            var width = GetWidth(run, text);
            var segments = _line.Segments;
            var last = segments.Count > 0 ? segments[segments.Count - 1] : null;

            if (last != null && last.Run == run && Math.Abs(last.X + last.Width - _x) < Epsilon)
            {
                last.Append(text);
                last.Width += width;
            }
            else
            {
                segments.Add(new TextLine.Segment(run, text, _x, width));
                _line.Include(run);
            }

            _x += width;
            _line.Width = _x;
            _hasContent = true;
        }

        private void StartLine()
        {
            _line = new TextLine();
            _x = 0;
            _hasContent = false;
        }

        private void FinishLine()
        {
            _line.Finish();
            _lines.Add(_line);
            _spaces.Clear();
            StartLine();
        }

        [Flags]
        private enum Kind
        {
            Other = 0,
            Letter = 1,
            Number = 2,
            Punctuation = 4,
            Cjk = 8,
        }
    }
}
