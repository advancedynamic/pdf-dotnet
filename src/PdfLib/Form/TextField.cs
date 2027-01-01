using System;
using System.Text;
using PdfLib.Parser.Objects;

namespace PdfLib.Form
{
    /// <summary>
    /// Represents a text input field in a PDF form.
    /// </summary>
    public sealed class TextField : FormField
    {
        private string _value = string.Empty;

        /// <summary>
        /// Gets or sets the maximum length of text.
        /// </summary>
        public int? MaxLength { get; set; }

        /// <summary>
        /// Gets or sets whether this is a multiline field.
        /// </summary>
        public bool IsMultiline
        {
            get => (FieldFlags & FieldFlags.Multiline) != 0;
            set
            {
                if (value)
                    FieldFlags |= FieldFlags.Multiline;
                else
                    FieldFlags &= ~FieldFlags.Multiline;
            }
        }

        /// <summary>
        /// Gets or sets whether this is a password field.
        /// </summary>
        public bool IsPassword
        {
            get => (FieldFlags & FieldFlags.Password) != 0;
            set
            {
                if (value)
                    FieldFlags |= FieldFlags.Password;
                else
                    FieldFlags &= ~FieldFlags.Password;
            }
        }

        /// <summary>
        /// Gets or sets whether this field has a comb layout.
        /// </summary>
        public bool IsComb
        {
            get => (FieldFlags & FieldFlags.Comb) != 0;
            set
            {
                if (value)
                    FieldFlags |= FieldFlags.Comb;
                else
                    FieldFlags &= ~FieldFlags.Comb;
            }
        }

        /// <summary>
        /// Gets or sets the default value.
        /// </summary>
        public string? DefaultValue { get; set; }

        /// <inheritdoc/>
        public override string FieldType => "Tx";

        /// <inheritdoc/>
        public override object? Value
        {
            get => _value;
            set => _value = value?.ToString() ?? string.Empty;
        }

        /// <summary>
        /// Gets or sets the text value.
        /// </summary>
        public string Text
        {
            get => _value;
            set => _value = value ?? string.Empty;
        }

        /// <summary>
        /// Creates a new text field.
        /// </summary>
        public TextField(string name) : base(name)
        {
            Width = 200;
            Height = 24;
        }

        /// <summary>
        /// Creates a new text field (factory method).
        /// </summary>
        public static TextField Create(string name) => new TextField(name);

        /// <summary>
        /// Sets the text value.
        /// </summary>
        public new TextField SetPosition(float x, float y)
        {
            base.SetPosition(x, y);
            return this;
        }

        /// <summary>
        /// Sets the field size.
        /// </summary>
        public new TextField SetSize(float width, float height)
        {
            base.SetSize(width, height);
            return this;
        }

        /// <summary>
        /// Sets the text value.
        /// </summary>
        public TextField SetValue(string value)
        {
            Text = value;
            return this;
        }

        /// <summary>
        /// Sets the default value.
        /// </summary>
        public TextField SetDefaultValue(string value)
        {
            DefaultValue = value;
            return this;
        }

        /// <summary>
        /// Sets the maximum length.
        /// </summary>
        public TextField SetMaxLength(int length)
        {
            MaxLength = length;
            return this;
        }

        /// <summary>
        /// Sets this as a multiline field.
        /// </summary>
        public TextField SetMultiline(bool multiline = true)
        {
            IsMultiline = multiline;
            return this;
        }

        /// <summary>
        /// Sets this as a password field.
        /// </summary>
        public TextField SetPassword(bool password = true)
        {
            IsPassword = password;
            return this;
        }

        /// <summary>
        /// Sets required state.
        /// </summary>
        public new TextField SetRequired(bool required = true)
        {
            base.SetRequired(required);
            return this;
        }

        /// <summary>
        /// Sets read-only state.
        /// </summary>
        public new TextField SetReadOnly(bool readOnly = true)
        {
            base.SetReadOnly(readOnly);
            return this;
        }

        /// <inheritdoc/>
        public override string GenerateAppearance()
        {
            var sb = new StringBuilder();

            // Background
            if (BackgroundColor.HasValue)
            {
                sb.AppendLine(FormattableString.Invariant($"{BackgroundColor.Value:F2} g"));
                sb.AppendLine(FormattableString.Invariant($"0 0 {Width:F2} {Height:F2} re f"));
            }

            // Border
            if (BorderColor.HasValue && BorderWidth > 0)
            {
                sb.AppendLine(FormattableString.Invariant($"{BorderColor.Value:F2} G"));
                sb.AppendLine(FormattableString.Invariant($"{BorderWidth:F2} w"));
                var halfBorder = BorderWidth / 2;
                sb.AppendLine(FormattableString.Invariant($"{halfBorder:F2} {halfBorder:F2} {Width - BorderWidth:F2} {Height - BorderWidth:F2} re S"));
            }

            // Text
            if (!string.IsNullOrEmpty(_value))
            {
                var displayValue = IsPassword ? new string('*', _value.Length) : _value;
                var padding = 2f;
                var textY = (Height - FontSize) / 2;

                sb.AppendLine("BT");
                sb.AppendLine(GetDefaultAppearance());
                sb.AppendLine(FormattableString.Invariant($"{padding:F2} {textY:F2} Td"));
                sb.AppendLine(FormattableString.Invariant($"({EscapeString(displayValue)}) Tj"));
                sb.AppendLine("ET");
            }

            return sb.ToString();
        }

        /// <inheritdoc/>
        public override PdfDictionary ToWidgetDictionary(PdfReference? pageRef = null)
        {
            var dict = base.ToWidgetDictionary(pageRef);

            if (!string.IsNullOrEmpty(_value))
            {
                dict.Set("V", PdfString.FromText(_value));
            }

            if (DefaultValue != null)
            {
                dict.Set("DV", PdfString.FromText(DefaultValue));
            }

            if (MaxLength.HasValue)
            {
                dict.Set("MaxLen", PdfNumber.Int(MaxLength.Value));
            }

            return dict;
        }

        private static string EscapeString(string s)
        {
            return s
                .Replace("\\", "\\\\")
                .Replace("(", "\\(")
                .Replace(")", "\\)")
                .Replace("\n", "\\n")
                .Replace("\r", "\\r");
        }
    }
}
