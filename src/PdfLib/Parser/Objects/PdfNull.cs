using System;

namespace PdfLib.Parser.Objects
{
    /// <summary>
    /// Represents a PDF null object.
    /// </summary>
    public sealed class PdfNull : PdfObject
    {
        /// <summary>
        /// Singleton instance of PdfNull.
        /// </summary>
        public static readonly PdfNull Instance = new PdfNull();

        private PdfNull()
        {
        }

        /// <inheritdoc />
        public override string TypeName => "null";

        /// <inheritdoc />
        public override bool IsNull => true;

        /// <inheritdoc />
        public override string ToPdfString() => "null";

        /// <inheritdoc />
        public override object? GetValue() => null;

        /// <summary>
        /// Creates a PdfNull instance.
        /// </summary>
        public static PdfNull Create() => Instance;
    }
}
