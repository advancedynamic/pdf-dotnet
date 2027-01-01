#if !NO_BOUNCYCASTLE
using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Parser.Objects;

namespace PdfLib.Security.Validation
{
    /// <summary>
    /// Finds out what was appended to a file after it had been signed.
    /// Two kinds of changes are recognized: data that is added to the document security store, and
    /// further signatures with their form fields. Programs update the modification date and the
    /// metadata along with them. Whatever cannot be shown to be one of these counts as a change.
    /// </summary>
    internal sealed class RevisionComparer
    {
        private const int MaxObjects = 200000;
        private const int MaxDepth = 200;
        private const int BytesPerObject = 200;

        /// <summary>Entries a new signature field may have. Actions and optional content are left out.</summary>
        private static readonly HashSet<string> FieldKeys = new HashSet<string>
        {
            "Type", "Subtype", "FT", "T", "TU", "TM", "Ff", "V", "Lock", "SV", "DA", "Q", "Rect", "P", "F", "AP",
            "NM", "M", "MK", "BS", "Border", "C",
        };

        /// <summary>Entries a form may have that was made for a signature.</summary>
        private static readonly HashSet<string> FormKeys = new HashSet<string> { "Fields", "SigFlags", "DA", "DR" };

        private readonly byte[] _data;
        private readonly RevisionReader _current;
        private readonly Func<PdfReference, bool> _isIntact;
        private readonly Dictionary<int, SignatureChanges> _results = new Dictionary<int, SignatureChanges>();
        private long _budget;
        private bool? _isCurrentSound;

        /// <param name="data">The complete file.</param>
        /// <param name="current">Reader of the complete file.</param>
        /// <param name="isIntact">Tells if the signature value with this reference has been verified.</param>
        /// <param name="budget">Work for all revisions together, in objects read.</param>
        public RevisionComparer(byte[] data, RevisionReader current, Func<PdfReference, bool> isIntact, long budget = 5000000)
        {
            _data = data;
            _current = current;
            _isIntact = isIntact;
            _budget = budget;
        }

        /// <summary>A result is "Other" only because the document is too large to compare.</summary>
        public bool IsIncomplete { get; private set; }

        public SignatureChanges Compare(int signedLength)
        {
            if (signedLength == _data.Length)
                return SignatureChanges.None;
            if (_results.TryGetValue(signedLength, out var known))
                return known;

            SignatureChanges result;
            try
            {
                result = new Comparison(this, new RevisionReader(_data, signedLength), signedLength).Classify();
            }
            catch (System.Exception)
            {
                // Files can be damaged in many ways. None of them is harmless.
                result = SignatureChanges.Other;
            }

            return _results[signedLength] = result;
        }

        private sealed class Comparison
        {
            private readonly RevisionComparer _owner;
            private readonly RevisionReader _old;
            private readonly RevisionReader _new;
            private readonly int _signedLength;
            private readonly HashSet<int> _added = new HashSet<int>();
            private readonly HashSet<int> _changed = new HashSet<int>();
            private readonly HashSet<int> _changedStores = new HashSet<int>();
            private readonly HashSet<int> _metadata = new HashSet<int>();
            private readonly HashSet<int> _reachable = new HashSet<int>();
            private readonly Dictionary<int, FieldNode> _fields = new Dictionary<int, FieldNode>();

            public Comparison(RevisionComparer owner, RevisionReader old, int signedLength)
            {
                _owner = owner;
                _old = old;
                _new = owner._current;
                _signedLength = signedLength;
            }

            public SignatureChanges Classify()
            {
                if (!(_old.Trailer.Get("Root") is PdfReference root) || !IsSame(root, _new.Trailer.Get("Root")) ||
                    !IsSame(_old.Trailer.Get("Info"), _new.Trailer.Get("Info")) ||
                    _new.IsEncrypted || _new.HasAmbiguousTrailer || _new.LastHybridSection >= _signedLength ||
                    _new.Entries.Count > MaxObjects || !FindChanges(root.ObjectNumber))
                    return SignatureChanges.Other;

                // From here on all objects are read, which takes time for each revision.
                if (_owner._budget <= 0)
                {
                    _owner.IsIncomplete = true;
                    return SignatureChanges.Other;
                }

                _owner._budget -= _new.Entries.Count + _signedLength / BytesPerObject;
                _owner._isCurrentSound ??= _new.FindWrongEntry() == null && _new.HasCleanEnd;
                if (_owner._isCurrentSound != true || _old.FindWrongEntry() != null || _new.HasConflictingObjects(_signedLength))
                    return SignatureChanges.Other;

                var store = _new.GetCatalog().Get("DSS");
                if (!FindNewSignatures() || !FindMetadata())
                    return SignatureChanges.Other;
                _changed.ExceptWith(_metadata);
                if (_fields.Count == 0 && (_changed.Count > 0 || store == null))
                    return SignatureChanges.Other;

                var ignored = _fields.Count == 0 ? new[] { "DSS", "Metadata" } : new[] { "DSS", "Metadata", "AcroForm" };
                if (!IsSameWithout(_old.GetCatalog(), _new.GetCatalog(), ignored))
                    return SignatureChanges.Other;

                _reachable.UnionWith(_metadata);
                if (store != null)
                    Collect(store);
                if (_fields.Count > 0)
                {
                    if (!IsFormExtended())
                        return SignatureChanges.Other;
                    foreach (var number in _changed)
                    {
                        if (!IsChangedForSignature(number))
                            return SignatureChanges.Other;
                    }

                    CollectSignatures();
                }

                foreach (var number in _added)
                {
                    var type = _new.GetObject(number) is RevisionStream stream ? _new.GetName(stream.Get("Type")) : null;
                    if (!_reachable.Contains(number) && type != "XRef" && type != "ObjStm")
                        return SignatureChanges.Other;
                }

                var touched = new HashSet<int>(_added.Concat(_changed).Concat(_changedStores).Concat(_metadata))
                {
                    root.ObjectNumber,
                };
                if (touched.Any(_new.IsAmbiguous) || !HasSameObjects(touched) || RefersToNewObjects(root.ObjectNumber))
                    return SignatureChanges.Other;

                return _fields.Count == 0 ? SignatureChanges.ValidationData : SignatureChanges.Signatures;
            }

            /// <summary>Sorts the cross-reference entries that differ.</summary>
            private bool FindChanges(int root)
            {
                foreach (var item in _new.Entries)
                {
                    var hasOld = _old.Entries.TryGetValue(item.Key, out var before);
                    var isNew = !hasOld || before.Kind == EntryKind.Free;
                    if (item.Value.Kind == EntryKind.Free)
                    {
                        if (!isNew)
                            return false;
                    }
                    else if (isNew)
                    {
                        _added.Add(item.Key);
                    }
                    else if (!before.Matches(item.Value))
                    {
                        if (IsStore(item.Key))
                            _changedStores.Add(item.Key);
                        else if (item.Key != root)
                            _changed.Add(item.Key);
                    }
                }

                return _old.Entries.Keys.All(_new.Entries.ContainsKey);
            }

            /// <summary>Finds the fields that were signed after the signed revision.</summary>
            /// <returns>False if one of them is not just a signature.</returns>
            private bool FindNewSignatures()
            {
                var oldFields = new Dictionary<int, FieldNode>();
                foreach (var field in SignedForm.GetFields(_old))
                {
                    if (field.Reference != null)
                        oldFields[field.Reference.ObjectNumber] = field;
                }

                foreach (var field in SignedForm.GetFields(_new))
                {
                    if (!field.IsSignature || !(field.Dictionary.Get("V") is PdfReference value) || !_added.Contains(value.ObjectNumber))
                        continue;
                    if (field.Reference == null || !_owner._isIntact(value) || !HasSimpleAppearance(field.Widget))
                        return false;

                    var number = field.Reference.ObjectNumber;
                    if (oldFields.TryGetValue(number, out var previous))
                    {
                        if (!previous.IsSignature || _old.Resolve(previous.Dictionary.Get("V")) != null)
                            return false;
                    }
                    else if (!_added.Contains(number) || !field.Dictionary.Keys.All(FieldKeys.Contains) ||
                             (field.Dictionary.Has("Subtype") && _new.GetName(field.Dictionary.Get("Subtype")) != "Widget"))
                    {
                        return false;
                    }

                    _fields[number] = field;
                }

                return true;
            }

            /// <summary>Finds the objects with the date of the last change and with the same metadata as before.</summary>
            /// <returns>False if the metadata says something new about the document.</returns>
            private bool FindMetadata()
            {
                if (_old.Trailer.Get("Info") is PdfReference info && _changed.Contains(info.ObjectNumber))
                {
                    var before = _old.GetDictionary(info);
                    var after = _new.GetDictionary(info);
                    if (before == null || after == null || !IsSameWithout(before, after, "ModDate", "CreationDate") ||
                        NormalizeDate(_old.GetText(before.Get("CreationDate"))) != NormalizeDate(_new.GetText(after.Get("CreationDate"))) ||
                        (after.Has("ModDate") && _new.GetText(after.Get("ModDate")) == null))
                        return false;
                    _metadata.Add(info.ObjectNumber);
                }

                var previous = _old.GetCatalog().Get("Metadata");
                var current = _new.GetCatalog().Get("Metadata");
                var isSame = IsSame(previous, current);
                var number = (current as PdfReference)?.ObjectNumber ?? 0;
                if (isSame && !_changed.Contains(number))
                    return true;
                if (!(_new.Resolve(current) is RevisionStream stream) || _new.GetName(stream.Get("Type")) != "Metadata" ||
                    (!isSame && !_added.Contains(number)))
                    return false;

                var texts = _new.GetDictionary(_new.Trailer.Get("Info"));
                if (!XmpComparer.IsUpdate(_old.Resolve(previous) is RevisionStream old ? _old.Decode(old) : null,
                        _new.Decode(stream), key => _new.GetText(texts?.Get(key))))
                    return false;
                _metadata.Add(number);
                return true;
            }

            /// <summary>Writes the time zone of a date in one way if it is UTC.</summary>
            private static string NormalizeDate(string? date)
            {
                return System.Text.RegularExpressions.Regex.Replace(date ?? "", @"(?:Z(?:00'?(?:00'?)?)?|[+-]00'?(?:00'?)?)\z", "Z");
            }

            /// <summary>Checks that the form is the same as before, except for new signature fields at its end.</summary>
            private bool IsFormExtended()
            {
                var before = _old.GetDictionary(_old.GetCatalog().Get("AcroForm"));
                var after = _new.GetDictionary(_new.GetCatalog().Get("AcroForm"));
                if (after == null)
                    return false;
                var isSame = before == null
                    ? after.Keys.All(FormKeys.Contains)
                    : IsSameWithout(before, after, "Fields", "SigFlags");
                return isSame && IsListExtended(_old.GetItems(before?.Get("Fields")), _new.GetItems(after.Get("Fields")));
            }

            /// <summary>Checks if the new version of an object differs only by what a signature needs.</summary>
            private bool IsChangedForSignature(int number)
            {
                // IsFormExtended() looked at the form in use, which has to be this one.
                if (_old.GetCatalog().Get("AcroForm") is PdfReference form && form.ObjectNumber == number)
                    return IsSame(form, _new.GetCatalog().Get("AcroForm"));

                var oldValue = _old.GetObject(number);
                var newValue = _new.GetObject(number);
                if (oldValue is PdfArray oldList && newValue is PdfArray newList)
                    return IsListExtended(oldList.ToList(), newList.ToList());
                if (!(oldValue is PdfDictionary before) || !(newValue is PdfDictionary after) ||
                    before is RevisionStream || after is RevisionStream)
                    return false;

                if (_fields.ContainsKey(number))
                    return IsSameWithout(before, after, "V", "AP");
                if (_fields.Values.Any(field => field.WidgetReference?.ObjectNumber == number))
                    return IsSameWithout(before, after, "AP");

                // What remains is a page that shows the signature.
                var list = after.Get("Annots");
                if (list is PdfReference reference)
                    _reachable.Add(reference.ObjectNumber);
                return IsSameWithout(before, after, "Annots") &&
                       IsListExtended(_old.GetItems(before.Get("Annots")), _new.GetItems(list));
            }

            /// <summary>Checks if a list only got references to signature fields at its end.</summary>
            private bool IsListExtended(IReadOnlyList<PdfObject> before, IReadOnlyList<PdfObject> after)
            {
                if (after.Count < before.Count)
                    return false;
                for (var i = 0; i < after.Count; i++)
                {
                    if (i < before.Count
                            ? !IsSame(before[i], after[i])
                            : !(after[i] is PdfReference reference) || !IsNewField(reference.ObjectNumber))
                        return false;
                }

                return true;
            }

            private bool IsNewField(int number) => _fields.ContainsKey(number);

            /// <summary>Checks that a widget looks the same whatever the mouse pointer does.</summary>
            private bool HasSimpleAppearance(PdfDictionary widget)
            {
                var appearance = _new.GetDictionary(widget.Get("AP"));
                return appearance == null || appearance.Keys.All(key => key == "N");
            }

            /// <summary>Collects all objects that belong to new signatures.</summary>
            private void CollectSignatures()
            {
                var form = _new.GetCatalog().Get("AcroForm");
                var dictionary = _new.GetDictionary(form);
                foreach (var item in new[] { form, dictionary?.Get("Fields") })
                {
                    if (item is PdfReference reference)
                        _reachable.Add(reference.ObjectNumber);
                }

                if (dictionary?.Get("DR") is { } resources)
                    Collect(resources);
                foreach (var field in _fields)
                {
                    _reachable.Add(field.Key);
                    Collect(Without(field.Value.Dictionary, "P"));
                    Collect(Without(field.Value.Widget, "P"));
                }
            }

            /// <summary>
            /// Checks that the other objects did not change, whatever their entries say.
            /// An object at the end of the signed part could go on in the appended part.
            /// </summary>
            private bool HasSameObjects(HashSet<int> touched)
            {
                return _old.Entries.Where(entry => entry.Value.Kind != EntryKind.Free && !touched.Contains(entry.Key))
                    .All(entry => IsSame(_old.GetObject(entry.Key), _new.GetObject(entry.Key)));
            }

            /// <summary>Checks if an object is the document security store or its VRI dictionary.</summary>
            private bool IsStore(int number)
            {
                var store = _old.GetCatalog().Get("DSS");
                return (store is PdfReference reference && reference.ObjectNumber == number) ||
                       (_old.GetDictionary(store)?.Get("VRI") is PdfReference related && related.ObjectNumber == number);
            }

            /// <summary>
            /// Checks if the signed part refers to objects that were added or changed later, other than
            /// through the document security store. That would bring new content into the signed part.
            /// </summary>
            private bool RefersToNewObjects(int root)
            {
                foreach (var entry in _old.Entries)
                {
                    var value = _old.GetObject(entry.Key);
                    if (value is PdfDictionary dictionary && !(value is RevisionStream))
                    {
                        if (entry.Key == root)
                            value = Without(dictionary, "DSS");
                        else if (IsStore(entry.Key))
                            value = Without(dictionary, "VRI");
                    }

                    if (value != null && GetReferences(value).Any(number => _added.Contains(number) || _changedStores.Contains(number)))
                        return true;
                }

                return false;
            }

            private bool IsSame(PdfObject? before, PdfObject? after) => _old.IsSame(before, _new, after);

            private bool IsSameWithout(PdfDictionary before, PdfDictionary after, params string[] keys) =>
                IsSame(Without(before, keys), Without(after, keys));

            private static PdfDictionary Without(PdfDictionary dictionary, params string[] keys)
            {
                var copy = new PdfDictionary();
                foreach (var entry in dictionary)
                {
                    if (!keys.Contains(entry.Key))
                        copy.Set(entry.Key, entry.Value);
                }

                return copy;
            }

            /// <summary>Collects the numbers of all objects that can be reached.</summary>
            private void Collect(PdfObject start)
            {
                var queue = new Stack<PdfObject>();
                queue.Push(start);
                while (queue.Count > 0)
                {
                    foreach (var number in GetReferences(queue.Pop()))
                    {
                        if (_reachable.Add(number) && _new.GetObject(number) is { } target)
                            queue.Push(target);
                    }
                }
            }

            /// <summary>Gets the numbers of the references in a value without following them.</summary>
            private static IEnumerable<int> GetReferences(PdfObject value)
            {
                var stack = new Stack<(PdfObject Value, int Depth)>();
                stack.Push((value, 0));
                while (stack.Count > 0)
                {
                    var (item, depth) = stack.Pop();
                    if (depth > MaxDepth)
                        throw new InvalidOperationException("Objects are nested too deeply");
                    if (item is PdfReference reference)
                        yield return reference.ObjectNumber;
                    var children = item is PdfDictionary dictionary ? dictionary.Values : item as IEnumerable<PdfObject>;
                    foreach (var child in children ?? Enumerable.Empty<PdfObject>())
                        stack.Push((child, depth + 1));
                }
            }
        }
    }
}
#endif
