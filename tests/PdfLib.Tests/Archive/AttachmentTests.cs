using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using PdfLib.Archive;
using PdfLib.Document;
using PdfLib.Exception;
using PdfLib.Manipulation;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Writer;
using Xunit;

namespace PdfLib.Tests.Archive
{
    public class AttachmentTests
    {
        private static Attachment Create(string name, string content = "x") =>
            Attachment.FromBytes(name, Encoding.ASCII.GetBytes(content), "text/plain");

        /// <summary>Gets the names and file specifications in the order of the file.</summary>
        private static List<(string Name, PdfDictionary File)> Read(PdfParser parser)
        {
            var names = (PdfDictionary)parser.Resolve(parser.GetCatalog().Get("Names"));
            var tree = (PdfDictionary)parser.Resolve(names.Get("EmbeddedFiles"));
            var pairs = (PdfArray)parser.Resolve(tree.Get("Names"));
            return Enumerable.Range(0, pairs.Count / 2).Select(i => (((PdfString)pairs[2 * i]).GetTextValue(),
                (PdfDictionary)parser.Resolve(pairs[2 * i + 1]))).ToList();
        }

        [Fact]
        public void Attachments_AreWritten()
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".csv");
            Attachment file;
            try
            {
                File.WriteAllText(path, "a,b\n");
                File.SetLastWriteTimeUtc(path, new DateTime(2023, 11, 14, 22, 13, 20, DateTimeKind.Utc));
                file = Attachment.FromFile(path, "text/csv", AttachmentRelationship.Data, "\u0416", "daftar.csv");
                Attachment.FromFile(path, "text/csv").Name.Should().Be(Path.GetFileName(path));
            }
            finally
            {
                File.Delete(path);
            }

            var parser = PdfParser.FromBytes(PdfDocument.Create().AddPage().AttachFile(Create("\u00F6.txt")).AttachFile(file)
                .AttachFile(Create("10")).AttachFile(Create("9")).Render());

            var files = Read(parser);
            files.Select(item => item.Name).Should().Equal("10", "9", "daftar.csv", "\u00F6.txt");
            var specification = files[2].File;
            specification.GetName("AFRelationship").Should().Be("Data");
            ((PdfString)specification.Get("UF")!).GetTextValue().Should().Be("daftar.csv");
            ((PdfString)specification.Get("Desc")!).GetTextValue().Should().Be("\u0416");
            var stream = (PdfStream)parser.Resolve(specification.GetDictionary("EF")!.Get("F"));
            stream.GetName("Subtype").Should().Be("text/csv");
            var data = parser.DecodeStream(stream);
            Encoding.ASCII.GetString(data).Should().Be("a,b\n");
            var parameters = stream.GetDictionary("Params")!;
            parameters.GetInt("Size").Should().Be(4);
            parameters.GetString("ModDate").Should().Be("D:20231114221320+00'00'");
            using (var md5 = MD5.Create())
                ((PdfString)parameters.Get("CheckSum")!).Bytes.Should().Equal(md5.ComputeHash(data));
            ((PdfArray)parser.GetCatalog().Get("AF")!).Count.Should().Be(4);
        }

        /// <summary>Creates a document whose name tree has a loop, as a hostile file might.</summary>
        private static byte[] CreateLoaded()
        {
            var writer = new PdfWriter();
            var pages = writer.ReserveObject();
            var page = writer.AddObject(new PdfDictionary().Set("Type", PdfName.Page).Set("Parent", pages)
                .Set("MediaBox", PdfArray.Rectangle(0, 0, 100, 100)));
            writer.SetObject(pages, new PdfDictionary().Set("Type", PdfName.Pages).Set("Count", PdfNumber.Int(1))
                .Set("Kids", new PdfArray(page)));
            var file = writer.AddObject(new PdfDictionary().Set("Type", PdfName.Create("Filespec")).Set("F", PdfString.Literal("b.txt"))
                .Set("EF", new PdfDictionary().Set("F", writer.AddObject(new PdfStream(new PdfDictionary(), new byte[3])))));
            var leaf = writer.AddObject(new PdfDictionary().Set("Names", new PdfArray(PdfString.Literal("b.txt"), file)));
            var root = writer.ReserveObject();
            writer.SetObject(root, new PdfDictionary().Set("Kids", new PdfArray(leaf, root)));
            writer.Root = writer.AddObject(new PdfDictionary().Set("Type", PdfName.Catalog).Set("Pages", pages)
                .Set("Names", new PdfDictionary().Set("EmbeddedFiles", root)).Set("AF", new PdfArray(file)));
            return writer.ToArray();
        }

        [Fact]
        public void AttachmentsOfALoadedFile_AreKept()
        {
            var adder = new AttachmentAdder().LoadContent(CreateLoaded()).Add(Create("a.txt"));

            var parser = PdfParser.FromBytes(adder.Apply().GetBytes());

            Read(parser).Select(item => item.Name).Should().Equal("a.txt", "b.txt");
            ((PdfArray)parser.GetCatalog().Get("AF")!).Select(item => ((PdfDictionary)parser.Resolve(item)).GetString("F"))
                .Should().Equal("b.txt", "a.txt");

            // The name is the same in another encoding as well.
            Action apply = () => adder.Add(Create("\u0416")).Add(Create("b.txt")).Apply();
            apply.Should().Throw<WriterException>().WithMessage("*two attachments named b.txt*");
        }

        [Fact]
        public void Names_MustBeUnique()
        {
            Action attach = () => PdfDocument.Create().AttachFile(Create("a")).AttachFile(Create("a"));

            attach.Should().Throw<ArgumentException>();
        }

        [Theory]
        [InlineData("", "text/plain")]
        [InlineData("../a", "text/plain")]
        [InlineData("a\\b", "text/plain")]
        [InlineData("a\nb", "text/plain")]
        [InlineData("..", "text/plain")]
        [InlineData("a", "text")]
        [InlineData("a", "")]
        [InlineData("a", "text/plain\n")]
        public void InvalidArguments_AreRefused(string name, string mimeType)
        {
            Action create = () => Attachment.FromBytes(name, new byte[0], mimeType);

            create.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void HalfSurrogates_AreRefused()
        {
            Action name = () => Create("a\uD800");
            Action description = () => Attachment.FromBytes("a", new byte[0], "a/b", description: "\uDC00");

            name.Should().Throw<ArgumentException>();
            description.Should().Throw<ArgumentException>();
        }
    }
}
