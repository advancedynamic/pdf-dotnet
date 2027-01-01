using System;
using System.IO;
using System.Linq;
using System.Text;
using FluentAssertions;
using PdfLib.Html;
using Xunit;

namespace PdfLib.Tests.Html
{
    public sealed class HtmlImageTests : IDisposable
    {
        /// <summary>A PNG image of 8 x 4 pixels.</summary>
        internal const string Png =
            "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAECAIAAAA8r+mnAAAAEUlEQVR4nGM4YSOHFTFQTwIAKo0kQUMFngIAAAAASUVORK5CYII=";

        internal const string DataUri = "data:image/png;base64," + Png;

        private readonly string _directory = Path.Combine(Path.GetTempPath(), "pdflib-html-" + Guid.NewGuid().ToString("N"));
        private readonly string _base;

        public HtmlImageTests()
        {
            _base = Path.Combine(_directory, "base");
            Directory.CreateDirectory(Path.Combine(_base, "sub"));
            Directory.CreateDirectory(Path.Combine(_directory, "base2"));
            var png = Convert.FromBase64String(Png);
            File.WriteAllBytes(Path.Combine(_directory, "outside.png"), png);
            File.WriteAllBytes(Path.Combine(_base, "a.png"), png);
            File.WriteAllBytes(Path.Combine(_base, "sub", "b c.png"), png);
            File.WriteAllBytes(Path.Combine(_base, "bad.png"), png.Take(30).ToArray());
            // Same prefix as the base directory
            File.WriteAllBytes(Path.Combine(_directory, "base2", "a.png"), png);
            File.WriteAllBytes(Path.Combine(_directory, "base2", "only-here.png"), png);
        }

        public void Dispose() => Directory.Delete(_directory, true);

        [Fact]
        public void DataUriIsDrawnInItsSize()
        {
            var image = new HtmlConverter().Layout("<p>before <img src='" + DataUri + "' width='40'> after</p>", null, new string[0])
                .Pages[0].Elements.Single(element => element.Type == LayoutElementType.Image);

            // 40 px are 30 pt, and the image is twice as wide as high
            image.Width.Should().BeApproximately(30, 0.001);
            image.Height.Should().BeApproximately(15, 0.001);
        }

        [Fact]
        public void LocalAndRemoteImagesAreNotLoadedByDefault()
        {
            var converter = new HtmlConverter();
            var pages = converter.Layout("<img src='" + _base + "/a.png' alt='ALT'><img src='http://127.0.0.1:1/x.png'>", null, new string[0]).Pages;

            pages[0].Elements.Select(element => element.Text).Should().Equal("ALT");
            converter.Warnings.Should().HaveCount(2).And.OnlyContain(warning => warning.Contains("not allowed"));
        }

        [Theory]
        [InlineData("a.png", true)]
        [InlineData("/a.png", true)]
        [InlineData("sub/b%20c.png", true)]
        [InlineData("sub/../a.png", true)]
        [InlineData("a.png?v=1", true)]
        [InlineData("{dir}/base/a.png", true)]
        [InlineData("../outside.png", false)]
        [InlineData("sub/../../outside.png", false)]
        [InlineData("%2e%2e/outside.png", false)]
        [InlineData("../base2/a.png", false)]
        [InlineData("{dir}/outside.png", false)]
        [InlineData("{dir}/base2/a.png", false)]
        [InlineData("{dir}/base/../outside.png", false)]
        [InlineData("file://{dir}/base/a.png", false)]
        [InlineData("a.png%00.jpg", false)]
        [InlineData("bad.png", false)]
        [InlineData("sub", false)]
        [InlineData("missing.png", false)]
        [InlineData("", false)]
        [InlineData("data:image/png;base64,!!!", false)]
        [InlineData("data:,nothing", false)]
        [InlineData("data:nothing", false)]
        public void OnlyImagesInTheDirectoryAreLoaded(string source, bool isLoaded)
        {
            var converter = new HtmlConverter().SetImageDirectory(_base);

            IsDrawn(converter, "<img src=\"" + source.Replace("{dir}", _directory) + "\">").Should().Be(isLoaded);
            converter.Warnings.Should().HaveCount(isLoaded || source.Length == 0 ? 0 : 1);
        }

#if NET
        [Fact]
        public void LinksOnlyWorkWithinTheDirectories()
        {
            File.CreateSymbolicLink(Path.Combine(_base, "link.png"), Path.Combine(_directory, "outside.png"));
            File.CreateSymbolicLink(Path.Combine(_base, "inner.png"), "sub/b c.png");
            File.CreateSymbolicLink(Path.Combine(_base, "loop.png"), "loop.png");
            Directory.CreateSymbolicLink(Path.Combine(_base, "shared"), Path.Combine(_directory, "base2"));
            var base2 = Path.Combine(_directory, "base2");
            bool IsLoaded(string source, params string[] directories) =>
                IsDrawn(new HtmlConverter().SetImageDirectory(directories), "<img src='" + source + "'>");

            IsLoaded("inner.png", _base).Should().BeTrue();
            IsLoaded("link.png", _base).Should().BeFalse();
            IsLoaded("loop.png", _base).Should().BeFalse();
            IsLoaded("shared/only-here.png", _base).Should().BeFalse();
            IsLoaded("shared/../outside.png", _base).Should().BeFalse();
            IsLoaded("shared/only-here.png", _base, base2).Should().BeTrue();
            IsLoaded("link.png", _base, base2).Should().BeFalse();
            IsLoaded("a.png", Path.Combine(_base, "shared")).Should().BeTrue();
        }
#endif

        [Fact]
        public void SeveralDirectories()
        {
            var base2 = Path.Combine(_directory, "base2");
            bool IsLoaded(string source, params string[] directories) =>
                IsDrawn(new HtmlConverter().SetImageDirectory(directories), "<img src='" + source + "'>");

            IsLoaded("only-here.png", _base, base2).Should().BeTrue();
            IsLoaded(base2 + "/only-here.png", _base, base2).Should().BeTrue();
            IsLoaded("only-here.png", _base).Should().BeFalse();
            new Action(() => IsLoaded("a.png", _base, _base + "-missing")).Should().Throw<DirectoryNotFoundException>();
        }

        [Fact]
        public void ImageWithTooManyPixelsIsRefused()
        {
            var png = Convert.FromBase64String(Png);
            // Only the header says 60000 x 60000
            png[18] = png[22] = 0xEA;
            png[19] = png[23] = 0x60;
            var converter = new HtmlConverter();

            IsDrawn(converter, "<img src='data:image/png;base64," + Convert.ToBase64String(png) + "'>").Should().BeFalse();
            converter.Warnings.Should().ContainSingle().Which.Should().Contain("pixels");
        }

        [Fact]
        public void ImagesCanBeDisabled()
        {
            var converter = new HtmlConverter().EnableImages(false);

            IsDrawn(converter, "x<img src='" + DataUri + "'>").Should().BeFalse();
            converter.Warnings.Should().BeEmpty();
        }

        [Fact]
        public void ImageFitsThePage()
        {
            var pages = new HtmlConverter().Layout("<img src='" + DataUri + "' width='9999' height='99999'>", null, new string[0]).Pages;

            pages.Should().ContainSingle();
            pages[0].Elements[0].Width.Should().BeLessOrEqualTo(495.01);
            pages[0].Elements[0].Height.Should().BeLessOrEqualTo(742);
        }

        private static bool IsDrawn(HtmlConverter converter, string html) =>
            Encoding.ASCII.GetString(converter.Convert(html).Pages[0].Graphics.GetBytes()).Contains(" Do");
    }
}
