using System.Diagnostics;
using System.Text;
using FluentAssertions;
using PdfLib.Exception;
using PdfLib.Extraction;
using Xunit;

namespace PdfLib.Tests.Extraction
{
    public class CMapTests
    {
        [Fact]
        public void MapsCharactersAndRanges()
        {
            var map = Parse(@"/CIDInit /ProcSet findresource begin
                1 begincodespacerange <0000> <FFFF> endcodespacerange
                3 beginbfchar <0001> <0041> <0002> <00660069> <0003> <D83DDE00> endbfchar
                3 beginbfrange <0010> <0012> <0061> <0020> <0022> [<0078> <0079007A> <00E9>] <0000> <00FF> <4E00> endbfrange");

            map.GetText("\u0000\u0001").Should().Be("A");
            map.GetText("\u0000\u0002").Should().Be("fi");
            map.GetText("\u0000\u0003").Should().Be("\U0001F600");
            map.GetText("\u0000\u0012").Should().Be("c");
            map.GetText("\u0000\u0021").Should().Be("yz");
            map.GetText("\u0000\u0022").Should().Be("é");
            map.GetText("\u0000\u0030").Should().Be("\u4E30");
            map.GetText("\u0001\u0000").Should().BeNull();
        }

        [Fact]
        public void SplitsCodesOfDifferentLengths()
        {
            Parse("2 begincodespacerange <00> <80> <8140> <9FFC> endcodespacerange")
                .Split("A\u0081@B\u009F\u00FC").Should().Equal("A", "\u0081@", "B", "\u009F\u00FC");
        }

        [Fact]
        public void MapsCids()
        {
            var map = Parse(@"/WMode 1 def 1 begincodespacerange <00> <FF> endcodespacerange
                1 begincidrange <20> <7E> 100 endcidrange 1 begincidchar <80> 7 endcidchar");

            map.IsVertical.Should().BeTrue();
            map.GetCid("A").Should().Be(133);
            map.GetCid("\u0080").Should().Be(7);
            map.GetCid("\u00FF").Should().Be(0);
        }

        [Fact]
        public void KnowsPredefinedMaps()
        {
            CMap.GetPredefined("Identity-H")!.GetCid("\u0012\u0034").Should().Be(0x1234);
            CMap.GetPredefined("Identity-V")!.IsVertical.Should().BeTrue();
            var utf16 = CMap.GetPredefined("UniJIS-UTF16-H")!;
            utf16.Split("\u0030\u0042\u00D8\u003D\u00DE\0").Should().Equal("\u0030\u0042", "\u00D8\u003D\u00DE\0");
            utf16.GetText("\u0030\u0042").Should().Be("\u3042");
            foreach (var name in new[] { "GBK-EUC-H", "UniJIS-UTF16", "UniJIS-UTF8-H", "UniJIS-UTF16-XX-H", "" })
                CMap.GetPredefined(name).Should().BeNull();
        }

        [Fact]
        public void LargeRangesAreNotExpanded()
        {
            var time = Stopwatch.StartNew();
            var map = Parse(Repeat("1 beginbfrange <00000000> <FFFFFFFF> <0041> endbfrange\n", 1000));

            map.GetText("\0\0\0\u0001").Should().Be("B");
            time.ElapsedMilliseconds.Should().BeLessThan(5000);
        }

        [Fact]
        public void LimitsEntries()
        {
            FluentActions.Invoking(() => Parse(Repeat(Repeat("<01> <41> ", 50_000) + "endbfchar\n", 3)))
                .Should().Throw<ParserException>();
        }

        private static CMap Parse(string text) => CMap.Parse(Encoding.ASCII.GetBytes(text));

        private static string Repeat(string text, int count) => new StringBuilder().Insert(0, text, count).ToString();
    }
}
