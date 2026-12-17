using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Layout;

namespace PdfLib.Rdlc
{
    /// <summary>Something positioned on the (still unpaginated) report surface.</summary>
    internal abstract class Element
    {
        public double X, Y, Width, Height;

        /// <summary>Draws with the element's position shifted by dx, dy.</summary>
        public abstract void Draw(PdfPageCanvas canvas, double dx, double dy);

        /// <summary>Offsets from the top where a page may cut through the element without halving a line.</summary>
        public virtual IEnumerable<double> Cuts() => Enumerable.Empty<double>();
    }

    internal sealed class RepeatRegion
    {
        /// <summary>The region in which the header rows are repeated.</summary>
        public double Top, Bottom;

        /// <summary>Position of the header rows.</summary>
        public double HeaderTop, HeaderBottom;

        public readonly List<Element> Header = new List<Element>();
    }

    /// <summary>Row header cells to show again on the horizontal pages that continue a tablix.</summary>
    internal sealed class SideRegion
    {
        /// <summary>Horizontal extent of the header cells, and the right edge of the tablix.</summary>
        public double Left, Right, End;

        public readonly List<Element> Header = new List<Element>();
    }

    /// <summary>The laid out form of an item or container, positioned relative to its own top left.</summary>
    internal sealed class Fragment
    {
        public double Width, Height;
        public readonly List<Element> Elements = new List<Element>();

        /// <summary>Vertical ranges that should not be split over two pages.</summary>
        public readonly List<(double Top, double Bottom)> Keep = new List<(double, double)>();

        public readonly List<RepeatRegion> Repeats = new List<RepeatRegion>();

        public readonly List<SideRegion> Sides = new List<SideRegion>();

        /// <summary>Moves the content of another fragment into this one.</summary>
        public void Append(Fragment other, double dx, double dy)
        {
            foreach (var e in other.Elements)
            {
                e.X += dx;
                e.Y += dy;
                Elements.Add(e);
            }

            foreach (var (top, bottom) in other.Keep)
                Keep.Add((top + dy, bottom + dy));
            foreach (var r in other.Repeats)
            {
                r.Top += dy;
                r.Bottom += dy;
                r.HeaderTop += dy;
                r.HeaderBottom += dy;
                foreach (var e in r.Header)
                {
                    if (!other.Elements.Contains(e))
                    {
                        e.X += dx;
                        e.Y += dy;
                    }
                }

                Repeats.Add(r);
            }

            foreach (var side in other.Sides)
            {
                side.Left += dx;
                side.Right += dx;
                side.End += dx;
                Sides.Add(side);
            }
        }
    }

    internal sealed class Fill : Element
    {
        public PdfColor Color;

        public override void Draw(PdfPageCanvas canvas, double dx, double dy) =>
            canvas.FillRectangle(X + dx, Y + dy, Width, Height, Color);
    }

    internal sealed class Stroke : Element
    {
        public PdfPen Pen;

        public override void Draw(PdfPageCanvas canvas, double dx, double dy) =>
            canvas.DrawLine(X + dx, Y + dy, X + dx + Width, Y + dy + Height, Pen);
    }

    internal sealed class Picture : Element
    {
        public PngImage Image = null!;
        public string Sizing = "";

        public override void Draw(PdfPageCanvas canvas, double dx, double dy)
        {
            double x = X + dx, y = Y + dy;
            switch (Sizing)
            {
                case "Fit":
                case "AutoSize":
                    canvas.DrawImage(Image, x, y, Width, Height);
                    break;
                case "Clip":
                    canvas.BeginClip(x, y, Width, Height);
                    // PNG pixels at 96 dpi.
                    canvas.DrawImage(Image, x, y, Image.Width * 0.75, Image.Height * 0.75);
                    canvas.EndClip();
                    break;
                default:
                    canvas.DrawImageProportional(Image, x, y, Width, Height);
                    break;
            }
        }
    }

    /// <summary>Text of a textbox. Only the strings are kept; wrapping is repeated when drawing.</summary>
    internal sealed class TextElement : Element
    {
        public FontLibrary Fonts = null!;
        public PdfParagraph[] Paragraphs = null!;
        public PdfVerticalAlign Align;
        public double PadLeft, PadRight, PadTop, PadBottom, TextHeight;
        public bool MarkMissing;

        private double Offset()
        {
            double free = Math.Max(0, Height - PadTop - PadBottom - TextHeight);
            return PadTop + (Align == PdfVerticalAlign.Middle ? free / 2 : Align == PdfVerticalAlign.Bottom ? free : 0);
        }

        // Missing characters were already reported when the textbox was measured.
        private PdfTextBlock Wrap() =>
            PdfTextBlock.Create(Fonts, Paragraphs, Width - PadLeft - PadRight, MarkMissing ? _ => { } : null);

        public override void Draw(PdfPageCanvas canvas, double dx, double dy)
        {
            var block = Wrap();
            canvas.BeginClip(X + dx, Y + dy, Width, Height);
            canvas.DrawText(block, X + dx + PadLeft, Y + dy + Offset(), Width - PadLeft - PadRight);
            canvas.EndClip();
        }

        public override IEnumerable<double> Cuts()
        {
            double top = Offset();
            return Wrap().LineBoundaries().Select(y => top + y);
        }
    }
}
