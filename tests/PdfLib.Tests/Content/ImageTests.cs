using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using FluentAssertions;
using PdfLib.Content.Image;
using PdfLib.Parser.Objects;
using Xunit;

namespace PdfLib.Tests.Content
{
    public class ImageTests
    {
        public static IEnumerable<object[]> Png => TestCases.Read("ImageCases", "png");

        public static IEnumerable<object[]> BadPng => TestCases.Read("ImageCases", "bad-png");

        public static IEnumerable<object[]> BadJpeg => TestCases.Read("ImageCases", "bad-jpeg");

        [Theory]
        [MemberData(nameof(Png))]
        public void Png_IsConverted(
            string name, string data, string colorSpace, string bits, string colors, string alpha, string alphaBits)
        {
            var image = Image.FromPngData(TestCases.Bytes(data));

            image.ColorSpace.Should().Be(colorSpace, name);
            image.BitsPerComponent.Should().Be(int.Parse(bits));
            Inflate(image.Data).Should().BeEquivalentTo(colors);
            image.HasSoftMask.Should().Be(alpha != "-");
            if (image.HasSoftMask)
            {
                Inflate(image.SoftMaskData).Should().BeEquivalentTo(alpha);
                ((PdfNumber)image.CreateSoftMaskStream().Get("BitsPerComponent")!).IntValue
                    .Should().Be(int.Parse(alphaBits));
            }
        }

        [Theory]
        [MemberData(nameof(BadPng))]
        public void Png_RejectsDamage(string name, string data, string message)
        {
            Action read = () => Image.FromPngData(TestCases.Bytes(data));

            read.Should().Throw<ArgumentException>(name).WithMessage($"*{message}*");
        }

        [Theory]
        [MemberData(nameof(BadJpeg))]
        public void Jpeg_RejectsDamage(string name, string data, string message)
        {
            Action read = () => Image.FromJpegData(TestCases.Bytes(data));

            read.Should().Throw<ArgumentException>(name).WithMessage($"*{message}*");
        }

        /// <summary>Many megabytes behind a header that declares a single pixel.</summary>
        [Fact]
        public void Png_StopsAtTheDeclaredSize()
        {
            var valid = TestCases.Bytes((string)BadPng.Single(parts => (string)parts[0] == "missing row")[1]);
            using var pixels = new MemoryStream();
            pixels.Write(new byte[] { 0x78, 0x9C }, 0, 2);
            using (var deflate = new DeflateStream(pixels, CompressionLevel.Optimal, true))
            {
                var zeros = new byte[1 << 20];
                for (var i = 0; i < 300; i++)
                    deflate.Write(zeros, 0, zeros.Length);
            }
            var length = BitConverter.GetBytes((int)pixels.Length).AsEnumerable().Reverse();
            var bomb = valid.Take(33).Concat(length).Concat(Encoding.ASCII.GetBytes("IDAT"))
                .Concat(pixels.ToArray()).Concat(new byte[8]).Concat(Encoding.ASCII.GetBytes("IEND"))
                .Concat(new byte[4]).ToArray();

            var before = GC.GetAllocatedBytesForCurrentThread();
            Action read = () => Image.FromPngData(bomb);

            read.Should().Throw<ArgumentException>().WithMessage("*more pixels*");
            (GC.GetAllocatedBytesForCurrentThread() - before).Should().BeLessThan(32 << 20);
        }

        [Fact]
        public void Jpeg_InvertsOnlyAdobeColors()
        {
            const string frame = "FFC000140800010001040111000211000311000411 00";
            var plain = Image.FromJpegData(TestCases.Bytes("FFD8" + frame.Replace(" ", "")));
            var adobe = Image.FromJpegData(TestCases.Bytes(
                "FFD8FFEE000E41646F62650064000000000 0".Replace(" ", "") + frame.Replace(" ", "")));

            plain.ColorSpace.Should().Be(Image.ColorSpaceCmyk);
            plain.ToPdfStream().Get("Decode").Should().BeNull();
            adobe.ToPdfStream().Get("Decode").Should().NotBeNull();
        }

        [Fact]
        public void RawData_MustMatchTheDimensions()
        {
            Image.FromRawData(new byte[4], 10, 2, Image.ColorSpaceGray, 1).Width.Should().Be(10);

            foreach (var create in new Action[]
            {
                () => Image.FromRawData(new byte[1], 2, 1, Image.ColorSpaceGray),
                () => Image.FromRawData(new byte[0], 0, 0, Image.ColorSpaceGray),
                () => Image.FromRawData(new byte[0], -1, -1, Image.ColorSpaceGray),
                () => Image.FromRawData(new byte[1], 1, 1, "Nonsense"),
                () => Image.FromRawData(new byte[1], 1, 1, Image.ColorSpaceGray, 7),
                () => ImageFactory.Placeholder(1_000_000, 1_000_000),
            })
            {
                create.Should().Throw<ArgumentException>();
            }
        }

        private static string Inflate(byte[] data)
        {
            using var stream = new DeflateStream(new MemoryStream(data, 2, data.Length - 2), CompressionMode.Decompress);
            using var result = new MemoryStream();
            stream.CopyTo(result);
            return TestCases.ToHex(result.ToArray());
        }
    }
}
