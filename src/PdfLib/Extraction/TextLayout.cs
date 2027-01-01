using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PdfLib.Extraction
{
    /// <summary>Arranges the words of a page in lines and blocks in reading order.</summary>
    internal static class TextLayout
    {
        /// <summary>Smallest distance that separates two stretches of text, in parts of the font size.</summary>
        public const double WideGap = 1.0;

        /// <summary>Smallest distance between two words that counts as a space, in parts of the font size.</summary>
        private const double Space = 0.15;

        /// <summary>Overlap of two words that shows that they do not belong together, in parts of the font size.</summary>
        private const double Overlap = 0.3;

        /// <summary>Number of words to look back for a copy of a word.</summary>
        private const int MaxDuplicateDistance = 200;

        private const int MaxColumnDepth = 6;
        private const int MaxColumnLines = 2000;
        private const int MaxColumnSegments = 20000;
        private const int ColumnLookahead = 200;
        private const int MaxGutters = 16;

        /// <summary>Arranges the text of a page.</summary>
        /// <param name="pieces">The words in the order in which they were drawn.</param>
        /// <param name="rowTolerance">Largest difference in height within a line, in points.</param>
        public static List<List<TextLine>> Arrange(List<TextPiece> pieces, double? rowTolerance)
        {
            var directions = new Dictionary<int, List<TextPiece>>();
            foreach (var piece in pieces)
            {
                var degrees = (int)Math.Round(piece.Angle, MidpointRounding.AwayFromZero);
                degrees = Math.Abs(degrees) < 2 ? 0 : degrees == -180 ? 180 : degrees;
                var radians = degrees / 180.0 * Math.PI;
                piece.Start = piece.X * Math.Cos(radians) + piece.Y * Math.Sin(radians);
                piece.Baseline = piece.Y * Math.Cos(radians) - piece.X * Math.Sin(radians);
                if (!directions.TryGetValue(degrees, out var group))
                    directions[degrees] = group = new List<TextPiece>();
                group.Add(piece);
            }

            // Horizontal text first, then text in other directions.
            var blocks = new List<List<TextLine>>();
            foreach (var direction in directions.OrderBy(item => Math.Abs(item.Key)).ThenBy(item => item.Key))
            {
                foreach (var lines in SplitColumns(BuildLines(direction.Value, rowTolerance), 0))
                {
                    if (lines.Count > 0)
                        blocks.Add(lines.Select(line => CreateLine(line, direction.Key, blocks.Count)).ToList());
                }
            }

            return blocks;
        }

        /// <summary>Groups words by baseline. The lines go from top to bottom, the words in writing direction.</summary>
        private static List<List<TextPiece>> BuildLines(List<TextPiece> pieces, double? tolerance)
        {
            var lines = new List<List<TextPiece>>();
            double baseline = 0, size = 0;
            foreach (var piece in pieces.OrderByDescending(piece => piece.Baseline).ThenBy(piece => piece.Start))
            {
                // Superscripts and subscripts are smaller and may be further away.
                var largest = Math.Max(size, piece.Size);
                var limit = tolerance ?? (Math.Min(size, piece.Size) < 0.8 * largest ? 0.55 : 0.3) * largest;
                if (lines.Count == 0 || Math.Abs(piece.Baseline - baseline) > limit)
                {
                    lines.Add(new List<TextPiece> { piece });
                    baseline = piece.Baseline;
                    size = piece.Size;
                    continue;
                }

                lines[lines.Count - 1].Add(piece);
                if (piece.Size > size * 1.05)
                {
                    // The largest text defines the baseline of the line.
                    baseline = piece.Baseline;
                    size = piece.Size;
                }
            }

            return lines.Select(SortLine).ToList();
        }

        /// <summary>
        /// Sorts the words of a line and drops text that was drawn twice to look bold. Words that were drawn one after the
        /// other stay together, so that texts drawn over each other are not mixed.
        /// </summary>
        private static List<TextPiece> SortLine(List<TextPiece> line)
        {
            var chains = new List<List<TextPiece>>();
            TextPiece? previous = null;
            foreach (var piece in line.OrderBy(piece => piece.Sequence))
            {
                var gap = previous == null ? double.PositiveInfinity : piece.Start - previous.End;
                if (gap > WideGap * piece.Size || gap < -Overlap * piece.Size)
                    chains.Add(new List<TextPiece>());
                chains[chains.Count - 1].Add(piece);
                previous = piece;
            }

            var result = new List<TextPiece>();
            foreach (var piece in chains.OrderBy(chain => chain[0].Start).SelectMany(chain => chain))
            {
                if (!IsCopy(piece, result))
                    result.Add(piece);
            }

            return result;
        }

        private static bool IsCopy(TextPiece piece, List<TextPiece> others)
        {
            for (var i = others.Count - 1; i >= 0 && others.Count - 1 - i < MaxDuplicateDistance; i--)
            {
                var other = others[i];
                if (piece.Start - other.Start > 0.1 * piece.Size)
                    return false;
                if (other.Start - piece.Start < 0.1 * piece.Size && Math.Abs(other.Size - piece.Size) < 0.05 * piece.Size &&
                    Math.Abs(other.Baseline - piece.Baseline) < 0.1 * piece.Size && other.Text == piece.Text)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Finds columns of running text and puts them one after the other. Tables keep their rows: only columns whose lines
        /// are long and mostly filled, as in an article, are separated.
        /// </summary>
        private static List<List<List<TextPiece>>> SplitColumns(List<List<TextPiece>> lines, int depth)
        {
            var single = new List<List<List<TextPiece>>> { lines };
            if (depth >= MaxColumnDepth || lines.Count < 6 || lines.Count > MaxColumnLines)
                return single;
            var segments = lines.Select(GetSegments).ToList();
            if (segments.Sum(line => line.Count) > MaxColumnSegments)
                return single;

            var blocks = new List<List<List<TextPiece>>>();
            var pending = new List<List<TextPiece>>();
            for (var i = 0; i < lines.Count;)
            {
                if (!(FindGutter(segments, i) is (int, double) gutter))
                {
                    pending.Add(lines[i++]);
                    continue;
                }

                var left = new List<List<TextPiece>>();
                var right = new List<List<TextPiece>>();
                for (; i <= gutter.Last; i++)
                {
                    var before = lines[i].Where(piece => piece.Start < gutter.Position).ToList();
                    var after = lines[i].Where(piece => !(piece.Start < gutter.Position)).ToList();
                    if (before.Count > 0)
                        left.Add(before);
                    if (after.Count > 0)
                        right.Add(after);
                }

                blocks.Add(pending);
                blocks.AddRange(SplitColumns(left, depth + 1));
                blocks.AddRange(SplitColumns(right, depth + 1));
                pending = new List<List<TextPiece>>();
            }
            blocks.Add(pending);

            return blocks.Where(block => block.Count > 0).ToList();
        }

        /// <summary>
        /// Finds a vertical strip without text that separates two columns, starting at a line. The result is the last line of
        /// the columns and a position inside the strip.
        /// </summary>
        private static (int Last, double Position)? FindGutter(List<List<Segment>> segments, int first)
        {
            var candidates = new List<(double Low, double High, int Left, int Right)>
            {
                (double.NegativeInfinity, double.PositiveInfinity, 0, 0)
            };
            (int Last, double Position)? best = null;
            var end = Math.Min(segments.Count, first + ColumnLookahead);
            for (var i = first; i < end; i++)
            {
                var next = new List<(double Low, double High, int Left, int Right)>();
                foreach (var (low, high, left, right) in candidates)
                {
                    var edge = double.NegativeInfinity;
                    for (var j = 0; j <= segments[i].Count; j++)
                    {
                        var isEnd = j == segments[i].Count;
                        var start = isEnd ? double.PositiveInfinity : segments[i][j].Start;
                        var from = Math.Max(low, edge);
                        var to = Math.Min(high, start);
                        if (to - from > 0 && next.Count < MaxGutters)
                            next.Add((from, to, left + (j > 0 ? 1 : 0), right + (isEnd ? 0 : 1)));
                        if (isEnd || start >= high)
                            break;
                        edge = segments[i][j].End;
                    }
                }

                candidates = next;
                var isFound = false;
                foreach (var (low, high, left, right) in candidates)
                {
                    isFound |= left > 0 && right > 0;
                    if (left >= 3 && right >= 3 && (best == null || i > best.Value.Last))
                        best = (i, (low + high) / 2);
                }
                if (i - first > 20 && !isFound)
                    break;
            }

            if (!(best is (int, double) result))
                return null;
            var sides = segments.Skip(first).Take(result.Last - first + 1).SelectMany(line => line)
                .ToLookup(segment => segment.Start < result.Position);
            return IsRunningText(sides[true].ToList()) && IsRunningText(sides[false].ToList()) ? best : null;
        }

        private static bool IsRunningText(List<Segment> segments)
        {
            if (segments.Count < 3)
                return false;

            var widths = segments.Select(segment => segment.End - segment.Start).OrderBy(width => width).ToList();
            return (double)segments.Sum(segment => (long)segment.Length) / segments.Count >= 15 &&
                widths[widths.Count / 2] >= 0.6 * widths[widths.Count - 1];
        }

        /// <summary>Gets the stretches of a line between wide gaps.</summary>
        private static List<Segment> GetSegments(List<TextPiece> line)
        {
            var segments = new List<Segment>();
            foreach (var piece in line)
            {
                var length = Encoding.UTF8.GetByteCount(piece.Text);
                var last = segments.Count - 1;
                if (last >= 0 && piece.Start - segments[last].End < WideGap * piece.Size)
                    segments[last] = new Segment(
                        segments[last].Start, Math.Max(segments[last].End, piece.End), segments[last].Length + length + 1);
                else
                    segments.Add(new Segment(piece.Start, piece.End, length));
            }

            return segments;
        }

        private static TextLine CreateLine(List<TextPiece> pieces, int angle, int blockNumber)
        {
            var runs = new List<PositionedText>();
            var text = new StringBuilder();
            var first = pieces[0];
            var previous = first;
            var hasSpaceBefore = false;
            double end = 0, runEnd = 0, size = 0;
            var right = double.NegativeInfinity;

            void EndRun() => runs.Add(new PositionedText(
                text.ToString(), first.X, first.Y, runEnd - first.Start, first.Size, first.Font, angle, hasSpaceBefore));

            for (var i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                size = Math.Max(size, piece.Size);
                if (i > 0)
                {
                    var gap = piece.Start - end;
                    var smaller = Math.Min(piece.Size, previous.Size);
                    var hasSpace = gap > Space * smaller || gap < -Overlap * smaller ||
                        (piece.IsAfterSpace && piece.Sequence == previous.Sequence + 1);
                    if (gap >= WideGap * smaller || gap < -Overlap * smaller || piece.Font != previous.Font ||
                        Math.Abs(piece.Size - previous.Size) > 0.02 * piece.Size ||
                        Math.Abs(piece.Baseline - previous.Baseline) > 0.1 * piece.Size)
                    {
                        EndRun();
                        text.Clear();
                        first = piece;
                        hasSpaceBefore = hasSpace;
                    }
                    else if (hasSpace)
                    {
                        text.Append(' ');
                    }
                }

                text.Append(piece.Text);
                end = piece.End;
                runEnd = piece == first ? end : Math.Max(runEnd, end);
                right = Math.Max(right, end);
                previous = piece;
            }
            EndRun();

            // The largest text gives the baseline.
            var main = pieces[0];
            foreach (var piece in pieces)
            {
                if (piece.Size > main.Size * 1.05)
                    main = piece;
            }

            return new TextLine(
                runs, pieces[0].X, angle == 0 ? main.Y : pieces[0].Y, right - pieces[0].Start, size, angle, blockNumber);
        }

        /// <summary>A stretch of a line, with its length in bytes.</summary>
        private readonly struct Segment
        {
            public Segment(double start, double end, int length)
            {
                Start = start;
                End = end;
                Length = length;
            }

            public double Start { get; }

            public double End { get; }

            public int Length { get; }
        }
    }
}
