using System;
using System.Collections.Generic;
using System.Linq;
using PdfLib.Parser.Objects;

namespace PdfLib.Form
{
    /// <summary>
    /// Represents a group of radio buttons in a PDF form.
    /// </summary>
    public sealed class RadioButtonGroup : FormField
    {
        private readonly List<RadioButtonOption> _options;
        private string? _selectedValue;

        /// <summary>
        /// Gets the options in this radio group.
        /// </summary>
        public IReadOnlyList<RadioButtonOption> Options => _options.AsReadOnly();

        /// <summary>
        /// Gets or sets the selected value.
        /// </summary>
        public string? SelectedValue
        {
            get => _selectedValue;
            set
            {
                _selectedValue = value;
                foreach (var option in _options)
                {
                    option.IsSelected = option.ExportValue == value;
                }
            }
        }

        /// <inheritdoc/>
        public override string FieldType => "Btn";

        /// <inheritdoc/>
        public override object? Value
        {
            get => _selectedValue;
            set => SelectedValue = value?.ToString();
        }

        /// <summary>
        /// Creates a new radio button group.
        /// </summary>
        public RadioButtonGroup(string name) : base(name)
        {
            _options = new List<RadioButtonOption>();
            // Radio button flag
            FieldFlags |= FieldFlags.Radio | FieldFlags.NoToggleToOff;
        }

        /// <summary>
        /// Creates a new radio button group (factory method).
        /// </summary>
        public static RadioButtonGroup Create(string name) => new RadioButtonGroup(name);

        /// <summary>
        /// Adds a radio button option.
        /// </summary>
        public RadioButtonGroup AddOption(string exportValue, string? label = null, float x = 0, float y = 0)
        {
            var option = new RadioButtonOption(this, exportValue, label ?? exportValue)
            {
                X = x,
                Y = y,
                Page = Page,
                IsSelected = exportValue == _selectedValue
            };
            _options.Add(option);
            return this;
        }

        /// <summary>
        /// Adds a radio button option object.
        /// </summary>
        public RadioButtonGroup AddOption(RadioButtonOption option)
        {
            option.Group = this;
            option.IsSelected = option.ExportValue == _selectedValue;
            _options.Add(option);
            return this;
        }

        /// <summary>
        /// Sets the selected value.
        /// </summary>
        public RadioButtonGroup SetValue(string value)
        {
            SelectedValue = value;
            return this;
        }

        /// <summary>
        /// Sets required state.
        /// </summary>
        public new RadioButtonGroup SetRequired(bool required = true)
        {
            base.SetRequired(required);
            return this;
        }

        /// <summary>
        /// Sets read-only state.
        /// </summary>
        public new RadioButtonGroup SetReadOnly(bool readOnly = true)
        {
            base.SetReadOnly(readOnly);
            return this;
        }

        /// <summary>
        /// Allows toggling off (deselecting all options).
        /// </summary>
        public RadioButtonGroup AllowToggleOff(bool allow = true)
        {
            if (allow)
                FieldFlags &= ~FieldFlags.NoToggleToOff;
            else
                FieldFlags |= FieldFlags.NoToggleToOff;
            return this;
        }

        /// <inheritdoc/>
        public override string GenerateAppearance()
        {
            // Radio groups don't have a single appearance; each option does
            return string.Empty;
        }

        /// <inheritdoc/>
        public override PdfDictionary ToWidgetDictionary(PdfReference? pageRef = null)
        {
            // For radio buttons, we create a parent field with Kids
            var dict = new PdfDictionary();

            dict.Set("FT", PdfName.Create(FieldType));
            dict.Set("T", PdfString.FromText(Name));
            dict.Set("Ff", PdfNumber.Int((int)FieldFlags));

            if (_selectedValue != null)
            {
                dict.Set("V", PdfName.Create(_selectedValue));
            }
            else
            {
                dict.Set("V", PdfName.Create("Off"));
            }

            if (Tooltip != null)
            {
                dict.Set("TU", PdfString.FromText(Tooltip));
            }

            // Kids array will be populated when writing
            dict.Set("Kids", new PdfArray());

            return dict;
        }

        /// <summary>
        /// Gets the widget dictionaries for all options.
        /// </summary>
        public List<PdfDictionary> GetOptionWidgets(PdfReference parentRef, PdfReference? pageRef = null)
        {
            var widgets = new List<PdfDictionary>();

            foreach (var option in _options)
            {
                var widget = option.ToWidgetDictionary(parentRef, pageRef);
                widgets.Add(widget);
            }

            return widgets;
        }
    }
}
