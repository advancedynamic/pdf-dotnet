using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using PdfLib.Html;
using Xunit;

namespace PdfLib.Tests.Html
{
    /// <summary>
    /// Boxes outside of the normal flow, text that is not broken, and the space at the ends of pages. The content area is
    /// 495 x 742 points, with its upper left corner at 50 and 792.
    /// </summary>
    public class HtmlFloatTests
    {
        private const string Lorem =
            "Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. ";

        private static readonly double Ascent = 792 - Find(Layout("<body style=\"margin:0\">a"), "a").Y;

        [Fact]
        public void FloatAfterTextIsOnTheSameLineAtTheRightEdge()
        {
            var pages = Layout("<div style=\"padding:10pt\">left <span style=\"float:right\">right</span></div><div>next</div>");

            Find(pages, "right").Y.Should().BeApproximately(Find(pages, "left").Y, 0.01);
            // "right" is 23.34 points wide
            Find(pages, "right").X.Should().BeApproximately(535 - 23.34, 0.1);
            Find(pages, "next").Y.Should().BeApproximately(
                Find(Layout("<div style=\"padding:10pt\">left</div><div>next</div>"), "next").Y, 0.01);
        }

        [Fact]
        public void TextFlowsAroundAFloat()
        {
            var lines = GetTexts(Layout("<div style=\"float:left;width:100pt;height:50pt\">box</div>" + Repeat(Lorem, 8))[0])
                .Where(text => text.Text != "box").ToList();

            lines[0].X.Should().BeApproximately(150, 0.01);
            lines[lines.Count - 1].X.Should().BeApproximately(50, 0.01);
            foreach (var line in lines)
                line.X.Should().BeApproximately(line.Y + line.Height > 742 ? 150 : 50, 0.01);
        }

        [Fact]
        public void ColumnsOfFloatsAndClear()
        {
            string Column(string text) => "<div style=\"float:left;width:50%\">" + text + "</div>";
            var pages = Layout(Column("one") + Column("two") + Column("three") + "<div style=\"clear:both;margin-top:5pt\">after</div>");
            var texts = new[] { "one", "two", "three", "after" }.Select(text => Find(pages, text)).ToList();

            texts.Select(text => Math.Round(text.X, 2)).Should().Equal(50, 297.5, 50, 50);
            texts[1].Y.Should().BeApproximately(texts[0].Y, 0.01);
            texts[2].Y.Should().BeLessThan(texts[1].Y);
            texts[3].Y.Should().BeLessThan(texts[2].Y);
        }

        [Theory]
        [InlineData("<div>", "</div>", false)]
        [InlineData("<div style=\"overflow:hidden\">", "</div>", true)]
        [InlineData("<style>.c::after{content:\"\";display:table;clear:both}</style><div class=\"c\">", "</div>", true)]
        [InlineData("<div>", "<br style=\"clear:both\"></div>", true)]
        [InlineData("<table><tr><td>", "</table>", true)]
        [InlineData("<div><span style=\"display:inline-block\">", "</span></div>", true)]
        [InlineData("<div style=\"float:left\">", "</div><br style=\"clear:left\">", true)]
        [InlineData("<div>", "<div style=\"clear:right\"></div></div>", false)]
        public void BoxesThatContainTheirFloats(string open, string close, bool contains)
        {
            var pages = Layout(open + "<div style=\"float:left;height:100pt;width:10pt\">f</div>" + close + "<p style=\"margin:0\">after</p>");

            (Find(pages, "after").Y < 692).Should().Be(contains);
        }

        [Theory]
        [InlineData("top:0;left:0", 52, 790)]
        [InlineData("right:0;top:10pt;width:50pt", 198, 780)]
        [InlineData("bottom:0;left:50%;height:20pt", 150, 714)]
        [InlineData("top:0;left:0;height:100%;padding-top:30pt", 52, 760)]
        public void AbsoluteBoxTakesNoSpace(string style, double x, double top)
        {
            const string Open = "<div style=\"position:relative;height:100pt;width:200pt;border:2pt solid #000\">in";
            var pages = Layout(Open + "<div style=\"position:absolute;" + style + "\">box</div></div><p>after</p>");

            Find(pages, "box").X.Should().BeApproximately(x, 0.1);
            (Find(pages, "box").Y + Ascent).Should().BeApproximately(top, 0.1);
            Find(pages, "after").Y.Should().BeApproximately(Find(Layout(Open + "</div><p>after</p>"), "after").Y, 0.01);
        }

        [Fact]
        public void AbsoluteBoxInACell()
        {
            var pages = Layout("<table style=\"border-spacing:0\"><tr><td style=\"height:200pt;padding:0\">a</td>" +
                "<td style=\"position:relative;width:100pt;padding:0\">b<div style=\"position:absolute;bottom:0;right:0;width:30pt;height:20pt\">" +
                "box</div></td></tr></table>");

            (Find(pages, "box").Y + Ascent).Should().BeApproximately(592 + 20, 0.1);
            Find(pages, "box").X.Should().BeGreaterThan(Find(pages, "b").X + 60);
        }

        [Fact]
        public void AbsoluteBoxWithoutPositionedBlockIsOnItsPage()
        {
            var pages = Layout("<p>one</p><p style=\"page-break-before:always\">two</p>" +
                "<div style=\"position:absolute;right:0;bottom:0;width:40pt;height:20pt\">box</div><p>three</p>");

            ReadStrings(pages).Should().Equal("one", "two|three|box");
            Find(pages, "box").X.Should().BeApproximately(505, 0.1);
            (Find(pages, "box").Y + Ascent).Should().BeApproximately(70, 0.1);
        }

        [Theory]
        [InlineData("top:99999pt")]
        [InlineData("top:-99999pt")]
        [InlineData("bottom:-99999pt;left:99999pt")]
        [InlineData("height:99999pt")]
        public void OffsetsOfAbsoluteBoxesAddNoPages(string style) =>
            Layout("<div style=\"position:relative\">a<div style=\"position:absolute;" + style + "\">b</div></div>").Should().HaveCount(1);

        [Fact]
        public void OrderOfAbsoluteBoxes()
        {
            var pages = Layout("<div style=\"position:absolute;z-index:2\">top</div><div style=\"position:absolute;z-index:-1\">back</div>" +
                "<div style=\"position:absolute\">middle</div>text");

            ReadStrings(pages).Should().Equal("back|text|middle|top");
        }

        [Fact]
        public void TextWithoutWrappingStaysOnOneLineIfItFits()
        {
            const string Text = "these words stay on one line";
            var pages = Layout("<p style=\"text-indent:200pt\">before text that fills most of the line <span style=\"white-space:nowrap\">" +
                Text + "</span> after</p>");
            Find(pages, "these").Text.Trim().Should().Be(Text);
            Find(pages, "these").Y.Should().BeLessThan(Find(pages, "before").Y);

            var texts = GetTexts(Layout("<p style=\"white-space:nowrap\">" + Repeat(Lorem, 5) + "</p>")[0]).ToList();
            texts.Count.Should().BeGreaterThan(5);
            string.Concat(texts.Select(text => text.Text)).Replace(" ", "").Should().Be(Repeat(Lorem, 5).Replace(" ", ""));

            ReadStrings(Layout("<div style=\"position:fixed;top:50%;left:50%;transform:translate(-50%,-50%) rotate(-45deg);" +
                "font-size:80px;white-space:nowrap\">NOT VALIDATED</div>")).Should().Equal("NOT VALIDATED");
        }

        [Theory]
        [InlineData("margin:0", 0, 0)]
        [InlineData("padding:30pt 0 60pt", 30, 60)]
        [InlineData("margin:30pt 0 60pt", 30, 60)]
        [InlineData("margin:10pt 0;padding:30pt 0 60pt", 40, 70)]
        public void SpaceOfTheBodyIsOnEachPage(string style, double top, double bottom)
        {
            var pages = Layout("<body style=\"" + style + "\">" + Repeat("<p style=\"margin:0\">x</p>", 120));
            pages.Count.Should().BeGreaterThan(2);

            foreach (var page in pages)
            {
                var texts = GetTexts(page).ToList();
                (texts[0].Y + Ascent).Should().BeApproximately(792 - top, 0.1);
                if (page != pages[pages.Count - 1])
                    texts[texts.Count - 1].Y.Should().BeInRange(50 + bottom, 50 + bottom + 30);
            }
        }

        [Fact]
        public void BottomPaddingOfAnOpenBlockIsFreeOnEachPage()
        {
            var pages = Layout("<div style=\"padding:40pt 0 100pt\"><div style=\"padding-bottom:20pt\"><table>" +
                Repeat("<tr><td>x</td></tr>", 120) + "</table></div></div>");

            pages.Count.Should().BeGreaterThan(2);
            foreach (var page in pages.Take(pages.Count - 1))
                GetTexts(page).Last().Y.Should().BeInRange(170, 210);
        }

        [Fact]
        public void EmptySpaceAtTheEndOfABoxMakesNoPage()
        {
            var counts = new List<int>();
            for (var height = 810; height < 870; height += 3)
            {
                var pages = Layout("<body style=\"margin:0;padding:30px 40px;font-size:12px\"><div style=\"height:" + height + "px\">a</div>" +
                    "<div style=\"margin-top:40px;padding-top:12px;border-top:1px solid #ccc\">x<p>y</p></div>");
                counts.Add(pages.Count);
                pages.Should().OnlyContain(page => GetTexts(page).Any());
            }

            counts.Distinct().Should().Equal(1, 2);
        }

        [Fact]
        public void FloatsOfSeveralPages()
        {
            var pages = Layout(Repeat("<div style=\"float:left;width:100pt;height:50pt\">f</div>", 200));

            pages.Should().HaveCount(4);
            pages.SelectMany(GetTexts).Should().HaveCount(200);
        }

        [Fact]
        public void DashedAndDottedBorders()
        {
            string Draw(string style) => Encoding.ASCII.GetString(
                new HtmlConverter().Convert("<div style=\"width:100pt;" + style + "\">a</div>").Pages[0].Graphics.GetBytes());
            int Count(string style, string dash) =>
                Regex.Matches(Draw(style), "^\\[" + dash + "[.0]* [\\d.]+\\] 0[.0]* d\\r?$", RegexOptions.Multiline).Count;

            Draw("border:1pt solid red").Should().NotContain("] 0");
            Count("border:1pt dashed red", "3").Should().Be(4);
            Count("border-top:2pt dotted red", "0").Should().Be(1);
            Count("border:1pt dashed red;border-radius:5pt", "3").Should().Be(1);
            Draw("border:1pt dotted rgba(0,0,0,.5)").Should().Contain("1 J\n");
        }

        [Fact]
        public void OtherBorderStylesAreReported()
        {
            var converter = new HtmlConverter();
            converter.Convert("<p style=\"border:3px double red\">a</p><p style=\"border:1px dashed red\">b</p>");

            converter.Warnings.Should().Equal("CSS without effect: border-style: double");
        }

        [Theory]
        [InlineData("table")]
        [InlineData("inline-table")]
        [InlineData("table-cell")]
        [InlineData("table-row")]
        [InlineData("table-caption")]
        [InlineData("table-row-group")]
        [InlineData("table-column")]
        public void LineBreakIsNeverAPartOfATable(string display) =>
            ReadStrings(Layout("<span>a<br style=\"display:" + display + "\">b</span>")).Should().Equal("a|b");

        [Fact]
        public void FixedElementWithTableDisplayIsOnEachPage() =>
            ReadStrings(Layout("<div style=\"position:fixed;bottom:0;display:table-cell\">foot</div><p>a</p>" +
                "<p style=\"page-break-before:always\">b</p>")).Should().Equal("a|foot", "b|foot");

        [Theory]
        [InlineData("min-width:200pt", 200)]
        [InlineData("min-width:200pt;padding:0 10pt", 220)]
        [InlineData("min-width:200pt;padding:0 10pt;box-sizing:border-box", 200)]
        [InlineData("min-width:200pt;width:300pt", 300)]
        public void MinimumWidthOfAnInlineBlock(string style, double width) =>
            Find(Layout("<span style=\"display:inline-block;" + style + "\">a</span>b"), "b").X.Should().BeApproximately(50 + width, 0.1);

        [Fact]
        public void MaximumHeightOfAnImage()
        {
            var image = Layout("<img src=\"" + HtmlImageTests.DataUri + "\" width=\"100\" style=\"max-height:10pt\">")[0].Elements
                .Single(element => element.Type == LayoutElementType.Image);

            image.Height.Should().BeApproximately(10, 0.01);
            image.Width.Should().BeApproximately(20, 0.01);
        }

        [Fact]
        public void ManyBoxesAreFast()
        {
            var watch = Stopwatch.StartNew();
            TestThread.Run(() => Layout(Repeat("<div style=\"float:left;width:0.1px;height:9000px\">a</div>", 1000) + Repeat("<p>x</p>", 1000) +
                Repeat("<div style=\"position:absolute;right:1px\"><div style=\"float:left\">a", 100)));

            watch.Elapsed.TotalSeconds.Should().BeLessThan(10);
        }

        private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

        private static List<LayoutPage> Layout(string html) => new HtmlConverter().Layout(html, null, Array.Empty<string>()).Pages;

        private static IEnumerable<LayoutElement> GetTexts(LayoutPage page) =>
            page.Elements.Where(element => element.Type == LayoutElementType.Text);

        private static LayoutElement Find(List<LayoutPage> pages, string text) =>
            pages.SelectMany(GetTexts).First(element => element.Text.Contains(text));

        private static IEnumerable<string> ReadStrings(List<LayoutPage> pages) =>
            pages.Select(page => string.Join("|", GetTexts(page).Select(text => text.Text)));
    }
}
