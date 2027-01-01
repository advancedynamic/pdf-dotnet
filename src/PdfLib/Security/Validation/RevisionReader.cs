#if !NO_BOUNCYCASTLE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using PdfLib.Exception;
using PdfLib.Parser.Objects;

namespace PdfLib.Security.Validation
{
    internal enum EntryKind
    {
        Free,
        InUse,
        Compressed,
    }

    /// <summary>A cross-reference entry.</summary>
    internal readonly struct RevisionEntry
    {
        public RevisionEntry(EntryKind kind, int position, int index)
        {
            Kind = kind;
            Position = position;
            Index = index;
        }

        public EntryKind Kind { get; }

        /// <summary>Offset in the file, or the number of the object stream.</summary>
        public int Position { get; }

        /// <summary>Generation number, or the index in the object stream.</summary>
        public int Index { get; }

        public bool Matches(RevisionEntry other) =>
            Kind == other.Kind && Position == other.Position && Index == other.Index;
    }

    /// <summary>A stream that refers to its bytes in the file.</summary>
    internal sealed class RevisionStream : PdfDictionary
    {
        public RevisionStream(PdfDictionary dictionary, int start, int length)
        {
            foreach (var entry in dictionary)
                Set(entry.Key, entry.Value);
            Start = start;
            Length = length;
        }

        public int Start { get; }

        public int Length { get; }
    }

    /// <summary>
    /// Reads one revision of a file: the bytes up to a certain length.
    /// It never repairs anything. Whatever readers might see differently is an error here,
    /// since an attacker could use it to show something other than what was checked.
    /// </summary>
    internal sealed class RevisionReader
    {
        private const int MaxDepth = 100;
        private const int MaxReferenceChain = 32;
        private const int MaxSections = 2000;
        private const int TailLength = 1024;
        private const long MaxDecodedSize = 256L * 1024 * 1024;

        private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

        private readonly byte[] _data;
        private readonly Dictionary<int, RevisionEntry> _entries = new Dictionary<int, RevisionEntry>();
        private readonly Dictionary<int, PdfObject?> _objects = new Dictionary<int, PdfObject?>();
        private readonly Dictionary<int, ObjectStream> _containers = new Dictionary<int, ObjectStream>();
        private readonly HashSet<int> _loading = new HashSet<int>();
        private readonly HashSet<int> _ambiguous = new HashSet<int>();
        private Dictionary<int, int>? _headers;
        private long _decodedSize;

        public RevisionReader(byte[] data, int length)
        {
            _data = data;
            Length = length;
            if (length < 8 || Latin1.GetString(data, 0, 5) != "%PDF-")
                throw new ParserException("The file does not start with a PDF header");
            Trailer = ReadSections(FindStartXref());
        }

        /// <summary>Number of bytes in this revision.</summary>
        public int Length { get; }

        /// <summary>Trailer of the newest cross-reference section.</summary>
        public PdfDictionary Trailer { get; }

        public IReadOnlyDictionary<int, RevisionEntry> Entries => _entries;

        public bool IsEncrypted { get; private set; }

        /// <summary>The file ends with "startxref", an offset and the end marker, and nothing else.</summary>
        public bool HasCleanEnd { get; private set; }

        /// <summary>A trailer has an entry twice.</summary>
        public bool HasAmbiguousTrailer { get; private set; }

        /// <summary>Largest offset of a section that only some readers use, or -1.</summary>
        public int LastHybridSection { get; private set; } = -1;

        /// <summary>An object has an entry twice. Readers differ in which one they use.</summary>
        public bool IsAmbiguous(int number)
        {
            GetObject(number);
            return _ambiguous.Contains(number);
        }

        public PdfObject? Resolve(PdfObject? value)
        {
            for (var i = 0; value is PdfReference reference; i++)
            {
                if (i == MaxReferenceChain)
                    return null;
                value = _entries.TryGetValue(reference.ObjectNumber, out var entry) &&
                        reference.Generation == (entry.Kind == EntryKind.Compressed ? 0 : entry.Index)
                    ? GetObject(reference.ObjectNumber)
                    : null;
            }

            return value is PdfNull ? null : value;
        }

        /// <summary>Gets a dictionary that is not a stream.</summary>
        public PdfDictionary? GetDictionary(PdfObject? value)
        {
            var dictionary = Resolve(value) as PdfDictionary;
            return dictionary is RevisionStream ? null : dictionary;
        }

        public IReadOnlyList<PdfObject> GetItems(PdfObject? value)
        {
            return Resolve(value) is PdfArray array ? new List<PdfObject>(array) : new List<PdfObject>();
        }

        public string? GetName(PdfObject? value) => (Resolve(value) as PdfName)?.Value;

        public string? GetText(PdfObject? value) => (Resolve(value) as PdfString)?.GetTextValue();

        public PdfDictionary GetCatalog()
        {
            return GetDictionary(Trailer.Get("Root")) ?? throw new ParserException("The document has no catalog");
        }

        public PdfObject? GetObject(int number)
        {
            if (_objects.TryGetValue(number, out var known))
                return known;
            if (!_entries.TryGetValue(number, out var entry) || entry.Kind == EntryKind.Free)
                return null;
            // Objects can need others to be read, such as the length of a stream.
            if (_loading.Count >= MaxReferenceChain || !_loading.Add(number))
                throw new ParserException("Object " + number + " needs itself or too many others");

            try
            {
                var value = entry.Kind == EntryKind.Compressed
                    ? ReadCompressed(number, entry)
                    : ReadIndirect(number, entry);
                _objects[number] = value;
                return value;
            }
            finally
            {
                _loading.Remove(number);
            }
        }

        /// <summary>Finds an entry that does not lead to its object.</summary>
        public int? FindWrongEntry()
        {
            foreach (var item in _entries)
            {
                var entry = item.Value;
                try
                {
                    if (entry.Kind == EntryKind.InUse)
                    {
                        ReadHeader(new Cursor(_data, entry.Position, Length), item.Key, entry.Index);
                    }
                    else if (entry.Kind == EntryKind.Compressed)
                    {
                        var numbers = GetContainer(entry.Position).Numbers;
                        if (entry.Index >= numbers.Length || numbers[entry.Index] != item.Key)
                            return item.Key;
                    }
                }
                catch (System.Exception)
                {
                    return item.Key;
                }
            }

            return null;
        }

        /// <summary>
        /// Checks if a reader that ignores the cross-reference data, because it finds it
        /// damaged, would see other objects than this one does.
        /// </summary>
        /// <param name="start">From here on no object may be left out of the cross-reference data.</param>
        public bool HasConflictingObjects(int start)
        {
            var found = FindObjectHeaders();
            var containers = new Dictionary<int, int>();
            foreach (var item in found)
            {
                var isListed = _entries.TryGetValue(item.Key, out var entry) && entry.Kind == EntryKind.InUse &&
                               SkipSpace(entry.Position) == item.Value;
                if (item.Value >= start && !isListed)
                    return true;
                if (!isListed)
                {
                    if (LooksLikeObjectStream(item.Value))
                        return true;
                    continue;
                }

                if (!(GetObject(item.Key) is RevisionStream stream) || GetName(stream.Get("Type")) != "ObjStm")
                    continue;
                foreach (var number in GetContainer(item.Key).Numbers)
                {
                    if (!containers.TryGetValue(number, out var other) || found[other] < item.Value)
                        containers[number] = item.Key;
                }
            }

            foreach (var item in _entries)
            {
                var entry = item.Value;
                if (entry.Kind == EntryKind.Free)
                    continue;
                var hasPlain = found.TryGetValue(item.Key, out var plain);
                var hasContainer = containers.TryGetValue(item.Key, out var container);
                if (entry.Kind == EntryKind.InUse)
                {
                    if (!hasPlain || plain != SkipSpace(entry.Position) || (hasContainer && found[container] > plain))
                        return true;
                }
                else if (!hasContainer || container != entry.Position || (hasPlain && plain > found[container]))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Checks that two values are the same, whatever the order of dictionary entries.</summary>
        public bool IsSame(PdfObject? value, RevisionReader otherReader, PdfObject? other, int depth = 0)
        {
            if (depth > MaxDepth)
                throw new ParserException("Objects are nested too deeply");
            if (value == null || value is PdfNull)
                return other == null || other is PdfNull;

            switch (value)
            {
                case PdfReference reference:
                    return other is PdfReference r && r.ObjectNumber == reference.ObjectNumber &&
                           r.Generation == reference.Generation;
                case PdfName name:
                    return other is PdfName n && n.Value == name.Value;
                case PdfBoolean boolean:
                    return other is PdfBoolean b && b.Value == boolean.Value;
                case PdfNumber number:
                    return other is PdfNumber m && m.Value.Equals(number.Value);
                case PdfString text:
                    return other is PdfString s && AreEqual(text.Bytes, 0, s.Bytes, 0, text.Bytes.Length, s.Bytes.Length);
                case PdfArray array:
                    if (!(other is PdfArray list) || list.Count != array.Count)
                        return false;
                    for (var i = 0; i < array.Count; i++)
                    {
                        if (!IsSame(array[i], otherReader, list[i], depth + 1))
                            return false;
                    }

                    return true;
                case PdfDictionary dictionary:
                    if (!(other is PdfDictionary entries) || entries.Count != dictionary.Count)
                        return false;
                    foreach (var entry in dictionary)
                    {
                        if (!entries.Has(entry.Key) ||
                            !IsSame(entry.Value, otherReader, entries.Get(entry.Key), depth + 1))
                            return false;
                    }

                    if (!(dictionary is RevisionStream) && !(entries is RevisionStream))
                        return true;
                    return dictionary is RevisionStream left && entries is RevisionStream right &&
                           AreEqual(_data, left.Start, otherReader._data, right.Start, left.Length, right.Length);
                default:
                    return false;
            }
        }

        /// <summary>Decodes a stream that has no filter, or only FlateDecode.</summary>
        public byte[] Decode(RevisionStream stream)
        {
            var filters = Resolve(stream.Get("Filter")) is PdfArray list
                ? (IReadOnlyList<PdfObject>)new List<PdfObject>(list)
                : stream.Has("Filter") ? new[] { stream.Get("Filter")! } : new PdfObject[0];
            if (filters.Count == 0)
            {
                CountDecoded(stream.Length);
                var copy = new byte[stream.Length];
                Buffer.BlockCopy(_data, stream.Start, copy, 0, copy.Length);
                return copy;
            }

            var filter = GetName(filters[0]);
            if (filters.Count != 1 || filter != "FlateDecode" || stream.Length < 2)
                throw new ParserException("Unsupported filter in a stream with document data");
            var parameters = Resolve(stream.Get("DecodeParms"));
            if (parameters is PdfArray sets)
                parameters = sets.Count == 0 ? null : Resolve(sets[0]);

            using var input = new MemoryStream(_data, stream.Start + 2, stream.Length - 2);
            using var inflate = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[16384];
            int count;
            while ((count = inflate.Read(buffer, 0, buffer.Length)) > 0)
            {
                CountDecoded(count);
                output.Write(buffer, 0, count);
            }

            return RemovePredictor(output.ToArray(), parameters as PdfDictionary);
        }

        /// <summary>
        /// Reads the object of a signature again, with a marker in place of the gap that the signature leaves out.
        /// </summary>
        public static PdfDictionary? ReadWithMarker(byte[] data, int offset, int number, int start, int resume, string marker)
        {
            var head = start - offset;
            var tail = Math.Min(data.Length - resume, 1048576);
            var literal = Latin1.GetBytes("(" + marker + ")");
            var copy = new byte[head + literal.Length + tail];
            Buffer.BlockCopy(data, offset, copy, 0, head);
            Buffer.BlockCopy(literal, 0, copy, head, literal.Length);
            Buffer.BlockCopy(data, resume, copy, head + literal.Length, tail);

            var cursor = new Cursor(copy, 0, copy.Length);
            ReadHeader(cursor, number, null);
            var value = cursor.ReadValue(0) as PdfDictionary;
            return cursor.HasDuplicate || cursor.ReadKeyword() != "endobj" ? null : value;
        }

        private static bool AreEqual(byte[] left, int leftStart, byte[] right, int rightStart, int length, int otherLength)
        {
            if (length != otherLength)
                return false;
            if (ReferenceEquals(left, right) && leftStart == rightStart)
                return true;
            for (var i = 0; i < length; i++)
            {
                if (left[leftStart + i] != right[rightStart + i])
                    return false;
            }

            return true;
        }

        private void CountDecoded(long size)
        {
            _decodedSize += size;
            if (_decodedSize > MaxDecodedSize)
                throw new ParserException("The document has too much compressed data");
        }

        private byte[] RemovePredictor(byte[] data, PdfDictionary? parameters)
        {
            int Get(string key, int fallback) =>
                parameters?.Get(key) is { } value ? ToInt(Resolve(value)) : fallback;

            var predictor = Get("Predictor", 1);
            if (predictor == 1)
                return data;
            if (predictor < 10 || predictor > 15 || Get("Colors", 1) != 1 || Get("BitsPerComponent", 8) != 8)
                throw new ParserException("Unsupported predictor in a stream with document data");
            var columns = Get("Columns", 1);
            if (columns < 1 || columns > 1000000 || data.Length % (columns + 1) != 0)
                throw new ParserException("Wrong size of a stream with document data");

            var rows = data.Length / (columns + 1);
            var result = new byte[rows * columns];
            for (var row = 0; row < rows; row++)
            {
                var source = row * (columns + 1);
                var target = row * columns;
                var type = data[source++];
                for (var i = 0; i < columns; i++)
                {
                    var left = i > 0 ? result[target + i - 1] : 0;
                    var up = row > 0 ? result[target + i - columns] : 0;
                    var corner = i > 0 && row > 0 ? result[target + i - columns - 1] : 0;
                    int add;
                    switch (type)
                    {
                        case 0: add = 0; break;
                        case 1: add = left; break;
                        case 2: add = up; break;
                        case 3: add = (left + up) / 2; break;
                        case 4:
                            var estimate = left + up - corner;
                            int a = Math.Abs(estimate - left), b = Math.Abs(estimate - up), c = Math.Abs(estimate - corner);
                            add = a <= b && a <= c ? left : b <= c ? up : corner;
                            break;
                        default: throw new ParserException("Unknown predictor in a stream with document data");
                    }

                    result[target + i] = (byte)(data[source + i] + add);
                }
            }

            return result;
        }

        private static int ToInt(PdfObject? value)
        {
            if (value is PdfNumber number && number.IsInteger && number.Value >= 0 && number.Value <= int.MaxValue)
                return (int)number.Value;
            throw new ParserException("A number is missing or out of range");
        }

        private int SkipSpace(int position)
        {
            while (position < Length && Cursor.IsSpace(_data[position]))
                position++;
            return position;
        }

        private int FindStartXref()
        {
            var from = Math.Max(0, Length - TailLength);
            var tail = Latin1.GetString(_data, from, Length - from);
            var at = tail.LastIndexOf("startxref", StringComparison.Ordinal);
            if (at < 0)
                throw new ParserException("The file has no startxref at its end");

            var cursor = new Cursor(_data, from + at + 9, Length);
            var position = cursor.ReadInteger();
            cursor.SkipSpace();
            HasCleanEnd = cursor.Accept("%%EOF") && SkipSpace(cursor.Position) == Length;
            return position;
        }

        private PdfDictionary ReadSections(int position)
        {
            PdfDictionary? newest = null;
            var visited = new HashSet<int>();
            int? next = position;
            while (next != null)
            {
                if (!visited.Add(next.Value) || visited.Count > MaxSections)
                    throw new ParserException("The cross-reference sections form a loop");

                var start = next.Value;
                var section = new Dictionary<int, RevisionEntry>();
                var trailer = ReadSection(start, section);
                if (trailer.Get("XRefStm") is { } hybrid && !(trailer is RevisionStream))
                {
                    // Objects that old readers should not see are marked as free in the table.
                    LastHybridSection = Math.Max(LastHybridSection, start);
                    var hidden = new Dictionary<int, RevisionEntry>();
                    if (!(ReadSection(ToInt(hybrid), hidden) is RevisionStream))
                        throw new ParserException("XRefStm does not lead to a cross-reference stream");
                    foreach (var item in hidden)
                    {
                        if (!section.TryGetValue(item.Key, out var entry) || entry.Kind == EntryKind.Free)
                            section[item.Key] = item.Value;
                    }
                }

                foreach (var item in section)
                {
                    if (!_entries.ContainsKey(item.Key))
                        _entries[item.Key] = item.Value;
                }

                IsEncrypted |= trailer.Has("Encrypt");
                newest ??= trailer;
                next = trailer.Get("Prev") is { } previous ? ToInt(previous) : (int?)null;
            }

            // Number 0 is the head of the list of free objects.
            _entries.Remove(0);
            return newest!;
        }

        private PdfDictionary ReadSection(int position, Dictionary<int, RevisionEntry> section)
        {
            if (position >= Length)
                throw new ParserException("A cross-reference section is outside of the file");
            var cursor = new Cursor(_data, position, Length);
            cursor.SkipSpace();
            var trailer = cursor.Accept("xref") ? ReadTable(cursor, section) : ReadXrefStream(position, section);
            return trailer;
        }

        private PdfDictionary ReadTable(Cursor cursor, Dictionary<int, RevisionEntry> section)
        {
            while (true)
            {
                cursor.SkipSpace();
                if (cursor.Accept("trailer"))
                    break;
                var first = cursor.ReadInteger();
                var count = cursor.ReadInteger();
                for (var i = 0; i < count; i++)
                {
                    var offset = cursor.ReadLong();
                    var generation = cursor.ReadInteger();
                    var kind = cursor.ReadKeyword();
                    if (kind != "n" && kind != "f")
                        throw new ParserException("Wrong entry in a cross-reference table");
                    var number = checked(first + i);
                    if (section.ContainsKey(number))
                        throw new ParserException("A cross-reference table has object " + number + " twice");
                    if (kind == "n" && offset >= Length)
                        throw new ParserException("The entry of object " + number + " is outside of the file");
                    section[number] = kind == "n"
                        ? new RevisionEntry(EntryKind.InUse, (int)offset, generation)
                        : new RevisionEntry(EntryKind.Free, 0, generation);
                }
            }

            var trailer = cursor.ReadValue(0) as PdfDictionary ?? throw new ParserException("The trailer is missing");
            HasAmbiguousTrailer |= cursor.HasDuplicate;
            return trailer;
        }

        private RevisionStream ReadXrefStream(int position, Dictionary<int, RevisionEntry> section)
        {
            var cursor = new Cursor(_data, position, Length);
            ReadHeader(cursor, null, null);
            // The length has to be direct here, since nothing can be looked up yet.
            var stream = ReadBody(cursor, false) as RevisionStream;
            if (stream == null || (stream.Get("Type") as PdfName)?.Value != "XRef")
                throw new ParserException("The cross-reference stream is missing");
            HasAmbiguousTrailer |= cursor.HasDuplicate;

            if (!(stream.Get("W") is PdfArray widths) || widths.Count != 3)
                throw new ParserException("The cross-reference stream has no widths");
            var width = new[] { ToInt(widths[0]), ToInt(widths[1]), ToInt(widths[2]) };
            if (width[0] > 8 || width[1] > 8 || width[2] > 8 || width[1] == 0)
                throw new ParserException("Wrong widths in a cross-reference stream");
            var index = stream.Get("Index") as PdfArray ?? new PdfArray(PdfNumber.Int(0), stream.Get("Size") ?? PdfNull.Instance);
            if (index.Count % 2 != 0)
                throw new ParserException("Wrong index in a cross-reference stream");

            var data = Decode(stream);
            var at = 0;
            long Read(int size, long fallback)
            {
                if (size == 0)
                    return fallback;
                if (at + size > data.Length)
                    throw new ParserException("A cross-reference stream is too short");
                ulong value = 0;
                for (var i = 0; i < size; i++)
                    value = (value << 8) | data[at++];
                return value > int.MaxValue ? long.MaxValue : (long)value;
            }

            for (var pair = 0; pair < index.Count; pair += 2)
            {
                var first = ToInt(index[pair]);
                var count = ToInt(index[pair + 1]);
                for (var i = 0; i < count; i++)
                {
                    var type = Read(width[0], 1);
                    var second = Read(width[1], 0);
                    var third = Read(width[2], 0);
                    var number = checked(first + i);
                    if (section.ContainsKey(number))
                        throw new ParserException("A cross-reference stream has object " + number + " twice");
                    if (type == 0)
                    {
                        section[number] = new RevisionEntry(EntryKind.Free, 0, 0);
                        continue;
                    }

                    if (type > 2 || second > int.MaxValue || third > int.MaxValue || (type == 1 && second >= Length))
                        throw new ParserException("The entry of object " + number + " is wrong");
                    section[number] = new RevisionEntry(
                        type == 1 ? EntryKind.InUse : EntryKind.Compressed, (int)second, (int)third);
                }
            }

            return stream;
        }

        private static void ReadHeader(Cursor cursor, int? number, int? generation)
        {
            cursor.SkipSpace();
            var foundNumber = cursor.ReadInteger();
            var foundGeneration = cursor.ReadInteger();
            if (cursor.ReadKeyword() != "obj" || (number != null && number != foundNumber) ||
                (generation != null && generation != foundGeneration))
                throw new ParserException("The entry of object " + (number ?? foundNumber) + " is wrong");
        }

        private PdfObject ReadIndirect(int number, RevisionEntry entry)
        {
            var cursor = new Cursor(_data, entry.Position, Length);
            ReadHeader(cursor, number, entry.Index);
            var value = ReadBody(cursor, true);
            if (cursor.HasDuplicate)
                _ambiguous.Add(number);
            return value;
        }

        private PdfObject ReadBody(Cursor cursor, bool mayLookUp)
        {
            var value = cursor.ReadValue(0);
            var keyword = cursor.ReadKeyword();
            if (keyword == "stream" && value is PdfDictionary dictionary)
            {
                cursor.SkipStreamEol();
                var length = dictionary.Get("Length");
                var size = ToInt(length is PdfReference && mayLookUp ? Resolve(length) : length);
                var start = cursor.Position;
                if (size > Length - start)
                    throw new ParserException("A stream goes on behind the end of the file");
                cursor.Position = start + size;
                value = new RevisionStream(dictionary, start, size);
                if (cursor.ReadKeyword() != "endstream")
                    throw new ParserException("The length of a stream is wrong");
                keyword = cursor.ReadKeyword();
            }

            if (keyword != "endobj")
                throw new ParserException("The end of an object is missing");
            return value;
        }

        private PdfObject ReadCompressed(int number, RevisionEntry entry)
        {
            var container = GetContainer(entry.Position);
            if (entry.Index >= container.Numbers.Length || container.Numbers[entry.Index] != number)
                throw new ParserException("The entry of object " + number + " is wrong");
            var cursor = new Cursor(container.Data, container.Offsets[entry.Index], container.Data.Length);
            var value = cursor.ReadValue(0);
            if (cursor.HasDuplicate)
                _ambiguous.Add(number);
            return value;
        }

        private ObjectStream GetContainer(int number)
        {
            if (_containers.TryGetValue(number, out var known))
                return known;
            if (!_entries.TryGetValue(number, out var entry) || entry.Kind != EntryKind.InUse ||
                !(GetObject(number) is RevisionStream stream) || GetName(stream.Get("Type")) != "ObjStm")
                throw new ParserException("Object stream " + number + " is missing");

            var data = Decode(stream);
            var count = ToInt(Resolve(stream.Get("N")));
            var first = ToInt(Resolve(stream.Get("First")));
            if (first > data.Length || count > first)
                throw new ParserException("Object stream " + number + " is damaged");
            var numbers = new int[count];
            var offsets = new int[count];
            var cursor = new Cursor(data, 0, first);
            for (var i = 0; i < count; i++)
            {
                numbers[i] = cursor.ReadInteger();
                offsets[i] = checked(first + cursor.ReadInteger());
                if (offsets[i] >= data.Length)
                    throw new ParserException("Object stream " + number + " is damaged");
            }

            return _containers[number] = new ObjectStream(data, numbers, offsets);
        }

        private bool LooksLikeObjectStream(int position)
        {
            try
            {
                var cursor = new Cursor(_data, position, Length);
                ReadHeader(cursor, null, null);
                return cursor.ReadValue(0) is PdfDictionary dictionary && GetName(dictionary.Get("Type")) == "ObjStm";
            }
            catch (ParserException)
            {
                return false;
            }
        }

        /// <summary>
        /// Finds the last "1 0 obj" with each number, also inside of streams, which some
        /// readers do not skip when they repair a file.
        /// </summary>
        private Dictionary<int, int> FindObjectHeaders()
        {
            if (_headers != null)
                return _headers;
            var result = new Dictionary<int, int>();
            for (var i = 4; i + 2 < Length; i++)
            {
                if (_data[i] != 'o' || _data[i + 1] != 'b' || _data[i + 2] != 'j' ||
                    (i + 3 < Length && Cursor.IsLetter(_data[i + 3])))
                    continue;
                var position = i - 1;
                if (!SkipBack(ref position, false) || !SkipBack(ref position, true) || !SkipBack(ref position, false))
                    continue;
                var end = position;
                if (!SkipBack(ref position, true) || end - position > 10)
                    continue;
                long number = 0;
                for (var j = position + 1; j <= end; j++)
                    number = number * 10 + _data[j] - '0';
                if (number <= int.MaxValue)
                    result[(int)number] = position + 1;
            }

            return _headers = result;
        }

        private bool SkipBack(ref int position, bool digits)
        {
            var start = position;
            while (position >= 0 && start - position < 32 &&
                   (digits ? _data[position] >= '0' && _data[position] <= '9' : Cursor.IsSpace(_data[position])))
                position--;
            return position < start;
        }

        private sealed class ObjectStream
        {
            public ObjectStream(byte[] data, int[] numbers, int[] offsets)
            {
                Data = data;
                Numbers = numbers;
                Offsets = offsets;
            }

            public byte[] Data { get; }

            public int[] Numbers { get; }

            public int[] Offsets { get; }
        }

        /// <summary>Reads values from bytes.</summary>
        private sealed class Cursor
        {
            private readonly byte[] _data;
            private readonly int _end;

            public Cursor(byte[] data, int position, int end)
            {
                _data = data;
                Position = position;
                _end = end;
            }

            public int Position { get; set; }

            public bool HasDuplicate { get; private set; }

            public static bool IsSpace(byte b) => b == 0 || b == 9 || b == 10 || b == 12 || b == 13 || b == 32;

            public static bool IsLetter(byte b) => (b >= 'a' && b <= 'z') || (b >= 'A' && b <= 'Z');

            private static bool IsDelimiter(byte b) =>
                b == '(' || b == ')' || b == '<' || b == '>' || b == '[' || b == ']' || b == '{' || b == '}' ||
                b == '/' || b == '%';

            private static int HexValue(byte b) =>
                b >= '0' && b <= '9' ? b - '0' : b >= 'a' && b <= 'f' ? b - 'a' + 10 : b >= 'A' && b <= 'F' ? b - 'A' + 10 : -1;

            public void SkipSpace()
            {
                while (Position < _end && IsSpace(_data[Position]))
                    Position++;
            }

            public bool Accept(string text)
            {
                if (Position + text.Length > _end)
                    return false;
                for (var i = 0; i < text.Length; i++)
                {
                    if (_data[Position + i] != text[i])
                        return false;
                }

                Position += text.Length;
                return true;
            }

            public void SkipStreamEol()
            {
                if (!Accept("\r\n") && !Accept("\n"))
                    throw new ParserException("There is no line end after \"stream\"");
            }

            public int ReadInteger()
            {
                var value = ReadLong();
                return value <= int.MaxValue ? (int)value : throw new ParserException("A number is out of range");
            }

            public long ReadLong()
            {
                SkipSpaceAndComments();
                long value = 0;
                var start = Position;
                while (Position < _end && _data[Position] >= '0' && _data[Position] <= '9')
                {
                    if (Position - start == 15)
                        throw new ParserException("A number is out of range");
                    value = value * 10 + _data[Position++] - '0';
                }

                if (Position == start || (Position < _end && !IsSpace(_data[Position]) && !IsDelimiter(_data[Position])))
                    throw new ParserException("Expected a number at position " + start);
                return value;
            }

            public string ReadKeyword()
            {
                SkipSpaceAndComments();
                var text = new StringBuilder();
                while (Position < _end && IsLetter(_data[Position]) && text.Length < 16)
                    text.Append((char)_data[Position++]);
                return text.ToString();
            }

            public PdfObject ReadValue(int depth)
            {
                if (depth > MaxDepth)
                    throw new ParserException("Objects are nested too deeply");
                SkipSpaceAndComments();
                if (Position >= _end)
                    throw new ParserException("An object goes on behind the end of its data");

                var b = _data[Position];
                switch (b)
                {
                    case (byte)'/':
                        Position++;
                        return PdfName.Create(ReadName());
                    case (byte)'(':
                        Position++;
                        return PdfString.FromBytes(ReadLiteral());
                    case (byte)'[':
                        Position++;
                        return ReadArray(depth);
                    case (byte)'<':
                        Position++;
                        return Accept("<") ? ReadDictionary(depth) : (PdfObject)PdfString.HexFromBytes(ReadHex());
                }

                if ((b >= '0' && b <= '9') || b == '+' || b == '-' || b == '.')
                    return ReadNumberOrReference();
                var start = Position;
                switch (ReadKeyword())
                {
                    case "null": return PdfNull.Instance;
                    case "true": return PdfBoolean.Create(true);
                    case "false": return PdfBoolean.Create(false);
                    default: throw new ParserException("Unexpected data at position " + start);
                }
            }

            private void SkipSpaceAndComments()
            {
                while (true)
                {
                    SkipSpace();
                    if (Position >= _end || _data[Position] != '%')
                        return;
                    while (Position < _end && _data[Position] != '\r' && _data[Position] != '\n')
                        Position++;
                }
            }

            private PdfArray ReadArray(int depth)
            {
                var result = new PdfArray();
                while (true)
                {
                    SkipSpaceAndComments();
                    if (Accept("]"))
                        return result;
                    result.Add(ReadValue(depth + 1));
                }
            }

            private PdfDictionary ReadDictionary(int depth)
            {
                var result = new PdfDictionary();
                var keys = new HashSet<string>(StringComparer.Ordinal);
                while (true)
                {
                    SkipSpaceAndComments();
                    if (Accept(">>"))
                        return result;
                    if (!Accept("/"))
                        throw new ParserException("Expected a name at position " + Position);
                    var key = ReadName();
                    HasDuplicate |= !keys.Add(key);
                    var value = ReadValue(depth + 1);
                    // An entry with null is the same as no entry.
                    if (value is PdfNull)
                        result.Remove(key);
                    else
                        result.Set(key, value);
                }
            }

            private string ReadName()
            {
                var text = new StringBuilder();
                while (Position < _end && !IsSpace(_data[Position]) && !IsDelimiter(_data[Position]))
                {
                    var b = _data[Position++];
                    if (b == '#' && Position + 1 < _end && HexValue(_data[Position]) >= 0 && HexValue(_data[Position + 1]) >= 0)
                    {
                        text.Append((char)(HexValue(_data[Position]) * 16 + HexValue(_data[Position + 1])));
                        Position += 2;
                    }
                    else
                    {
                        text.Append((char)b);
                    }
                }

                return text.ToString();
            }

            private byte[] ReadHex()
            {
                using var result = new MemoryStream();
                var high = -1;
                while (Position < _end)
                {
                    var b = _data[Position++];
                    if (b == '>')
                    {
                        if (high >= 0)
                            result.WriteByte((byte)(high * 16));
                        return result.ToArray();
                    }

                    if (IsSpace(b))
                        continue;
                    var digit = HexValue(b);
                    if (digit < 0)
                        break;
                    if (high < 0)
                    {
                        high = digit;
                        continue;
                    }

                    result.WriteByte((byte)(high * 16 + digit));
                    high = -1;
                }

                throw new ParserException("A hexadecimal string is damaged");
            }

            private byte[] ReadLiteral()
            {
                using var result = new MemoryStream();
                var depth = 1;
                while (Position < _end)
                {
                    var b = _data[Position++];
                    switch (b)
                    {
                        case (byte)'(':
                            depth++;
                            break;
                        case (byte)')':
                            if (--depth == 0)
                                return result.ToArray();
                            break;
                        case (byte)'\r':
                            Accept("\n");
                            b = (byte)'\n';
                            break;
                        case (byte)'\\':
                            if (!ReadEscape(out b))
                                continue;
                            break;
                    }

                    result.WriteByte(b);
                }

                throw new ParserException("A string has no end");
            }

            private bool ReadEscape(out byte value)
            {
                value = 0;
                if (Position >= _end)
                    return false;
                value = _data[Position++];
                switch (value)
                {
                    case (byte)'n': value = 10; return true;
                    case (byte)'r': value = 13; return true;
                    case (byte)'t': value = 9; return true;
                    case (byte)'b': value = 8; return true;
                    case (byte)'f': value = 12; return true;
                    case (byte)'\n': return false;
                    case (byte)'\r':
                        Accept("\n");
                        return false;
                }

                if (value < '0' || value > '7')
                    return true;
                var code = value - '0';
                for (var i = 0; i < 2 && Position < _end && _data[Position] >= '0' && _data[Position] <= '7'; i++)
                    code = code * 8 + _data[Position++] - '0';
                value = (byte)code;
                return true;
            }

            private PdfObject ReadNumberOrReference()
            {
                var start = Position;
                var digits = 0;
                var isReal = false;
                if (_data[Position] == '+' || _data[Position] == '-')
                    Position++;
                while (Position < _end && ((_data[Position] >= '0' && _data[Position] <= '9') || _data[Position] == '.'))
                {
                    if (_data[Position] == '.')
                    {
                        if (isReal)
                            throw new ParserException("Wrong number at position " + start);
                        isReal = true;
                    }
                    else
                    {
                        digits++;
                    }

                    Position++;
                }

                if (digits == 0 || digits > 300 ||
                    (Position < _end && !IsSpace(_data[Position]) && !IsDelimiter(_data[Position])))
                    throw new ParserException("Wrong number at position " + start);
                var text = Latin1.GetString(_data, start, Position - start);
                if (isReal)
                    return PdfNumber.Real(double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture));
                if (digits > 15)
                    throw new ParserException("A number is out of range");

                var value = long.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                if (_data[start] >= '0' && _data[start] <= '9' && value <= int.MaxValue)
                {
                    var saved = Position;
                    SkipSpaceAndComments();
                    var generation = 0;
                    var count = 0;
                    while (Position < _end && count < 6 && _data[Position] >= '0' && _data[Position] <= '9')
                    {
                        generation = generation * 10 + _data[Position++] - '0';
                        count++;
                    }

                    if (count > 0 && Position < _end && IsSpace(_data[Position]))
                    {
                        SkipSpaceAndComments();
                        if (Accept("R") && (Position >= _end || IsSpace(_data[Position]) || IsDelimiter(_data[Position])))
                            return new PdfReference((int)value, generation);
                    }

                    Position = saved;
                }

                return PdfNumber.Int(value);
            }
        }
    }
}
#endif
