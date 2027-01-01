using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PdfLib.Exception;
using PdfLib.Parser.Objects;
using PdfLib.Security;

namespace PdfLib.Parser
{
    /// <summary>The part that reads damaged files.</summary>
    internal sealed partial class DocumentReader
    {
        private const int HeaderSearchLength = 1024;
        private const int MaxTrailers = 50;
        private const int MaxTrailerLength = 65536;

        private readonly Dictionary<int, int> _generations = new Dictionary<int, int>();
        private readonly Dictionary<int, ParserException> _failures = new Dictionary<int, ParserException>();
        private Dictionary<int, XrefEntry>? _scanned;
        private int _endstreamFrom;
        private int _endstreamAt = -1;

        private readonly string? _password;
        private int _encryptionNumber;

        private DocumentReader(byte[] data, string? password)
        {
            _password = password;
            // Offsets count from the header, which some files have behind other data.
            var header = Find(data, "%PDF-", 0, Math.Min(data.Length, HeaderSearchLength));
            if (header > 0)
            {
                var copy = new byte[data.Length - header];
                Buffer.BlockCopy(data, header, copy, 0, copy.Length);
                data = copy;
            }

            _data = data;
            _isLenient = true;
            Length = data.Length;
            Version = (header < 0 ? null : ReadVersion()) ?? throw ParserException.InvalidHeader();
            Trailer = new PdfDictionary();
            try
            {
                Trailer = ReadSections(FindStartXref());
                StartDecryption();
            }
            catch (System.Exception e) when (IsDamage(e))
            {
                Rebuild(e);
                return;
            }

            if (HasCatalog())
                return;
            var entries = new Dictionary<int, XrefEntry>(_entries);
            var trailer = Trailer;
            var isEncrypted = IsEncrypted;
            var decryptor = Decryptor;
            try
            {
                Rebuild(new ParserException("The document has no catalog"));
            }
            catch (ParserException)
            {
                // Nothing better in the file. Keep what its own trailer says.
                SetEntries(entries);
                Trailer = trailer;
                IsEncrypted = isEncrypted;
                Decryptor = decryptor;
                WasRepaired = false;
            }
        }

        /// <summary>The cross-reference data is wrong, and objects were found by searching the file.</summary>
        public bool WasRepaired { get; private set; }

        /// <summary>Decrypts the objects, or null if they are not encrypted or not to be decrypted.</summary>
        public StandardDecryptor? Decryptor { get; private set; }

        /// <summary>Opens a file that may be damaged or encrypted.</summary>
        /// <param name="data">The file</param>
        /// <param name="password">User or owner password. Without one the empty password is tried.</param>
        public static DocumentReader Open(byte[] data, string? password = null) => new DocumentReader(data, password);

        private void StartDecryption()
        {
            Decryptor = null;
            _encryptionNumber = 0;
            if (!IsEncrypted)
                return;
            var value = Trailer.Get("Encrypt");
            var dictionary = GetDictionary(value) ?? throw new ParserException("The encryption dictionary is missing");
            if (value is PdfReference reference)
                _encryptionNumber = reference.ObjectNumber;
            var id = (Resolve(GetItems(Trailer.Get("ID")).FirstOrDefault()) as PdfString)?.Bytes ?? new byte[0];
            Decryptor = new StandardDecryptor(dictionary, id, _password, Resolve);

            // What was read for this was not decrypted.
            _objects.Clear();
            _containers.Clear();
        }

        private static bool IsDamage(System.Exception e) =>
            e is ParserException || e is OverflowException || e is InvalidDataException;

        private string? ReadVersion()
        {
            var position = 5;
            var end = Math.Min(Length, 16);
            while (position < end && _data[position] >= '0' && _data[position] <= '9')
                position++;
            if (position == 5 || position >= end || _data[position] != '.')
                return null;
            var point = position++;
            while (position < end && _data[position] >= '0' && _data[position] <= '9')
                position++;
            return position == point + 1 ? null : Latin1.GetString(_data, 5, position - 5);
        }

        private bool HasCatalog()
        {
            try
            {
                return GetDictionary(Trailer.Get("Root")) != null;
            }
            catch (ParserException)
            {
                return false;
            }
        }

        private PdfObject? LoadObject(int number, XrefEntry entry)
        {
            if (_loading.Contains(number))
                return null; // The object depends on itself.
            if (_failures.TryGetValue(number, out var failure))
                throw failure;
            if (_loading.Count >= MaxReferenceChain)
                throw new ParserException("Object " + number + " needs too many others");

            _loading.Add(number);
            try
            {
                return _objects[number] = ReadEntryOrSearch(number, entry);
            }
            catch (ParserException e)
            {
                // Inner objects may have failed only because of the outer ones.
                if (_loading.Count == 1)
                    _failures[number] = e;
                throw;
            }
            finally
            {
                _loading.Remove(number);
            }
        }

        private PdfObject? ReadEntryOrSearch(int number, XrefEntry entry)
        {
            ParserException error;
            try
            {
                return ReadEntry(number, entry);
            }
            catch (System.Exception e) when (IsDamage(e))
            {
                error = e as ParserException ?? new ParserException("Object " + number + " is damaged", e);
            }

            var isFound = FindScannedEntry(number, out var scanned);
            if (isFound && !scanned.Matches(entry))
            {
                try
                {
                    var value = ReadEntry(number, scanned);
                    _entries[number] = scanned;
                    WasRepaired = true;
                    return value;
                }
                catch (System.Exception e) when (e is OverflowException || e is InvalidDataException)
                {
                    throw new ParserException("Object " + number + " is damaged", e);
                }
            }

            // If the search did not find the object, the entry leads to something
            // else and the object is missing. All other errors are real.
            if (isFound || entry.Kind == EntryKind.Compressed)
                throw error;
            return null;
        }

        private PdfObject ReadDamagedBody(TokenReader cursor, bool mayLookUp)
        {
            var start = cursor.Position;
            if (cursor.ReadKeyword() == "endobj")
                return PdfNull.Instance;
            cursor.Position = start;
            var value = cursor.ReadValue(0);
            return value is PdfDictionary dictionary && cursor.ReadKeyword() == "stream"
                ? ReadDamagedStream(cursor, dictionary, mayLookUp)
                : value;
        }

        private StreamSlice ReadDamagedStream(TokenReader cursor, PdfDictionary dictionary, bool mayLookUp)
        {
            // Some files have a lone CR or blanks in front of the line end.
            var start = cursor.Position;
            var at = start;
            while (at < Length && at - start < 32 && (_data[at] == ' ' || _data[at] == '\t'))
                at++;
            if (at < Length && (_data[at] == '\r' || _data[at] == '\n'))
                start = at + (_data[at] == '\r' && at + 1 < Length && _data[at + 1] == '\n' ? 2 : 1);

            var end = -1;
            var length = FindLength(dictionary.Get("Length"), mayLookUp);
            if (length >= 0 && length <= Length - start)
            {
                end = start + length;
                while (end < Length && end - start - length < 32 && TokenReader.IsSpace(_data[end]))
                    end++;
                if (!IsAt("endstream", end))
                    end = -1;
            }

            if (end < 0)
            {
                end = FindEndstream(start);
                // The line end before "endstream" is not part of the data.
                length = end - start;
                if (length > 0 && _data[end - 1] == '\n')
                    length--;
                if (length > 0 && length >= end - start - 1 && _data[start + length - 1] == '\r')
                    length--;
            }

            cursor.Position = end + 9;
            return new StreamSlice(dictionary, start, length);
        }

        private int FindLength(PdfObject? length, bool mayLookUp)
        {
            try
            {
                return ToInt(length is PdfReference && mayLookUp ? Resolve(length) : length);
            }
            catch (ParserException)
            {
                return -1;
            }
        }

        private int FindEndstream(int start)
        {
            // Many streams without an end would search the same bytes again and again.
            if (_endstreamAt < 0 || start < _endstreamFrom || start > _endstreamAt)
            {
                var at = Find(_data, "endstream", start, Length);
                _endstreamFrom = start;
                _endstreamAt = at < 0 ? int.MaxValue : at;
            }

            return _endstreamAt == int.MaxValue
                ? throw new ParserException("A stream has no end")
                : _endstreamAt;
        }

        private bool IsAt(string text, int position)
        {
            if (position + text.Length > Length)
                return false;
            for (var i = 0; i < text.Length; i++)
            {
                if (_data[position + i] != text[i])
                    return false;
            }

            return true;
        }

        private static int Find(byte[] data, string text, int from, int end)
        {
            while (from + text.Length <= end)
            {
                var at = Array.IndexOf(data, (byte)text[0], from, end - from - text.Length + 1);
                if (at < 0)
                    return -1;
                var i = 1;
                while (i < text.Length && data[at + i] == text[i])
                    i++;
                if (i == text.Length)
                    return at;
                from = at + 1;
            }

            return -1;
        }

        private int FindLast(string text, int from)
        {
            for (var at = Length - text.Length; at >= from; at--)
            {
                if (IsAt(text, at))
                    return at;
            }

            return -1;
        }

        private void SetEntries(Dictionary<int, XrefEntry> entries)
        {
            _entries.Clear();
            foreach (var item in entries)
                _entries[item.Key] = item.Value;
            _objects.Clear();
            _containers.Clear();
            _failures.Clear();
        }

        /// <summary>Makes new cross-reference data from the objects that are in the file.</summary>
        private void Rebuild(System.Exception cause)
        {
            Decryptor = null;
            SetEntries(new Dictionary<int, XrefEntry>());
            var scan = ScanObjects();
            SetEntries(scan.Entries);
            Trailer = FindTrailer(scan.Trailers);
            IsEncrypted = Trailer.Has("Encrypt");
            WasRepaired = true;
            StartDecryption();
            AddCompressedObjects(scan);
            _scanned = scan.Entries;
            SetEntries(scan.Entries);
            if (!HasCatalog() && !FindCatalog(scan.Ends))
                throw cause as ParserException ?? new ParserException("The file is damaged", cause);
        }

        private bool FindScannedEntry(int number, out XrefEntry entry)
        {
            if (_scanned == null)
            {
                // Reading objects during the search must not start another one.
                _scanned = new Dictionary<int, XrefEntry>();
                var scan = ScanObjects();
                AddCompressedObjects(scan);
                _scanned = scan.Entries;
            }

            return _scanned.TryGetValue(number, out entry);
        }

        private Scan ScanObjects()
        {
            _scanned ??= new Dictionary<int, XrefEntry>();
            var scan = new Scan();
            var trailers = new List<int>();
            var budget = 4L * Length + MaxTrailerLength;
            var current = 0;
            var body = 0;
            var isParsed = false;
            var hasEnd = true;
            for (var i = 0; i < Length; i++)
            {
                switch (_data[i])
                {
                    case (byte)'o':
                        if (!FindHeader(i, out var number, out var generation, out var position))
                            continue;
                        if (current > 0)
                            scan.Ends[current] = position;
                        i += 2;
                        current = 0;
                        if (number < 1 || number > MaxObjectNumber)
                            continue;
                        scan.Entries[number] = new XrefEntry(EntryKind.InUse, position, generation);
                        if (scan.Entries.Count > EntryLimit)
                            throw new ParserException("The file has too many objects");
                        scan.Ends[number] = Length;
                        current = number;
                        body = i + 1;
                        isParsed = false;
                        break;

                    case (byte)'t':
                        if (IsWord("trailer", i))
                            trailers.Add(i + 7);
                        break;

                    case (byte)'s':
                        // A stream: read its dictionary to find out where the data ends. Once per
                        // object, since the keyword may occur in it any number of times.
                        if (current == 0 || isParsed || !hasEnd || budget <= 0 || !IsWord("stream", i))
                            continue;
                        isParsed = true;
                        var cursor = new TokenReader(_data, body, Length, true);
                        PdfDictionary? dictionary = null;
                        try
                        {
                            dictionary = cursor.ReadValue(0) as PdfDictionary;
                        }
                        catch (ParserException)
                        {
                            // Only the objects behind it can be found.
                        }

                        // Objects can overlap, for example with an open string in each.
                        budget -= cursor.Position - body;
                        if (dictionary == null || cursor.ReadKeyword() != "stream")
                            continue;
                        try
                        {
                            ReadDamagedStream(cursor, dictionary, true);
                        }
                        catch (ParserException)
                        {
                            hasEnd = false;
                            continue;
                        }

                        var type = (dictionary.Get("Type") as PdfName)?.Value;
                        if (type == "ObjStm")
                            scan.ObjectStreams.Add(new KeyValuePair<int, XrefEntry>(current, scan.Entries[current]));
                        else if (type == "XRef")
                            scan.Trailers[body] = dictionary;
                        i = cursor.Position - 1;
                        scan.Ends[current] = cursor.Position;
                        current = 0;
                        break;
                }
            }

            foreach (var offset in trailers.Skip(trailers.Count - MaxTrailers))
            {
                if (ReadPart(offset, offset + MaxTrailerLength) is { } trailer)
                    scan.Trailers[offset] = trailer;
            }

            return scan;
        }

        private bool IsWord(string word, int position)
        {
            return IsAt(word, position) && (position == 0 || !TokenReader.IsLetter(_data[position - 1])) &&
                   (position + word.Length >= Length || !TokenReader.IsLetter(_data[position + word.Length]));
        }

        private PdfDictionary? ReadPart(int start, int end)
        {
            try
            {
                return new TokenReader(_data, start, Math.Min(end, Length), true).ReadValue(0) as PdfDictionary;
            }
            catch (ParserException)
            {
                return null;
            }
        }

        private void AddCompressedObjects(Scan scan)
        {
            var plain = new Dictionary<int, XrefEntry>(scan.Entries);
            foreach (var item in scan.ObjectStreams)
            {
                // Ignore streams that were replaced later in the file.
                if (!plain[item.Key].Matches(item.Value))
                    continue;

                int[] numbers;
                try
                {
                    numbers = ReadIndirect(item.Key, item.Value) is StreamSlice stream
                        ? ReadContainer(item.Key, stream).Numbers
                        : new int[0];
                }
                catch (System.Exception e) when (IsDamage(e) || e is NotSupportedException)
                {
                    continue;
                }

                for (var i = 0; i < numbers.Length; i++)
                {
                    var known = -1;
                    if (scan.Entries.TryGetValue(numbers[i], out var entry))
                        known = entry.Kind == EntryKind.Compressed ? plain[entry.Position].Position : entry.Position;
                    if (numbers[i] > 0 && known <= item.Value.Position && scan.Entries.Count < EntryLimit)
                        scan.Entries[numbers[i]] = new XrefEntry(EntryKind.Compressed, item.Key, i);
                }
            }
        }

        private PdfDictionary FindTrailer(SortedDictionary<int, PdfDictionary> trailers)
        {
            var result = new PdfDictionary();
            result.Set("Size", PdfNumber.Int(_entries.Count == 0 ? 1 : _entries.Keys.Max() + 1));
            foreach (var key in new[] { "Root", "Info", "ID", "Encrypt" })
            {
                foreach (var trailer in trailers.Values.Reverse())
                {
                    if (trailer.Get(key) is { } value && (key != "Root" || value is PdfReference))
                    {
                        result.Set(key, value);
                        break;
                    }
                }
            }

            return result;
        }

        private bool FindCatalog(Dictionary<int, int> ends)
        {
            foreach (var item in _entries.OrderByDescending(x => x.Value.Kind).ThenByDescending(x => x.Value.Position).ToList())
            {
                if (item.Value.Kind == EntryKind.InUse)
                {
                    // Look only at the object itself. Damaged ones have no end, and
                    // reading the rest of the file for each of them takes too long.
                    var start = Find(_data, "obj", item.Value.Position, Length);
                    var end = ends.TryGetValue(item.Key, out var limit) ? limit : 0;
                    if ((ReadPart(start + 3, end)?.Get("Type") as PdfName)?.Value != "Catalog")
                        continue;
                }

                try
                {
                    if (!(GetObject(item.Key) is PdfDictionary dictionary) || dictionary is StreamSlice ||
                        GetName(dictionary.Get("Type")) != "Catalog")
                        continue;
                }
                catch (ParserException)
                {
                    continue;
                }

                var generation = item.Value.Kind == EntryKind.Compressed ? 0 : item.Value.Index;
                Trailer.Set("Root", new PdfReference(item.Key, generation));
                return true;
            }

            return false;
        }

        private sealed class Scan
        {
            public Dictionary<int, XrefEntry> Entries { get; } = new Dictionary<int, XrefEntry>();

            /// <summary>Where the objects end at the latest.</summary>
            public Dictionary<int, int> Ends { get; } = new Dictionary<int, int>();

            public List<KeyValuePair<int, XrefEntry>> ObjectStreams { get; } = new List<KeyValuePair<int, XrefEntry>>();

            /// <summary>Trailers by offset.</summary>
            public SortedDictionary<int, PdfDictionary> Trailers { get; } = new SortedDictionary<int, PdfDictionary>();
        }
    }
}
