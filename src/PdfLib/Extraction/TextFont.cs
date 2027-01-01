using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using PdfLib.Exception;
using PdfLib.Font;
using PdfLib.Parser.Objects;

namespace PdfLib.Extraction
{
    /// <summary>The text of a character code, its width in thousandths of the font size, and if it is the space of word spacing.</summary>
    internal readonly struct Glyph
    {
        public Glyph(string text, double width, bool isSpace)
        {
            Text = text;
            Width = width;
            IsSpace = isSpace;
        }

        public string Text { get; }

        public double Width { get; }

        public bool IsSpace { get; }
    }

    /// <summary>A font of a parsed document: turns the strings of text operators into text and widths.</summary>
    internal sealed class TextFont
    {
        private const string Unknown = "\uFFFD";
        private const int MaxCid = 0xFFFF;
        private const int MaxWidthEntries = 300_000;

        /// <summary>The CMaps of these collections have no table here.</summary>
        private static readonly string[] Collections = { "GB1", "CNS1", "Japan1", "Japan2", "Korea1", "KR" };

        private static readonly IReadOnlyDictionary<int, string> NoCharacters = new Dictionary<int, string>();

        /// <summary>Widths by character code or CID, in thousandths of the font size.</summary>
        private readonly Dictionary<long, double> _widths = new Dictionary<long, double>();

        private readonly Dictionary<string, Glyph> _glyphs = new Dictionary<string, Glyph>(StringComparer.Ordinal);

        private CMap? _toUnicode;

        /// <summary>Set for composite fonts only.</summary>
        private CMap? _encoding;

        /// <summary>Text by character code, for simple fonts.</summary>
        private IReadOnlyDictionary<int, string> _characters = NoCharacters;

        private double _defaultWidth;
        private Type1Font? _metrics;

        private TextFont()
        {
        }

        /// <summary>Gets the PostScript name without a subset prefix.</summary>
        public string Name { get; private set; } = "";

        public bool IsBold { get; private set; }

        public bool IsItalic { get; private set; }

        public bool IsVertical => _encoding?.IsVertical ?? false;

        /// <summary>Gets the factor between the size operand and the visible size (Type 3 fonts).</summary>
        public double SizeFactor { get; private set; } = 1;

        /// <summary>Reads a font dictionary.</summary>
        /// <exception cref="ParserException">If the character codes of a composite font can not be separated.</exception>
        public static TextFont FromDictionary(ObjectResolver resolver, PdfDictionary dictionary)
        {
            var subtype = resolver.GetName(dictionary, "Subtype");
            var name = resolver.GetName(dictionary, "BaseFont") ?? resolver.GetName(dictionary, "Name") ?? "";
            var font = new TextFont
            {
                Name = Regex.Replace(DecodeName(name), @"^[A-Z]{6}\+", ""),
                _toUnicode = ReadToUnicode(resolver, dictionary)
            };

            var descendant = ObjectResolver.AsDictionary(resolver.GetItems(dictionary.Get("DescendantFonts"))?.FirstOrDefault());
            var descriptor = resolver.GetDictionary(descendant ?? dictionary, "FontDescriptor");
            var flags = ToInteger(resolver.GetNumber(descriptor, "Flags") ?? 0);
            font.IsBold = HasWord(font.Name, "bold") || HasWord(font.Name, "black") || HasWord(font.Name, "heavy") ||
                (flags & 0x40000) != 0 || (resolver.GetNumber(descriptor, "FontWeight") ?? 400) >= 600;
            font.IsItalic = IsItalicName(font.Name) || (flags & 0x40) != 0;

            if (subtype == "Type0")
                font.ReadComposite(resolver, dictionary, descendant);
            else
                font.ReadSimple(resolver, dictionary, descriptor, subtype ?? "", (flags & 4) != 0);
            return font;
        }

        /// <summary>Gets the font that is used where a stream names a font that does not exist.</summary>
        public static TextFont CreateFallback()
        {
            return new TextFont
            {
                Name = Type1Font.HELVETICA,
                _characters = Encodings.Get("WinAnsiEncoding") ?? NoCharacters,
                _metrics = Type1Font.Helvetica()
            };
        }

        /// <summary>Decodes a string operand, with one byte in each character.</summary>
        public List<Glyph> Decode(string bytes)
        {
            var codes = _encoding != null ? _encoding.Split(bytes) : bytes.Select(b => b.ToString()).ToList();
            var glyphs = new List<Glyph>(codes.Count);
            foreach (var code in codes)
            {
                if (!_glyphs.TryGetValue(code, out var glyph))
                    _glyphs[code] = glyph = CreateGlyph(code);
                glyphs.Add(glyph);
            }

            return glyphs;
        }

        private Glyph CreateGlyph(string code)
        {
            string? text;
            double width;
            if (_encoding != null)
            {
                text = _toUnicode?.GetText(code);
                if (text == null && _encoding.HasUnicodeCodes)
                    text = _encoding.GetText(code);
                width = _widths.TryGetValue(_encoding.GetCid(code), out var known) ? known : _defaultWidth;
            }
            else
            {
                // A few producers write two-byte codes into the CMap of a simple font.
                text = _toUnicode?.GetText(code) ?? _toUnicode?.GetText("\0" + code) ??
                    (_characters.TryGetValue(code[0], out var character) ? character : null);
                width = _widths.TryGetValue(code[0], out var known) ? known : GetStandardWidth(code[0]);
            }

            return new Glyph(Clean(text ?? Unknown), width, code == " ");
        }

        /// <summary>Gets a width from the metrics of the standard 14 fonts.</summary>
        private double GetStandardWidth(int code)
        {
            if (_metrics == null)
                return _defaultWidth;

            // Symbol and ZapfDingbats use the character code, all others WinAnsiEncoding.
            if (_metrics.Name != Type1Font.SYMBOL && _metrics.Name != Type1Font.ZAPF_DINGBATS &&
                _characters.TryGetValue(code, out var character))
                code = Encodings.GetWinAnsiCode(character) ?? code;
            return _metrics.Metrics.GetWidth(code);
        }

        /// <summary>Removes control characters and splits the ligatures of Latin script.</summary>
        private static string Clean(string text)
        {
            var result = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                switch (c)
                {
                    case '\uFB00': result.Append("ff"); break;
                    case '\uFB01': result.Append("fi"); break;
                    case '\uFB02': result.Append("fl"); break;
                    case '\uFB03': result.Append("ffi"); break;
                    case '\uFB04': result.Append("ffl"); break;
                    case '\uFB05':
                    case '\uFB06': result.Append("st"); break;
                    case '\t':
                    case '\n':
                    case '\r': result.Append(' '); break;
                    default:
                        if (c >= ' ' && (c < 0x7F || c > 0x9F) && c != '\uFEFF')
                            result.Append(c);
                        break;
                }
            }

            return result.ToString();
        }

        private static CMap? ReadToUnicode(ObjectResolver resolver, PdfDictionary dictionary)
        {
            var entry = resolver.Resolve(dictionary.Get("ToUnicode"));
            if (entry is PdfName name)
                return CMap.GetPredefined(name.Value);
            if (!(entry is PdfStream stream))
                return null;

            try
            {
                return CMap.Parse(resolver.Decode(stream));
            }
            catch (PdfException)
            {
                // A damaged map is optional information. The encoding is used instead.
                return null;
            }
        }

        private void ReadComposite(ObjectResolver resolver, PdfDictionary dictionary, PdfDictionary? descendant)
        {
            var entry = resolver.Resolve(dictionary.Get("Encoding"));
            if (entry is PdfStream stream)
            {
                _encoding = CMap.Parse(resolver.Decode(stream));
            }
            else
            {
                var name = (entry as PdfName)?.Value ?? "Identity-H";
                _encoding = CMap.GetPredefined(name) ?? (_toUnicode?.HasCodespaces == true ? _toUnicode : null) ??
                    throw new ParserException($"Unsupported PDF feature: predefined CMap {name} without a ToUnicode map");
            }

            // The codes are numbers in the collection then, and there is no table for them here.
            var collection = resolver.GetDictionary(descendant, "CIDSystemInfo");
            if (_toUnicode == null && !_encoding.HasUnicodeCodes &&
                resolver.Resolve(collection?.Get("Ordering")) is PdfString ordering && Collections.Contains(ordering.Value))
                throw new ParserException(
                    $"Unsupported PDF feature: character collection Adobe-{ordering.Value} without a ToUnicode map");

            _defaultWidth = resolver.GetNumber(descendant, "DW") ?? 1000;
            ReadWidths(resolver, resolver.GetItems(descendant?.Get("W")) ?? new List<PdfObject>());
        }

        private void ReadWidths(ObjectResolver resolver, List<PdfObject> items)
        {
            var budget = MaxWidthEntries;
            for (var i = 0; i + 1 < items.Count;)
            {
                if (!(items[i] is PdfNumber first))
                {
                    i++;
                    continue;
                }

                var start = ToInteger(first.Value);
                if (items[i + 1] is PdfArray list)
                {
                    for (var j = 0; j < list.Count && budget > 0; j++)
                    {
                        if (resolver.Resolve(list[j]) is PdfNumber width)
                        {
                            budget--;
                            _widths[start + j] = width.Value;
                        }
                    }
                    i += 2;
                    continue;
                }

                if (i + 2 < items.Count && items[i + 1] is PdfNumber second && items[i + 2] is PdfNumber common)
                {
                    var last = Math.Min(ToInteger(second.Value), MaxCid);
                    for (var cid = Math.Max(0, start); cid <= last && budget > 0; cid++, budget--)
                        _widths[cid] = common.Value;
                }
                i += 3;
            }
        }

        private void ReadSimple(
            ObjectResolver resolver, PdfDictionary dictionary, PdfDictionary? descriptor, string subtype, bool isSymbolic)
        {
            var standard = GetStandardName(Name);
            _metrics = Type1Font.Create(standard ?? Type1Font.HELVETICA);
            _characters = ReadEncoding(resolver, dictionary, standard, subtype, isSymbolic);

            double scale = 1;
            if (subtype == "Type3")
            {
                var matrix = resolver.GetNumbers(dictionary, "FontMatrix", 6) ?? new[] { 0.001, 0, 0, 0.001, 0, 0 };
                scale = matrix[0] * 1000;
                _metrics = null;
                var box = resolver.GetNumbers(dictionary, "FontBBox", 4) ?? new double[4];
                var height = Math.Abs((box[3] - box[1]) * matrix[3]);
                var factor = Math.Abs(matrix[3]) * 1000;
                if (!(factor > 0.5 && factor < 2) && height > 0)
                    factor = height;
                SizeFactor = factor > 0 && !double.IsInfinity(factor) ? factor : 1;
            }

            var widths = resolver.GetItems(dictionary.Get("Widths"));
            if (widths == null)
                return;

            var first = ToInteger(resolver.GetNumber(dictionary, "FirstChar") ?? 0);
            for (var i = 0; i < widths.Count && i < 256; i++)
            {
                if (widths[i] is PdfNumber width)
                    _widths[first + i] = width.Value * scale;
            }
            _metrics = null;
            _defaultWidth = resolver.GetNumber(descriptor, "MissingWidth") ?? 0;
        }

        private static IReadOnlyDictionary<int, string> ReadEncoding(
            ObjectResolver resolver, PdfDictionary dictionary, string? standard, string subtype, bool isSymbolic)
        {
            var entry = resolver.Resolve(dictionary.Get("Encoding"));
            // The encoding inside an embedded font program is not read.
            var builtIn = Encodings.Get(standard == Type1Font.SYMBOL || standard == Type1Font.ZAPF_DINGBATS ? standard
                : subtype == "TrueType" ? "WinAnsiEncoding" : "StandardEncoding") ?? NoCharacters;

            // There is no table for the expert set: its characters are reported as unknown.
            if (entry is PdfName name)
                return name.Value == "MacExpertEncoding" ? NoCharacters : Encodings.Get(name.Value) ?? builtIn;
            if (!(ObjectResolver.AsDictionary(entry) is PdfDictionary encoding))
                return builtIn;

            var source = Encodings.Get(resolver.GetName(encoding, "BaseEncoding") ?? "") ??
                (subtype == "Type3" || (isSymbolic && standard == null) ? NoCharacters : builtIn);
            var characters = source.ToDictionary(item => item.Key, item => item.Value);
            long code = 0;
            foreach (var item in resolver.GetItems(encoding.Get("Differences")) ?? new List<PdfObject>())
            {
                if (item is PdfNumber number)
                {
                    code = ToInteger(number.Value);
                }
                else if (item is PdfName glyph)
                {
                    if (code >= 0 && code <= 255)
                    {
                        if (Encodings.GetGlyph(glyph.Value) is string text)
                            characters[(int)code] = text;
                        else
                            characters.Remove((int)code);
                    }
                    code++;
                }
            }

            return characters;
        }

        /// <summary>Finds the standard 14 font with the metrics of a font name.</summary>
        private static string? GetStandardName(string name)
        {
            if (Type1Font.IsStandard(name))
                return name;

            var isBold = HasWord(name, "bold");
            var isItalic = IsItalicName(name);
            if (HasPrefix(name, "Arial") || HasPrefix(name, "Helvetica"))
                return isBold
                    ? isItalic ? Type1Font.HELVETICA_BOLD_OBLIQUE : Type1Font.HELVETICA_BOLD
                    : isItalic ? Type1Font.HELVETICA_OBLIQUE : Type1Font.HELVETICA;
            if (HasPrefix(name, "Times"))
                return isBold
                    ? isItalic ? Type1Font.TIMES_BOLD_ITALIC : Type1Font.TIMES_BOLD
                    : isItalic ? Type1Font.TIMES_ITALIC : Type1Font.TIMES_ROMAN;
            return HasPrefix(name, "Courier") ? Type1Font.COURIER
                : name.StartsWith("Symbol", StringComparison.Ordinal) ? Type1Font.SYMBOL : null;
        }

        private static bool IsItalicName(string name) => HasWord(name, "italic") || HasWord(name, "oblique");

        private static bool HasWord(string name, string word) => name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

        private static bool HasPrefix(string name, string prefix) => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

        /// <summary>Names are bytes, which should be UTF-8.</summary>
        private static string DecodeName(string name)
        {
            try
            {
                return new UTF8Encoding(false, true).GetString(name.Select(c => (byte)c).ToArray());
            }
            catch (ArgumentException)
            {
                return name;
            }
        }

        private static long ToInteger(double value) => (long)Math.Max(-1e15, Math.Min(1e15, value));
    }
}
