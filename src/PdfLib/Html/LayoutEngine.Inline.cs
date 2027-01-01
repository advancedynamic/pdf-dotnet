using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfLib.Html
{
    /// <content>Text, images and boxes in lines.</content>
    internal sealed partial class LayoutEngine
    {
        private static readonly Regex Spaces = new Regex("[ \t\r\n\f]+", RegexOptions.CultureInvariant);
        private static readonly Regex SpacesInLine = new Regex("[ \t\f]+", RegexOptions.CultureInvariant);
        private static readonly Regex LineFeeds = new Regex(" ?\r?\n ?", RegexOptions.CultureInvariant);

        /// <summary>Places text and inline elements.</summary>
        private void LayoutInline(List<HtmlElement> elements, ComputedStyle style, double x, double width, double indent)
        {
            var runs = new List<TextRun>();
            var endsWithSpace = true;
            _lineStart = x;
            CollectRuns(elements, style, width, runs, ref endsWithSpace, false);
            LayoutRuns(runs, style, x, width, indent);
        }

        private void LayoutRuns(List<TextRun> runs, ComputedStyle style, double x, double width, double indent = 0)
        {
            var hasFloats = !_floats.IsEmpty || runs.Exists(run => run.Box?.FloatSide != null);
            var lines = hasFloats
                ? _breaker.Break(runs, width, indent, _floats, x, _y + _pendingMargin)
                : _breaker.Break(runs, width, indent);
            foreach (var (box, left, boxTop) in _breaker.Floats)
            {
                if (box.Canvas != null)
                {
                    _canvas.Merge(box.Canvas, left, boxTop);
                    _canvas.KeepTogether(boxTop, boxTop + box.Height);
                }
            }
            if (lines.Count == 0)
                return;
            ApplyMargin();

            foreach (var line in lines)
            {
                var top = _y += line.Gap;
                var baseline = top + line.Ascent;
                _firstBaseline ??= baseline;
                _lastBaseline = baseline;
                var offset = x + line.Shift + line.GetOffset(line.Room ?? width, style.Align);
                var elements = new List<LayoutElement>();

                foreach (var (run, right) in _markers)
                {
                    elements.Add(LayoutElement.CreateText(run, run.Text,
                        Math.Max(-_marginLeft, right - _breaker.GetWidth(run, run.Text)), baseline - run.Rise, 0));
                }
                _markers.Clear();

                foreach (var segment in line.Segments)
                {
                    AddSegment(elements, segment, offset, baseline);
                    if (segment.Run.Box is InlineBox box && box.IsText && box.Canvas != null)
                    {
                        // The box reaches over the edges of the line, but must not be cut from it at the end of a page.
                        var boxTop = top + line.GetBoxTop(segment.Run, box);
                        foreach (var element in box.Canvas.GetElements(offset + segment.X, 0))
                        {
                            element.Y = boxTop - element.Y;
                            elements.Add(element);
                        }
                    }
                }
                var height = Math.Min(line.Height, _contentHeight);
                _canvas.AddAtom(top, top + height, elements);

                var hasBoxes = false;
                foreach (var segment in line.Segments)
                {
                    if (segment.Run.Box is InlineBox box && !box.IsText && box.Canvas != null)
                    {
                        hasBoxes = true;
                        // A box that is higher than a page continues on the next one.
                        height = line.Height;
                        _canvas.Merge(box.Canvas, offset + segment.X, top + line.GetBoxTop(segment.Run, box));
                    }
                }
                _y += height;
                if (hasBoxes)
                    _canvas.KeepTogether(top, _y);
                Keep();
            }
        }

        /// <summary>Adds the elements that draw a part of a line.</summary>
        internal static void AddSegment(List<LayoutElement> elements, TextLine.Segment segment, double x, double baseline)
        {
            var run = segment.Run;
            x += segment.X;
            if (run.Box != null)
                return;
            if (run.Image != null)
            {
                elements.Add(LayoutElement.CreateImage(run, x, baseline));
                return;
            }

            if (run.Background is Rgba background)
            {
                elements.Add(LayoutElement.Fill(
                    background, x, baseline - run.Rise + run.FontSize * 0.25, segment.Width, run.FontSize * 1.15));
            }
            var text = segment.Text;
            if (Css.Trim(text).Length > 0 || run.Underline || run.Strike)
                elements.Add(LayoutElement.CreateText(run, text, x, baseline - run.Rise, segment.Width));
        }

        /// <summary>Collects the text of inline elements, with spaces collapsed.</summary>
        /// <param name="elements">The elements.</param>
        /// <param name="style">Style around them.</param>
        /// <param name="width">Width of the lines.</param>
        /// <param name="runs">The result.</param>
        /// <param name="endsWithSpace">Whether the text so far ends with a space.</param>
        /// <param name="measure">Whether only the width matters.</param>
        private void CollectRuns(
            List<HtmlElement> elements, ComputedStyle style, double width, List<TextRun> runs, ref bool endsWithSpace, bool measure)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            foreach (var element in elements)
            {
                if (element.IsText)
                {
                    var text = CollapseSpaces(element.Content, style, ref endsWithSpace);
                    if (text.Length > 0)
                        runs.Add(CreateRun(text, style));
                    continue;
                }

                if (element.Tag == HtmlElement.Counter)
                {
                    if (_pageNumber is int number)
                    {
                        number = element.Content == "pages" ? _pageCount : number;
                        runs.Add(CreateRun(number.ToString(CultureInfo.InvariantCulture), style));
                        endsWithSpace = false;
                    }
                    else
                    {
                        _hasLostCounter = true;
                    }
                    continue;
                }

                if (element.Tag == "br")
                {
                    runs.Add(CreateRun("\n", style));
                    endsWithSpace = true;
                    continue;
                }

                var css = GetCss(element);
                if (GetLower(css, "display") == "none")
                    continue;
                if (IsOutOfFlow(element))
                {
                    if (measure)
                        continue;
                    var y = _y + _pendingMargin;
                    if (GetLower(css, "position") == "absolute")
                    {
                        var (placeX, placeY) = _outerPlace ?? (_lineStart, y);
                        _absolute[_absolute.Count - 1].Add(new Positioned(element, WithoutBackground(style, 0), placeX, placeY));
                    }
                    else if (_fixedElements.Add(element))
                    {
                        _fixed.Add((element, WithoutBackground(style, 0), y < _contentHeight ? y : 0));
                    }
                    continue;
                }
                var child = style.Derive(element.Tag, css, element.Href, MaxFontSize);
                child.Background = Rgba.Over(Rgba.Parse(Get(css, "background-color")), style.Background);

                var side = GetFloat(element);
                var run = side != null ? CreateFloatRun(element, css, style, child, width, measure, side)
                    : element.IsImage ? CreateImageRun(element, css, child, width)
                    : IsInlineBox(element) ? CreateBoxRun(element, css, style, child, width, measure)
                    : HasInlineFrame(css, child) ? CreateFramedRun(element, css, style, child, width, measure)
                    : null;
                if (run != null)
                {
                    runs.Add(run);
                    endsWithSpace &= side != null;
                }
                else if (!element.IsImage)
                {
                    CollectRuns(GetChildren(element, child), child, width, runs, ref endsWithSpace, measure);
                }
            }
        }

        private static string CollapseSpaces(string text, ComputedStyle style, ref bool endsWithSpace)
        {
            if (style.PreservesSpaces)
            {
                endsWithSpace = false;
                return text.Replace("\r\n", "\n").Replace('\r', '\n');
            }

            text = style.WhiteSpace == "pre-line"
                ? LineFeeds.Replace(SpacesInLine.Replace(text, " "), "\n")
                : Spaces.Replace(text, " ");
            if (endsWithSpace && text.Length > 0 && text[0] == ' ')
                text = text.Substring(1);
            if (text.Length > 0)
                endsWithSpace = text[text.Length - 1] == ' ' || text[text.Length - 1] == '\n';

            return text;
        }

        /// <param name="style">The style to copy.</param>
        /// <param name="rise">Distance above the baseline that the element has itself.</param>
        private static ComputedStyle WithoutBackground(ComputedStyle style, double rise)
        {
            var result = style.Clone();
            result.Background = null;
            result.Rise -= rise;
            return result;
        }

        /// <summary>Checks if inline text needs a box around it.</summary>
        private static bool HasInlineFrame(Dictionary<string, string> css, ComputedStyle style) =>
            GetSpace(css, style, 0, "margin-left", "margin-right", "padding-left", "padding-right") > 0 ||
            GetBorders(css, style).Count > 0 ||
            (Rgba.Parse(Get(css, "background-color")) != null &&
                (GetSpace(css, style, 0, "padding-top", "padding-bottom") > 0 || GetRadii(css, style).Length > 0));

        /// <summary>
        /// Places inline text with padding, borders or round corners. The result is null if it does not fit on one line.
        /// </summary>
        private TextRun? CreateFramedRun(
            HtmlElement element, Dictionary<string, string> css, ComputedStyle parent, ComputedStyle style, double width, bool measure)
        {
            var (minimum, maximum) = MeasureBlock(element, parent, width);
            if (maximum + 0.01 > width || style.PreservesSpaces || HasLineBreak(element))
                return null;
            if (measure)
                return CreateBoxRun(style, new InlineBox(minimum, maximum));

            // The box is as high as the letters. Neither it nor its padding make the line higher.
            _cssCache[element] = new Dictionary<string, string>(css, StringComparer.Ordinal)
            {
                ["line-height"] = "1.15", ["margin-top"] = "0", ["margin-bottom"] = "0",
            };
            var margins = GetSpace(css, style, width, "margin-left", "margin-right");
            var outer = maximum + 0.01;
            var (canvas, height, baseline) = LayoutSeparately(
                element, WithoutBackground(parent, style.Rise), outer, Math.Max(0, outer - margins));
            _cssCache[element] = css;

            return CreateBoxRun(style, new InlineBox(minimum, outer, height, baseline, "", canvas, true));
        }

        /// <summary>Places a box next to which lines flow.</summary>
        private TextRun CreateFloatRun(HtmlElement element, Dictionary<string, string> css, ComputedStyle parent, ComputedStyle style,
            double width, bool measure, string side)
        {
            var placed = _placed;
            _placed = element;
            var (minimum, maximum) = MeasureBlock(element, parent, width);
            var margins = GetSpace(css, style, width, "margin-left", "margin-right");
            if (element.IsImage)
            {
                // A percentage refers to the width around the image, not to the image.
                _cssCache[element] = new Dictionary<string, string>(css, StringComparer.Ordinal) { ["width"] = ToPoints(maximum) };
                minimum = maximum += margins;
            }

            InlineBox box;
            if (measure)
            {
                // The box is a little wider than its content, see below.
                box = new InlineBox(minimum, maximum + 0.02);
            }
            else
            {
                var wanted = element.IsImage ? null : GetGivenWidth(element, css, style, width);
                var outer = Math.Max(1, wanted != null ? wanted.Value + margins : Math.Min(Math.Max(minimum, width), maximum + 0.01));
                var (canvas, height, _) = LayoutSeparately(element, WithoutBackground(parent, 0), outer, Math.Max(0, outer - margins));
                box = new InlineBox(minimum, outer, height, canvas: canvas, floatSide: side);
            }
            _cssCache[element] = css;
            _placed = placed;

            return CreateBoxRun(style, box);
        }

        private static bool HasLineBreak(HtmlElement element)
        {
            foreach (var child in element.Children)
            {
                if (child.Tag == "br" || HasLineBreak(child))
                    return true;
            }

            return false;
        }

        /// <summary>Places a box that is part of a line.</summary>
        private TextRun CreateBoxRun(
            HtmlElement element, Dictionary<string, string> css, ComputedStyle parent, ComputedStyle style, double width, bool measure)
        {
            var (minimum, maximum) = MeasureBlock(element, parent, width);
            if (measure)
                return CreateBoxRun(style, new InlineBox(minimum, maximum));

            var margins = GetSpace(css, style, width, "margin-left", "margin-right");
            // Without some room to spare, rounding could break a line.
            var outer = GetGivenWidth(element, css, style, width) is double wanted ? wanted + margins : maximum + 0.01;
            outer = Math.Max(1, Math.Min(outer, width));
            var (canvas, height, baseline) = LayoutSeparately(
                element, WithoutBackground(parent, style.Rise), outer, Math.Max(0, outer - margins));

            return CreateBoxRun(style, new InlineBox(
                minimum, outer, height, baseline, Css.Trim(GetLower(css, "vertical-align")), canvas));
        }

        private TextRun CreateBoxRun(ComputedStyle style, InlineBox box)
        {
            var run = CreateRun("", style);
            run.Box = box;
            return run;
        }

        private TextRun? CreateImageRun(HtmlElement element, Dictionary<string, string> css, ComputedStyle style, double width)
        {
            var image = element.Content.Length > 0 ? ImageLoader?.Invoke(element.Content) : null;
            if (image == null)
            {
                var alternative = Css.Trim(element.GetAttribute("alt") ?? "");
                return alternative.Length == 0 ? null : CreateRun(alternative, style);
            }

            var maxHeight = Math.Max(1, _contentHeight - style.FontSize * style.LineHeight);
            double? GetSize(string property, double percentOf) =>
                GetLengthOrAttribute(element, css, property, style, percentOf) is double length && length > 0 ? length : (double?)null;

            var givenHeight = GetSize("height", maxHeight);
            var ratio = (double)image.Height / image.Width;
            var imageWidth = GetSize("width", width) ?? (givenHeight != null ? givenHeight.Value / ratio : image.Width * 0.75);
            var imageHeight = givenHeight ?? imageWidth * ratio;
            var scale = Math.Min(
                Math.Min(1, width / imageWidth),
                Math.Min(maxHeight / imageHeight, (GetSize("max-width", width) ?? width) / imageWidth));
            scale = Math.Min(scale, (GetSize("max-height", maxHeight) ?? maxHeight) / imageHeight);

            var plain = style.Clone();
            plain.Rise = 0;
            return new TextRun("", Fonts.Resolve(style.FontFamily), plain)
            {
                Image = image, Width = imageWidth * scale, Height = imageHeight * scale,
            };
        }

        private TextRun CreateRun(string text, ComputedStyle style)
        {
            switch (style.Transform)
            {
                case "uppercase":
                    text = ToUpper(text);
                    break;
                case "lowercase":
                    text = text.ToLowerInvariant();
                    break;
                case "capitalize":
                    text = Capitalize(text);
                    break;
            }

            return new TextRun(text, Fonts.Resolve(style.FontFamily, style.Bold, style.Italic), style)
            {
                LineHeight = Math.Min(style.LineHeight, _contentHeight / style.FontSize), Preserve = style.PreservesSpaces,
                IsUnbroken = style.WhiteSpace == "nowrap",
            };
        }

        internal static string ToUpper(string text) => text.ToUpperInvariant().Replace("\u00DF", "SS");

        private static string Capitalize(string text)
        {
            var result = new StringBuilder(text.Length);
            var isInside = false;
            foreach (var c in text)
            {
                var isLetter = char.IsLetter(c);
                result.Append(isLetter && !isInside ? ToUpper(c.ToString()) : c.ToString());
                isInside = isLetter || char.IsNumber(c) || char.IsSurrogate(c) || c == '\'' || c == '\u2019';
            }

            return result.ToString();
        }
    }
}
