using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PdfLib.Parser.Objects;

namespace PdfLib.Form
{
    /// <summary>
    /// Represents a list box field in a PDF form.
    /// </summary>
    public sealed class ListBoxField : FormField
    {
        private readonly List<(string value, string display)> _options;
        private readonly List<string> _selectedValues;

        /// <summary>
        /// Gets the options available in this list box.
        /// </summary>
        public IReadOnlyList<(string value, string display)> Options => _options.AsReadOnly();

        /// <summary>
        /// Gets or sets whether multiple selections are allowed.
        /// </summary>
        public bool IsMultiSelect
        {
            get => (FieldFlags & FieldFlags.MultiSelect) != 0;
            set
            {
                if (value)
                    FieldFlags |= FieldFlags.MultiSelect;
                else
                    FieldFlags &= ~FieldFlags.MultiSelect;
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

        /// <summary>
        /// Gets or sets whether to commit value on selection change.
        /// </summary>
        public bool CommitOnSelChange
        {
            get => (FieldFlags & FieldFlags.CommitOnSelChange) != 0;
            set
            {
                if (value)
                    FieldFlags |= FieldFlags.CommitOnSelChange;
                else
                    FieldFlags &= ~FieldFlags.CommitOnSelChange;
            }
        }

        /// <summary>
        /// Gets the selected values.
        /// </summary>
        public IReadOnlyList<string> SelectedValues => _selectedValues.AsReadOnly();

        /// <inheritdoc/>
        public override string FieldType => "Ch";

        /// <inheritdoc/>
        public override object? Value
        {
            get => _selectedValues.Count > 0 ? _selectedValues[0] : null;
            set
            {
                _selectedValues.Clear();
                if (value != null)
                    _selectedValues.Add(value.ToString()!);
            }
        }

        /// <summary>
        /// Creates a new list box field.
        /// </summary>
        public ListBoxField(string name) : base(name)
        {
            _options = new List<(string, string)>();
            _selectedValues = new List<string>();
            Width = 200;
            Height = 100;
            // No Combo flag = listbox
        }

        /// <summary>
        /// Creates a new list box field (factory method).
        /// </summary>
        public static ListBoxField Create(string name) => new ListBoxField(name);

        /// <summary>
        /// Sets the list box position.
        /// </summary>
        public new ListBoxField SetPosition(float x, float y)
        {
            base.SetPosition(x, y);
            return this;
        }

        /// <summary>
        /// Sets the list box size.
        /// </summary>
        public new ListBoxField SetSize(float width, float height)
        {
            base.SetSize(width, height);
            return this;
        }

        /// <summary>
        /// Adds an option to the list box.
        /// </summary>
        public ListBoxField AddOption(string value, string? display = null)
        {
            _options.Add((value, display ?? value));
            return this;
        }

        /// <summary>
        /// Adds multiple options to the list box.
        /// </summary>
        public ListBoxField AddOptions(params string[] values)
        {
            foreach (var value in values)
            {
                _options.Add((value, value));
            }
            return this;
        }

        /// <summary>
        /// Sets the selected value (single selection).
        /// </summary>
        public ListBoxField SetValue(string value)
        {
            _selectedValues.Clear();
            _selectedValues.Add(value);
            return this;
        }

        /// <summary>
        /// Sets the selected values (multiple selection).
        /// </summary>
        public ListBoxField SetValues(params string[] values)
        {
            _selectedValues.Clear();
            _selectedValues.AddRange(values);
            return this;
        }

        /// <summary>
        /// Selects an option by value.
        /// </summary>
        public ListBoxField Select(string value)
        {
            if (!_selectedValues.Contains(value))
            {
                if (!IsMultiSelect)
                    _selectedValues.Clear();
                _selectedValues.Add(value);
            }
            return this;
        }

        /// <summary>
        /// Deselects an option by value.
        /// </summary>
        public ListBoxField Deselect(string value)
        {
            _selectedValues.Remove(value);
            return this;
        }

        /// <summary>
        /// Clears all selections.
        /// </summary>
        public ListBoxField ClearSelection()
        {
            _selectedValues.Clear();
            return this;
        }

        /// <summary>
        /// Sets whether multiple selections are allowed.
        /// </summary>
        public ListBoxField SetMultiSelect(bool multiSelect = true)
        {
            IsMultiSelect = multiSelect;
            return this;
        }

        /// <summary>
        /// Sets whether options are sorted.
        /// </summary>
        public ListBoxField SetSorted(bool sorted = true)
        {
            IsSorted = sorted;
            return this;
        }

        /// <summary>
        /// Sets required state.
        /// </summary>
        public new ListBoxField SetRequired(bool required = true)
        {
            base.SetRequired(required);
            return this;
        }

        /// <summary>
        /// Sets read-only state.
        /// </summary>
        public new ListBoxField SetReadOnly(bool readOnly = true)
        {
            base.SetReadOnly(readOnly);
            return this;
        }

        /// <summary>
        /// Gets the selected indices.
        /// </summary>
        public List<int> GetSelectedIndices()
        {
            var indices = new List<int>();
            for (var i = 0; i < _options.Count; i++)
            {
                if (_selectedValues.Contains(_options[i].value))
                    indices.Add(i);
            }
            return indices;
        }

        /// <inheritdoc/>
        public override string GenerateAppearance()
        {
            var sb = new StringBuilder();
            var lineHeight = FontSize + 2;
            var visibleLines = (int)(Height / lineHeight);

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

            // Draw options
            var padding = 2f;
            var y = Height - lineHeight;

            for (var i = 0; i < Math.Min(_options.Count, visibleLines); i++)
            {
                var (value, display) = _options[i];
                var isSelected = _selectedValues.Contains(value);

                // Highlight selected items
                if (isSelected)
                {
                    sb.AppendLine("0.8 0.8 1 rg"); // Light blue background
                    sb.AppendLine(FormattableString.Invariant($"{padding:F2} {y:F2} {Width - 2 * padding:F2} {lineHeight:F2} re f"));
                }

                // Draw text
                sb.AppendLine("BT");
                sb.AppendLine(GetDefaultAppearance());
                sb.AppendLine(FormattableString.Invariant($"{padding:F2} {y + 2:F2} Td"));
                sb.AppendLine(FormattableString.Invariant($"({EscapeString(display)}) Tj"));
                sb.AppendLine("ET");

                y -= lineHeight;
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

            // Selected values
            if (_selectedValues.Count == 1)
            {
                dict.Set("V", PdfString.FromText(_selectedValues[0]));
            }
            else if (_selectedValues.Count > 1)
            {
                var valueArray = new PdfArray();
                foreach (var v in _selectedValues)
                {
                    valueArray.Add(PdfString.FromText(v));
                }
                dict.Set("V", valueArray);
            }

            // Selected indices
            var indices = GetSelectedIndices();
            if (indices.Count > 0)
            {
                if (indices.Count == 1)
                {
                    dict.Set("I", new PdfArray(new PdfObject[] { PdfNumber.Int(indices[0]) }));
                }
                else
                {
                    var indexArray = new PdfArray();
                    foreach (var idx in indices)
                    {
                        indexArray.Add(PdfNumber.Int(idx));
                    }
                    dict.Set("I", indexArray);
                }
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
