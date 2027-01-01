using System;
using System.Collections.Generic;
using System.Text;
using PdfLib.Parser.Objects;

namespace PdfLib.Form
{
    /// <summary>
    /// Represents a dropdown (combo box) field in a PDF form.
    /// </summary>
    public sealed class DropdownField : FormField
    {
        private readonly List<(string value, string display)> _options;
        private string? _selectedValue;

        /// <summary>
        /// Gets the options available in this dropdown.
        /// </summary>
        public IReadOnlyList<(string value, string display)> Options => _options.AsReadOnly();

        /// <summary>
        /// Gets or sets whether the dropdown is editable.
        /// </summary>
        public bool IsEditable
        {
            get => (FieldFlags & FieldFlags.Edit) != 0;
            set
            {
                if (value)
                    FieldFlags |= FieldFlags.Edit;
                else
                    FieldFlags &= ~FieldFlags.Edit;
            }
        }

        /// <summary>
        /// Gets or sets whether options should be sorted alphabetically.
        /// </summary>
        public bool IsSorted
        {
            get => (FieldFlags & FieldFlags.Sort) != 0;
            set
            {
                if (value)
                    FieldFlags |= FieldFlags.Sort;
                else
                    FieldFlags &= ~FieldFlags.Sort;
            }
        }

        /// <inheritdoc/>
        public override string FieldType => "Ch";

        /// <inheritdoc/>
        public override object? Value
        {
            get => _selectedValue;
            set => _selectedValue = value?.ToString();
        }

        /// <summary>
        /// Gets or sets the selected value.
        /// </summary>
        public string? SelectedValue
        {
            get => _selectedValue;
            set => _selectedValue = value;
        }

        /// <summary>
        /// Creates a new dropdown field.
        /// </summary>
        public DropdownField(string name) : base(name)
        {
            _options = new List<(string, string)>();
            Width = 200;
            Height = 24;
            // Combo flag indicates dropdown
            FieldFlags |= FieldFlags.Combo;
        }

        /// <summary>
        /// Creates a new dropdown field (factory method).
        /// </summary>
        public static DropdownField Create(string name) => new DropdownField(name);

        /// <summary>
        /// Sets the dropdown position.
        /// </summary>
        public new DropdownField SetPosition(float x, float y)
        {
            base.SetPosition(x, y);
            return this;
        }

        /// <summary>
        /// Sets the dropdown size.
        /// </summary>
        public new DropdownField SetSize(float width, float height)
        {
            base.SetSize(width, height);
            return this;
        }

        /// <summary>
        /// Adds an option to the dropdown.
        /// </summary>
        public DropdownField AddOption(string value, string? display = null)
        {
            _options.Add((value, display ?? value));
            return this;
        }

        /// <summary>
        /// Adds multiple options to the dropdown.
        /// </summary>
        public DropdownField AddOptions(params string[] values)
        {
            foreach (var value in values)
            {
                _options.Add((value, value));
            }
            return this;
        }

        /// <summary>
        /// Sets the selected value.
        /// </summary>
        public DropdownField SetValue(string value)
        {
            SelectedValue = value;
            return this;
        }

        /// <summary>
        /// Sets whether the dropdown is editable.
        /// </summary>
        public DropdownField SetEditable(bool editable = true)
        {
            IsEditable = editable;
            return this;
        }

        /// <summary>
        /// Sets whether options are sorted.
        /// </summary>
        public DropdownField SetSorted(bool sorted = true)
        {
            IsSorted = sorted;
            return this;
        }

        /// <summary>
        /// Sets required state.
        /// </summary>
        public new DropdownField SetRequired(bool required = true)
        {
            base.SetRequired(required);
            return this;
        }

        /// <summary>
        /// Sets read-only state.
        /// </summary>
        public new DropdownField SetReadOnly(bool readOnly = true)
        {
            base.SetReadOnly(readOnly);
            return this;
        }

        /// <summary>
        /// Gets the display text for the selected value.
        /// </summary>
        public string? GetSelectedDisplay()
        {
            if (_selectedValue == null)
                return null;

            foreach (var (value, display) in _options)
            {
                if (value == _selectedValue)
                    return display;
            }

            // If editable and not in options, return the value itself
            return IsEditable ? _selectedValue : null;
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

            // Draw dropdown arrow
            var arrowWidth = Height * 0.8f;
            var arrowX = Width - arrowWidth;
            sb.AppendLine(FormattableString.Invariant($"{BorderColor ?? 0:F2} g"));
            sb.AppendLine(FormattableString.Invariant($"{arrowX:F2} 0 {arrowWidth:F2} {Height:F2} re f"));

            // Arrow triangle
            sb.AppendLine("1 g");
            var triSize = Height * 0.3f;
            var triCenterX = arrowX + arrowWidth / 2;
            var triCenterY = Height / 2;
            sb.AppendLine(FormattableString.Invariant($"{triCenterX - triSize / 2:F2} {triCenterY + triSize / 3:F2} m"));
            sb.AppendLine(FormattableString.Invariant($"{triCenterX + triSize / 2:F2} {triCenterY + triSize / 3:F2} l"));
            sb.AppendLine(FormattableString.Invariant($"{triCenterX:F2} {triCenterY - triSize / 2:F2} l"));
            sb.AppendLine("f");

            // Display text
            var displayText = GetSelectedDisplay() ?? string.Empty;
            if (!string.IsNullOrEmpty(displayText))
            {
                var padding = 2f;
                var textY = (Height - FontSize) / 2;

                sb.AppendLine("BT");
                sb.AppendLine(GetDefaultAppearance());
                sb.AppendLine(FormattableString.Invariant($"{padding:F2} {textY:F2} Td"));
                sb.AppendLine(FormattableString.Invariant($"({EscapeString(displayText)}) Tj"));
                sb.AppendLine("ET");
            }

            return sb.ToString();
        }

        /// <inheritdoc/>
        public override PdfDictionary ToWidgetDictionary(PdfReference? pageRef = null)
        {
            var dict = base.ToWidgetDictionary(pageRef);

            // Options array
            var optArray = new PdfArray();
            foreach (var (value, display) in _options)
            {
                if (value == display)
                {
                    optArray.Add(PdfString.FromText(value));
                }
                else
                {
                    var optPair = new PdfArray();
                    optPair.Add(PdfString.FromText(value));
                    optPair.Add(PdfString.FromText(display));
                    optArray.Add(optPair);
                }
            }
            dict.Set("Opt", optArray);

            // Selected value
            if (_selectedValue != null)
            {
                dict.Set("V", PdfString.FromText(_selectedValue));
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
