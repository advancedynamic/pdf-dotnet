using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PdfLib.Layout
{
    /// <summary>
    /// A parsed TrueType (glyf based) font. Instances are immutable and can be shared between threads.
    /// </summary>
    public sealed class TrueTypeFont
    {
        private readonly byte[] _data;
        private readonly Dictionary<string, (int Offset, int Length)> _tables = new Dictionary<string, (int, int)>();
        private readonly Dictionary<int, int> _cmap = new Dictionary<int, int>();
        private readonly int[] _advances;
        private readonly int[] _loca;

        internal string PostScriptName { get; }
        internal int UnitsPerEm { get; }
        internal int[] BoundingBox { get; }
        internal double Ascent { get; }
        internal double Descent { get; }
        internal double CapHeight { get; }
        internal double ItalicAngle { get; }
        internal int GlyphCount { get; }

        private TrueTypeFont(byte[] data)
        {
            _data = data;
            if (data.Length < 12 || (U32(0) != 0x00010000 && U32(0) != 0x74727565))
                throw new InvalidDataException("Only TrueType (glyf) fonts are supported; OpenType CFF and font collections are not.");

            int count = U16(4);
            for (int i = 0; i < count; i++)
            {
                int p = 12 + i * 16;
                _tables[Encoding.ASCII.GetString(data, p, 4)] = ((int)U32(p + 8), (int)U32(p + 12));
            }

            foreach (var required in new[] { "head", "hhea", "maxp", "hmtx", "loca", "glyf", "cmap" })
            {
                if (!_tables.ContainsKey(required))
                    throw new InvalidDataException("Font is missing the '" + required + "' table.");
            }

            int head = _tables["head"].Offset;
            UnitsPerEm = U16(head + 18);
            BoundingBox = new[] { Scale(S16(head + 36)), Scale(S16(head + 38)), Scale(S16(head + 40)), Scale(S16(head + 42)) };
            bool longLoca = S16(head + 50) != 0;

            int hhea = _tables["hhea"].Offset;
            Ascent = S16(hhea + 4) / (double)UnitsPerEm;
            Descent = -S16(hhea + 6) / (double)UnitsPerEm;
            int metrics = U16(hhea + 34);
            GlyphCount = U16(_tables["maxp"].Offset + 4);
            CapHeight = Ascent;
            if (_tables.TryGetValue("OS/2", out var os2) && os2.Length >= 90 && U16(os2.Offset) >= 2)
                CapHeight = S16(os2.Offset + 88) / (double)UnitsPerEm;
            if (_tables.TryGetValue("post", out var post))
                ItalicAngle = S16(post.Offset + 4) + U16(post.Offset + 6) / 65536.0;

            int hmtx = _tables["hmtx"].Offset;
            _advances = new int[GlyphCount];
            for (int g = 0; g < GlyphCount; g++)
                _advances[g] = U16(hmtx + Math.Min(g, metrics - 1) * 4);

            int loca = _tables["loca"].Offset;
            _loca = new int[GlyphCount + 1];
            for (int g = 0; g <= GlyphCount; g++)
                _loca[g] = longLoca ? (int)U32(loca + g * 4) : U16(loca + g * 2) * 2;

            ReadCmap();
            PostScriptName = ReadPostScriptName();
        }

        /// <summary>Parses a font from its file bytes.</summary>
        public static TrueTypeFont Load(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            try
            {
                return new TrueTypeFont((byte[])data.Clone());
            }
            catch (System.Exception ex) when (ex is IndexOutOfRangeException || ex is ArgumentException)
            {
                throw new InvalidDataException("The font file is truncated or corrupt.", ex);
            }
        }

        /// <summary>Parses a font from a file.</summary>
        public static TrueTypeFont Load(string path) => Load(File.ReadAllBytes(path));

        /// <summary>Parses a font from a stream.</summary>
        public static TrueTypeFont Load(Stream stream)
        {
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                return Load(copy.ToArray());
            }
        }

        internal bool TryGetGlyph(int codePoint, out int glyph) => _cmap.TryGetValue(codePoint, out glyph);

        /// <summary>Advance width of a glyph in 1/1000 of the font size.</summary>
        internal int Width(int glyph) => Scale(_advances[glyph < GlyphCount ? glyph : 0]);

        private int Scale(int units) => (int)Math.Round(units * 1000.0 / UnitsPerEm);

        private int U16(int p) => (_data[p] << 8) | _data[p + 1];
        private int S16(int p) => (short)U16(p);
        private uint U32(int p) => ((uint)U16(p) << 16) | (uint)U16(p + 2);

        private void ReadCmap()
        {
            int cmap = _tables["cmap"].Offset;
            int best = -1, bestFormat = 0;
            for (int i = 0; i < U16(cmap + 2); i++)
            {
                int platform = U16(cmap + 4 + i * 8);
                int offset = cmap + (int)U32(cmap + 8 + i * 8);
                int format = U16(offset);
                if ((platform == 3 || platform == 0) && (format == 4 || format == 12) && format > bestFormat)
                {
                    best = offset;
                    bestFormat = format;
                }
            }

            if (best < 0) throw new InvalidDataException("Font has no Unicode character map.");

            if (bestFormat == 12)
            {
                int groups = (int)U32(best + 12);
                for (int i = 0; i < groups; i++)
                {
                    int p = best + 16 + i * 12;
                    int start = (int)U32(p), end = (int)U32(p + 4), glyph = (int)U32(p + 8);
                    if (end > 0x10FFFF || start > end) throw new InvalidDataException("Font character map is corrupt.");
                    for (int c = start; c <= end; c++)
                        _cmap[c] = glyph + (c - start);
                }

                return;
            }

            int segments = U16(best + 6) / 2;
            int ends = best + 14, starts = ends + segments * 2 + 2, deltas = starts + segments * 2, ranges = deltas + segments * 2;
            for (int i = 0; i < segments; i++)
            {
                int start = U16(starts + i * 2), end = U16(ends + i * 2), delta = S16(deltas + i * 2), range = U16(ranges + i * 2);
                for (int c = start; c <= end && c != 0xFFFF; c++)
                {
                    int glyph;
                    if (range == 0)
                    {
                        glyph = (c + delta) & 0xFFFF;
                    }
                    else
                    {
                        glyph = U16(ranges + i * 2 + range + (c - start) * 2);
                        if (glyph != 0) glyph = (glyph + delta) & 0xFFFF;
                    }

                    if (glyph != 0) _cmap[c] = glyph;
                }
            }
        }

        private string ReadPostScriptName()
        {
            if (_tables.TryGetValue("name", out var name))
            {
                int strings = name.Offset + U16(name.Offset + 4);
                for (int i = 0; i < U16(name.Offset + 2); i++)
                {
                    int p = name.Offset + 6 + i * 12;
                    if (U16(p + 6) != 6) continue;
                    var encoding = U16(p) == 1 ? Encoding.ASCII : Encoding.BigEndianUnicode;
                    var raw = encoding.GetString(_data, strings + U16(p + 10), U16(p + 8));
                    var clean = new StringBuilder();
                    foreach (var c in raw)
                        if (c > 32 && c < 127 && "[](){}<>/%#".IndexOf(c) < 0) clean.Append(c);
                    if (clean.Length > 0) return clean.ToString();
                }
            }

            return "EmbeddedFont";
        }

        /// <summary>
        /// Builds a font file that keeps the original glyph numbering but only has outlines for the used glyphs.
        /// </summary>
        internal byte[] Subset(IEnumerable<int> used)
        {
            int glyf = _tables["glyf"].Offset;
            var keep = new SortedSet<int> { 0 };
            var pending = new Stack<int>(used);
            pending.Push(0);
            var seen = new HashSet<int>();
            while (pending.Count > 0)
            {
                int g = pending.Pop();
                if (g >= GlyphCount || !seen.Add(g)) continue;
                keep.Add(g);
                int start = glyf + _loca[g], length = _loca[g + 1] - _loca[g];
                if (length < 10 || S16(start) >= 0) continue;

                // Composite glyph: keep the glyphs it is built from.
                int p = start + 10, flags;
                do
                {
                    flags = U16(p);
                    pending.Push(U16(p + 2));
                    p += 4 + ((flags & 1) != 0 ? 4 : 2);
                    if ((flags & 8) != 0) p += 2;
                    else if ((flags & 64) != 0) p += 4;
                    else if ((flags & 128) != 0) p += 8;
                }
                while ((flags & 32) != 0);
            }

            var newGlyf = new MemoryStream();
            var newLoca = new byte[(GlyphCount + 1) * 4];
            for (int g = 0; g < GlyphCount; g++)
            {
                Put32(newLoca, g * 4, (uint)newGlyf.Length);
                if (keep.Contains(g))
                {
                    newGlyf.Write(_data, glyf + _loca[g], _loca[g + 1] - _loca[g]);
                    while (newGlyf.Length % 4 != 0) newGlyf.WriteByte(0);
                }
            }

            Put32(newLoca, GlyphCount * 4, (uint)newGlyf.Length);

            var output = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var tag in new[] { "cvt ", "fpgm", "head", "hhea", "hmtx", "maxp", "prep" })
            {
                if (!_tables.TryGetValue(tag, out var t)) continue;
                var copy = new byte[t.Length];
                Array.Copy(_data, t.Offset, copy, 0, t.Length);
                output[tag] = copy;
            }

            output["head"][50] = 0;
            output["head"][51] = 1; // long loca
            Put32(output["head"], 8, 0);
            output["glyf"] = newGlyf.ToArray();
            output["loca"] = newLoca;

            var file = new MemoryStream();
            var header = new byte[12 + output.Count * 16];
            Put32(header, 0, 0x00010000);
            int log = 0;
            while ((2 << log) <= output.Count) log++;
            Put16(header, 4, output.Count);
            Put16(header, 6, (1 << log) * 16);
            Put16(header, 8, log);
            Put16(header, 10, output.Count * 16 - (1 << log) * 16);

            int offset = header.Length, index = 0;
            foreach (var table in output)
            {
                int p = 12 + index++ * 16;
                Encoding.ASCII.GetBytes(table.Key, 0, 4, header, p);
                Put32(header, p + 4, Checksum(table.Value));
                Put32(header, p + 8, (uint)offset);
                Put32(header, p + 12, (uint)table.Value.Length);
                offset += (table.Value.Length + 3) & ~3;
            }

            file.Write(header, 0, header.Length);
            foreach (var table in output)
            {
                file.Write(table.Value, 0, table.Value.Length);
                while (file.Length % 4 != 0) file.WriteByte(0);
            }

            return file.ToArray();
        }

        private static uint Checksum(byte[] table)
        {
            uint sum = 0;
            for (int i = 0; i < table.Length; i++)
                sum = unchecked(sum + ((uint)table[i] << (24 - (i % 4) * 8)));
            return sum;
        }

        private static void Put16(byte[] b, int p, int v)
        {
            b[p] = (byte)(v >> 8);
            b[p + 1] = (byte)v;
        }

        private static void Put32(byte[] b, int p, uint v)
        {
            Put16(b, p, (int)(v >> 16));
            Put16(b, p + 2, (int)(v & 0xFFFF));
        }
    }
}
