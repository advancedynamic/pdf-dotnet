using System;
using FluentAssertions;
using PdfLib.Parser.Objects;
using Xunit;

namespace PdfLib.Tests.Parser.Objects
{
    public class PdfNullTests
    {
        [Fact]
        public void Instance_ShouldBeSingleton()
        {
            var null1 = PdfNull.Instance;
            var null2 = PdfNull.Create();

            null1.Should().BeSameAs(null2);
        }

        [Fact]
        public void ToPdfString_ShouldReturnNull()
        {
            PdfNull.Instance.ToPdfString().Should().Be("null");
        }

        [Fact]
        public void IsNull_ShouldBeTrue()
        {
            PdfNull.Instance.IsNull.Should().BeTrue();
        }

        [Fact]
        public void GetValue_ShouldReturnNull()
        {
            PdfNull.Instance.GetValue().Should().BeNull();
        }
    }

    public class PdfBooleanTests
    {
        [Fact]
        public void True_ShouldBeSingleton()
        {
            PdfBoolean.Create(true).Should().BeSameAs(PdfBoolean.True);
        }

        [Fact]
        public void False_ShouldBeSingleton()
        {
            PdfBoolean.Create(false).Should().BeSameAs(PdfBoolean.False);
        }

        [Theory]
        [InlineData(true, "true")]
        [InlineData(false, "false")]
        public void ToPdfString_ShouldReturnCorrectValue(bool value, string expected)
        {
            PdfBoolean.Create(value).ToPdfString().Should().Be(expected);
        }

        [Fact]
        public void ImplicitConversion_ShouldWork()
        {
            PdfBoolean pdfBool = true;
            bool nativeBool = pdfBool;

            nativeBool.Should().BeTrue();
        }
    }

    public class PdfNumberTests
    {
        [Theory]
        [InlineData(0, "0")]
        [InlineData(42, "42")]
        [InlineData(-17, "-17")]
        public void Int_ShouldFormatCorrectly(int value, string expected)
        {
            PdfNumber.Int(value).ToPdfString().Should().Be(expected);
        }

        [Theory]
        [InlineData(3.14159, "3.14159")]
        [InlineData(0.5, "0.5")]
        [InlineData(-2.5, "-2.5")]
        public void Real_ShouldFormatCorrectly(double value, string expected)
        {
            PdfNumber.Real(value).ToPdfString().Should().Be(expected);
        }

        [Fact]
        public void IsInteger_ShouldBeCorrect()
        {
            PdfNumber.Int(42).IsInteger.Should().BeTrue();
            PdfNumber.Real(42.5).IsInteger.Should().BeFalse();
        }

        [Fact]
        public void Parse_ShouldHandleIntegerAndReal()
        {
            PdfNumber.Parse("42").IsInteger.Should().BeTrue();
            PdfNumber.Parse("42.5").IsInteger.Should().BeFalse();
        }
    }

    public class PdfStringTests
    {
        [Fact]
        public void Literal_ShouldEscapeSpecialCharacters()
        {
            var str = PdfString.Literal("Hello (World)");
            str.ToPdfString().Should().Be("(Hello \\(World\\))");
        }

        [Fact]
        public void Hex_ShouldFormatAsHexadecimal()
        {
            var str = PdfString.Hex("AB");
            str.ToPdfString().Should().Be("<4142>");
        }

        [Fact]
        public void ParseHex_ShouldDecodeCorrectly()
        {
            var str = PdfString.ParseHex("48656C6C6F");
            str.Value.Should().Be("Hello");
        }

        [Fact]
        public void Utf16Be_ShouldIncludeBom()
        {
            var str = PdfString.Utf16Be("Hello");
            str.Bytes[0].Should().Be(0xFE);
            str.Bytes[1].Should().Be(0xFF);
        }
    }

    public class PdfNameTests
    {
        [Fact]
        public void Create_ShouldStoreValue()
        {
            var name = PdfName.Create("Type");
            name.Value.Should().Be("Type");
        }

        [Fact]
        public void ToPdfString_ShouldIncludeSlash()
        {
            var name = PdfName.Create("Type");
            name.ToPdfString().Should().Be("/Type");
        }

        [Fact]
        public void ToPdfString_ShouldEncodeSpecialCharacters()
        {
            var name = PdfName.Create("My Name");
            name.ToPdfString().Should().Be("/My#20Name");
        }

        [Fact]
        public void Parse_ShouldDecodeHashSequences()
        {
            var name = PdfName.Parse("/My#20Name");
            name.Value.Should().Be("My Name");
        }

        [Fact]
        public void Equals_ShouldCompareValues()
        {
            var name1 = PdfName.Create("Type");
            var name2 = PdfName.Create("Type");
            var name3 = PdfName.Create("Other");

            name1.Should().Be(name2);
            name1.Should().NotBe(name3);
        }

        [Fact]
        public void CommonNames_ShouldBePreDefined()
        {
            PdfName.Type.Value.Should().Be("Type");
            PdfName.Page.Value.Should().Be("Page");
            PdfName.Catalog.Value.Should().Be("Catalog");
        }
    }

    public class PdfArrayTests
    {
        [Fact]
        public void Empty_ShouldFormatCorrectly()
        {
            var array = new PdfArray();
            array.ToPdfString().Should().Be("[]");
        }

        [Fact]
        public void WithItems_ShouldFormatCorrectly()
        {
            var array = new PdfArray(
                PdfNumber.Int(1),
                PdfNumber.Int(2),
                PdfNumber.Int(3)
            );
            array.ToPdfString().Should().Be("[1 2 3]");
        }

        [Fact]
        public void Push_ShouldAddItems()
        {
            var array = new PdfArray();
            array.Push(PdfNumber.Int(1)).Push(PdfNumber.Int(2));

            array.Count.Should().Be(2);
        }

        [Fact]
        public void Rectangle_ShouldCreate4ElementArray()
        {
            var rect = PdfArray.Rectangle(0, 0, 612, 792);

            rect.Count.Should().Be(4);
            rect.ToDoubleArray().Should().BeEquivalentTo(new[] { 0.0, 0.0, 612.0, 792.0 });
        }
    }

    public class PdfDictionaryTests
    {
        [Fact]
        public void Empty_ShouldFormatCorrectly()
        {
            var dict = new PdfDictionary();
            dict.ToPdfString().Should().Be("<<>>");
        }

        [Fact]
        public void Set_ShouldAddEntries()
        {
            var dict = new PdfDictionary();
            dict.Set("Type", PdfName.Create("Page"));
            dict.Set("Count", PdfNumber.Int(5));

            dict.ContainsKey("Type").Should().BeTrue();
            dict.ContainsKey("Count").Should().BeTrue();
        }

        [Fact]
        public void GetTypedValue_ShouldWork()
        {
            var dict = new PdfDictionary();
            dict.Set("Name", PdfName.Create("Test"));
            dict.Set("Value", PdfNumber.Int(42));

            dict.GetName("Name").Should().Be("Test");
            dict.GetInt("Value").Should().Be(42);
        }

        [Fact]
        public void Merge_ShouldCombineDictionaries()
        {
            var dict1 = new PdfDictionary();
            dict1.Set("A", PdfNumber.Int(1));

            var dict2 = new PdfDictionary();
            dict2.Set("B", PdfNumber.Int(2));

            dict1.Merge(dict2);

            dict1.ContainsKey("A").Should().BeTrue();
            dict1.ContainsKey("B").Should().BeTrue();
        }
    }

    public class PdfReferenceTests
    {
        [Fact]
        public void Create_ShouldStoreValues()
        {
            var reference = PdfReference.Create(5, 0);

            reference.ObjectNumber.Should().Be(5);
            reference.Generation.Should().Be(0);
        }

        [Fact]
        public void ToPdfString_ShouldFormatCorrectly()
        {
            var reference = PdfReference.Create(5, 0);
            reference.ToPdfString().Should().Be("5 0 R");
        }

        [Fact]
        public void ToObjectDefinition_ShouldFormatCorrectly()
        {
            var reference = PdfReference.Create(5, 0);
            reference.ToObjectDefinition().Should().Be("5 0 obj");
        }

        [Fact]
        public void Parse_ShouldWork()
        {
            var reference = PdfReference.Parse("5 0 R");

            reference.ObjectNumber.Should().Be(5);
            reference.Generation.Should().Be(0);
        }

        [Fact]
        public void Equals_ShouldCompareValues()
        {
            var ref1 = PdfReference.Create(5, 0);
            var ref2 = PdfReference.Create(5, 0);
            var ref3 = PdfReference.Create(6, 0);

            ref1.Should().Be(ref2);
            ref1.Should().NotBe(ref3);
        }
    }
}
