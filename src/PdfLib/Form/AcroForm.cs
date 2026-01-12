using System;
using System.Collections.Generic;
using PdfLib.Parser.Objects;

namespace PdfLib.Form
{
    /// <summary>
    /// Signature flags for the AcroForm.
    /// </summary>
    [Flags]
    public enum SignatureFlags
    {
        None = 0,
        SignaturesExist = 1,
        AppendOnly = 2
    }

    /// <summary>
    /// Represents the AcroForm (interactive forms) structure in a PDF.
    /// </summary>
    public sealed class AcroForm
    {
        private readonly FormFieldCollection _fields;

        /// <summary>
        /// Gets the form fields.
        /// </summary>
        public FormFieldCollection Fields => _fields;

        /// <summary>
        /// Gets or sets whether appearances need to be generated.
        /// </summary>
        public bool NeedAppearances { get; set; } = true;

        /// <summary>
        /// Gets or sets the signature flags.
        /// </summary>
        public SignatureFlags SigFlags { get; set; } = SignatureFlags.None;

        /// <summary>
        /// Gets or sets the default appearance string.
        /// </summary>
        public string DefaultAppearance { get; set; } = "/Helv 12 Tf 0 g";

        /// <summary>
        /// Gets or sets the default font name.
        /// </summary>
        public string DefaultFontName { get; set; } = "Helv";

        /// <summary>
        /// Gets or sets the default font size.
        /// </summary>
        public float DefaultFontSize { get; set; } = 12;

        /// <summary>
        /// Gets or sets the default text alignment.
        /// </summary>
        public TextAlignment DefaultAlignment { get; set; } = TextAlignment.Left;

        /// <summary>
        /// Gets or sets the calculation order field names.
        /// </summary>
        public List<string> CalculationOrder { get; } = new List<string>();

        /// <summary>
        /// Creates a new AcroForm.
        /// </summary>
        public AcroForm()
        {
            _fields = new FormFieldCollection();
        }

        /// <summary>
        /// Creates a new AcroForm (factory method).
        /// </summary>
        public static AcroForm Create() => new AcroForm();

        /// <summary>
        /// Adds a text field to the form.
        /// </summary>
        public TextField AddTextField(string name)
        {
            var field = new TextField(name);
            _fields.Add(field);
            return field;
        }

        /// <summary>
        /// Adds a checkbox field to the form.
        /// </summary>
        public CheckboxField AddCheckbox(string name)
        {
            var field = new CheckboxField(name);
            _fields.Add(field);
            return field;
        }

        /// <summary>
        /// Adds a radio button group to the form.
        /// </summary>
        public RadioButtonGroup AddRadioGroup(string name)
        {
            var field = new RadioButtonGroup(name);
            _fields.Add(field);
            return field;
        }

        /// <summary>
        /// Adds a dropdown field to the form.
        /// </summary>
        public DropdownField AddDropdown(string name)
        {
            var field = new DropdownField(name);
            _fields.Add(field);
            return field;
        }

        /// <summary>
        /// Adds a list box field to the form.
        /// </summary>
        public ListBoxField AddListBox(string name)
        {
            var field = new ListBoxField(name);
            _fields.Add(field);
            return field;
        }

        /// <summary>
        /// Adds an existing field to the form.
        /// </summary>
        public AcroForm AddField(FormField field)
        {
            _fields.Add(field);
            return this;
        }

        /// <summary>
        /// Gets a field by name.
        /// </summary>
        public FormField? GetField(string name)
        {
            return _fields.GetByName(name);
        }

        /// <summary>
        /// Gets a field by name with type casting.
        /// </summary>
        public T? GetField<T>(string name) where T : FormField
        {
            return _fields.GetByName(name) as T;
        }

        /// <summary>
        /// Sets a field value by name.
        /// </summary>
        public AcroForm SetFieldValue(string name, object? value)
        {
            var field = _fields.GetByName(name);
            if (field != null)
            {
                field.Value = value;
            }
            return this;
        }

        /// <summary>
        /// Sets multiple field values.
        /// </summary>
        public AcroForm SetFieldValues(Dictionary<string, object?> values)
        {
            _fields.SetValues(values);
            return this;
        }

        /// <summary>
        /// Gets all field values.
        /// </summary>
        public Dictionary<string, object?> GetFieldValues()
        {
            return _fields.GetValues();
        }

        /// <summary>
        /// Converts the AcroForm to a PDF dictionary.
        /// </summary>
        public PdfDictionary ToDictionary(PdfArray fieldRefs)
        {
            var dict = new PdfDictionary();

            // Fields array (will be populated with references)
            dict.Set("Fields", fieldRefs);

            // Need appearances flag
            if (NeedAppearances)
            {
                dict.Set("NeedAppearances", PdfBoolean.True);
            }

            // Signature flags
            if (SigFlags != SignatureFlags.None)
            {
                dict.Set("SigFlags", PdfNumber.Int((int)SigFlags));
            }

            // Default appearance
            dict.Set("DA", PdfString.Literal(DefaultAppearance));

            // Default alignment
            if (DefaultAlignment != TextAlignment.Left)
            {
                dict.Set("Q", PdfNumber.Int((int)DefaultAlignment));
            }

            // Calculation order
            if (CalculationOrder.Count > 0)
            {
                // CO array would contain references to fields in calculation order
                // This would be populated during writing with actual field references
            }

            // Default resources
            var resources = CreateDefaultResources();
            dict.Set("DR", resources);

            return dict;
        }

        /// <summary>
        /// Creates default resources dictionary for the form.
        /// </summary>
        public PdfDictionary CreateDefaultResources()
        {
            var resources = new PdfDictionary();
            var fonts = new PdfDictionary();

            // Helvetica
            var helv = new PdfDictionary();
            helv.Set("Type", PdfName.Create("Font"));
            helv.Set("Subtype", PdfName.Create("Type1"));
            helv.Set("BaseFont", PdfName.Create("Helvetica"));
            helv.Set("Encoding", PdfName.Create("WinAnsiEncoding"));
            fonts.Set("Helv", helv);

            // Helvetica-Bold
            var helvB = new PdfDictionary();
            helvB.Set("Type", PdfName.Create("Font"));
            helvB.Set("Subtype", PdfName.Create("Type1"));
            helvB.Set("BaseFont", PdfName.Create("Helvetica-Bold"));
            helvB.Set("Encoding", PdfName.Create("WinAnsiEncoding"));
            fonts.Set("HeBo", helvB);

            // ZapfDingbats (for checkboxes and radio buttons)
            var zadb = new PdfDictionary();
            zadb.Set("Type", PdfName.Create("Font"));
            zadb.Set("Subtype", PdfName.Create("Type1"));
            zadb.Set("BaseFont", PdfName.Create("ZapfDingbats"));
            fonts.Set("ZaDb", zadb);

            resources.Set("Font", fonts);
            return resources;
        }

        /// <summary>
        /// Validates the form structure.
        /// </summary>
        public List<string> Validate()
        {
            var errors = new List<string>();

            // Check for duplicate field names
            var names = new HashSet<string>();
            foreach (var field in _fields)
            {
                if (!names.Add(field.Name))
                {
                    errors.Add($"Duplicate field name: {field.Name}");
                }
            }

            // Check required fields have values
            foreach (var field in _fields)
            {
                if ((field.FieldFlags & FieldFlags.Required) != 0)
                {
                    if (field.Value == null || (field.Value is string s && string.IsNullOrEmpty(s)))
                    {
                        errors.Add($"Required field '{field.Name}' has no value");
                    }
                }
            }

            return errors;
        }
    }
}
