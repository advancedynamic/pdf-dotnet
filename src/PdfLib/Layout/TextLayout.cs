using System;
using System.Collections.Generic;
using System.Text;

namespace PdfLib.Layout
{
    /// <summary>A run of text with one style.</summary>
    public sealed class PdfTextRun
    {
        /// <summary>Creates a run.</summary>
        public PdfTextRun(string text, PdfTextStyle style)
        {
            Text = text ?? "";
            Style = style ?? throw new ArgumentNullException(nameof(style));
        }

        /// <summary>The text. Line breaks start new lines.</summary>
        public string Text { get; }

        /// <summary>The style.</summary>
        public PdfTextStyle Style { get; }
    }

    /// <summary>A paragraph made of styled runs.</summary>
    public sealed class PdfParagraph
    {
        /// <summary>Creates an empty paragraph.</summary>
        public PdfParagraph()
        {
        }

        /// <summary>Creates a paragraph with a single run.</summary>
        public PdfParagraph(string text, PdfTextStyle style, PdfAlign align = PdfAlign.Left)
        {
            Runs.Add(new PdfTextRun(text, style));
            Align = align;
        }

        /// <summary>The runs.</summary>
        public List<PdfTextRun> Runs { get; } = new List<PdfTextRun>();

        /// <summary>Horizontal alignment.</summary>
        public PdfAlign Align { get; set; }

        /// <summary>Extra space above, in points.</summary>
        public double SpaceBefore { get; set; }

        /// <summary>Extra space below, in points.</summary>
        public double SpaceAfter { get; set; }

        /// <summary>Indent of the whole paragraph from the left, in points.</summary>
        public double LeftIndent { get; set; }
    }

    /// <summary>Text wrapped to a width, ready to be measured and drawn.</summary>
    public sealed class PdfTextBlock
    {
        internal readonly List<Line> Lines = new List<Line>();

        /// <summary>Total height in points.</summary>
        public double Height { get; private set; }

        /// <summary>Number of wrapped lines.</summary>
        public int LineCount => Lines.Count;

        /// <summary>Offsets from the top at which the block can be cut without halving a line.</summary>
        public IEnumerable<double> LineBoundaries()
        {
            double y = 0;
            foreach (var line in Lines)
            {
                yield return y;
                y += line.Height;
            }

            yield return y;
        }

        /// <summary>Wraps paragraphs to the given width.</summary>
        /// <param name="fonts">The fonts.</param>
        /// <param name="paragraphs">The text.</param>
        /// <param name="width">Width in points.</param>
        /// <param name="missingGlyph">
        /// Called with each character that no font has; a box is drawn in its place. Without it, such a
        /// character throws.
        /// </param>
        public static PdfTextBlock Create(FontLibrary fonts, IEnumerable<PdfParagraph> paragraphs, double width,
            Action<int>? missingGlyph = null)
        {
            var block = new PdfTextBlock();
            foreach (var paragraph in paragraphs)
                block.Add(fonts, paragraph, width, missingGlyph);
            return block;
        }

        private void Add(FontLibrary fonts, PdfParagraph paragraph, double width, Action<int>? missingGlyph)
        {
            double available = Math.Max(1, width - paragraph.LeftIndent);
            var atoms = Shape(fonts, paragraph, missingGlyph);
            var line = NewLine(paragraph);
            line.SpaceBefore = paragraph.SpaceBefore;
            int i = 0;
            while (i < atoms.Count)
            {
                if (atoms[i].CodePoint == '\n')
                {
                    line.Include(atoms[i]);
                    Commit(line);
                    line = NewLine(paragraph);
                    i++;
                    continue;
                }

                // A word is a run of non-space characters; spaces are taken one at a time.
                int end = i + 1;
                if (atoms[i].CodePoint != ' ')
                {
                    while (end < atoms.Count && atoms[end].CodePoint != ' ' && atoms[end].CodePoint != '\n' &&
                           atoms[end - 1].CodePoint != '-')
                        end++;
                }

                double wordWidth = 0;
                for (int k = i; k < end; k++)
                    wordWidth += atoms[k].Width;

                if (atoms[i].CodePoint != ' ' && line.Atoms.Count > 0 && line.Width + wordWidth > available + 0.01)
                {
                    Commit(line);
                    line = NewLine(paragraph);
                }

                for (; i < end; i++)
                {
                    // Words longer than the line are broken between characters.
                    if (atoms[i].CodePoint != ' ' && line.Atoms.Count > 0 && line.Width + atoms[i].Width > available + 0.01)
                    {
                        Commit(line);
                        line = NewLine(paragraph);
                    }

                    line.Atoms.Add(atoms[i]);
                    line.Include(atoms[i]);
                    line.Width += atoms[i].Width;
                }
            }

            line.SpaceAfter = paragraph.SpaceAfter;
            Commit(line);
        }

        private static Line NewLine(PdfParagraph paragraph) =>
            new Line { Align = paragraph.Align, Indent = paragraph.LeftIndent };

        private void Commit(Line line)
        {
            while (line.Atoms.Count > 0 && line.Atoms[line.Atoms.Count - 1].CodePoint == ' ')
            {
                line.Width -= line.Atoms[line.Atoms.Count - 1].Width;
                line.Atoms.RemoveAt(line.Atoms.Count - 1);
            }

            Lines.Add(line);
            Height += line.Height;
        }

        private static List<Atom> Shape(FontLibrary fonts, PdfParagraph paragraph, Action<int>? missingGlyph)
        {
            var atoms = new List<Atom>();
            foreach (var run in paragraph.Runs)
            {
                var style = run.Style;
                var primary = fonts.Resolve(style.Family, style.Bold, style.Italic);
                var text = run.Text;
                for (int i = 0; i < text.Length; i++)
                {
                    int code = text[i];
                    if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                        code = char.ConvertToUtf32(text[i], text[++i]);
                    if (code == '\r') continue;
                    // Invisible characters that often arrive with text pasted from word processors.
                    if (code == 0x200B || code == 0x200C || code == 0x200D || code == 0x2060 || code == 0xFEFF || code == 0xAD) continue;
                    if (code == 0x2028 || code == 0x2029 || code == 0x0B) code = '\n';
                    if (code == '\t' || code == 0xA0 && !primary.TryGetGlyph(code, out _)) code = ' ';

                    var font = primary;
                    int glyph = 0;
                    if (code != '\n' && !primary.TryGetGlyph(code, out glyph))
                    {
                        if (code < 32) continue;
                        if (fonts.Fallback(code, style.Bold, style.Italic, out glyph) is { } other) font = other;
                        else if (missingGlyph != null)
                        {
                            missingGlyph(code);
                            atoms.Add(new Atom
                            {
                                CodePoint = code, Font = primary, Style = style, Missing = true, Width = style.Size * 0.6
                            });
                            continue;
                        }
                        else
                            throw new InvalidOperationException(string.Format(
                                "No registered font for '{0}' has the character U+{1:X4}. Set a fallback family that contains it.",
                                style.Family, code));
                    }

                    atoms.Add(new Atom
                    {
                        CodePoint = code,
                        Glyph = glyph,
                        Font = font,
                        Style = style,
                        Width = code == '\n' ? 0 : font.Width(glyph) * style.Size / 1000.0
                    });
                }
            }

            if (atoms.Count == 0 && paragraph.Runs.Count > 0)
            {
                // Keeps the height of an empty paragraph.
                var style = paragraph.Runs[0].Style;
                atoms.Add(new Atom { CodePoint = '\n', Font = fonts.Resolve(style.Family, style.Bold, style.Italic), Style = style });
            }

            return atoms;
        }

        internal struct Atom
        {
            public int CodePoint;
            public int Glyph;
            public TrueTypeFont Font;
            public PdfTextStyle Style;
            public double Width;

            /// <summary>No font has the character: a box is drawn instead.</summary>
            public bool Missing;
        }

        internal sealed class Line
        {
            public readonly List<Atom> Atoms = new List<Atom>();
            public PdfAlign Align;
            public double Indent;
            public double Width;
            public double Ascent;
            public double Descent;
            public double SpaceBefore;
            public double SpaceAfter;

            public double Height => SpaceBefore + Ascent + Descent + SpaceAfter;

            public void Include(Atom atom)
            {
                Ascent = Math.Max(Ascent, atom.Font.Ascent * atom.Style.Size);
                Descent = Math.Max(Descent, atom.Font.Descent * atom.Style.Size);
            }
        }
    }
}
