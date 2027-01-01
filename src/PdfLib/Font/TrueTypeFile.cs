using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PdfLib.Exception;

namespace PdfLib.Font
{
    /// <summary>
    /// Reads the tables of a TrueType font file. The file is untrusted: every read is checked against the bounds
    /// of its table.
    /// </summary>
    internal sealed class TrueTypeFile
    {
        public const int MaxFileSize = 64 * 1024 * 1024;
        private const int MaxComponentDepth = 32;

        private readonly Dictionary<string, (long Offset, long Length)> _tables =
            new Dictionary<string, (long, long)>(StringComparer.Ordinal);

        private readonly int _metricCount;
        private readonly bool _hasLongOffsets;
        private (int Format, long Offset, bool IsSymbol)? _characterMap;

        /// <exception cref="FontException">The font is damaged or not supported.</exception>
        public TrueTypeFile(byte[] data)
        {
            Data = data;
            if (data.Length > MaxFileSize)
                throw new FontException($"Font file is larger than {MaxFileSize >> 20} MB");

            ReadTableDirectory();
            foreach (var tag in new[] { "glyf", "head", "hhea", "hmtx", "loca", "maxp" })
            {
                if (!HasTable(tag))
                    throw new FontException($"Font has no \"{tag}\" table");
            }

            if (ReadUnsigned("head", 12, 4) != 0x5F0F3CF5)
                throw new FontException("Font has an invalid \"head\" table");

            UnitsPerEm = (int)ReadUnsigned("head", 18, 2);
            if (UnitsPerEm < 16 || UnitsPerEm > 16384)
                throw new FontException($"Font has an invalid number of units per em: {UnitsPerEm}");

            var offsetFormat = ReadUnsigned("head", 50, 2);
            if (offsetFormat > 1)
                throw new FontException($"Font has an unknown glyph offset format: {offsetFormat}");
            _hasLongOffsets = offsetFormat == 1;

            GlyphCount = (int)ReadUnsigned("maxp", 4, 2);
            if (GlyphCount == 0)
                throw new FontException("Font has no glyphs");
            if (GetTableLength("loca") < (GlyphCount + 1) * (_hasLongOffsets ? 4 : 2))
                throw new FontException("Font table \"loca\" is too short");

            _metricCount = (int)ReadUnsigned("hhea", 34, 2);
            if (_metricCount == 0 || _metricCount > GlyphCount || GetTableLength("hmtx") < _metricCount * 4)
                throw new FontException("Font has invalid horizontal metrics");
        }

        public byte[] Data { get; }

        public int UnitsPerEm { get; }

        public int GlyphCount { get; }

        public bool HasTable(string tag) => _tables.ContainsKey(tag);

        public long GetTableLength(string tag) => _tables.TryGetValue(tag, out var table) ? table.Length : 0;

        /// <summary>Gets a copy of a table, which is empty if it does not exist.</summary>
        public byte[] GetTable(string tag) =>
            _tables.TryGetValue(tag, out var table) ? Copy(table.Offset, table.Length) : Array.Empty<byte>();

        /// <summary>Reads a big-endian unsigned integer of 1, 2 or 4 bytes from a table.</summary>
        public long ReadUnsigned(string tag, long offset, int size)
        {
            _tables.TryGetValue(tag, out var table);
            if (offset < 0 || offset + size > table.Length)
                throw new FontException($"Font table \"{tag}\" is too short");
            return UnpackAt(table.Offset + offset, size);
        }

        /// <summary>Reads a big-endian signed 16-bit integer from a table.</summary>
        public int ReadSigned(string tag, long offset) => (short)ReadUnsigned(tag, offset, 2);

        /// <summary>Gets the glyph of a Unicode character, 0 if there is none.</summary>
        public int GetGlyphIndex(int codePoint)
        {
            var map = _characterMap ??= FindCharacterMap();
            var glyph = LookUpGlyph(map, codePoint);
            if (glyph == 0 && map.IsSymbol && codePoint <= 0xFF)
            {
                // Symbol fonts place their characters in a private use area.
                glyph = LookUpGlyph(map, 0xF000 + codePoint);
            }

            return glyph < GlyphCount ? (int)glyph : 0;
        }

        /// <summary>Gets advance width and left side bearing in font units.</summary>
        public (int Advance, int Bearing) GetHorizontalMetrics(int glyph)
        {
            AssertGlyph(glyph);
            if (glyph < _metricCount)
                return ((int)ReadUnsigned("hmtx", glyph * 4, 2), ReadSigned("hmtx", glyph * 4 + 2));

            // Later glyphs repeat the last advance width; some fonts lack bearings.
            var offset = _metricCount * 4 + (glyph - _metricCount) * 2;
            return ((int)ReadUnsigned("hmtx", (_metricCount - 1) * 4, 2),
                offset + 2 <= GetTableLength("hmtx") ? ReadSigned("hmtx", offset) : 0);
        }

        /// <summary>Gets the outline of a glyph. It is empty for glyphs such as the space.</summary>
        public byte[] GetGlyph(int glyph)
        {
            var (start, end) = GetGlyphRange(glyph);
            return Copy(_tables["glyf"].Offset + start, end - start);
        }

        /// <summary>Gets the highest coordinate of a glyph in font units, or null if the glyph is empty.</summary>
        public int? GetGlyphTop(int glyph)
        {
            var (start, end) = GetGlyphRange(glyph);
            return end - start < 10 ? (int?)null : ReadSigned("glyf", start + 8);
        }

        /// <summary>Adds the glyphs that composite glyphs consist of. The result has an ascending order.</summary>
        public int[] AddComponents(IEnumerable<int> glyphs)
        {
            var states = new SortedDictionary<int, bool>();
            foreach (var glyph in glyphs)
                VisitGlyph(glyph, states, 0);
            return states.Keys.ToArray();
        }

        /// <summary>Gets an entry of the naming table.</summary>
        public string? GetName(int nameId)
        {
            if (!HasTable("name"))
                return null;

            var count = ReadUnsigned("name", 2, 2);
            var strings = ReadUnsigned("name", 4, 2);
            string? result = null;
            for (var i = 0; i < count; i++)
            {
                var record = 6 + i * 12;
                if (ReadUnsigned("name", record + 6, 2) != nameId)
                    continue;

                var platform = ReadUnsigned("name", record, 2);
                var length = ReadUnsigned("name", record + 8, 2);
                var offset = strings + ReadUnsigned("name", record + 10, 2);
                if (length == 0 || offset + length > GetTableLength("name"))
                    continue;

                var value = Copy(_tables["name"].Offset + offset, length);
                if (platform == 3 || platform == 0)
                    return Encoding.BigEndianUnicode.GetString(value);
                if (platform == 1 && result == null && value.All(b => b >= 0x20 && b <= 0x7E))
                    result = Encoding.ASCII.GetString(value);
            }

            return result;
        }

        private void ReadTableDirectory()
        {
            var signature = Data.Length < 4 ? 0 : UnpackAt(0, 4);
            if (signature == 0x4F54544F)
                throw new FontException("OpenType fonts with CFF outlines are not supported, use a TrueType version");
            if (signature == 0x74746366)
                throw new FontException("Font collections (TTC) are not supported, extract a single font first");
            if (signature == 0x774F4646 || signature == 0x774F4632)
                throw new FontException("Web fonts (WOFF) are not supported, convert the font to TTF first");
            if ((signature != 0x00010000 && signature != 0x74727565) || Data.Length < 12)
                throw new FontException("File is not a TrueType font");

            var count = UnpackAt(4, 2);
            if (Data.Length < 12 + count * 16)
                throw new FontException("Font table directory is truncated");

            for (var i = 0; i < count; i++)
            {
                var entry = 12 + i * 16;
                var tag = Encoding.ASCII.GetString(Data, entry, 4);
                var offset = UnpackAt(entry + 8, 4);
                var length = UnpackAt(entry + 12, 4);
                if (offset + length > Data.Length)
                    throw new FontException("A font table exceeds the file");
                if (_tables.ContainsKey(tag))
                    throw new FontException("A font table exists twice");
                _tables[tag] = (offset, length);
            }
        }

        /// <summary>Chooses the best Unicode character map.</summary>
        private (int Format, long Offset, bool IsSymbol) FindCharacterMap()
        {
            if (!HasTable("cmap"))
                throw new FontException("Font has no \"cmap\" table");

            (int, long, bool) best = default;
            var bestPriority = 0;
            var count = ReadUnsigned("cmap", 2, 2);
            for (var i = 0; i < count; i++)
            {
                var platform = ReadUnsigned("cmap", 4 + i * 8, 2);
                var encoding = ReadUnsigned("cmap", 6 + i * 8, 2);
                var offset = ReadUnsigned("cmap", 8 + i * 8, 4);
                if (offset + 2 > GetTableLength("cmap"))
                    continue;

                var format = (int)ReadUnsigned("cmap", offset, 2);
                var priority =
                    format == 12 && ((platform == 3 && encoding == 10) || platform == 0) ? 4
                    : format == 4 && platform == 3 && encoding == 1 ? 3
                    : format == 4 && platform == 0 ? 2
                    : format == 4 && platform == 3 && encoding == 0 ? 1
                    : 0;
                if (priority > bestPriority)
                {
                    best = (format, offset, priority == 1);
                    bestPriority = priority;
                }
            }

            return bestPriority > 0 ? best : throw new FontException("Font has no supported Unicode character map");
        }

        private long LookUpGlyph((int Format, long Offset, bool IsSymbol) map, int codePoint) => map.Format == 12
            ? LookUpInGroups(map.Offset, codePoint)
            : LookUpInSegments(map.Offset, codePoint);

        /// <summary>Finds a glyph in a character map of format 4.</summary>
        private long LookUpInSegments(long map, int codePoint)
        {
            if (codePoint > 0xFFFF)
                return 0;

            var size = ReadUnsigned("cmap", map + 6, 2) & ~1;
            var endCodes = map + 14;
            if (!(Search(size >> 1, endCodes, 2, codePoint) is long segment))
                return 0;

            var startCodes = endCodes + size + 2;
            var start = ReadUnsigned("cmap", startCodes + segment * 2, 2);
            if (codePoint < start)
                return 0;

            var delta = ReadUnsigned("cmap", startCodes + size + segment * 2, 2);
            var rangeEntry = startCodes + 2 * size + segment * 2;
            var rangeOffset = ReadUnsigned("cmap", rangeEntry, 2);
            if (rangeOffset == 0)
                return (codePoint + delta) & 0xFFFF;

            var glyphEntry = rangeEntry + rangeOffset + (codePoint - start) * 2;
            if (rangeOffset == 0xFFFF || glyphEntry + 2 > GetTableLength("cmap"))
                return 0;
            var glyph = ReadUnsigned("cmap", glyphEntry, 2);
            return glyph == 0 ? 0 : (glyph + delta) & 0xFFFF;
        }

        /// <summary>Finds a glyph in a character map of format 12.</summary>
        private long LookUpInGroups(long map, int codePoint)
        {
            var count = ReadUnsigned("cmap", map + 12, 4);
            if (count > GetTableLength("cmap") / 12)
                throw new FontException("Font table \"cmap\" is too short");
            if (!(Search(count, map + 20, 12, codePoint) is long group))
                return 0;

            var start = ReadUnsigned("cmap", map + 16 + group * 12, 4);
            return codePoint < start ? 0 : ReadUnsigned("cmap", map + 24 + group * 12, 4) + codePoint - start;
        }

        /// <summary>Finds the first entry of the character map whose end is not below a value.</summary>
        private long? Search(long count, long ends, int entrySize, int value)
        {
            long low = 0;
            var high = count;
            while (low < high)
            {
                var middle = (low + high) >> 1;
                if (ReadUnsigned("cmap", ends + middle * entrySize, entrySize == 2 ? 2 : 4) < value)
                    low = middle + 1;
                else
                    high = middle;
            }

            return low < count ? low : (long?)null;
        }

        /// <summary>Gets start and end of a glyph in the "glyf" table.</summary>
        private (long Start, long End) GetGlyphRange(int glyph)
        {
            AssertGlyph(glyph);
            var size = _hasLongOffsets ? 4 : 2;
            var unit = _hasLongOffsets ? 1 : 2;
            var start = ReadUnsigned("loca", (long)glyph * size, size) * unit;
            var end = ReadUnsigned("loca", (long)glyph * size + size, size) * unit;
            if (start > end || end > GetTableLength("glyf"))
                throw new FontException($"Font has an invalid outline for glyph {glyph}");
            return (start, end);
        }

        /// <param name="glyph">The glyph.</param>
        /// <param name="states">False while a glyph is being visited, then true.</param>
        /// <param name="depth">The number of glyphs around this one.</param>
        private void VisitGlyph(int glyph, SortedDictionary<int, bool> states, int depth)
        {
            if (states.TryGetValue(glyph, out var isDone))
            {
                if (!isDone)
                    throw new FontException($"Glyph {glyph} contains itself");
                return;
            }
            if (depth > MaxComponentDepth)
                throw new FontException("Composite glyphs are nested too deeply");

            states[glyph] = false;
            foreach (var component in GetComponents(glyph))
                VisitGlyph(component, states, depth + 1);
            states[glyph] = true;
        }

        /// <summary>Gets the glyphs that a glyph refers to directly.</summary>
        private IEnumerable<int> GetComponents(int glyph)
        {
            var (start, end) = GetGlyphRange(glyph);
            var components = new SortedSet<int>();
            if (end - start < 10 || ReadSigned("glyf", start) >= 0)
                return components;

            var position = start + 10;
            long flags;
            do
            {
                if (position + 4 > end)
                    throw new FontException($"Composite glyph {glyph} is truncated");
                flags = ReadUnsigned("glyf", position, 2);
                var component = (int)ReadUnsigned("glyf", position + 2, 2);
                AssertGlyph(component);
                components.Add(component);

                position += 4 + ((flags & 0x0001) != 0 ? 4 : 2); // Arguments are words or bytes
                position += (flags & 0x0008) != 0 ? 2 // One scale
                    : (flags & 0x0040) != 0 ? 4 // Two scales
                    : (flags & 0x0080) != 0 ? 8 // A matrix
                    : 0;
            }
            while ((flags & 0x0020) != 0);

            if (position > end)
                throw new FontException($"Composite glyph {glyph} is truncated");
            return components;
        }

        private void AssertGlyph(int glyph)
        {
            if (glyph < 0 || glyph >= GlyphCount)
                throw new FontException($"Font has no glyph {glyph}");
        }

        private byte[] Copy(long offset, long length)
        {
            var result = new byte[length];
            Array.Copy(Data, offset, result, 0, length);
            return result;
        }

        /// <summary>Reads an unsigned integer at a position that was checked before.</summary>
        private long UnpackAt(long position, int size)
        {
            long value = 0;
            for (var i = 0; i < size; i++)
                value = (value << 8) | Data[position + i];
            return value;
        }
    }
}
