using System;
using System.Text;
using PdfLib.Parser.Objects;

namespace PdfLib.Form
{
    /// <summary>
    /// Represents a checkbox field in a PDF form.
    /// </summary>
    public sealed class CheckboxField : FormField
    {
        private bool _checked;

        /// <summary>
        /// Gets or sets the export value when checked.
        /// </summary>
        public string ExportValue { get; set; } = "Yes";

        /// <summary>
        /// Gets or sets whether the checkbox is checked.
        /// </summary>
        public bool IsChecked
        {
            get => _checked;
            set => _checked = value;
        }

        /// <inheritdoc/>
        public override string FieldType => "Btn";

        /// <inheritdoc/>
        public override object? Value
        {
            get => _checked;
            set
            {
                if (value is bool b)
                    _checked = b;
                else if (value is string s)
                    _checked = s == ExportValue || s.ToLower() == "yes" || s.ToLower() == "true" || s == "1";
                else
                    _checked = value != null && Convert.ToBoolean(value);
            }
        }

        /// <summary>
        /// Creates a new checkbox field.
        /// </summary>
        public CheckboxField(string name) : base(name)
        {
            Width = 16;
            Height = 16;
        }

        /// <summary>
        /// Creates a new checkbox field (factory method).
        /// </summary>
        public static CheckboxField Create(string name) => new CheckboxField(name);

        /// <summary>
        /// Sets the checkbox position.
        /// </summary>
        public new CheckboxField SetPosition(float x, float y)
        {
            base.SetPosition(x, y);
            return this;
        }

        /// <summary>
        /// Sets the checkbox size.
        /// </summary>
        public new CheckboxField SetSize(float width, float height)
        {
            base.SetSize(width, height);
            return this;
        }

        /// <summary>
        /// Sets the checked state.
        /// </summary>
        public CheckboxField SetChecked(bool isChecked = true)
        {
            IsChecked = isChecked;
            return this;
        }

        /// <summary>
        /// Sets the export value.
        /// </summary>
        public CheckboxField SetExportValue(string value)
        {
            ExportValue = value;
            return this;
        }

        /// <summary>
        /// Sets required state.
        /// </summary>
        public new CheckboxField SetRequired(bool required = true)
        {
            base.SetRequired(required);
            return this;
        }

        /// <summary>
        /// Sets read-only state.
        /// </summary>
        public new CheckboxField SetReadOnly(bool readOnly = true)
        {
            base.SetReadOnly(readOnly);
            return this;
        }

        /// <inheritdoc/>
        public override string GenerateAppearance()
        {
            return _checked ? GenerateOnAppearance() : GenerateOffAppearance();
        }

        /// <summary>
        /// Generates the appearance for the checked state.
        /// </summary>
        public string GenerateOnAppearance()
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

            // Checkmark (using ZapfDingbats '4' character = checkmark)
            // Or draw a simple X/checkmark with lines
            sb.AppendLine(FormattableString.Invariant($"{TextColor:F2} g"));
            sb.AppendLine("q");
            sb.AppendLine(FormattableString.Invariant($"{TextColor:F2} G"));
            sb.AppendLine("2 w");

            // Draw checkmark path
            var margin = Width * 0.2f;
            var x1 = margin;
            var y1 = Height * 0.5f;
            var x2 = Width * 0.4f;
            var y2 = margin;
            var x3 = Width - margin;
            var y3 = Height - margin;

            sb.AppendLine(FormattableString.Invariant($"{x1:F2} {y1:F2} m"));
            sb.AppendLine(FormattableString.Invariant($"{x2:F2} {y2:F2} l"));
            sb.AppendLine(FormattableString.Invariant($"{x3:F2} {y3:F2} l"));
            sb.AppendLine("S");
            sb.AppendLine("Q");

            return sb.ToString();
        }

        /// <summary>
        /// Generates the appearance for the unchecked state.
        /// </summary>
        public string GenerateOffAppearance()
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

            return sb.ToString();
        }

        /// <inheritdoc/>
        public override PdfDictionary ToWidgetDictionary(PdfReference? pageRef = null)
        {
            var dict = base.ToWidgetDictionary(pageRef);

            // Set the current value
            var currentValue = _checked ? PdfName.Create(ExportValue) : PdfName.Create("Off");
            dict.Set("V", currentValue);
            dict.Set("AS", currentValue);

            // Appearance dictionary with /N for normal appearances
            var ap = new PdfDictionary();
            var normalAp = new PdfDictionary();

            // We'll reference appearance streams by name
            // In practice, these should be stream references
            dict.Set("AP", ap);

            // Mark this as not a radio button
            dict.Remove("Ff");
            dict.Set("Ff", PdfNumber.Int((int)(FieldFlags & ~FieldFlags.Radio)));

            return dict;
        }

        /// <summary>
        /// Creates the appearance streams dictionary for this checkbox.
        /// </summary>
        public PdfDictionary CreateAppearancesDictionary()
        {
            var ap = new PdfDictionary();
            var normal = new PdfDictionary();

            // Create "Yes" appearance
            var onContent = GenerateOnAppearance();
            var onData = Encoding.GetEncoding("ISO-8859-1").GetBytes(onContent);
            var onStream = new PdfStream(new PdfDictionary(), onData, false);
            SetupAppearanceStream(onStream);

            // Create "Off" appearance
            var offContent = GenerateOffAppearance();
            var offData = Encoding.GetEncoding("ISO-8859-1").GetBytes(offContent);
            var offStream = new PdfStream(new PdfDictionary(), offData, false);
            SetupAppearanceStream(offStream);

            normal.Set(ExportValue, onStream);
            normal.Set("Off", offStream);
            ap.Set("N", normal);

            return ap;
        }

        private void SetupAppearanceStream(PdfStream stream)
        {
            stream.Set("Type", PdfName.Create("XObject"));
            stream.Set("Subtype", PdfName.Create("Form"));
            stream.Set("FormType", PdfNumber.Int(1));
            stream.Set("BBox", new PdfArray(new PdfObject[]
            {
                PdfNumber.Int(0),
                PdfNumber.Int(0),
                PdfNumber.Real(Width),
                PdfNumber.Real(Height)
            }));
        }
    }
}
