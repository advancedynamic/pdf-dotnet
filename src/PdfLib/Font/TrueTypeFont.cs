using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PdfLib.Exception;
using PdfLib.Parser.Objects;
using PdfLib.Writer;
using StreamWriter = PdfLib.Writer.StreamWriter;

namespace PdfLib.Font
{
    /// <summary>
    /// TrueType font that is embedded in the document.
    /// </summary>
    /// <remarks>
    /// It is written as a composite font in the Identity-H encoding, so any character of the font can be used.
    /// Only the used glyphs are embedded, and a ToUnicode map keeps the text searchable. Text is set character by
    /// character: there is no kerning, no ligatures, no contextual shaping and no reordering of right-to-left
    /// text. The font collects the used characters, so use one instance for each document.
    /// </remarks>
    public sealed class TrueTypeFont : IEmbeddableFont
    {
        private readonly TrueTypeFile _file;
        private readonly object _lock = new object();

        /// <summary>Assigned codes by code point.</summary>
        private readonly Dictionary<int, (int Cid, int Glyph)> _codes = new Dictionary<int, (int, int)>();

        /// <summary>Used characters by code.</summary>
        private readonly SortedDictionary<int, (int Glyph, int CodePoint)> _used =
            new SortedDictionary<int, (int, int)>();

        /// <summary>Code points that own the code that is equal to their glyph.</summary>
        private readonly Dictionary<int, int> _glyphOwners = new Dictionary<int, int>();

        private int _nextAlias;

        private TrueTypeFont(byte[] data, bool ignoreEmbeddingRestrictions)
        {
            _file = new TrueTypeFile(data);
            _nextAlias = _file.GlyphCount;
            EmbeddingPermissions = _file.GetTableLength("OS/2") >= 10 ? (int)_file.ReadUnsigned("OS/2", 8, 2) : 0;
            Name = ReadPostScriptName();
            if (!ignoreEmbeddingRestrictions)
                AssertEmbeddingAllowed();
            Metrics = ReadMetrics();
        }

        /// <summary>
        /// Loads a font from a TTF file.
        /// </summary>
        /// <param name="path">The file.</param>
        /// <param name="ignoreEmbeddingRestrictions">Accept a font whose license bits forbid embedding. Only for
        /// a font that you have a separate permission to embed.</param>
        /// <exception cref="FontException">The font is missing, damaged, not supported or must not be embedded.
        /// </exception>
        public static TrueTypeFont FromFile(string path, bool ignoreEmbeddingRestrictions = false)
        {
            if (!File.Exists(path))
                throw new FontException($"Font file not found: {path}");
            if (new FileInfo(path).Length > TrueTypeFile.MaxFileSize)
                throw new FontException($"Font file is larger than {TrueTypeFile.MaxFileSize >> 20} MB");
            try
            {
                return new TrueTypeFont(File.ReadAllBytes(path), ignoreEmbeddingRestrictions);
            }
            catch (IOException error)
            {
                throw new FontException($"Could not read font file: {path}", error);
            }
            catch (UnauthorizedAccessException error)
            {
                throw new FontException($"Could not read font file: {path}", error);
            }
        }

        /// <summary>
        /// Loads a font from the contents of a TTF file.
        /// </summary>
        /// <param name="data">The contents.</param>
        /// <param name="ignoreEmbeddingRestrictions">See <see cref="FromFile"/>.</param>
        /// <exception cref="FontException">The font is damaged, not supported or must not be embedded.</exception>
        public static TrueTypeFont FromBytes(byte[] data, bool ignoreEmbeddingRestrictions = false) =>
            new TrueTypeFont(
                (byte[])(data ?? throw new ArgumentNullException(nameof(data))).Clone(), ignoreEmbeddingRestrictions);

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public string PostScriptName => Name;

        /// <inheritdoc/>
        public string Type => "Type0";

        /// <inheritdoc/>
        public string Encoding => "Identity-H";

        /// <inheritdoc/>
        public bool IsEmbedded => true;

        /// <summary>Gets the license bits of the font (OS/2 fsType).</summary>
        public int EmbeddingPermissions { get; }

        /// <summary>
        /// Gets the metrics, scaled to 1/1000 em. Widths are listed for the characters 32 to 255 only.
        /// </summary>
        public FontMetrics Metrics { get; }

        /// <inheritdoc/>
        public int Ascender => Metrics.Ascender;

        /// <inheritdoc/>
        public int Descender => Metrics.Descender;

        /// <inheritdoc/>
        public int LineHeight => Metrics.LineHeight;

        /// <inheritdoc/>
        public int CapHeight => Metrics.CapHeight;

        /// <inheritdoc/>
        public int XHeight => Metrics.XHeight;

        /// <inheritdoc/>
        public int UnderlinePosition => Metrics.UnderlinePosition;

        /// <inheritdoc/>
        public int UnderlineThickness => Metrics.UnderlineThickness;

        /// <inheritdoc/>
        public bool HasCharacter(char c) => HasCodePoint(c);

        /// <summary>Checks if the font has a Unicode character, which can be outside the basic plane.</summary>
        public bool HasCodePoint(int codePoint) => _file.GetGlyphIndex(codePoint) != 0;

        /// <inheritdoc/>
        public double GetTextWidth(string text, double fontSize)
        {
            long width = 0;
            foreach (var codePoint in CodePoints.Of(text))
                width += GetGlyphWidth(_file.GetGlyphIndex(codePoint));
            return width * fontSize / 1000;
        }

        /// <inheritdoc/>
        public int GetCharWidth(char c) => GetGlyphWidth(_file.GetGlyphIndex(c));

        /// <summary>Not available, because an embedded font consists of several objects.</summary>
        /// <exception cref="NotSupportedException">Always.</exception>
        public PdfDictionary ToDictionary() =>
            throw new NotSupportedException("An embedded font consists of several objects");

        byte[] IEmbeddableFont.EncodeText(string text)
        {
            var result = new List<byte>(text.Length * 2);
            lock (_lock)
            {
                foreach (var codePoint in CodePoints.Of(text))
                {
                    var (cid, glyph) = AssignCode(codePoint);
                    if (!_used.ContainsKey(cid))
                        _used[cid] = (glyph, codePoint);
                    result.Add((byte)(cid >> 8));
                    result.Add((byte)cid);
                }
            }

            return result.ToArray();
        }

        PdfReference IEmbeddableFont.WriteTo(Func<PdfObject, PdfReference> add)
        {
            SortedDictionary<int, (int Glyph, int CodePoint)> used;
            lock (_lock)
                used = new SortedDictionary<int, (int, int)>(_used);
            if (!used.ContainsKey(0))
                used[0] = (0, 0xFFFD);
            var last = used.Keys.Last();

            var mustEmbedAll = (EmbeddingPermissions & 0x0100) != 0;
            var program = mustEmbedAll
                ? _file.Data
                : TrueTypeSubsetter.CreateSubset(_file, used.Values.Select(character => character.Glyph));
            var baseFont = PdfName.Create(mustEmbedAll ? Name : CreateSubsetTag(used.Keys) + "+" + Name);

            var programStream = StreamWriter.CreateCompressedStream(program);
            programStream.Set("Length1", PdfNumber.Int(program.Length));

            var descriptor = new PdfDictionary();
            descriptor.Set("Type", PdfName.Create("FontDescriptor"));
            descriptor.Set("FontName", baseFont);
            descriptor.Set("Flags", PdfNumber.Int(Metrics.Flags));
            descriptor.Set("FontBBox", new PdfArray(Metrics.GetBoundingBox()
                .Select(value => (PdfObject)PdfNumber.Int(value)).ToArray()));
            descriptor.Set("ItalicAngle", PdfNumber.Create(Math.Round(ReadItalicAngle(), 4)));
            descriptor.Set("Ascent", PdfNumber.Int(Ascender));
            descriptor.Set("Descent", PdfNumber.Int(Descender));
            descriptor.Set("CapHeight", PdfNumber.Int(CapHeight));
            descriptor.Set("XHeight", PdfNumber.Int(XHeight));
            descriptor.Set("StemV", PdfNumber.Int(Metrics.StemV));
            descriptor.Set("FontFile2", add(programStream));
            if (!mustEmbedAll)
            {
                // Required by PDF/A-1. The subset has an entry for every lower glyph, and the components of a glyph can be
                // higher than all glyphs of the text.
                var highest = Math.Max(last, _file.AddComponents(used.Values.Select(character => character.Glyph)).Last());
                var set = new byte[highest / 8 + 1];
                for (var cid = 0; cid <= highest; cid++)
                    set[cid / 8] |= (byte)(0x80 >> (cid % 8));
                descriptor.Set("CIDSet", add(StreamWriter.CreateCompressedStream(set)));
            }

            var system = new PdfDictionary();
            system.Set("Registry", PdfString.Literal("Adobe"));
            system.Set("Ordering", PdfString.Literal("Identity"));
            system.Set("Supplement", PdfNumber.Int(0));
            var descendant = new PdfDictionary();
            descendant.Set("Type", PdfName.Create("Font"));
            descendant.Set("Subtype", PdfName.Create("CIDFontType2"));
            descendant.Set("BaseFont", baseFont);
            descendant.Set("CIDSystemInfo", system);
            descendant.Set("FontDescriptor", add(descriptor));
            descendant.Set("DW", PdfNumber.Int(GetGlyphWidth(0)));
            descendant.Set("W", CreateWidths(used));
            descendant.Set("CIDToGIDMap", last >= _file.GlyphCount
                ? add(StreamWriter.CreateCompressedStream(CreateGlyphMap(used, last)))
                : (PdfObject)PdfName.Create("Identity"));

            var font = new PdfDictionary();
            font.Set("Type", PdfName.Create("Font"));
            font.Set("Subtype", PdfName.Create("Type0"));
            font.Set("BaseFont", baseFont);
            font.Set("Encoding", PdfName.Create("Identity-H"));
            font.Set("DescendantFonts", new PdfArray(add(descendant)));
            font.Set("ToUnicode", add(StreamWriter.CreateCompressedStream(CreateUnicodeMap(used))));
            return add(font);
        }

        /// <summary>
        /// Gets the character code of a code point. It is the glyph index, unless another code point already has
        /// that one. Such characters get a code above the last glyph, so that each code has a single meaning.
        /// </summary>
        private (int Cid, int Glyph) AssignCode(int codePoint)
        {
            if (_codes.TryGetValue(codePoint, out var code))
                return code;

            var glyph = _file.GetGlyphIndex(codePoint);
            var cid = glyph;
            if (glyph != 0)
            {
                if (!_glyphOwners.TryGetValue(glyph, out var owner))
                    _glyphOwners[glyph] = owner = codePoint;
                if (owner != codePoint && _nextAlias <= 0xFFFF)
                    cid = _nextAlias++;
            }

            return _codes[codePoint] = (cid, glyph);
        }

        private int GetGlyphWidth(int glyph) => Scale(_file.GetHorizontalMetrics(glyph).Advance);

        /// <summary>Converts font units to 1/1000 em.</summary>
        private int Scale(int value) =>
            (int)Math.Round(value * 1000.0 / _file.UnitsPerEm, MidpointRounding.AwayFromZero);

        private void AssertEmbeddingAllowed()
        {
            // Older fonts may set several levels, of which the least strict counts.
            if ((EmbeddingPermissions & 0x000E) == 0x0002)
                throw new FontException($"The license bits of font {Name} forbid embedding");
            if ((EmbeddingPermissions & 0x0200) != 0)
                throw new FontException($"The license bits of font {Name} allow embedding of bitmaps only");
        }

        private string ReadPostScriptName()
        {
            var name = new string((_file.GetName(6) ?? _file.GetName(4) ?? "")
                .Where(c => c >= '!' && c <= '~' && "[](){}<>/%".IndexOf(c) < 0).Take(63).ToArray());
            return name.Length == 0 ? "EmbeddedFont" : name;
        }

        private double ReadItalicAngle() => _file.GetTableLength("post") < 8
            ? 0
            : _file.ReadSigned("post", 4) + _file.ReadUnsigned("post", 6, 2) / 65536.0;

        private FontMetrics ReadMetrics()
        {
            var hasStyle = _file.GetTableLength("OS/2") >= 78;
            var hasHeights = hasStyle && _file.ReadUnsigned("OS/2", 0, 2) >= 2 && _file.GetTableLength("OS/2") >= 90;
            var hasPostScript = _file.GetTableLength("post") >= 16;

            var ascender = _file.ReadSigned("hhea", 4);
            var capHeight = hasHeights ? _file.ReadSigned("OS/2", 88) : 0;
            var xHeight = hasHeights ? _file.ReadSigned("OS/2", 86) : 0;
            if (capHeight <= 0)
                capHeight = GetCharacterTop('H') ?? ascender;
            if (xHeight <= 0)
                xHeight = GetCharacterTop('x') ?? capHeight * 2 / 3;

            var weight = hasStyle ? Math.Max(1, Math.Min(1000, (int)_file.ReadUnsigned("OS/2", 4, 2))) : 400;
            var italicAngle = ReadItalicAngle();
            var familyClass = hasStyle ? _file.ReadUnsigned("OS/2", 30, 2) >> 8 : 0;

            // The characters are not limited to the standard Latin set.
            var flags = 0x0004;
            flags |= hasPostScript && _file.ReadUnsigned("post", 12, 4) != 0 ? 0x0001 : 0;
            flags |= (familyClass >= 1 && familyClass <= 5) || familyClass == 7 ? 0x0002 : 0;
            flags |= italicAngle != 0 ? 0x0040 : 0;
            flags |= weight >= 700 ? 0x40000 : 0;

            var widths = new Dictionary<int, int>();
            for (var c = 0x20; c <= 0xFF; c++)
            {
                if (c < 0x7F || c >= 0xA0)
                    widths[c] = GetGlyphWidth(_file.GetGlyphIndex(c));
            }

            // TrueType fonts do not state the stem width; this follows the weight.
            var stem = (int)Math.Round(50 + weight / 65.0 * (weight / 65.0), MidpointRounding.AwayFromZero);

            return new FontMetrics(
                ascender: Scale(ascender),
                descender: Scale(_file.ReadSigned("hhea", 6)),
                lineGap: Scale(_file.ReadSigned("hhea", 8)),
                capHeight: Scale(capHeight),
                xHeight: Scale(xHeight),
                unitsPerEm: 1000,
                underlinePosition: hasPostScript ? Scale(_file.ReadSigned("post", 8)) : -100,
                underlineThickness: hasPostScript ? Scale(_file.ReadSigned("post", 10)) : 50,
                stemV: stem,
                stemH: stem,
                italicAngle: (int)Math.Round(italicAngle, MidpointRounding.AwayFromZero),
                flags: flags,
                defaultWidth: GetGlyphWidth(0),
                widths: widths,
                bbox: new[] { 36, 38, 40, 42 }.Select(offset => Scale(_file.ReadSigned("head", offset))).ToArray());
        }

        private int? GetCharacterTop(char character)
        {
            var glyph = _file.GetGlyphIndex(character);
            return glyph == 0 ? null : _file.GetGlyphTop(glyph);
        }

        /// <summary>Creates the prefix that marks a subset, different for each set of glyphs.</summary>
        private string CreateSubsetTag(IEnumerable<int> codes)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(System.Text.Encoding.ASCII.GetBytes(Name + string.Join(",", codes)));
                return new string(hash.Take(6).Select(value => (char)('A' + value % 26)).ToArray());
            }
        }

        /// <summary>Creates the /W array: runs of consecutive codes with their widths.</summary>
        private PdfArray CreateWidths(SortedDictionary<int, (int Glyph, int CodePoint)> used)
        {
            var widths = new PdfArray();
            PdfArray? run = null;
            var next = -1;
            foreach (var character in used)
            {
                if (run == null || character.Key != next)
                {
                    run = new PdfArray();
                    widths.Add(PdfNumber.Int(character.Key));
                    widths.Add(run);
                }
                run.Add(PdfNumber.Int(GetGlyphWidth(character.Value.Glyph)));
                next = character.Key + 1;
            }

            return widths;
        }

        /// <summary>Creates the glyph index for every code up to the last used one.</summary>
        private static byte[] CreateGlyphMap(SortedDictionary<int, (int Glyph, int CodePoint)> used, int last)
        {
            var map = new byte[(last + 1) * 2];
            foreach (var character in used)
            {
                map[character.Key * 2] = (byte)(character.Value.Glyph >> 8);
                map[character.Key * 2 + 1] = (byte)character.Value.Glyph;
            }

            return map;
        }

        private static byte[] CreateUnicodeMap(SortedDictionary<int, (int Glyph, int CodePoint)> used)
        {
            var map = new StringBuilder("/CIDInit /ProcSet findresource begin\n")
                .Append("12 dict begin\n")
                .Append("begincmap\n")
                .Append("/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n")
                .Append("/CMapName /Adobe-Identity-UCS def\n")
                .Append("/CMapType 2 def\n")
                .Append("1 begincodespacerange\n")
                .Append("<0000> <FFFF>\n")
                .Append("endcodespacerange\n");

            var characters = used.ToArray();
            for (var start = 0; start < characters.Length; start += 100)
            {
                var chunk = characters.Skip(start).Take(100).ToArray();
                map.Append(chunk.Length.ToString(CultureInfo.InvariantCulture)).Append(" beginbfchar\n");
                foreach (var character in chunk)
                {
                    // Missing characters all share the code of .notdef.
                    map.Append('<').Append(character.Key.ToString("X4", CultureInfo.InvariantCulture)).Append("> <");
                    var codePoint = character.Key == 0 ? 0xFFFD : character.Value.CodePoint;
                    foreach (var unit in char.ConvertFromUtf32(codePoint))
                        map.Append(((int)unit).ToString("X4", CultureInfo.InvariantCulture));
                    map.Append(">\n");
                }
                map.Append("endbfchar\n");
            }

            map.Append("endcmap\n")
                .Append("CMapName currentdict /CMap defineresource pop\n")
                .Append("end\n")
                .Append("end\n");
            return System.Text.Encoding.ASCII.GetBytes(map.ToString());
        }
    }
}
