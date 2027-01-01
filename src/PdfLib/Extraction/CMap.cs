using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Exception;
using PdfLib.Parser.Objects;

namespace PdfLib.Extraction
{
    /// <summary>
    /// A character map: splits strings into codes and maps codes to text or CIDs. Strings and codes have one byte in each
    /// character.
    /// </summary>
    internal sealed class CMap
    {
        private const int MaxEntries = 100_000;
        private const int MaxCodespaces = 256;

        /// <summary>Steps back over earlier ranges when ranges overlap.</summary>
        private const int MaxOverlap = 64;

        /// <summary>Code length, first and last code, by length and first code.</summary>
        private readonly Dictionary<(int, uint), (int Size, uint Low, uint High)> _codespaces =
            new Dictionary<(int, uint), (int, uint, uint)>();

        /// <summary>Text (string) or CID (long) by the key of a code.</summary>
        private readonly Dictionary<long, object> _single = new Dictionary<long, object>();

        private List<(long First, long Last, object Target)> _ranges = new List<(long, long, object)>();

        /// <summary>Highest last key up to each range. Null if the ranges are not sorted.</summary>
        private List<long>? _reach;

        private int _entryCount;
        private bool _isIdentity;
        private int[]? _sizes;

        /// <summary>Gets whether the codes themselves are Unicode, as in "UniJIS-UTF16-H".</summary>
        public bool HasUnicodeCodes { get; private set; }

        public bool IsVertical { get; private set; }

        public bool HasCodespaces => _codespaces.Count > 0;

        /// <summary>Reads an embedded CMap.</summary>
        public static CMap Parse(byte[] data)
        {
            var map = new CMap();
            var tokenizer = new ContentTokenizer(data);
            while (tokenizer.Next() is string name)
            {
                var operands = tokenizer.Operands;
                switch (name)
                {
                    case "endcodespacerange":
                        map.AddCodespaces(operands);
                        break;
                    case "endbfchar":
                    case "endcidchar":
                        for (var i = 0; i + 1 < operands.Count; i += 2)
                            map.AddRange(operands[i], operands[i], operands[i + 1]);
                        break;
                    case "endbfrange":
                    case "endcidrange":
                        for (var i = 0; i + 2 < operands.Count; i += 3)
                            map.AddRange(operands[i], operands[i + 1], operands[i + 2]);
                        break;
                    case "def":
                        if (operands.Count > 1 && operands[0] is PdfName key && key.Value == "WMode")
                            map.IsVertical = operands[1] is long mode && mode == 1;
                        break;
                    case "usecmap":
                        // "Adobe-Identity-UCS" and similar names refer to the map itself.
                        if (operands.LastOrDefault() is PdfName other && GetPredefined(other.Value) is CMap parent)
                            map.Add(parent);
                        break;
                }
            }

            return map;
        }

        /// <summary>Gets a predefined CMap, or null if it is not supported.</summary>
        public static CMap? GetPredefined(string name)
        {
            var map = new CMap { IsVertical = name.EndsWith("-V", StringComparison.Ordinal) };
            if (name == "Identity-H" || name == "Identity-V")
            {
                map._isIdentity = true;
                map.AddCodespace(2, 0, 0xFFFF);
                return map;
            }

            var parts = name.Split('-');
            var isUnicode = (parts.Length == 3 || (parts.Length == 4 && parts[2] == "HW")) &&
                Array.IndexOf(new[] { "UniGB", "UniCNS", "UniJIS", "UniJIS2004", "UniKS" }, parts[0]) >= 0 &&
                (parts[1] == "UCS2" || parts[1] == "UTF16") &&
                (parts[parts.Length - 1] == "H" || parts[parts.Length - 1] == "V");
            if (!isUnicode)
                return null;

            map.HasUnicodeCodes = true;
            if (parts[1] == "UCS2")
            {
                map.AddCodespace(2, 0, 0xFFFF);
                return map;
            }

            // Surrogate pairs are codes of four bytes.
            map.AddCodespace(2, 0, 0xD7FF);
            map.AddCodespace(2, 0xE000, 0xFFFF);
            map.AddCodespace(4, 0xD800DC00, 0xDBFFDFFF);
            return map;
        }

        /// <summary>Splits a string into character codes.</summary>
        public List<string> Split(string bytes)
        {
            _sizes ??= _codespaces.Values.Select(space => space.Size).Distinct().OrderBy(size => size).ToArray();
            var codes = new List<string>();
            for (var position = 0; position < bytes.Length;)
            {
                var size = _sizes.Length > 0 ? _sizes[0] : 2;
                // Usually all codes have the same length.
                if (_sizes.Length > 1)
                {
                    foreach (var candidate in _sizes)
                    {
                        if (position + candidate <= bytes.Length && IsInCodespace(bytes.Substring(position, candidate)))
                        {
                            size = candidate;
                            break;
                        }
                    }
                }
                codes.Add(bytes.Substring(position, Math.Min(size, bytes.Length - position)));
                position += size;
            }

            return codes;
        }

        /// <summary>Gets the text of a character code, or null if the map has none.</summary>
        public string? GetText(string code)
        {
            var (target, offset) = Find(code);
            if (target is List<object?> list)
            {
                target = offset < list.Count ? (list[(int)offset] as PdfString)?.Value : null;
                offset = 0;
            }
            if (!(target is string text) || text.Length == 0)
                return HasUnicodeCodes || _isIdentity ? Encodings.FromUtf16(code) : null;

            return Encodings.FromUtf16(offset == 0 ? text : Increment(text, offset));
        }

        /// <summary>Gets the CID of a character code, or 0 if the map has none.</summary>
        public long GetCid(string code)
        {
            var (target, offset) = Find(code);
            return target is long cid ? cid + offset : _isIdentity ? GetNumber(code) : 0;
        }

        /// <summary>Gets the target and the distance from the first code of its range.</summary>
        private (object? Target, long Offset) Find(string code)
        {
            var key = GetKey(code);
            if (_single.TryGetValue(key, out var single))
                return (single, 0);

            var reach = _reach ?? SortRanges();
            var low = 0;
            var high = _ranges.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (_ranges[middle].First <= key)
                    low = middle + 1;
                else
                    high = middle;
            }

            for (var i = low - 1; i >= 0 && low - 1 - i < MaxOverlap && reach[i] >= key; i--)
            {
                if (_ranges[i].Last >= key)
                    return (_ranges[i].Target, key - _ranges[i].First);
            }

            return (null, 0);
        }

        private List<long> SortRanges()
        {
            _ranges = _ranges.OrderBy(range => range.First).ToList();
            var reach = new List<long>(_ranges.Count);
            long highest = 0;
            foreach (var range in _ranges)
            {
                highest = Math.Max(highest, range.Last);
                reach.Add(highest);
            }

            return _reach = reach;
        }

        private bool IsInCodespace(string code)
        {
            foreach (var (size, low, high) in _codespaces.Values)
            {
                if (size != code.Length)
                    continue;
                // Each byte has to be inside its own range.
                var isInside = true;
                for (var i = 0; i < size && isInside; i++)
                {
                    var shift = 8 * (size - 1 - i);
                    isInside = code[i] >= (low >> shift & 0xFF) && code[i] <= (high >> shift & 0xFF);
                }
                if (isInside)
                    return true;
            }

            return false;
        }

        private void Add(CMap other)
        {
            foreach (var space in other._codespaces)
            {
                if (!_codespaces.ContainsKey(space.Key))
                    _codespaces[space.Key] = space.Value;
            }
            _isIdentity |= other._isIdentity;
            HasUnicodeCodes |= other.HasUnicodeCodes;
            IsVertical |= other.IsVertical;
        }

        private void AddCodespace(int size, uint low, uint high) => _codespaces[(size, low)] = (size, low, high);

        private void AddCodespaces(List<object?> operands)
        {
            for (var i = 0; i + 1 < operands.Count; i += 2)
            {
                if (operands[i] is PdfString low && operands[i + 1] is PdfString high && low.Bytes.Length >= 1 &&
                    low.Bytes.Length <= 4 && high.Bytes.Length == low.Bytes.Length && _codespaces.Count < MaxCodespaces)
                    AddCodespace(low.Bytes.Length, GetNumber(low.Value), GetNumber(high.Value));
            }
        }

        private void AddRange(object? low, object? high, object? target)
        {
            if (++_entryCount > MaxEntries)
                throw new ParserException("Too many entries in a CMap");
            if (!(low is PdfString start) || !(high is PdfString end) ||
                start.Bytes.Length < 1 || start.Bytes.Length > 4 || start.Bytes.Length != end.Bytes.Length)
                return;

            if (target is PdfString text)
                target = text.Value;
            else if (!(target is long) && !(target is List<object?>))
                return;

            var first = GetKey(start.Value);
            var last = GetKey(end.Value);
            if (first == last && !(target is List<object?>))
            {
                _single[first] = target;
            }
            else if (last >= first)
            {
                _ranges.Add((first, last, target));
                _reach = null;
            }
        }

        /// <summary>Adds an offset to the last UTF-16 unit of a target.</summary>
        private static string Increment(string target, long offset)
        {
            var size = Math.Min(2, target.Length);
            var value = GetNumber(target.Substring(target.Length - size)) + offset;
            var unit = size == 1 ? "" : ((char)(value >> 8 & 0xFF)).ToString();
            return target.Substring(0, target.Length - size) + unit + (char)(value & 0xFF);
        }

        /// <summary>Gets a key that differs for codes of different lengths.</summary>
        private static long GetKey(string code) => (long)code.Length << 32 | GetNumber(code);

        private static uint GetNumber(string bytes)
        {
            uint number = 0;
            foreach (var b in bytes)
                number = number << 8 | b;
            return number;
        }
    }
}
