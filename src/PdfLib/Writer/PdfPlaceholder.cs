using PdfLib.Parser.Objects;

namespace PdfLib.Writer
{
    /// <summary>Text that is replaced after the file was written. It remembers where it is.</summary>
    internal sealed class PdfPlaceholder : PdfObject
    {
        public PdfPlaceholder(string text)
        {
            Text = text;
        }

        public string Text { get; }

        /// <summary>Offset in the file, once it was written.</summary>
        public long Position { get; set; } = -1;

        /// <inheritdoc />
        public override string TypeName => "placeholder";

        /// <inheritdoc />
        public override string ToPdfString() => Text;

        /// <inheritdoc />
        public override object GetValue() => Text;
    }
}
