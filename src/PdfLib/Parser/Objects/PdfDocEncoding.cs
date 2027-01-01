namespace PdfLib.Parser.Objects
{
    /// <summary>The encoding of text strings without a byte order mark. It differs from ISO 8859-1 in some codes.</summary>
    internal static class PdfDocEncoding
    {
        // Codes 18 to 1F, 80 to 9E and A0.
        private const string Low = "\u02D8\u02C7\u02C6\u02D9\u02DD\u02DB\u02DA\u02DC";
        private const string High =
            "\u2022\u2020\u2021\u2026\u2014\u2013\u0192\u2044\u2039\u203A\u2212\u2030\u201E\u201C\u201D\u2018" +
            "\u2019\u201A\u2122\uFB01\uFB02\u0141\u0152\u0160\u0178\u017D\u0131\u0142\u0153\u0161\u017E";

        /// <summary>Gets the codes of a text, or null if it has characters that the encoding does not have.</summary>
        public static byte[]? Encode(string text)
        {
            var result = new byte[text.Length];
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                int code = c;
                if (c == '\u20AC')
                    code = 0xA0;
                else if (c >= 0x80 && (c <= 0xA0 || c > 0xFF || c == 0xAD))
                    code = Low.IndexOf(c) >= 0 ? 0x18 + Low.IndexOf(c) : High.IndexOf(c) >= 0 ? 0x80 + High.IndexOf(c) : -1;
                if (code < 0)
                    return null;
                result[i] = (byte)code;
            }

            return result;
        }

        public static string Decode(byte[] bytes)
        {
            var result = new char[bytes.Length];
            for (var i = 0; i < bytes.Length; i++)
            {
                var code = bytes[i];
                result[i] = code >= 0x18 && code < 0x20 ? Low[code - 0x18]
                    : code >= 0x80 && code <= 0x9E ? High[code - 0x80]
                    : code == 0xA0 ? '\u20AC' : (char)code;
            }

            return new string(result);
        }
    }
}
