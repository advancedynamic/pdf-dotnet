using System;

namespace PdfLib.Parser.Objects
{
    /// <summary>
    /// Represents a PDF boolean object (true or false).
    /// </summary>
    public sealed class PdfBoolean : PdfObject
    {
        /// <summary>
        /// Singleton instance for true.
        /// </summary>
        public static readonly PdfBoolean True = new PdfBoolean(true);

        /// <summary>
        /// Singleton instance for false.
        /// </summary>
        public static readonly PdfBoolean False = new PdfBoolean(false);

        /// <summary>
        /// Gets the boolean value.
        /// </summary>
        public bool Value { get; }

        private PdfBoolean(bool value)
        {
            Value = value;
        }

        /// <inheritdoc />
        public override string TypeName => "boolean";

        /// <inheritdoc />
        public override string ToPdfString() => Value ? "true" : "false";

        /// <inheritdoc />
        public override object GetValue() => Value;

        /// <summary>
        /// Creates a PdfBoolean from a boolean value.
        /// </summary>
        public static PdfBoolean Create(bool value) => value ? True : False;

        /// <summary>
        /// Implicit conversion from bool.
        /// </summary>
        public static implicit operator PdfBoolean(bool value) => Create(value);

        /// <summary>
        /// Implicit conversion to bool.
        /// </summary>
        public static implicit operator bool(PdfBoolean pdfBool) => pdfBool.Value;
    }
}
