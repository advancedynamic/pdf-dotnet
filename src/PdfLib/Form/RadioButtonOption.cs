using System;
using System.Text;
using PdfLib.Parser.Objects;

namespace PdfLib.Form
{
    /// <summary>
    /// Represents a single radio button option within a group.
    /// </summary>
    public sealed class RadioButtonOption
    {
        /// <summary>
        /// Gets or sets the parent radio button group.
        /// </summary>
        public RadioButtonGroup? Group { get; set; }

        /// <summary>
        /// Gets or sets the export value for this option.
        /// </summary>
        public string ExportValue { get; set; }

        /// <summary>
        /// Gets or sets the display label.
        /// </summary>
        public string Label { get; set; }

        /// <summary>
        /// Gets or sets the X position.
        /// </summary>
        public float X { get; set; }

        /// <summary>
        /// Gets or sets the Y position.
        /// </summary>
        public float Y { get; set; }

        /// <summary>
        /// Gets or sets the width.
        /// </summary>
        public float Width { get; set; } = 16;

        /// <summary>
        /// Gets or sets the height.
        /// </summary>
        public float Height { get; set; } = 16;

        /// <summary>
        /// Gets or sets whether this option is selected.
        /// </summary>
        public bool IsSelected { get; set; }

        /// <summary>
        /// Gets or sets the page number (1-based).
        /// </summary>
        public int Page { get; set; } = 1;

        /// <summary>
        /// Gets or sets the border color.
        /// </summary>
        public float BorderColor { get; set; } = 0;

        /// <summary>
        /// Gets or sets the background color (null for transparent).
        /// </summary>
        public float? BackgroundColor { get; set; }

        /// <summary>
        /// Gets or sets the border width.
        /// </summary>
        public float BorderWidth { get; set; } = 1;

        /// <summary>
        /// Creates a new radio button option.
        /// </summary>
        public RadioButtonOption(RadioButtonGroup? group, string exportValue, string label)
        {
            Group = group;
            ExportValue = exportValue ?? throw new ArgumentNullException(nameof(exportValue));
            Label = label ?? exportValue;
        }

        /// <summary>
        /// Creates a new radio button option (factory method).
        /// </summary>
        public static RadioButtonOption Create(string exportValue, string? label = null)
        {
            return new RadioButtonOption(null, exportValue, label ?? exportValue);
        }

        /// <summary>
        /// Sets the position.
        /// </summary>
        public RadioButtonOption SetPosition(float x, float y)
        {
            X = x;
            Y = y;
            return this;
        }

        /// <summary>
        /// Sets the size.
        /// </summary>
        public RadioButtonOption SetSize(float width, float height)
        {
            Width = width;
            Height = height;
            return this;
        }

        /// <summary>
        /// Sets the page number.
        /// </summary>
        public RadioButtonOption SetPage(int page)
        {
            Page = page;
            return this;
        }

        /// <summary>
        /// Gets the rectangle array.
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
        /// Generates the selected appearance.
        /// </summary>
        public string GenerateSelectedAppearance()
        {
            var sb = new StringBuilder();

            // Draw circle background
            if (BackgroundColor.HasValue)
            {
                sb.AppendLine(FormattableString.Invariant($"{BackgroundColor.Value:F2} g"));
                DrawCircle(sb, Width / 2, Height / 2, Math.Min(Width, Height) / 2 - 1, true);
            }

            // Draw circle border
            sb.AppendLine(FormattableString.Invariant($"{BorderColor:F2} G"));
            sb.AppendLine(FormattableString.Invariant($"{BorderWidth:F2} w"));
            DrawCircle(sb, Width / 2, Height / 2, Math.Min(Width, Height) / 2 - BorderWidth, false);

            // Draw inner filled circle (selected indicator)
            sb.AppendLine("0 g");
            DrawCircle(sb, Width / 2, Height / 2, Math.Min(Width, Height) / 4, true);

            return sb.ToString();
        }

        /// <summary>
        /// Generates the unselected appearance.
        /// </summary>
        public string GenerateUnselectedAppearance()
        {
            var sb = new StringBuilder();

            // Draw circle background
            if (BackgroundColor.HasValue)
            {
                sb.AppendLine(FormattableString.Invariant($"{BackgroundColor.Value:F2} g"));
                DrawCircle(sb, Width / 2, Height / 2, Math.Min(Width, Height) / 2 - 1, true);
            }

            // Draw circle border
            sb.AppendLine(FormattableString.Invariant($"{BorderColor:F2} G"));
            sb.AppendLine(FormattableString.Invariant($"{BorderWidth:F2} w"));
            DrawCircle(sb, Width / 2, Height / 2, Math.Min(Width, Height) / 2 - BorderWidth, false);

            return sb.ToString();
        }

        private static void DrawCircle(StringBuilder sb, float cx, float cy, float r, bool fill)
        {
            // Approximate circle with bezier curves
            // Magic number for bezier control points: 4/3 * tan(pi/8) ≈ 0.5523
            var k = 0.5523f * r;

            sb.AppendLine(FormattableString.Invariant($"{cx + r:F2} {cy:F2} m"));
            sb.AppendLine(FormattableString.Invariant($"{cx + r:F2} {cy + k:F2} {cx + k:F2} {cy + r:F2} {cx:F2} {cy + r:F2} c"));
            sb.AppendLine(FormattableString.Invariant($"{cx - k:F2} {cy + r:F2} {cx - r:F2} {cy + k:F2} {cx - r:F2} {cy:F2} c"));
            sb.AppendLine(FormattableString.Invariant($"{cx - r:F2} {cy - k:F2} {cx - k:F2} {cy - r:F2} {cx:F2} {cy - r:F2} c"));
            sb.AppendLine(FormattableString.Invariant($"{cx + k:F2} {cy - r:F2} {cx + r:F2} {cy - k:F2} {cx + r:F2} {cy:F2} c"));
            sb.AppendLine(fill ? "f" : "s");
        }

        /// <summary>
        /// Converts to a widget annotation dictionary.
        /// </summary>
        public PdfDictionary ToWidgetDictionary(PdfReference parentRef, PdfReference? pageRef = null)
        {
            var dict = new PdfDictionary();

            dict.Set("Type", PdfName.Create("Annot"));
            dict.Set("Subtype", PdfName.Create("Widget"));
            dict.Set("Rect", GetRect());
            dict.Set("Parent", parentRef);
            dict.Set("F", PdfNumber.Int((int)AnnotationFlags.Print));

            // Appearance state
            var currentState = IsSelected ? PdfName.Create(ExportValue) : PdfName.Create("Off");
            dict.Set("AS", currentState);

            if (pageRef != null)
            {
                dict.Set("P", pageRef);
            }

            // Appearance characteristics
            var mk = new PdfDictionary();
            mk.Set("BC", new PdfArray(new PdfObject[] { PdfNumber.Real(BorderColor) }));
            if (BackgroundColor.HasValue)
            {
                mk.Set("BG", new PdfArray(new PdfObject[] { PdfNumber.Real(BackgroundColor.Value) }));
            }
            dict.Set("MK", mk);

            return dict;
        }

        /// <summary>
        /// Creates appearance streams for this option.
        /// </summary>
        public PdfDictionary CreateAppearancesDictionary()
        {
            var ap = new PdfDictionary();
            var normal = new PdfDictionary();

            // Create selected appearance
            var onContent = GenerateSelectedAppearance();
            var onData = Encoding.GetEncoding("ISO-8859-1").GetBytes(onContent);
            var onStream = new PdfStream(new PdfDictionary(), onData, false);
            SetupAppearanceStream(onStream);

            // Create unselected appearance
            var offContent = GenerateUnselectedAppearance();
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
