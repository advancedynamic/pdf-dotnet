using System;
using System.Text;
using PdfLib.Form;
using PdfLib.Parser.Objects;

namespace PdfLib.Security
{
    /// <summary>
    /// Represents a digital signature field in a PDF form.
    /// </summary>
    public sealed class SignatureField : FormField
    {
        /// <summary>
        /// Gets or sets the signature value dictionary.
        /// </summary>
        public PdfDictionary? SignatureValue { get; set; }

        /// <summary>
        /// Gets or sets the signer name.
        /// </summary>
        public string? SignerName { get; set; }

        /// <summary>
        /// Gets or sets the signing reason.
        /// </summary>
        public string? Reason { get; set; }

        /// <summary>
        /// Gets or sets the signing location.
        /// </summary>
        public string? Location { get; set; }

        /// <summary>
        /// Gets or sets the contact info.
        /// </summary>
        public string? ContactInfo { get; set; }

        /// <summary>
        /// Gets or sets the signing date.
        /// </summary>
        public DateTime? SignDate { get; set; }

        /// <summary>
        /// Gets whether this field is signed.
        /// </summary>
        public bool IsSigned => SignatureValue != null;

        /// <inheritdoc/>
        public override string FieldType => "Sig";

        /// <inheritdoc/>
        public override object? Value
        {
            get => SignatureValue;
            set => SignatureValue = value as PdfDictionary;
        }

        /// <summary>
        /// Creates a new signature field.
        /// </summary>
        public SignatureField(string name) : base(name)
        {
            Width = 200;
            Height = 50;
        }

        /// <summary>
        /// Creates a new signature field (factory method).
        /// </summary>
        public static SignatureField Create(string name) => new SignatureField(name);

        /// <summary>
        /// Sets the field position.
        /// </summary>
        public new SignatureField SetPosition(float x, float y)
        {
            base.SetPosition(x, y);
            return this;
        }

        /// <summary>
        /// Sets the field size.
        /// </summary>
        public new SignatureField SetSize(float width, float height)
        {
            base.SetSize(width, height);
            return this;
        }

        /// <summary>
        /// Sets the signer name.
        /// </summary>
        public SignatureField SetSignerName(string name)
        {
            SignerName = name;
            return this;
        }

        /// <summary>
        /// Sets the signing reason.
        /// </summary>
        public SignatureField SetReason(string reason)
        {
            Reason = reason;
            return this;
        }

        /// <summary>
        /// Sets the signing location.
        /// </summary>
        public SignatureField SetLocation(string location)
        {
            Location = location;
            return this;
        }

        /// <summary>
        /// Sets the contact info.
        /// </summary>
        public SignatureField SetContactInfo(string contactInfo)
        {
            ContactInfo = contactInfo;
            return this;
        }

        /// <inheritdoc/>
        public override string GenerateAppearance()
        {
            var sb = new StringBuilder();

            // Background
            if (BackgroundColor.HasValue)
            {
                sb.AppendLine($"{BackgroundColor.Value:F2} g");
                sb.AppendLine($"0 0 {Width:F2} {Height:F2} re f");
            }

            // Border
            if (BorderColor.HasValue && BorderWidth > 0)
            {
                sb.AppendLine($"{BorderColor.Value:F2} G");
                sb.AppendLine($"{BorderWidth:F2} w");
                var halfBorder = BorderWidth / 2;
                sb.AppendLine($"{halfBorder:F2} {halfBorder:F2} {Width - BorderWidth:F2} {Height - BorderWidth:F2} re S");
            }

            // If signed, show signature info
            if (IsSigned && !string.IsNullOrEmpty(SignerName))
            {
                var padding = 4f;
                var lineHeight = FontSize + 2;
                var y = Height - lineHeight;

                sb.AppendLine("BT");
                sb.AppendLine(GetDefaultAppearance());

                // Signed by
                sb.AppendLine($"{padding:F2} {y:F2} Td");
                sb.AppendLine($"(Digitally signed by: {EscapeString(SignerName)}) Tj");

                if (!string.IsNullOrEmpty(Reason))
                {
                    y -= lineHeight;
                    sb.AppendLine($"0 -{lineHeight:F2} Td");
                    sb.AppendLine($"(Reason: {EscapeString(Reason)}) Tj");
                }

                if (SignDate.HasValue)
                {
                    y -= lineHeight;
                    sb.AppendLine($"0 -{lineHeight:F2} Td");
                    sb.AppendLine($"(Date: {SignDate.Value:yyyy-MM-dd HH:mm:ss}) Tj");
                }

                sb.AppendLine("ET");
            }
            else
            {
                // Unsigned placeholder
                var padding = 4f;
                var y = (Height - FontSize) / 2;

                sb.AppendLine("BT");
                sb.AppendLine($"/Helv {FontSize:F1} Tf 0.6 g");
                sb.AppendLine($"{padding:F2} {y:F2} Td");
                sb.AppendLine("(Click to sign) Tj");
                sb.AppendLine("ET");
            }

            return sb.ToString();
        }

        /// <inheritdoc/>
        public override PdfDictionary ToWidgetDictionary(PdfReference? pageRef = null)
        {
            var dict = base.ToWidgetDictionary(pageRef);

            // Lock field after signing
            if (IsSigned)
            {
                dict.Set("V", SignatureValue!);
            }

            return dict;
        }

        /// <summary>
        /// Creates a signature value dictionary for signing.
        /// </summary>
        public PdfDictionary CreateSignatureValueDictionary(int byteRangeStart, int byteRangeEnd, int contentsSize)
        {
            var sig = new PdfDictionary();

            sig.Set("Type", PdfName.Create("Sig"));
            sig.Set("Filter", PdfName.Create("Adobe.PPKLite"));
            sig.Set("SubFilter", PdfName.Create("adbe.pkcs7.detached"));

            if (!string.IsNullOrEmpty(SignerName))
                sig.Set("Name", PdfString.Literal(SignerName));

            if (!string.IsNullOrEmpty(Reason))
                sig.Set("Reason", PdfString.Literal(Reason));

            if (!string.IsNullOrEmpty(Location))
                sig.Set("Location", PdfString.Literal(Location));

            if (!string.IsNullOrEmpty(ContactInfo))
                sig.Set("ContactInfo", PdfString.Literal(ContactInfo));

            var signDate = SignDate ?? DateTime.Now;
            sig.Set("M", PdfString.Literal(FormatPdfDate(signDate)));

            // ByteRange placeholder - will be updated after computing actual positions
            var byteRange = new PdfArray();
            byteRange.Add(PdfNumber.Int(0));
            byteRange.Add(PdfNumber.Int(byteRangeStart));
            byteRange.Add(PdfNumber.Int(byteRangeEnd));
            byteRange.Add(PdfNumber.Int(0)); // Will be updated
            sig.Set("ByteRange", byteRange);

            // Contents placeholder (will contain PKCS#7 signature)
            var contentsPlaceholder = new byte[contentsSize];
            sig.Set("Contents", PdfString.FromBytes(contentsPlaceholder, true));

            return sig;
        }

        private static string FormatPdfDate(DateTime date)
        {
            var offset = TimeZoneInfo.Local.GetUtcOffset(date);
            var sign = offset >= TimeSpan.Zero ? '+' : '-';
            var hours = Math.Abs(offset.Hours);
            var minutes = Math.Abs(offset.Minutes);
            return $"D:{date:yyyyMMddHHmmss}{sign}{hours:D2}'{minutes:D2}'";
        }

        private static string EscapeString(string s)
        {
            return s
                .Replace("\\", "\\\\")
                .Replace("(", "\\(")
                .Replace(")", "\\)")
                .Replace("\n", " ")
                .Replace("\r", "");
        }
    }
}
