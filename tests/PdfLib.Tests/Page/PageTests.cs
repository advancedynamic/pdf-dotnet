using System;
using FluentAssertions;
using PdfLib.Page;
using Xunit;
using PdfPage = PdfLib.Page.Page;

namespace PdfLib.Tests.Page
{
    public class PageSizeTests
    {
        [Fact]
        public void A4_ShouldHaveCorrectDimensions()
        {
            var size = PageSize.A4();

            size.Width.Should().BeApproximately(595, 1);
            size.Height.Should().BeApproximately(842, 1);
        }

        [Fact]
        public void Letter_ShouldHaveCorrectDimensions()
        {
            var size = PageSize.Letter();

            size.Width.Should().BeApproximately(612, 1);
            size.Height.Should().BeApproximately(792, 1);
        }

        [Fact]
        public void Landscape_ShouldSwapDimensions()
        {
            var portrait = PageSize.A4();
            var landscape = portrait.Landscape();

            landscape.Width.Should().BeGreaterThan(landscape.Height);
            landscape.Width.Should().BeApproximately(portrait.Height, 0.01);
            landscape.Height.Should().BeApproximately(portrait.Width, 0.01);
        }

        [Fact]
        public void Portrait_ShouldKeepTallOrientation()
        {
            var landscape = PageSize.A4().Landscape();
            var portrait = landscape.Portrait();

            portrait.Height.Should().BeGreaterThan(portrait.Width);
        }

        [Fact]
        public void FromMillimeters_ShouldConvertCorrectly()
        {
            var size = PageSize.FromMillimeters(210, 297); // A4 in mm

            size.Width.Should().BeApproximately(595, 1);
            size.Height.Should().BeApproximately(842, 1);
        }

        [Fact]
        public void FromInches_ShouldConvertCorrectly()
        {
            var size = PageSize.FromInches(8.5, 11); // Letter in inches

            size.Width.Should().BeApproximately(612, 1);
            size.Height.Should().BeApproximately(792, 1);
        }

        [Fact]
        public void WidthMm_ShouldReturnMillimeters()
        {
            var size = PageSize.A4();

            size.WidthMm.Should().BeApproximately(210, 1);
            size.HeightMm.Should().BeApproximately(297, 1);
        }

        [Fact]
        public void IsLandscape_ShouldBeCorrect()
        {
            PageSize.A4().IsLandscape.Should().BeFalse();
            PageSize.A4().Landscape().IsLandscape.Should().BeTrue();
        }

        [Fact]
        public void Constructor_WithInvalidDimensions_ShouldThrow()
        {
            Action act1 = () => new PageSize(0, 100);
            Action act2 = () => new PageSize(100, -1);

            act1.Should().Throw<ArgumentOutOfRangeException>();
            act2.Should().Throw<ArgumentOutOfRangeException>();
        }
    }

    public class PageBoxTests
    {
        [Fact]
        public void Create_ShouldSetDimensions()
        {
            var box = PageBox.Create(612, 792);

            box.LowerLeftX.Should().Be(0);
            box.LowerLeftY.Should().Be(0);
            box.UpperRightX.Should().Be(612);
            box.UpperRightY.Should().Be(792);
        }

        [Fact]
        public void Width_ShouldBeCalculated()
        {
            var box = PageBox.Create(612, 792);

            box.Width.Should().Be(612);
            box.Height.Should().Be(792);
        }

        [Fact]
        public void Inset_ShouldReduceSize()
        {
            var box = PageBox.Create(612, 792);
            var inset = box.Inset(36); // 0.5 inch margin

            inset.LowerLeftX.Should().Be(36);
            inset.LowerLeftY.Should().Be(36);
            inset.UpperRightX.Should().Be(612 - 36);
            inset.UpperRightY.Should().Be(792 - 36);
        }

        [Fact]
        public void FromPageSize_ShouldCreateMatchingBox()
        {
            var size = PageSize.Letter();
            var box = PageBox.FromPageSize(size);

            box.Width.Should().Be(size.Width);
            box.Height.Should().Be(size.Height);
        }

        [Fact]
        public void ToArray_ShouldReturnPdfArray()
        {
            var box = PageBox.Create(612, 792);
            var array = box.ToArray();

            array.Count.Should().Be(4);
            array.ToDoubleArray().Should().BeEquivalentTo(new[] { 0.0, 0.0, 612.0, 792.0 });
        }
    }

    public class PageTests
    {
        [Fact]
        public void New_ShouldUseA4ByDefault()
        {
            var page = new PdfPage();

            page.Width.Should().BeApproximately(595, 1);
            page.Height.Should().BeApproximately(842, 1);
        }

        [Fact]
        public void New_WithSize_ShouldUseThatSize()
        {
            var page = new PdfPage(PageSize.Letter());

            page.Width.Should().BeApproximately(612, 1);
            page.Height.Should().BeApproximately(792, 1);
        }

        [Fact]
        public void SetRotation_ShouldUpdateRotation()
        {
            var page = new PdfPage();
            page.SetRotation(90);

            page.Rotation.Should().Be(90);
        }

        [Fact]
        public void SetRotation_WithInvalidAngle_ShouldThrow()
        {
            var page = new PdfPage();

            Action act = () => page.SetRotation(45);
            act.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void SetRotation_ShouldNormalizeNegativeAngles()
        {
            var page = new PdfPage();
            page.SetRotation(-90);

            page.Rotation.Should().Be(270);
        }

        [Fact]
        public void AddText_ShouldAddToContentStream()
        {
            var page = new PdfPage();
            page.AddText("Hello", 100, 700);

            var content = page.GetContentStream();
            content.Should().Contain("BT");
            content.Should().Contain("ET");
            content.Should().Contain("Hello");
        }

        [Fact]
        public void DrawLine_ShouldAddLineOperators()
        {
            var page = new PdfPage();
            page.DrawLine(0, 0, 100, 100);

            var content = page.GetContentStream();
            content.Should().Contain("m"); // moveto
            content.Should().Contain("l"); // lineto
            content.Should().Contain("S"); // stroke
        }

        [Fact]
        public void DrawRectangle_ShouldAddRectOperators()
        {
            var page = new PdfPage();
            page.DrawRectangle(10, 10, 100, 50);

            var content = page.GetContentStream();
            content.Should().Contain("re"); // rectangle
            content.Should().Contain("S"); // stroke
        }

        [Fact]
        public void DrawRectangle_WithFill_ShouldUseFillOperator()
        {
            var page = new PdfPage();
            page.DrawRectangle(10, 10, 100, 50, fill: true);

            var content = page.GetContentStream();
            content.Should().Contain("f"); // fill
        }

        [Fact]
        public void SetCropBox_ShouldUpdateCropBox()
        {
            var page = new PdfPage();
            var cropBox = PageBox.Create(500, 700, 50, 50);
            page.SetCropBox(cropBox);

            page.CropBox.Should().NotBeNull();
            page.CropBox!.Width.Should().Be(500);
        }

        [Fact]
        public void FluentInterface_ShouldChain()
        {
            var page = new PdfPage(PageSize.A4())
                .SetRotation(90)
                .SetCropBox(PageBox.Create(500, 700))
                .AddText("Hello", 100, 600)
                .DrawLine(0, 0, 100, 100);

            page.Rotation.Should().Be(90);
            page.CropBox.Should().NotBeNull();
        }
    }
}
