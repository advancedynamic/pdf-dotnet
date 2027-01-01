using System.Collections.Generic;
using System.IO;
using System.Linq;
using Org.BouncyCastle.Utilities.Encoders;

namespace PdfLib.Tests
{
    /// <summary>Reads the embedded files with one test case in each line.</summary>
    internal static class TestCases
    {
        public static IEnumerable<object[]> Read(string file, string kind)
        {
            using var reader = new StreamReader(typeof(TestCases).Assembly.GetManifestResourceStream(file)!);
            return reader.ReadToEnd().Split('\n')
                .Select(line => line.Split('|'))
                .Where(parts => parts[0] == kind)
                .Select(parts => parts.Skip(1).ToArray<object>())
                .ToList();
        }

        public static byte[] Bytes(string hex) => Hex.DecodeStrict(hex);

        public static string ToHex(byte[] bytes) => Hex.ToHexString(bytes);
    }
}
