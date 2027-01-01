using System.Collections.Generic;

namespace PdfLib.Font
{
    /// <summary>The encoding of the standard text fonts.</summary>
    internal static class WinAnsi
    {
        private static readonly Dictionary<char, byte> Special = new Dictionary<char, byte>
        {
            ['\u20AC'] = 0x80, ['\u201A'] = 0x82, ['\u0192'] = 0x83, ['\u201E'] = 0x84, ['\u2026'] = 0x85,
            ['\u2020'] = 0x86, ['\u2021'] = 0x87, ['\u02C6'] = 0x88, ['\u2030'] = 0x89, ['\u0160'] = 0x8A,
            ['\u2039'] = 0x8B, ['\u0152'] = 0x8C, ['\u017D'] = 0x8E, ['\u2018'] = 0x91, ['\u2019'] = 0x92,
            ['\u201C'] = 0x93, ['\u201D'] = 0x94, ['\u2022'] = 0x95, ['\u2013'] = 0x96, ['\u2014'] = 0x97,
            ['\u02DC'] = 0x98, ['\u2122'] = 0x99, ['\u0161'] = 0x9A, ['\u203A'] = 0x9B, ['\u0153'] = 0x9C,
            ['\u017E'] = 0x9E, ['\u0178'] = 0x9F,
        };

        /// <summary>Gets the codes of a text, or null if it has characters that the encoding does not have.</summary>
        public static byte[]? Encode(string text)
        {
            var result = new byte[text.Length];
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if ((c >= 0x20 && c <= 0x7E) || (c >= 0xA0 && c <= 0xFF))
                    result[i] = (byte)c;
                else if (Special.TryGetValue(c, out var code))
                    result[i] = code;
                else
                    return null;
            }

            return result;
        }
    }
}
