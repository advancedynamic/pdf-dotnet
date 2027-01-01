using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using PdfLib.Font;

namespace PdfLib.Html
{
    /// <summary>Finds the encoding of HTML files.</summary>
    internal static class HtmlEncoding
    {
        private static readonly Regex Declaration = new Regex(
            @"<meta\b[^>]*?\bcharset\s*=\s*[""']?\s*([\w.:-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly char[] Windows1252 = CreateWindows1252();

        /// <summary>
        /// Gets the text of a file. A byte order mark wins over a charset declaration. Invalid bytes become question marks.
        /// </summary>
        /// <param name="html">The file.</param>
        /// <param name="encoding">Encoding of a file that declares none, or one that is not known.</param>
        /// <exception cref="ArgumentException">The encoding is not known.</exception>
        public static string Read(byte[] html, string encoding)
        {
            foreach (var (mark, name) in new[]
            {
                (new byte[] { 0xEF, 0xBB, 0xBF }, "utf-8"), (new byte[] { 0xFE, 0xFF }, "utf-16BE"),
                (new byte[] { 0xFF, 0xFE }, "utf-16"),
            })
            {
                if (html.Length >= mark.Length && mark.SequenceEqual(html.Take(mark.Length)))
                    return Decode(html, name, mark.Length)!;
            }

            var match = Declaration.Match(Encoding.ASCII.GetString(html, 0, Math.Min(4096, html.Length)));
            if (match.Success)
            {
                // A document in UTF-16 could not have been searched.
                var name = match.Groups[1].Value;
                var isUtf16 = name.StartsWith("utf-16", StringComparison.OrdinalIgnoreCase);
                if (Decode(html, isUtf16 ? "utf-8" : name) is string result)
                    return result;
            }

            return Decode(html, encoding) ?? throw new ArgumentException("Unknown encoding: " + encoding, nameof(encoding));
        }

        /// <summary>Converts bytes to text. The result is null if the encoding is not known.</summary>
        public static string? Decode(byte[] bytes, string encoding, int start = 0)
        {
            switch (encoding.ToLowerInvariant())
            {
                // Browsers treat these the same.
                case "iso-8859-1":
                case "iso8859-1":
                case "latin1":
                case "us-ascii":
                case "ascii":
                case "windows-1252":
                case "cp1252":
                    var text = new char[bytes.Length - start];
                    for (var i = 0; i < text.Length; i++)
                        text[i] = Windows1252[bytes[start + i]];
                    return new string(text);
                case "utf8":
                    encoding = "utf-8";
                    break;
            }

            try
            {
                return GetEncoding(encoding)?.GetString(bytes, start, bytes.Length - start);
            }
            catch (System.Exception e) when (e is ArgumentException || e is NotSupportedException)
            {
                return null;
            }
        }

        private static Encoding? GetEncoding(string name)
        {
            var fallback = new DecoderReplacementFallback("?");
#if NETCOREAPP
            // Other encodings than Unicode have to be registered there, which a library should not do for everyone.
            var encoding = CodePagesEncodingProvider.Instance.GetEncoding(name, EncoderFallback.ReplacementFallback, fallback);
            if (encoding != null)
                return encoding;
#endif
            return Encoding.GetEncoding(name, EncoderFallback.ReplacementFallback, fallback);
        }

        private static char[] CreateWindows1252()
        {
            var result = Enumerable.Range(0, 256).Select(code => (char)code).ToArray();
            foreach (var special in WinAnsi.SpecialCharacters)
                result[special.Value] = special.Key;
            return result;
        }
    }
}
