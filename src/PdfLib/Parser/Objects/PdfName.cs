using System;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfLib.Parser.Objects
{
    /// <summary>
    /// Represents a PDF name object.
    /// Names are atomic symbols uniquely defined by a sequence of characters.
    /// </summary>
    public sealed class PdfName : PdfObject, IEquatable<PdfName>
    {
        // Common PDF names as constants for performance
        public static readonly PdfName Type = new PdfName("Type");
        public static readonly PdfName Subtype = new PdfName("Subtype");
        public static readonly PdfName Page = new PdfName("Page");
        public static readonly PdfName Pages = new PdfName("Pages");
        public static readonly PdfName Catalog = new PdfName("Catalog");
        public static readonly PdfName Contents = new PdfName("Contents");
        public static readonly PdfName Resources = new PdfName("Resources");
        public static readonly PdfName MediaBox = new PdfName("MediaBox");
        public static readonly PdfName CropBox = new PdfName("CropBox");
        public static readonly PdfName BleedBox = new PdfName("BleedBox");
        public static readonly PdfName TrimBox = new PdfName("TrimBox");
        public static readonly PdfName ArtBox = new PdfName("ArtBox");
        public static readonly PdfName Rotate = new PdfName("Rotate");
        public static readonly PdfName Parent = new PdfName("Parent");
        public static readonly PdfName Kids = new PdfName("Kids");
        public static readonly PdfName Count = new PdfName("Count");
        public static readonly PdfName Font = new PdfName("Font");
        public static readonly PdfName XObject = new PdfName("XObject");
        public static readonly PdfName Image = new PdfName("Image");
        public static readonly PdfName Form = new PdfName("Form");
        public static readonly PdfName Length = new PdfName("Length");
        public static readonly PdfName Filter = new PdfName("Filter");
        public static readonly PdfName FlateDecode = new PdfName("FlateDecode");
        public static readonly PdfName Width = new PdfName("Width");
        public static readonly PdfName Height = new PdfName("Height");
        public static readonly PdfName BitsPerComponent = new PdfName("BitsPerComponent");
        public static readonly PdfName ColorSpace = new PdfName("ColorSpace");
        public static readonly PdfName DeviceRGB = new PdfName("DeviceRGB");
        public static readonly PdfName DeviceGray = new PdfName("DeviceGray");
        public static readonly PdfName DeviceCMYK = new PdfName("DeviceCMYK");

        // Form field names
        public static readonly PdfName AcroForm = new PdfName("AcroForm");
        public static readonly PdfName Fields = new PdfName("Fields");
        public static readonly PdfName FT = new PdfName("FT");
        public static readonly PdfName Tx = new PdfName("Tx");
        public static readonly PdfName Btn = new PdfName("Btn");
        public static readonly PdfName Ch = new PdfName("Ch");
        public static readonly PdfName Sig = new PdfName("Sig");
        public static readonly PdfName V = new PdfName("V");
        public static readonly PdfName DV = new PdfName("DV");
        public static readonly PdfName Ff = new PdfName("Ff");
        public static readonly PdfName T = new PdfName("T");
        public static readonly PdfName TU = new PdfName("TU");
        public static readonly PdfName TM = new PdfName("TM");
        public static readonly PdfName Rect = new PdfName("Rect");
        public static readonly PdfName AP = new PdfName("AP");
        public static readonly PdfName N = new PdfName("N");
        public static readonly PdfName R = new PdfName("R");
        public static readonly PdfName D = new PdfName("D");
        public static readonly PdfName DA = new PdfName("DA");
        public static readonly PdfName Opt = new PdfName("Opt");
        public static readonly PdfName MaxLen = new PdfName("MaxLen");

        // Annotation names
        public static readonly PdfName Annot = new PdfName("Annot");
        public static readonly PdfName Annots = new PdfName("Annots");
        public static readonly PdfName Widget = new PdfName("Widget");
        public static readonly PdfName P = new PdfName("P");
        public static readonly PdfName F = new PdfName("F");
        public static readonly PdfName BS = new PdfName("BS");
        public static readonly PdfName MK = new PdfName("MK");
        public static readonly PdfName AA = new PdfName("AA");

        // Signature names
        public static readonly PdfName ByteRange = new PdfName("ByteRange");
        public static readonly PdfName Contents_Sig = new PdfName("Contents");
        public static readonly PdfName M = new PdfName("M");
        public static readonly PdfName Name = new PdfName("Name");
        public static readonly PdfName Reason = new PdfName("Reason");
        public static readonly PdfName Location = new PdfName("Location");
        public static readonly PdfName ContactInfo = new PdfName("ContactInfo");

        /// <summary>
        /// Gets the name value (without the leading slash).
        /// </summary>
        public string Value { get; }

        private PdfName(string value)
        {
            Value = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <inheritdoc />
        public override string TypeName => "name";

        /// <inheritdoc />
        public override string ToPdfString()
        {
            var sb = new StringBuilder();
            sb.Append('/');

            foreach (var c in Value)
            {
                if (c < 33 || c > 126 || c == '#' || c == '/' || c == '[' || c == ']' ||
                    c == '(' || c == ')' || c == '<' || c == '>' || c == '{' || c == '}' ||
                    c == '%')
                {
                    // Encode as #XX
                    sb.AppendFormat("#{0:X2}", (int)c);
                }
                else
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        /// <inheritdoc />
        public override object GetValue() => Value;

        /// <summary>
        /// Creates a PdfName from a string value.
        /// </summary>
        public static PdfName Create(string value) => new PdfName(value);

        /// <summary>
        /// Parses a PDF name string (decoding #XX sequences).
        /// </summary>
        public static PdfName Parse(string encodedName)
        {
            // Remove leading slash if present
            if (encodedName.StartsWith("/"))
            {
                encodedName = encodedName.Substring(1);
            }

            // Decode #XX sequences
            var result = Regex.Replace(encodedName, @"#([0-9A-Fa-f]{2})", m =>
            {
                var hex = m.Groups[1].Value;
                var charCode = Convert.ToInt32(hex, 16);
                return ((char)charCode).ToString();
            });

            return new PdfName(result);
        }

        /// <summary>
        /// Implicit conversion from string.
        /// </summary>
        public static implicit operator PdfName(string value) => Create(value);

        /// <summary>
        /// Implicit conversion to string.
        /// </summary>
        public static implicit operator string(PdfName name) => name.Value;

        public bool Equals(PdfName? other)
        {
            if (other is null) return false;
            return Value == other.Value;
        }

        public override bool Equals(object? obj) => Equals(obj as PdfName);

        public override int GetHashCode() => Value.GetHashCode();

        public static bool operator ==(PdfName? left, PdfName? right)
        {
            if (left is null) return right is null;
            return left.Equals(right);
        }

        public static bool operator !=(PdfName? left, PdfName? right) => !(left == right);
    }
}
