using System.Collections.Generic;
using System.Linq;
using System.Text;
using FluentAssertions;
using PdfLib.Exception;
using PdfLib.Extraction;
using PdfLib.Parser.Objects;
using Xunit;

namespace PdfLib.Tests.Extraction
{
    public class ContentTokenizerTests
    {
        [Fact]
        public void ReadsOperandsAndOperators()
        {
            var tokenizer = Read("/F#201 12.5 Tf% comment\n-3 +.5 --4 Td[(a)-120<4 2>]TJ T*");

            tokenizer.Next().Should().Be("Tf");
            tokenizer.Operands.Select(Simplify).Should().Equal("F 1", 12.5);
            tokenizer.Next().Should().Be("Td");
            tokenizer.Operands.Should().Equal(-3L, 0.5, -4L);
            tokenizer.Next().Should().Be("TJ");
            ((List<object?>)tokenizer.Operands[0]!).Select(Simplify).Should().Equal("a", -120L, "B");
            tokenizer.Next().Should().Be("T*");
            tokenizer.Operands.Should().BeEmpty();
            tokenizer.Next().Should().BeNull();
        }

        [Theory]
        [InlineData("(a(b)c)", "a(b)c")]
        [InlineData("(a\\)\\(b)", "a)(b")]
        [InlineData("(\\1011)", "A1")]
        [InlineData("(\\0a\\53x)", "\0a+x")]
        [InlineData("(\\n\\t\\\\)", "\n\t\\")]
        [InlineData("(a\\\r\nb\\\nc)", "abc")]
        [InlineData("(a\r\nb)", "a\nb")]
        [InlineData("(\\z)", "z")]
        [InlineData("(abc", "abc Tj")]
        [InlineData("<41 4>", "A@")]
        public void DecodesStrings(string source, string expected)
        {
            var tokenizer = new ContentTokenizer(Encoding.ASCII.GetBytes(source + " Tj"));
            tokenizer.Next();

            tokenizer.Operands.Select(Simplify).Should().Equal(expected);
        }

        [Fact]
        public void ReadsInlineDictionaries()
        {
            var tokenizer = Read("/Span <</MCID 3/ActualText(x)/Nested<</A[1 2]>>>> BDC");

            tokenizer.Next().Should().Be("BDC");
            var dictionary = (Dictionary<string, object?>)tokenizer.Operands[1]!;
            dictionary["MCID"].Should().Be(3L);
            var nested = (Dictionary<string, object?>)dictionary["Nested"]!;
            ((List<object?>)nested["A"]!).Should().Equal(1L, 2L);
        }

        [Theory]
        // The data looks like the end of the image followed by text.
        [InlineData("BI /W 16 /H 1 /CS /G /BPC 8 ID \n EI (no) Tj 12\nEI")]
        [InlineData("BI /W 9 /H 9 /F /Fl /L 16 ID \n EI (no) Tj 12\nEI")]
        [InlineData("BI /W 9 /H 9 /F /Fl ID ab EI \u0080\u00FF(no) Tj\nEI")]
        [InlineData("BI /W 128 /H 1 /IM true ID \n EI (no) Tj 12 EI")]
        public void SkipsInlineImages(string image)
        {
            var tokenizer = Read(image + "\n(yes) Tj");

            tokenizer.Next().Should().Be("BI");
            tokenizer.Next().Should().Be("Tj");
            tokenizer.Operands.Select(Simplify).Should().Equal("yes");
            tokenizer.Next().Should().BeNull();
        }

        [Fact]
        public void EndsOnMalformedInput()
        {
            foreach (var data in new[] { "<<", "[", "<</A", "<</A>", "(", "<41", "BI", "BI /W", "BI ID", ">>]})", "[1 Tj", "<<1 2>> x", "#", "(\\" })
            {
                var tokenizer = Read(data);
                var count = 0;
                while (tokenizer.Next() != null)
                    (++count).Should().BeLessThan(5);
            }
        }

        [Theory]
        [InlineData("[", 100_000)]
        [InlineData("<<", 100_000)]
        [InlineData("1 ", 300_000)]
        public void LimitsNestingAndOperands(string text, int count)
        {
            var tokenizer = Read(new StringBuilder().Insert(0, text, count).ToString());

            tokenizer.Invoking(t => t.Next()).Should().Throw<ParserException>();
        }

        private static ContentTokenizer Read(string data) => new ContentTokenizer(data.Select(c => (byte)c).ToArray());

        private static object? Simplify(object? value) =>
            value is PdfString text ? text.Value : value is PdfName name ? name.Value : value;
    }
}
