using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using FluentAssertions;
using PdfLib.Color;
using PdfLib.Content;
using PdfLib.Content.Image;
using PdfLib.Content.Text;
using PdfLib.Document;
using PdfLib.Exception;
using PdfLib.Font;
using PdfLib.Page;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using Xunit;
using PdfPage = PdfLib.Page.Page;

namespace PdfLib.Tests.Font
{
    public class FontTests
    {
        private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

        public static IEnumerable<object[]> Licenses => TestCases.Read("FontCases", "license");

        public static IEnumerable<object[]> Damaged => TestCases.Read("FontCases", "bad");

        [Fact]
        public void StandardFonts_KnowAllCharactersOfTheEncoding()
        {
            var font = Type1Font.Helvetica();

            font.GetCharWidth('€').Should().Be(556);
            font.GetCharWidth('•').Should().Be(350);
            font.GetCharWidth('æ').Should().Be(889);
            font.GetCharWidth('é').Should().Be(556);
            font.HasCharacter('€').Should().BeTrue();
            font.HasCharacter('Ж').Should().BeFalse();
            font.HasCharacter('\u0085').Should().BeFalse();
            Type1Font.TimesRoman().GetTextWidth("“€”", 1000).Should().Be(444 + 500 + 444);
            Type1Font.Symbol().GetTextWidth("α", 1000).Should().Be(631);
            Type1Font.Symbol().HasCharacter('α').Should().BeTrue();
            Type1Font.ZapfDingbats().HasCharacter('✔').Should().BeTrue();
        }

        [Fact]
        public void Text_IsWrittenInTheEncodingOfTheFont()
        {
            var page = new PdfPage(PageSize.A4());
            page.AddText("Harga: 5 € – “baik” (Ж)", 50, 700);
            page.AddText("α", 50, 650, new TextStyle(Type1Font.Symbol(), 12));

            var content = ReadContent(page, out _);

            content.Should().Contain("(Harga: 5 \u0080 \u0096 \u0093baik\u0094 \\(?\\)) Tj").And.Contain("(a) Tj");
        }

        [Fact]
        public void EmbeddedFont_HasItsMetrics()
        {
            var font = Create("tiny");

            font.Name.Should().Be("TinyTestFont");
            font.Type.Should().Be("Type0");
            font.IsEmbedded.Should().BeTrue();
            (font.Ascender, font.Descender, font.LineHeight).Should().Be((800, -200, 1090));
            (font.CapHeight, font.XHeight).Should().Be((650, 450));
            (font.UnderlinePosition, font.UnderlineThickness).Should().Be((-120, 60));
            font.Metrics.GetBoundingBox().Should().Equal(0, -200, 1000, 800);
            font.Metrics.IsItalic.Should().BeTrue();
            font.GetTextWidth("A ÁЖ€", 10).Should().Be((600 + 250 + 600 + 700 + 500) * 10 / 1000.0);
            font.HasCharacter('Ж').Should().BeTrue();
            font.HasCharacter('€').Should().BeFalse();
            Create("2048 units").GetCharWidth('A').Should().Be(293);
        }

        [Fact]
        public void EmbeddedFont_EncodesGlyphs()
        {
            Encode(Create("tiny"), "A ÁЖ").Should().Be("0002000100040006");
            Encode(Create("tiny"), "€").Should().Be("0000", "missing characters are not dropped");
            Encode(Create("tiny"), "A\r\n").Should().Be("00020001");
            Encode(Create("full map"), "A😀").Should().Be("00020006");
            Encode(Create("symbol"), "A").Should().Be("0002");

            var font = Create("tiny");
            Encode(font, " \u00A0Жא").Should().Be("0001000700060008", "characters with the same glyph differ");
            Encode(font, "א\u00A0").Should().Be("00080007", "codes are stable");

            Action invalid = () => Encode(font, "A\uD83D");
            invalid.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void EmbeddedFont_WritesOnlyUsedGlyphs()
        {
            var font = Create("tiny");
            var page = new PdfPage(PageSize.A4());
            page.AddText("ÁЖ \u00A0", 50, 700, new TextStyle(font, 20));

            ReadContent(page, out var parser).Should().Contain("<0004000600010007> Tj");
            var written = GetFont(parser, "F2");
            ((PdfName)written.Get("BaseFont")!).Value.Should().MatchRegex(@"^[A-Z]{6}\+TinyTestFont\z");
            var map = Latin1.GetString(parser.DecodeStream((PdfStream)parser.Resolve(written.Get("ToUnicode"))));
            map.Should().Contain("5 beginbfchar").And.Contain("<0000> <FFFD>").And.Contain("<0006> <0416>")
                .And.Contain("<0007> <00A0>");

            var descendant = (PdfDictionary)parser.Resolve(((PdfArray)parser.Resolve(written.Get("DescendantFonts")))[0]);
            string.Join(" ", ((PdfArray)parser.Resolve(descendant.Get("W"))).Select(value => value.ToPdfString()))
                .Should().Be("0 [500 250] 4 [600] 6 [700 250]");
            parser.DecodeStream((PdfStream)parser.Resolve(descendant.Get("CIDToGIDMap")))
                .Should().Equal(0, 0, 0, 1, 0, 0, 0, 0, 0, 4, 0, 0, 0, 6, 0, 1);

            var program = new TrueTypeFile(GetProgram(parser, descendant));
            var source = new TrueTypeFile(Data("tiny"));
            program.GlyphCount.Should().Be(7);
            program.GetGlyph(5).Should().BeEmpty();
            foreach (var glyph in new[] { 0, 2, 3, 4, 6 })
            {
                program.GetGlyph(glyph).Should().NotBeEmpty().And.Equal(source.GetGlyph(glyph));
                program.GetHorizontalMetrics(glyph).Should().Be(source.GetHorizontalMetrics(glyph));
            }

            // The sum of all words of a correct font file is a fixed number.
            uint sum = 0;
            for (var i = 0; i < program.Data.Length; i++)
                sum = unchecked(sum + ((uint)program.Data[i] << (24 - i % 4 * 8)));
            sum.Should().Be(0xB1B0AFBA);
        }

        [Fact]
        public void EmbeddedFont_IsWrittenOnceForAllPages()
        {
            var font = Create("tiny");
            var document = PdfDocument.Create();
            for (var i = 0; i < 3; i++)
                document.AddPageObject(new PdfPage().AddText("A", 50, 700, new TextStyle(font, 20)));

            var parser = PdfParser.FromBytes(document.Render());

            Enumerable.Range(0, 3)
                .Select(index => GetFonts(parser, index).GetReference("F2")!.ObjectNumber)
                .Distinct().Should().HaveCount(1);
        }

        [Fact]
        public void EmbeddedFont_HasWordSpacing()
        {
            var content = new ContentStream();
            var name = content.RegisterFont(Create("tiny"));
            content.BeginText().SetFont(name, 10).SetWordSpacing(2).ShowText("A A").EndText();

            content.GetString().Should().Contain("[<00020001> -200.0000 <0002>] TJ");
        }

        [Theory]
        [MemberData(nameof(Licenses))]
        public void License_IsRespected(string name, string data, string permissions, string isAllowed)
        {
            TrueTypeFont.FromBytes(TestCases.Bytes(data), true).EmbeddingPermissions.Should().Be(int.Parse(permissions));

            Action load = () => TrueTypeFont.FromBytes(TestCases.Bytes(data));
            if (isAllowed == "yes")
                load.Should().NotThrow(name);
            else
                load.Should().Throw<FontException>(name).WithMessage("*license*");
        }

        [Theory]
        [MemberData(nameof(Damaged))]
        public void DamagedFont_IsRejected(string name, string data, string message)
        {
            Action use = () =>
            {
                var font = TrueTypeFont.FromBytes(TestCases.Bytes(data));
                Write(font, "AÁ");
            };

            use.Should().Throw<FontException>(name).WithMessage($"*{message}*");
        }

        /// <summary>Damaged fonts may be refused or used, but must not cause other errors.</summary>
        [Fact]
        public void RandomDamage_IsHandled()
        {
            var data = Data("tiny");
            var random = new Random(7);
            var accepted = 0;
            for (var i = 0; i < 1000; i++)
            {
                var damaged = (byte[])data.Clone();
                for (var j = random.Next(1, 5); j > 0; j--)
                    damaged[random.Next(4, data.Length)] = (byte)random.Next(256);
                try
                {
                    Write(TrueTypeFont.FromBytes(damaged, true), "A ÁЖ€א");
                    accepted++;
                }
                catch (FontException)
                {
                    // Refused
                }
            }

            accepted.Should().BeInRange(1, 999);
        }

        [Fact]
        public void MissingFile_IsReported()
        {
            Action load = () => FontFactory.FromFile("/nonexistent/font.ttf");

            load.Should().Throw<FontException>().WithMessage("*not found*");
        }

        [Fact]
        public void Page_HasImagesOpacityAndLinks()
        {
            var culture = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            try
            {
                var image = ImageFactory.Placeholder(20, 10);
                var page = new PdfPage(PageSize.A4()).SetCropBox(PageBox.Create(500, 700, 5, 5));
                page.DrawImage(image, 50, 600, width: 100).DrawImage(image, 50, 500);
                page.Graphics.SaveState().SetOpacity(0.25).SetFillColor(RgbColor.PureRed())
                    .Rectangle(10, 10, 50, 50).Fill().RestoreState();
                page.AddLink(50, 600, 100, 50, "https://example.com/a");

                var content = ReadContent(page, out var parser);

                content.Should().Contain("100.0000 0.0000 0.0000 50.0000 50.0000 600.0000 cm").And.Contain("/GS250 gs");
                var dictionary = parser.GetPage(0);
                dictionary.Get("CropBox").Should().NotBeNull();
                var resources = (PdfDictionary)parser.Resolve(dictionary.Get("Resources"));
                ((PdfDictionary)parser.Resolve(resources.Get("XObject"))).Should().HaveCount(1, "it is the same image");
                var state = (PdfDictionary)parser.Resolve(
                    ((PdfDictionary)parser.Resolve(resources.Get("ExtGState"))).Get("GS250"));
                ((PdfNumber)state.Get("ca")!).Value.Should().Be(0.25);
                var link = (PdfDictionary)parser.Resolve(((PdfArray)parser.Resolve(dictionary.Get("Annots")))[0]);
                ((PdfString)((PdfDictionary)parser.Resolve(link.Get("A"))).Get("URI")!).Value
                    .Should().Be("https://example.com/a");
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        [Fact]
        public void InvalidDrawing_IsRejected()
        {
            var page = new PdfPage();
            foreach (var draw in new Action[]
            {
                () => page.AddLink(0, 0, 10, 10, "/relative"),
                () => page.AddLink(0, 0, 10, 10, "https://example.com/é"),
                () => page.AddLink(0, 0, 0, 10, "https://example.com/"),
                () => page.Graphics.SetOpacity(1.5),
                () => page.Graphics.SetOpacity(double.NaN),
                () => page.Graphics.MoveTo(double.NaN, 0),
                () => page.AddText("A", 0, 0, new TextOptions { FontName = "Nonsense" }),
            })
            {
                draw.Should().Throw<ArgumentException>();
            }
        }

        private static byte[] Data(string name) =>
            TestCases.Bytes((string)TestCases.Read("FontCases", "font").Single(parts => (string)parts[0] == name)[1]);

        private static TrueTypeFont Create(string name) => TrueTypeFont.FromBytes(Data(name));

        private static string Encode(TrueTypeFont font, string text) =>
            TestCases.ToHex(((IEmbeddableFont)font).EncodeText(text)).ToUpperInvariant();

        private static void Write(TrueTypeFont font, string text) => PdfDocument.Create()
            .AddPageObject(new PdfPage().AddText(text, 0, 0, new TextStyle(font, 10))).Render();

        private static string ReadContent(PdfPage page, out PdfParser parser)
        {
            parser = PdfParser.FromBytes(PdfDocument.Create().AddPageObject(page).Render());
            return Latin1.GetString(parser.DecodeStream((PdfStream)parser.Resolve(parser.GetPage(0).Get("Contents"))));
        }

        private static PdfDictionary GetFonts(PdfParser parser, int page) => (PdfDictionary)parser.Resolve(
            ((PdfDictionary)parser.Resolve(parser.GetPage(page).Get("Resources"))).Get("Font"));

        private static PdfDictionary GetFont(PdfParser parser, string name) =>
            (PdfDictionary)parser.Resolve(GetFonts(parser, 0).Get(name));

        private static byte[] GetProgram(PdfParser parser, PdfDictionary descendant) => parser.DecodeStream(
            (PdfStream)parser.Resolve(
                ((PdfDictionary)parser.Resolve(descendant.Get("FontDescriptor"))).Get("FontFile2")));
    }
}
