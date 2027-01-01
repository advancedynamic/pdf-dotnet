using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FluentAssertions;
using PdfLib.Exception;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Security;
using Xunit;

namespace PdfLib.Tests.Security
{
    /// <summary>Files that were encrypted by qpdf, with the passwords "user" and "owner".</summary>
    public class EncryptedFileTests
    {
        private static readonly string[] Names =
        {
            "rc4-40", "rc4-128", "aes-128", "aes-128-cleartext-metadata", "aes-256-r5", "aes-256", "aes-256-cleartext-metadata",
        };

        public static IEnumerable<object[]> Files() =>
            from name in Names from password in new[] { "user", "owner" } select new object[] { name, password };

        [Theory]
        [MemberData(nameof(Files))]
        public void File_IsDecrypted(string name, string password)
        {
            var file = Read(name);

            var parser = PdfParser.FromBytes(file, password);

            parser.IsOwner.Should().Be(password == "owner");
            parser.WasRepaired.Should().BeFalse();
            Check(parser);
            Check(PdfParser.FromBytes(new Encryptor().LoadContent(file, password).RemoveEncryption()));
            foreach (var wrong in new[] { null, "", "User" })
            {
                System.Action open = () => PdfParser.FromBytes(file, wrong);
                open.Should().Throw<InvalidPasswordException>();
            }
        }

        private static void Check(PdfParser parser)
        {
            parser.GetMetadata()!.Title.Should().Be("Secret title");
            Decode(parser, parser.GetPage(0).Get("Contents")).Should().Contain("(Secret text) Tj");
            Decode(parser, parser.GetCatalog().Get("Metadata")).Should().Be("<x>plain metadata</x>");
        }

        private static string Decode(PdfParser parser, PdfObject? stream) =>
            Encoding.ASCII.GetString(parser.DecodeStream((PdfStream)parser.Resolve(stream)));

        private static byte[] Read(string name)
        {
            using var stream = typeof(EncryptedFileTests).Assembly.GetManifestResourceStream(name)!;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
    }
}
