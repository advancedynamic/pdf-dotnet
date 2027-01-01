using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PdfLib.Exception;
using PdfLib.Extraction;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Archive
{
    /// <summary>
    /// Checks a finished document for everything that PDF/A forbids and that can get into it with the methods of this library.
    /// It looks at the objects to be written, so it also covers raw content streams. Where a feature would need checks of its
    /// own, such as further colour spaces, it is refused. This is no replacement for a validator: the font programs themselves,
    /// for example, are not examined.
    /// </summary>
    internal sealed class PdfAChecker
    {
        private const double MaxReal = 3.403e38;
        private const int MaxStringLength = 32767;
        private const int MaxNameLength = 127;
        private const int MaxStateNesting = 28;
        private const int MaxNesting = 100;

        private static readonly HashSet<string> Operators = new HashSet<string>((
            "b B b* B* BDC BMC BT BX c cm CS cs d d0 d1 Do DP EMC ET EX f F f* G g gs h i j J k K l m M MP n q Q re RG rg ri " +
            "s S SC sc SCN scn sh T* Tc Td TD Tf Tj TJ TL Tm Tr Ts Tw Tz v w W W* y ' \"").Split(' '), StringComparer.Ordinal);

        private static readonly HashSet<string> Intents = new HashSet<string>
        {
            "RelativeColorimetric", "AbsoluteColorimetric", "Perceptual", "Saturation",
        };

        private static readonly HashSet<string> BlendModes = new HashSet<string>
        {
            "Normal", "Compatible", "Multiply", "Screen", "Overlay", "Darken", "Lighten", "ColorDodge", "ColorBurn", "HardLight",
            "SoftLight", "Difference", "Exclusion", "Hue", "Saturation", "Color", "Luminosity",
        };

        private static readonly HashSet<string> ColorSpaces = new HashSet<string>
        {
            "DeviceGray", "DeviceRGB", "CalGray", "CalRGB", "Lab", "Indexed", "Pattern",
        };

        /// <summary>Resource category of the name operand, by operator.</summary>
        private static readonly Dictionary<string, string> ResourceOperators = new Dictionary<string, string>
        {
            ["Tf"] = "Font", ["Do"] = "XObject", ["gs"] = "ExtGState", ["sh"] = "Shading", ["cs"] = "ColorSpace",
            ["CS"] = "ColorSpace",
        };

        private readonly PdfWriter _writer;
        private readonly StreamDecoder _decoder;

        // Resources that have been checked, by number or, if they have none, by identity.
        private readonly HashSet<int> _checkedNumbers = new HashSet<int>();
        private readonly HashSet<PdfObject> _checkedObjects = new HashSet<PdfObject>(SameObject.Instance);

        public PdfAChecker(PdfWriter writer)
        {
            _writer = writer;
            _decoder = new StreamDecoder(Resolve, isStrict: true);
        }

        /// <exception cref="PdfAException">If the document would not conform.</exception>
        public void Check()
        {
            if (_writer.Encryption != null)
                throw new PdfAException("PDF/A documents cannot be encrypted");
            var version = _writer.Version;
            if (version.Length != 3 || !version.StartsWith("1.", StringComparison.Ordinal) || version[2] < '0' || version[2] > '7')
                throw new PdfAException("PDF/A-2 and PDF/A-3 need a PDF version from 1.0 to 1.7");

            for (var number = 1; number <= _writer.ObjectCount; number++)
            {
                var value = _writer.GetObject(new PdfReference(number));
                if (value == null)
                    continue;
                CheckLimits(value, 0);
                if (value is PdfStream stream)
                    CheckStream(stream);
                else if (value is PdfDictionary dictionary && GetName(dictionary, "Type") == "Page")
                    CheckPage(dictionary);
            }
        }

        private static void CheckLimits(PdfObject value, int depth)
        {
            if (depth > MaxNesting)
                throw CreateNestingException();

            switch (value)
            {
                case PdfDictionary dictionary:
                    foreach (var entry in dictionary)
                    {
                        CheckName(entry.Key);
                        CheckLimits(entry.Value, depth + 1);
                    }
                    break;
                case PdfArray array:
                    foreach (var item in array)
                        CheckLimits(item, depth + 1);
                    break;
                case PdfName name:
                    CheckName(name.Value);
                    break;
                case PdfString text:
                    CheckString(text);
                    break;
                case PdfNumber number:
                    CheckNumber(number.Value, number.IsInteger);
                    break;
            }
        }

        private static void CheckName(string name)
        {
            if (name.Length > MaxNameLength)
                throw new PdfAException("PDF/A limits names to " + MaxNameLength + " bytes");
            try
            {
                // Each character of a name stands for one byte.
                if (name.Any(c => c > 0xFF))
                    throw new PdfAException("PDF/A needs names in UTF-8");
                new UTF8Encoding(false, true).GetCharCount(name.Select(c => (byte)c).ToArray());
            }
            catch (DecoderFallbackException exception)
            {
                throw new PdfAException("PDF/A needs names in UTF-8", exception);
            }
        }

        private static void CheckString(PdfString text)
        {
            if (text.Bytes.Length > MaxStringLength)
                throw new PdfAException("PDF/A limits strings to " + MaxStringLength + " bytes");
        }

        private static void CheckNumber(double number, bool isInteger)
        {
            // Written so that NaN is refused as well.
            if (!(Math.Abs(number) <= (isInteger ? int.MaxValue : MaxReal)))
                throw new PdfAException("Number is too large for PDF/A");
        }

        private void CheckStream(PdfStream stream)
        {
            if (stream.Has("F") || stream.Has("FFilter") || stream.Has("FDecodeParms"))
                throw new PdfAException("PDF/A does not allow streams in external files");
            foreach (var filter in GetFilters(stream))
            {
                if (filter == "LZWDecode" || filter == "Crypt")
                    throw new PdfAException("PDF/A does not allow the filter " + filter);
            }
        }

        private IEnumerable<string?> GetFilters(PdfStream stream)
        {
            var filter = Resolve(stream.Get("Filter"));
            return (filter is PdfArray list ? list.Select(Resolve) : new[] { filter }).Select(item => (item as PdfName)?.Value);
        }

        private void CheckPage(PdfDictionary page)
        {
            foreach (var name in new[] { "MediaBox", "CropBox", "BleedBox", "TrimBox", "ArtBox" })
            {
                if (!(Resolve(page.Get(name)) is PdfArray box))
                    continue;
                var numbers = box.Select(item => (Resolve(item) as PdfNumber)?.Value ?? 0).Concat(new double[4]).ToArray();
                var width = Math.Abs(numbers[2] - numbers[0]);
                var height = Math.Abs(numbers[3] - numbers[1]);
                if (!(Math.Min(width, height) >= 3 && Math.Max(width, height) <= 14400))
                    throw new PdfAException("PDF/A needs a " + name + " of 3 to 14400 units on each side");
            }

            var contents = Resolve(page.Get("Contents"));
            using var data = new MemoryStream();
            foreach (var stream in (contents is PdfArray parts ? parts.Select(Resolve) : new[] { contents }).OfType<PdfStream>())
            {
                var part = Decode(stream);
                data.Write(part, 0, part.Length);
                data.WriteByte((byte)'\n');
            }

            CheckContent(data.ToArray(), GetDictionary(page, "Resources") ?? new PdfDictionary(), 0);
        }

        private byte[] Decode(PdfStream stream)
        {
            try
            {
                return _decoder.Decode(stream, stream.RawData);
            }
            catch (System.Exception exception) when (IsDecodingProblem(exception))
            {
                throw new PdfAException("A content stream cannot be decoded", exception);
            }
        }

        private static bool IsDecodingProblem(System.Exception exception) =>
            exception is ParserException || exception is NotSupportedException || exception is InvalidDataException;

        private void CheckContent(byte[] data, PdfDictionary resources, int depth)
        {
            if (depth > MaxNesting)
                throw CreateNestingException();
            CheckResources(resources, depth);

            try
            {
                CheckOperators(new ContentTokenizer(data), resources);
            }
            catch (System.Exception exception) when (IsDecodingProblem(exception))
            {
                throw new PdfAException("A content stream cannot be read", exception);
            }
        }

        private void CheckOperators(ContentTokenizer tokenizer, PdfDictionary resources)
        {
            var fonts = new Stack<(string Name, PdfDictionary Dictionary)?>();
            (string Name, PdfDictionary Dictionary)? font = null;
            while (tokenizer.Next() is { } op)
            {
                if (op == "BI")
                    throw new PdfAException("Inline images are not supported in PDF/A; use Page.DrawImage()");
                if (!Operators.Contains(op))
                    throw new PdfAException("Page content has an unknown operator: " + op.Substring(0, Math.Min(20, op.Length)));

                if (tokenizer.HasMalformedNumbers)
                    throw new PdfAException("Page content has a malformed number");

                var operands = tokenizer.Operands;
                foreach (var operand in operands)
                    CheckOperand(operand);
                var last = operands.Count > 0 ? operands[operands.Count - 1] : null;
                if (ResourceOperators.TryGetValue(op, out var category))
                {
                    var name = (op == "Tf" ? operands.FirstOrDefault() : last) as PdfName;
                    var resource = FindResource(resources, category, name?.Value ?? "");
                    if (op == "Tf")
                        font = ObjectResolver.AsDictionary(resource) is { } dictionary ? (name!.Value, dictionary) : null;
                }

                switch (op)
                {
                    case "q":
                        if (fonts.Count >= MaxStateNesting)
                            throw new PdfAException("PDF/A limits q operators to " + MaxStateNesting + " levels");
                        fonts.Push(font);
                        break;
                    case "Q":
                        font = fonts.Count > 0 ? fonts.Pop() : null;
                        break;
                    case "k":
                    case "K":
                        throw CreateCmykException();
                    case "ri":
                        if (!(last is PdfName intent) || !Intents.Contains(intent.Value))
                            throw new PdfAException("Page content has an unknown rendering intent");
                        break;
                    case "Tj":
                    case "'":
                    case "\"":
                        CheckText(new[] { last }, font);
                        break;
                    case "TJ":
                        CheckText(last as List<object?> ?? new List<object?>(), font);
                        break;
                }
            }
        }

        private static void CheckOperand(object? operand)
        {
            switch (operand)
            {
                case List<object?> items:
                    foreach (var item in items)
                        CheckOperand(item);
                    break;
                case Dictionary<string, object?> entries:
                    foreach (var entry in entries)
                    {
                        CheckName(entry.Key);
                        CheckOperand(entry.Value);
                    }
                    break;
                case long number:
                    CheckNumber(number, true);
                    break;
                case double number:
                    CheckNumber(number, false);
                    break;
                case PdfName name:
                    CheckName(name.Value);
                    break;
                case PdfString text:
                    CheckString(text);
                    break;
            }
        }

        /// <summary>Finds the resource that an operator refers to.</summary>
        private PdfObject? FindResource(PdfDictionary resources, string category, string name)
        {
            if (category == "ColorSpace")
            {
                if (name == "DeviceCMYK")
                    throw CreateCmykException();
                if (name == "DeviceGray" || name == "DeviceRGB" || name == "Pattern")
                    return null;
            }

            return Resolve(GetDictionary(resources, category)?.Get(name))
                ?? throw new PdfAException("Page content uses a resource that is not defined: " + category + " " + name);
        }

        private void CheckText(IEnumerable<object?> items, (string Name, PdfDictionary Dictionary)? font)
        {
            if (!(font is var (name, dictionary)))
                throw new PdfAException("Page content shows text without a font");
            if (GetName(dictionary, "Subtype") != "Type0")
                return;

            foreach (var text in items.OfType<PdfString>())
            {
                for (var i = 0; i + 1 < text.Bytes.Length; i += 2)
                {
                    if (text.Bytes[i] == 0 && text.Bytes[i + 1] == 0)
                        throw new PdfAException("Text contains a character that is missing from its font (" +
                            DescribeFont(dictionary, name) + ")");
                }
            }
        }

        private void CheckResources(PdfDictionary resources, int depth)
        {
            void CheckAll(string category, Action<PdfObject, string> check)
            {
                foreach (var entry in GetDictionary(resources, category) ?? new PdfDictionary())
                {
                    // Checked once, which also ends at resources that contain themselves.
                    if (IsNew(entry.Value) && Resolve(entry.Value) is { } value)
                        check(value, entry.Key);
                }
            }

            CheckAll("Font", CheckFont);
            CheckAll("XObject", (value, name) => CheckXObject(value, depth));
            CheckAll("ExtGState", (value, name) => CheckGraphicsState(value, depth));
            CheckAll("ColorSpace", (value, name) => CheckColorSpace(value, depth));
            CheckAll("Shading", (value, name) => CheckShading(value, depth));
            CheckAll("Pattern", (value, name) => CheckPattern(value, depth));
        }

        /// <summary>Checks if a resource is seen for the first time.</summary>
        private bool IsNew(PdfObject value) =>
            value is PdfReference reference ? _checkedNumbers.Add(reference.ObjectNumber) : _checkedObjects.Add(value);

        private void CheckFont(PdfObject value, string name)
        {
            var font = ObjectResolver.AsDictionary(value);
            var subtype = font == null ? null : GetName(font, "Subtype");
            if (font == null || !(subtype == "Type0" || subtype == "Type1" || subtype == "MMType1" || subtype == "TrueType"))
                throw new PdfAException("Font " + name + " has a type that is not supported in PDF/A");

            var described = font;
            if (subtype == "Type0")
            {
                if (GetName(font, "Encoding") != "Identity-H")
                    throw new PdfAException("Font " + name + " has an encoding that is not supported in PDF/A");
                described = ObjectResolver.AsDictionary(Resolve((Resolve(font.Get("DescendantFonts")) as PdfArray)?.FirstOrDefault()));
            }

            var descriptor = described == null ? null : GetDictionary(described, "FontDescriptor");
            if (descriptor != null && new[] { "FontFile", "FontFile2", "FontFile3" }.Any(key => Resolve(descriptor.Get(key)) is PdfStream))
                return;

            throw new PdfAException("Font " + DescribeFont(font, name) + " is not embedded, which PDF/A requires. " +
                "Load a font with FontFactory.FromFile() and use it for all text");
        }

        private string DescribeFont(PdfDictionary font, string name) => GetName(font, "BaseFont") ?? name;

        private void CheckXObject(PdfObject value, int depth)
        {
            var subtype = value is PdfStream ? GetName((PdfStream)value, "Subtype") : null;
            if (!(value is PdfStream stream) || !(subtype == "Image" || subtype == "Form"))
                throw new PdfAException("XObject has a type that PDF/A does not allow");
            foreach (var key in new[] { "OPI", "Alternates", "PS", "Subtype2", "Ref" })
            {
                if (stream.Has(key))
                    throw new PdfAException("PDF/A does not allow the entry " + key + " in an XObject");
            }

            if (subtype == "Form")
            {
                if (GetDictionary(stream, "Group") is { } group && Resolve(group.Get("CS")) is { } groupSpace)
                    CheckColorSpace(groupSpace, depth);
                CheckContent(Decode(stream), GetDictionary(stream, "Resources") ?? new PdfDictionary(), depth + 1);
                return;
            }

            if (Resolve(stream.Get("Interpolate")) is PdfBoolean { Value: true })
                throw new PdfAException("PDF/A does not allow interpolated images");
            if (GetFilters(stream).Contains("JPXDecode"))
                throw new PdfAException("JPEG 2000 images are not supported in PDF/A");
            if (Resolve(stream.Get("ColorSpace")) is { } space)
                CheckColorSpace(space, depth);
            if (Resolve(stream.Get("SMask")) is PdfStream mask)
            {
                if (depth > MaxNesting)
                    throw CreateNestingException();
                CheckXObject(mask, depth + 1);
            }
        }

        private void CheckGraphicsState(PdfObject value, int depth)
        {
            if (!(ObjectResolver.AsDictionary(value) is { } state))
                throw new PdfAException("A graphics state is not a dictionary");
            foreach (var key in new[] { "TR", "TR2", "HT", "HTP", "Font" })
            {
                if (state.Has(key))
                    throw new PdfAException("The entry " + key + " of a graphics state is not supported in PDF/A");
            }

            var modes = Resolve(state.Get("BM"));
            foreach (var mode in modes is PdfArray list ? list.Select(Resolve) : new[] { modes })
            {
                if (mode != null && !(mode is PdfName name && BlendModes.Contains(name.Value)))
                    throw new PdfAException("PDF/A does not allow unknown blend modes");
            }

            if (GetDictionary(state, "SMask")?.Get("G") is { } reference && Resolve(reference) is { } group && IsNew(reference))
                CheckXObject(group, depth + 1);
        }

        private void CheckColorSpace(PdfObject space, int depth)
        {
            if (depth > MaxNesting)
                throw CreateNestingException();
            var parts = space as PdfArray;
            var family = (parts == null ? space : Resolve(parts.FirstOrDefault())) is PdfName name ? name.Value : "";
            if (family == "DeviceCMYK")
                throw CreateCmykException();
            if (!ColorSpaces.Contains(family))
                throw new PdfAException("Color space " + family + " is not supported in PDF/A");
            if ((family == "Indexed" || family == "Pattern") && parts?.Count > 1 && Resolve(parts[1]) is { } basis)
                CheckColorSpace(basis, depth + 1);
        }

        private void CheckShading(PdfObject shading, int depth)
        {
            CheckColorSpace(Resolve((shading as PdfDictionary)?.Get("ColorSpace"))
                ?? throw new PdfAException("A shading has no color space"), depth);
        }

        private void CheckPattern(PdfObject pattern, int depth)
        {
            if (pattern is PdfStream stream)
            {
                CheckContent(Decode(stream), GetDictionary(stream, "Resources") ?? new PdfDictionary(), depth + 1);
                return;
            }

            if (!(pattern is PdfDictionary dictionary) || dictionary.Has("ExtGState") ||
                !(Resolve(dictionary.Get("Shading")) is { } shading))
                throw new PdfAException("A pattern has a form that is not supported in PDF/A");
            CheckShading(shading, depth);
        }

        private static PdfAException CreateNestingException() => new PdfAException("Objects are nested too deeply");

        private static PdfAException CreateCmykException() => new PdfAException(
            "PDF/A output uses an sRGB output intent, which does not allow CMYK colors and images. Convert them to RGB");

        /// <summary>Gets a dictionary that is not a stream.</summary>
        private PdfDictionary? GetDictionary(PdfDictionary dictionary, string key) =>
            ObjectResolver.AsDictionary(Resolve(dictionary.Get(key)));

        private string? GetName(PdfDictionary dictionary, string key) => (Resolve(dictionary.Get(key)) as PdfName)?.Value;

        private PdfObject? Resolve(PdfObject? value)
        {
            for (var i = 0; value is PdfReference reference && i < 32; i++)
                value = _writer.GetObject(reference);
            return value is PdfNull ? null : value;
        }
    }
}
