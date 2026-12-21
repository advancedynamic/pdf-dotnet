using System;
using System.Collections.Generic;
using System.Linq;

namespace PdfLib.Rdlc
{
    /// <summary>Cuts the laid out body into pages.</summary>
    internal static class Paginator
    {
        internal sealed class Slice
        {
            /// <summary>The part of the body surface that this page shows.</summary>
            public double Top, Bottom;

            public readonly List<Element> Elements = new List<Element>();
            public readonly List<RepeatRegion> Repeats = new List<RepeatRegion>();
            public double RepeatHeight;
        }

        public static List<Slice> Rows(Fragment body, double available)
        {
            var slices = new List<Slice>();
            var keep = body.Keep.OrderBy(k => k.Top).ToList();
            var elements = body.Elements.Select((e, order) => (Element: e, Order: order)).OrderBy(e => e.Element.Y).ToList();
            var active = new List<(Element Element, int Order)>();
            var open = new List<(double Top, double Bottom)>();
            int nextElement = 0, nextKeep = 0;
            double start = 0;
            do
            {
                var slice = new Slice { Top = start };
                foreach (var region in body.Repeats)
                {
                    if (start >= region.HeaderBottom - 0.01 && start < region.Bottom - 0.01)
                    {
                        double height = region.HeaderBottom - region.HeaderTop;
                        // Headers that would fill the page are not repeated.
                        if (slice.RepeatHeight + height < available / 2)
                        {
                            slice.Repeats.Add(region);
                            slice.RepeatHeight += height;
                        }
                    }
                }

                double room = available - slice.RepeatHeight;
                double cut = start + room;
                if (cut >= body.Height - 0.5)
                {
                    cut = body.Height;
                }
                else
                {
                    while (nextKeep < keep.Count && keep[nextKeep].Top < cut) open.Add(keep[nextKeep++]);
                    open.RemoveAll(k => k.Bottom <= start + 0.01);
                    bool moved = true;
                    while (moved)
                    {
                        moved = false;
                        foreach (var (top, bottom) in open)
                        {
                            if (top < cut - 0.01 && bottom > cut + 0.01 && top > start + 0.01 && bottom - top <= available)
                            {
                                cut = top;
                                moved = true;
                            }
                        }
                    }
                }

                while (nextElement < elements.Count && elements[nextElement].Element.Y < cut - 0.01)
                    active.Add(elements[nextElement++]);

                // Something taller than a page has to be split: cut between text lines.
                if (cut < body.Height)
                {
                    double best = 0;
                    bool through = false;
                    foreach (var (e, _) in active)
                    {
                        if (e is not TextElement || e.Y >= cut || e.Y + e.Height <= cut) continue;
                        var cuts = e.Cuts().Select(c => e.Y + c).Where(c => c > start + 1 && c <= cut + 0.01).ToList();
                        if (cuts.Count == 0) continue;
                        double candidate = cuts.Max();
                        best = through ? Math.Min(best, candidate) : candidate;
                        through = true;
                    }

                    if (through && best > start + 1) cut = best;
                }

                slice.Bottom = cut;
                slice.Elements.AddRange(active
                    .Where(a => a.Element.Y < cut - 0.01 || cut >= body.Height)
                    .OrderBy(a => a.Order)
                    .Select(a => a.Element));
                active.RemoveAll(a => a.Element.Y + a.Element.Height <= cut + 0.01);
                slices.Add(slice);
                start = cut;
            }
            while (start < body.Height - 0.5 && slices.Count < 20000);

            return slices;
        }

        /// <summary>Left edges of the horizontal pages for content wider than the page.</summary>
        public static List<double> Columns(double width, IReadOnlyList<Element> elements, double available,
            IReadOnlyList<SideRegion> sides)
        {
            var starts = new List<double> { 0 };
            double start = 0;
            while (width - start > available - SideWidth(sides, start, available) + 0.5 && starts.Count < 200)
            {
                double room = available - SideWidth(sides, start, available);
                double cut = start + room;
                bool moved = true;
                while (moved)
                {
                    moved = false;
                    foreach (var e in elements)
                    {
                        if ((e is TextElement || e is Picture) && e.X < cut - 0.5 && e.X + e.Width > cut + 0.5 &&
                            e.X > start + 0.5 && e.Width <= room)
                        {
                            cut = e.X;
                            moved = true;
                        }
                    }
                }

                starts.Add(start = cut);
            }

            return starts;
        }

        /// <summary>The repeated row header of a page that starts at the given position.</summary>
        public static SideRegion? Side(IReadOnlyList<SideRegion> sides, double start, double available)
        {
            SideRegion? widest = null;
            foreach (var side in sides)
            {
                double width = side.Right - side.Left;
                if (start >= side.Right - 0.01 && start < side.End - 0.5 && width <= available * 0.8 &&
                    (widest == null || width > widest.Right - widest.Left))
                    widest = side;
            }

            return widest;
        }

        private static double SideWidth(IReadOnlyList<SideRegion> sides, double start, double available) =>
            Side(sides, start, available) is { } side ? side.Right - side.Left : 0;
    }
}
