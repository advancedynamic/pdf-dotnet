using System;
using PdfLib.Parser.Objects;

namespace PdfLib.Form
{
    /// <summary>
    /// Field flags for PDF form fields.
    /// </summary>
    [Flags]
    public enum FieldFlags
    {
        None = 0,
        ReadOnly = 1 << 0,
        Required = 1 << 1,
        NoExport = 1 << 2,
        Multiline = 1 << 12,       // Text fields
        Password = 1 << 13,        // Text fields
        NoToggleToOff = 1 << 14,   // Radio buttons
        Radio = 1 << 15,           // Buttons
        Pushbutton = 1 << 16,      // Buttons
        Combo = 1 << 17,           // Choice fields (dropdown)
        Edit = 1 << 18,            // Choice fields (editable)
        Sort = 1 << 19,            // Choice fields
        FileSelect = 1 << 20,      // Text fields
        MultiSelect = 1 << 21,     // Choice fields
        DoNotSpellCheck = 1 << 22, // Text/Choice fields
        DoNotScroll = 1 << 23,     // Text fields
        Comb = 1 << 24,            // Text fields
        RichText = 1 << 25,        // Text fields
        CommitOnSelChange = 1 << 26 // Choice fields
    }

    /// <summary>
    /// Annotation flags for PDF form fields.
    /// </summary>
    [Flags]
    public enum AnnotationFlags
    {
        None = 0,
        Invisible = 1 << 0,
        Hidden = 1 << 1,
        Print = 1 << 2,
        NoZoom = 1 << 3,
        NoRotate = 1 << 4,
        NoView = 1 << 5,
        ReadOnly = 1 << 6,
        Locked = 1 << 7,
        ToggleNoView = 1 << 8,
        LockedContents = 1 << 9
    }

    /// <summary>
    /// Text alignment for form fields.
    /// </summary>
    public enum TextAlignment
    {
        Left = 0,
        Center = 1,
        Right = 2
    }

    /// <summary>
    /// Abstract base class for PDF form fields.
    /// </summary>
    public abstract class FormField
    {
        /// <summary>
        /// Gets or sets the field name.
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the page number (1-based).
        /// </summary>
        public int Page { get; set; } = 1;

        /// <summary>
        /// Gets or sets the X position (from left).
        /// </summary>
        public float X { get; set; }

        /// <summary>
        /// Gets or sets the Y position (from bottom).
        /// </summary>
        public float Y { get; set; }

        /// <summary>
        /// Gets or sets the field width.
        /// </summary>
        public float Width { get; set; }

        /// <summary>
        /// Gets or sets the field height.
        /// </summary>
        public float Height { get; set; }

        /// <summary>
        /// Gets or sets the field flags.
        /// </summary>
        public FieldFlags FieldFlags { get; set; } = FieldFlags.None;

        /// <summary>
        /// Gets or sets the annotation flags.
        /// </summary>
        public AnnotationFlags AnnotationFlags { get; set; } = AnnotationFlags.Print;

        /// <summary>
        /// Gets or sets the font name.
        /// </summary>
        public string FontName { get; set; } = "Helv";

        /// <summary>
        /// Gets or sets the font size.
        /// </summary>
        public float FontSize { get; set; } = 12;

        /// <summary>
        /// Gets or sets the text color (grayscale 0-1).
        /// </summary>
        public float TextColor { get; set; } = 0;

        /// <summary>
        /// Gets or sets the background color (null for transparent).
        /// </summary>
        public float? BackgroundColor { get; set; }

        /// <summary>
        /// Gets or sets the border color (null for no border).
        /// </summary>
        public float? BorderColor { get; set; } = 0;

        /// <summary>
        /// Gets or sets the border width.
        /// </summary>
        public float BorderWidth { get; set; } = 1;

        /// <summary>
        /// Gets or sets the text alignment.
        /// </summary>
        public TextAlignment Alignment { get; set; } = TextAlignment.Left;

        /// <summary>
        /// Gets or sets the tooltip text.
        /// </summary>
        public string? Tooltip { get; set; }

        /// <summary>
        /// Creates a new form field.
        /// </summary>
        protected FormField(string name)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
        }

        /// <summary>
        /// Gets the field type identifier.
        /// </summary>
        public abstract string FieldType { get; }

        /// <summary>
        /// Gets or sets the field value.
        /// </summary>
        public abstract object? Value { get; set; }

        /// <summary>
        /// Generates the appearance stream content.
        /// </summary>
        public abstract string GenerateAppearance();

        /// <summary>
        /// Sets the field position.
        /// </summary>
        public FormField SetPosition(float x, float y)
        {
            X = x;
            Y = y;
            return this;
        }

        /// <summary>
        /// Sets the field size.
        /// </summary>
        public FormField SetSize(float width, float height)
        {
            Width = width;
            Height = height;
            return this;
        }

        /// <summary>
        /// Sets whether the field is required.
        /// </summary>
        public FormField SetRequired(bool required = true)
        {
            if (required)
                FieldFlags |= FieldFlags.Required;
            else
                FieldFlags &= ~FieldFlags.Required;
            return this;
        }

        /// <summary>
        /// Sets whether the field is read-only.
        /// </summary>
        public FormField SetReadOnly(bool readOnly = true)
        {
            if (readOnly)
                FieldFlags |= FieldFlags.ReadOnly;
            else
                FieldFlags &= ~FieldFlags.ReadOnly;
            return this;
        }

        /// <summary>
        /// Sets the font for this field.
        /// </summary>
        public FormField SetFont(string fontName, float fontSize)
        {
            FontName = fontName;
            FontSize = fontSize;
            return this;
        }

        /// <summary>
        /// Sets the page number (1-based).
        /// </summary>
        public FormField SetPage(int page)
        {
            Page = page;
            return this;
        }

        /// <summary>
        /// Gets the rectangle array [x1, y1, x2, y2].
        /// </summary>
        public PdfArray GetRect()
        {
            return new PdfArray(new PdfObject[]
            {
                PdfNumber.Real(X),
                PdfNumber.Real(Y),
                PdfNumber.Real(X + Width),
                PdfNumber.Real(Y + Height)
            });
        }

        /// <summary>
        /// Gets the default appearance string.
        /// </summary>
        public string GetDefaultAppearance()
        {
            return FormattableString.Invariant($"{PdfName.Create(FontName).ToPdfString()} {FontSize:F1} Tf {TextColor:F2} g");
        }

        /// <summary>
        /// Converts the field to a widget annotation dictionary.
        /// </summary>
        public virtual PdfDictionary ToWidgetDictionary(PdfReference? pageRef = null)
        {
            var dict = new PdfDictionary();

            // Common entries
            dict.Set("Type", PdfName.Create("Annot"));
            dict.Set("Subtype", PdfName.Create("Widget"));
            dict.Set("FT", PdfName.Create(FieldType));
            dict.Set("T", PdfString.FromText(Name));
            dict.Set("Rect", GetRect());

            if (FieldFlags != FieldFlags.None)
            {
                dict.Set("Ff", PdfNumber.Int((int)FieldFlags));
            }

            if (AnnotationFlags != AnnotationFlags.None)
            {
                dict.Set("F", PdfNumber.Int((int)AnnotationFlags));
            }

            dict.Set("DA", PdfString.Literal(GetDefaultAppearance()));

            if (Alignment != TextAlignment.Left)
            {
                dict.Set("Q", PdfNumber.Int((int)Alignment));
            }

            if (Tooltip != null)
            {
                dict.Set("TU", PdfString.FromText(Tooltip));
            }

            if (pageRef != null)
            {
                dict.Set("P", pageRef);
            }

            // Border style
            if (BorderColor.HasValue || BorderWidth > 0)
            {
                var bs = new PdfDictionary();
                bs.Set("W", PdfNumber.Real(BorderWidth));
                bs.Set("S", PdfName.Create("S")); // Solid border
                dict.Set("BS", bs);
            }

            // Appearance characteristics
            var mk = new PdfDictionary();
            if (BorderColor.HasValue)
            {
                mk.Set("BC", new PdfArray(new PdfObject[] { PdfNumber.Real(BorderColor.Value) }));
            }
            if (BackgroundColor.HasValue)
            {
                mk.Set("BG", new PdfArray(new PdfObject[] { PdfNumber.Real(BackgroundColor.Value) }));
            }
            if (mk.Count > 0)
            {
                dict.Set("MK", mk);
            }

            return dict;
        }

        /// <summary>
        /// Creates the appearance stream dictionary.
        /// </summary>
        public PdfStream CreateAppearanceStream()
        {
            var content = GenerateAppearance();
            var data = System.Text.Encoding.GetEncoding("ISO-8859-1").GetBytes(content);

            var stream = new PdfStream(new PdfDictionary(), data, false);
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

            // Add font resources
            var resources = new PdfDictionary();
            var fonts = new PdfDictionary();
            var font = new PdfDictionary();
            font.Set("Type", PdfName.Create("Font"));
            font.Set("Subtype", PdfName.Create("Type1"));
            font.Set("BaseFont", PdfName.Create("Helvetica"));
            fonts.Set(FontName, font);
            resources.Set("Font", fonts);
            stream.Set("Resources", resources);

            return stream;
        }
    }
}
