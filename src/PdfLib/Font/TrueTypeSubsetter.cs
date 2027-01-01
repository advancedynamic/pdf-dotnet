using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PdfLib.Font
{
    /// <summary>
    /// Builds a font program that contains only some glyphs of a font. Glyphs keep their indexes: the outlines of
    /// others are left empty, and the glyphs after the last needed one are cut off.
    /// </summary>
    internal static class TrueTypeSubsetter
    {
        /// <summary>Creates the font program, with the tables that PDF requires.</summary>
        /// <param name="font">The font.</param>
        /// <param name="glyphs">Glyph indexes; .notdef and the components of composite glyphs are added.</param>
        public static byte[] CreateSubset(TrueTypeFile font, IEnumerable<int> glyphs)
        {
            var used = font.AddComponents(new[] { 0 }.Concat(glyphs));
            var glyphCount = used[used.Length - 1] + 1;
            var isUsed = new HashSet<int>(used);

            var outlines = new MemoryStream();
            var offsets = new MemoryStream();
            var metrics = new MemoryStream();
            for (var glyph = 0; glyph < glyphCount; glyph++)
            {
                Write(offsets, outlines.Length, 4);
                if (!isUsed.Contains(glyph))
                {
                    Write(metrics, 0, 4);
                    continue;
                }

                WritePadded(outlines, font.GetGlyph(glyph));
                var (advance, bearing) = font.GetHorizontalMetrics(glyph);
                Write(metrics, advance, 2);
                Write(metrics, bearing, 2);
            }
            Write(offsets, outlines.Length, 4);

            var head = font.GetTable("head");
            Put(head, 8, 0, 4);
            Put(head, 50, 1, 2);
            var horizontal = font.GetTable("hhea");
            Put(horizontal, 34, glyphCount, 2);
            var profile = font.GetTable("maxp");
            Put(profile, 4, glyphCount, 2);

            // In ascending order of the tags
            return Assemble(new[]
            {
                ("cvt ", font.GetTable("cvt ")),
                ("fpgm", font.GetTable("fpgm")),
                ("glyf", outlines.ToArray()),
                ("head", head),
                ("hhea", horizontal),
                ("hmtx", metrics.ToArray()),
                ("loca", offsets.ToArray()),
                ("maxp", profile),
                ("prep", font.GetTable("prep")),
            });
        }

        private static byte[] Assemble((string Tag, byte[] Data)[] all)
        {
            // Instructions are optional, outlines are empty if only .notdef is.
            var tables = all.Where(table => table.Data.Length > 0 || table.Tag == "glyf").ToArray();
            var power = 0;
            while (2 << power <= tables.Length)
                power++;

            var result = new MemoryStream();
            Write(result, 0x00010000, 4);
            Write(result, tables.Length, 2);
            Write(result, 16 << power, 2);
            Write(result, power, 2);
            Write(result, (tables.Length - (1 << power)) * 16, 2);

            long offset = 12 + 16 * tables.Length;
            long headOffset = 0;
            foreach (var (tag, data) in tables)
            {
                result.Write(Encoding.ASCII.GetBytes(tag), 0, 4);
                Write(result, GetChecksum(data), 4);
                Write(result, offset, 4);
                Write(result, data.Length, 4);
                if (tag == "head")
                    headOffset = offset;
                offset += (data.Length + 3) & ~3;
            }
            foreach (var (_, data) in tables)
                WritePadded(result, data);

            var font = result.ToArray();
            Put(font, (int)headOffset + 8, 0xB1B0AFBA - GetChecksum(font), 4);
            return font;
        }

        /// <summary>Adds up the 32-bit words of a table.</summary>
        private static long GetChecksum(byte[] data)
        {
            uint sum = 0;
            for (var i = 0; i < data.Length; i++)
                sum = unchecked(sum + ((uint)data[i] << (24 - (i & 3) * 8)));
            return sum;
        }

        private static void WritePadded(Stream stream, byte[] data)
        {
            stream.Write(data, 0, data.Length);
            for (var i = data.Length; (i & 3) != 0; i++)
                stream.WriteByte(0);
        }

        private static void Write(Stream stream, long value, int size)
        {
            for (var shift = (size - 1) * 8; shift >= 0; shift -= 8)
                stream.WriteByte((byte)(value >> shift));
        }

        private static void Put(byte[] data, int position, long value, int size)
        {
            for (var i = 0; i < size; i++)
                data[position + i] = (byte)(value >> ((size - 1 - i) * 8));
        }
    }
}
