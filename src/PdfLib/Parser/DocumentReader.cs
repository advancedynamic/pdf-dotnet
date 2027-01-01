using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PdfLib.Exception;
using PdfLib.Parser.Objects;

namespace PdfLib.Parser
{
    internal enum EntryKind
    {
        Free,
        InUse,
        Compressed,
    }

    /// <summary>A cross-reference entry.</summary>
    internal readonly struct XrefEntry
    {
        public XrefEntry(EntryKind kind, int position, int index)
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

        public bool Matches(XrefEntry other) =>
            Kind == other.Kind && Position == other.Position && Index == other.Index;
    }

    /// <summary>A stream that refers to its bytes in the file.</summary>
    internal sealed class StreamSlice : PdfDictionary
    {
        private readonly Func<byte[], byte[]>? _decrypt;

        public StreamSlice(PdfDictionary dictionary, int start, int length, Func<byte[], byte[]>? decrypt = null)
        {
            _decrypt = decrypt;
            foreach (var entry in dictionary)
                Set(entry.Key, entry.Value);
            Start = start;
            Length = length;
        }

        public int Start { get; }

        public int Length { get; }

        /// <summary>Gets a copy of the data, which is still encoded but no longer encrypted.</summary>
        public byte[] CopyData(byte[] file)
        {
            var copy = new byte[Length];
            Buffer.BlockCopy(file, Start, copy, 0, copy.Length);
            return _decrypt == null ? copy : _decrypt(copy);
        }
    }

    /// <summary>
    /// Reads the objects of a file. There are two ways:
    /// The constructor reads one revision, the bytes up to a certain length, and never repairs
    /// anything. Whatever readers might see differently is an error there, since an attacker could
    /// use it to show something other than what was signed.
    /// <see cref="Open"/> accepts damaged files and looks for the objects itself if it has to.
    /// </summary>
    internal sealed partial class DocumentReader
    {
        private const int MaxDepth = 100;
        private const int MaxReferenceChain = 32;
        private const int MaxSections = 2000;
        private const int TailLength = 1024;
        private const int MaxObjectNumber = 8388607;
        private const int MinEntryLimit = 100000;
        private const long MaxDecodedSize = 256L * 1024 * 1024;

        private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

        private readonly byte[] _data;
        private readonly Dictionary<int, XrefEntry> _entries = new Dictionary<int, XrefEntry>();
        private readonly Dictionary<int, PdfObject?> _objects = new Dictionary<int, PdfObject?>();
        private readonly Dictionary<int, ObjectStream> _containers = new Dictionary<int, ObjectStream>();
        private readonly HashSet<int> _loading = new HashSet<int>();
        private readonly HashSet<int> _ambiguous = new HashSet<int>();
        private readonly bool _isLenient;
        private Dictionary<int, int>? _headers;
        private long _decodedSize;
        private long _readSize;
        private long _entryCount;

        public DocumentReader(byte[] data, int length)
        {
            _data = data;
            Length = length;
            if (length < 8 || Latin1.GetString(data, 0, 5) != "%PDF-")
                throw new ParserException("The file does not start with a PDF header");
            Version = ReadVersion() ?? "1.4";
            Trailer = ReadSections(FindStartXref());
        }

        /// <summary>Version in the header.</summary>
        public string Version { get; }

        /// <summary>Number of bytes in this revision.</summary>
        public int Length { get; }

        /// <summary>Trailer of the newest cross-reference section.</summary>
        public PdfDictionary Trailer { get; private set; }

        public IReadOnlyDictionary<int, XrefEntry> Entries => _entries;

        public bool IsEncrypted { get; private set; }

        /// <summary>The file ends with "startxref", an offset and the end marker, and nothing else.</summary>
        public bool HasCleanEnd { get; private set; }

        /// <summary>Offset of the newest cross-reference section.</summary>
        public int StartXref { get; private set; }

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
                value = ResolveOnce(reference);
            }

            return value is PdfNull ? null : value;
        }

        /// <summary>Gets the object behind a reference, which can be a reference again.</summary>
        public PdfObject? ResolveOnce(PdfReference reference)
        {
            return HasGeneration(reference) ? GetObject(reference.ObjectNumber) : null;
        }

        private bool HasGeneration(PdfReference reference)
        {
            if (!_entries.TryGetValue(reference.ObjectNumber, out var entry))
                return false;
            if (reference.Generation == (entry.Kind == EntryKind.Compressed ? 0 : entry.Index))
                return true;
            // Accept what the object itself says if the entry disagrees.
            return _isLenient && GetObject(reference.ObjectNumber) != null &&
                   _generations.TryGetValue(reference.ObjectNumber, out var generation) &&
                   generation == reference.Generation;
        }

        /// <summary>Gets a stream with its own copy of the data, or the value itself if it is none.</summary>
        public PdfObject? Detach(PdfObject? value)
        {
            return value is StreamSlice slice ? new PdfStream(slice, CopyData(slice), true) : value;
        }

        private byte[] CopyData(StreamSlice stream) => stream.CopyData(_data);

        /// <summary>Gets a dictionary that is not a stream.</summary>
        public PdfDictionary? GetDictionary(PdfObject? value)
        {
            var dictionary = Resolve(value) as PdfDictionary;
            return dictionary is StreamSlice ? null : dictionary;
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
            if (_isLenient)
                return LoadObject(number, entry);
            // Objects can need others to be read, such as the length of a stream.
            if (_loading.Count >= MaxReferenceChain || !_loading.Add(number))
                throw new ParserException("Object " + number + " needs itself or too many others");

            try
            {
                var value = ReadEntry(number, entry);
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
                        ReadHeader(new TokenReader(_data, entry.Position, Length), item.Key, entry.Index);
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

                if (!(GetObject(item.Key) is StreamSlice stream) || GetName(stream.Get("Type")) != "ObjStm")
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
        public bool IsSame(PdfObject? value, DocumentReader otherReader, PdfObject? other, int depth = 0)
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

                    if (!(dictionary is StreamSlice) && !(entries is StreamSlice))
                        return true;
                    return dictionary is StreamSlice left && entries is StreamSlice right &&
                           AreEqual(_data, left.Start, otherReader._data, right.Start, left.Length, right.Length);
                default:
                    return false;
            }
        }

        /// <summary>Gets the content of a page, or null if it cannot be decoded.</summary>
        public byte[]? GetContent(PdfDictionary page)
        {
            var contents = Resolve(page.Get("Contents"));
            var streams = contents is PdfArray array ? array.Select(Resolve) : new[] { contents };
            using var result = new MemoryStream();
            try
            {
                foreach (var stream in streams.OfType<StreamSlice>())
                {
                    var data = Decode(stream);
                    result.Write(data, 0, data.Length);
                    result.WriteByte((byte)'\n');
                }
            }
            catch (System.Exception e) when (e is PdfException || e is NotSupportedException || e is InvalidDataException)
            {
                return null;
            }

            return result.ToArray();
        }

        /// <summary>Decodes a stream that has no filter, or only FlateDecode.</summary>
        public byte[] Decode(StreamSlice stream)
        {
            if (!_isLenient)
            {
                // Files have nothing but these, and each other filter is one more way to differ from readers.
                var filters = Resolve(stream.Get("Filter"));
                if (filters is PdfArray list)
                    filters = list.Count == 1 ? Resolve(list[0]) : list.Count == 0 ? null : list;
                if (filters != null && (filters as PdfName)?.Value != "FlateDecode")
                    throw new ParserException("Unsupported filter in a stream with document data");
            }

            var decoder = new StreamDecoder(Resolve, MaxDecodedSize - _decodedSize, !_isLenient);
            var result = decoder.Decode(stream, CopyData(stream));
            _decodedSize += result.Length;
            return result;
        }

        private void CountRead(long size)
        {
            // Objects do not overlap in a sound file, so each byte is read only a few times.
            _readSize += size;
            if (_readSize > 8 * (Length + _decodedSize) + 1048576)
                throw new ParserException("The objects of the file overlap");
        }

        private void AddEntry(Dictionary<int, XrefEntry> section, int number, XrefEntry entry)
        {
            if (number > MaxObjectNumber || section.Count >= EntryLimit || ++_entryCount > 10L * EntryLimit)
                throw new ParserException("The cross-reference data has too many entries");
            if (!_isLenient && section.ContainsKey(number))
                throw new ParserException("A cross-reference section has object " + number + " twice");
            section[number] = entry;
        }

        private int EntryLimit => Math.Min(MaxObjectNumber + 1, Math.Max(MinEntryLimit, Length / 2));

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

            var cursor = new TokenReader(copy, 0, copy.Length);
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

        private static int ToInt(PdfObject? value)
        {
            if (value is PdfNumber number && number.IsInteger && number.Value >= 0 && number.Value <= int.MaxValue)
                return (int)number.Value;
            throw new ParserException("A number is missing or out of range");
        }

        private int SkipSpace(int position)
        {
            while (position < Length && TokenReader.IsSpace(_data[position]))
                position++;
            return position;
        }

        private int FindStartXref()
        {
            var from = _isLenient ? 0 : Math.Max(0, Length - TailLength);
            var at = FindLast("startxref", from);
            if (at < 0)
                throw new ParserException("The file has no startxref at its end");

            var cursor = new TokenReader(_data, at + 9, Length);
            var position = StartXref = cursor.ReadInteger();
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
                if (_isLenient && visited.Contains(next.Value))
                    break;
                if (!visited.Add(next.Value) || visited.Count > MaxSections)
                    throw new ParserException("The cross-reference sections form a loop");

                var start = next.Value;
                var section = new Dictionary<int, XrefEntry>();
                var trailer = ReadSection(start, section);
                if (trailer.Get("XRefStm") is { } hybrid && !(trailer is StreamSlice))
                {
                    // Objects that old readers should not see are marked as free in the table.
                    LastHybridSection = Math.Max(LastHybridSection, start);
                    var hidden = new Dictionary<int, XrefEntry>();
                    if (!(ReadSection(ToInt(hybrid), hidden) is StreamSlice))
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

                if (_entries.Count > EntryLimit)
                    throw new ParserException("The cross-reference data has too many entries");
                IsEncrypted |= trailer.Has("Encrypt");
                newest ??= trailer;
                next = trailer.Get("Prev") is { } previous && (!_isLenient || previous is PdfNumber { Value: > 0 })
                    ? ToInt(previous)
                    : (int?)null;
            }

            // Number 0 is the head of the list of free objects.
            _entries.Remove(0);
            return newest!;
        }

        private PdfDictionary ReadSection(int position, Dictionary<int, XrefEntry> section)
        {
            if (position >= Length)
                throw new ParserException("A cross-reference section is outside of the file");
            var cursor = new TokenReader(_data, position, Length, _isLenient);
            cursor.SkipSpace();
            if (!cursor.Accept("xref"))
                return ReadXrefStream(position, section);
            var trailer = ReadTable(cursor, section);
            CountRead(cursor.Position - position);
            return trailer;
        }

        private PdfDictionary ReadTable(TokenReader cursor, Dictionary<int, XrefEntry> section)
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
                    if (kind == "n" && offset >= Length && !_isLenient)
                        throw new ParserException("The entry of object " + number + " is outside of the file");
                    AddEntry(section, number, kind == "n"
                        ? new XrefEntry(EntryKind.InUse, (int)Math.Min(offset, Length), generation)
                        : new XrefEntry(EntryKind.Free, 0, generation));
                }
            }

            var trailer = cursor.ReadValue(0) as PdfDictionary ?? throw new ParserException("The trailer is missing");
            HasAmbiguousTrailer |= cursor.HasDuplicate;
            return trailer;
        }

        private StreamSlice ReadXrefStream(int position, Dictionary<int, XrefEntry> section)
        {
            var cursor = new TokenReader(_data, position, Length, _isLenient);
            ReadHeader(cursor, null, null);
            // The length has to be direct here, since nothing can be looked up yet.
            var stream = ReadBody(cursor, false) as StreamSlice;
            if (stream == null || (stream.Get("Type") as PdfName)?.Value != "XRef")
                throw new ParserException("The cross-reference stream is missing");
            HasAmbiguousTrailer |= cursor.HasDuplicate;
            CountRead(cursor.Position - position);

            if (!(stream.Get("W") is PdfArray widths) || (widths.Count != 3 && !(_isLenient && widths.Count > 3)))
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
                    if (_isLenient && data.Length - at < width[0] + width[1] + width[2])
                        break;
                    var type = Read(width[0], 1);
                    var second = Read(width[1], 0);
                    var third = Read(width[2], 0);
                    var number = checked(first + i);
                    if (type == 0 || (type > 2 && _isLenient))
                    {
                        AddEntry(section, number, new XrefEntry(EntryKind.Free, 0, 0));
                        continue;
                    }

                    if (_isLenient)
                    {
                        second = Math.Min(second, type == 1 ? Length : int.MaxValue);
                        third = Math.Min(third, int.MaxValue);
                    }

                    if (type > 2 || second > int.MaxValue || third > int.MaxValue || (type == 1 && second >= Length && !_isLenient))
                        throw new ParserException("The entry of object " + number + " is wrong");
                    AddEntry(section, number, new XrefEntry(
                        type == 1 ? EntryKind.InUse : EntryKind.Compressed, (int)second, (int)third));
                }
            }

            return stream;
        }

        private static int ReadHeader(TokenReader cursor, int? number, int? generation)
        {
            cursor.SkipSpace();
            var foundNumber = cursor.ReadInteger();
            var foundGeneration = cursor.ReadInteger();
            if (cursor.ReadKeyword() != "obj" || (number != null && number != foundNumber) ||
                (generation != null && generation != foundGeneration))
                throw new ParserException("The entry of object " + (number ?? foundNumber) + " is wrong");
            return foundGeneration;
        }

        private PdfObject ReadEntry(int number, XrefEntry entry)
        {
            return entry.Kind == EntryKind.Compressed ? ReadCompressed(number, entry) : ReadIndirect(number, entry);
        }

        private PdfObject ReadIndirect(int number, XrefEntry entry)
        {
            var cursor = new TokenReader(_data, entry.Position, Length, _isLenient);
            _generations[number] = ReadHeader(cursor, number, _isLenient ? (int?)null : entry.Index);
            PdfObject value;
            try
            {
                value = ReadBody(cursor, true);
            }
            finally
            {
                CountRead(cursor.Position - entry.Position);
            }

            if (cursor.HasDuplicate)
                _ambiguous.Add(number);
            return Decryptor == null || number == _encryptionNumber
                ? value
                : Decryptor.Decrypt(value, number, _generations[number]);
        }

        private PdfObject ReadBody(TokenReader cursor, bool mayLookUp)
        {
            if (_isLenient)
                return ReadDamagedBody(cursor, mayLookUp);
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
                value = new StreamSlice(dictionary, start, size);
                if (cursor.ReadKeyword() != "endstream")
                    throw new ParserException("The length of a stream is wrong");
                keyword = cursor.ReadKeyword();
            }

            if (keyword != "endobj")
                throw new ParserException("The end of an object is missing");
            return value;
        }

        private PdfObject ReadCompressed(int number, XrefEntry entry)
        {
            var container = GetContainer(entry.Position);
            var index = entry.Index;
            if (index >= container.Numbers.Length || container.Numbers[index] != number)
            {
                // Some producers get the index wrong. The last one counts.
                index = _isLenient ? Array.LastIndexOf(container.Numbers, number) : -1;
                if (index < 0)
                    throw new ParserException("The entry of object " + number + " is wrong");
            }

            var cursor = new TokenReader(container.Data, container.Offsets[index], container.Data.Length, _isLenient);
            _generations[number] = 0;
            PdfObject value;
            try
            {
                value = cursor.ReadValue(0);
            }
            finally
            {
                CountRead(cursor.Position - container.Offsets[index]);
            }

            if (cursor.HasDuplicate)
                _ambiguous.Add(number);
            return value;
        }

        private ObjectStream GetContainer(int number)
        {
            if (_containers.TryGetValue(number, out var known))
                return known;
            if (!_entries.TryGetValue(number, out var entry) || entry.Kind != EntryKind.InUse ||
                !(GetObject(number) is StreamSlice stream) || GetName(stream.Get("Type")) != "ObjStm")
                throw new ParserException("Object stream " + number + " is missing");

            return _containers[number] = ReadContainer(number, stream);
        }

        private ObjectStream ReadContainer(int number, StreamSlice stream)
        {
            var data = Decode(stream);
            var count = ToInt(Resolve(stream.Get("N")));
            var first = ToInt(Resolve(stream.Get("First")));
            if (_isLenient)
                count = Math.Min(count, first / 2);
            if (first > data.Length || count > first)
                throw new ParserException("Object stream " + number + " is damaged");
            var numbers = new int[count];
            var offsets = new int[count];
            var cursor = new TokenReader(data, 0, first);
            for (var i = 0; i < count; i++)
            {
                try
                {
                    numbers[i] = cursor.ReadInteger();
                    offsets[i] = checked(first + cursor.ReadInteger());
                    if (offsets[i] >= data.Length)
                        throw new ParserException("Object stream " + number + " is damaged");
                }
                catch (ParserException) when (_isLenient)
                {
                    // Fewer objects than declared; use those that are there.
                    Array.Resize(ref numbers, i);
                    Array.Resize(ref offsets, i);
                    break;
                }
            }

            return new ObjectStream(data, numbers, offsets);
        }

        private bool LooksLikeObjectStream(int position)
        {
            try
            {
                var cursor = new TokenReader(_data, position, Length);
                ReadHeader(cursor, null, null);
                var value = cursor.ReadValue(0);
                CountRead(cursor.Position - position);
                return value is PdfDictionary dictionary && GetName(dictionary.Get("Type")) == "ObjStm";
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
                if (_data[i] == 'o' && FindHeader(i, out var number, out _, out var position))
                    result[number] = position;
            }

            return _headers = result;
        }

        /// <summary>Checks if a position has the "obj" of an object, and finds the numbers in front of it.</summary>
        private bool FindHeader(int keyword, out int number, out int generation, out int position)
        {
            number = generation = position = 0;
            if (keyword + 2 >= Length || _data[keyword] != 'o' || _data[keyword + 1] != 'b' || _data[keyword + 2] != 'j' ||
                (keyword + 3 < Length && TokenReader.IsLetter(_data[keyword + 3])))
                return false;
            var at = keyword - 1;
            if (!SkipBack(ref at, false))
                return false;
            var last = at;
            if (!SkipBack(ref at, true) || !ReadDigits(at + 1, last, out generation) || !SkipBack(ref at, false))
                return false;
            last = at;
            position = SkipBack(ref at, true) ? at + 1 : 0;
            return position > 0 && ReadDigits(position, last, out number);
        }

        private bool ReadDigits(int first, int last, out int value)
        {
            long result = 0;
            for (var i = first; i <= last && last - first < 10; i++)
                result = result * 10 + _data[i] - '0';
            value = result <= int.MaxValue ? (int)result : 0;
            return last - first < 10 && result <= int.MaxValue;
        }

        private bool SkipBack(ref int position, bool digits)
        {
            var start = position;
            while (position >= 0 && start - position < 32 &&
                   (digits ? _data[position] >= '0' && _data[position] <= '9' : TokenReader.IsSpace(_data[position])))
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
    }
}
