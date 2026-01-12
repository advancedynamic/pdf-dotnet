using System;

namespace PdfLib.Parser.Objects
{
    /// <summary>
    /// Abstract base class for all PDF objects.
    /// PDF supports 8 basic object types plus indirect objects.
    /// </summary>
    public abstract class PdfObject
    {
        /// <summary>
        /// Gets the PDF type name for this object.
        /// </summary>
        public abstract string TypeName { get; }

        /// <summary>
        /// Converts the object to its PDF string representation.
        /// </summary>
        public abstract string ToPdfString();

        /// <summary>
        /// Gets the native .NET value of this object.
        /// </summary>
        public abstract object? GetValue();

        /// <summary>
        /// Determines if this object is null.
        /// </summary>
        public virtual bool IsNull => false;

        /// <summary>
        /// Returns the PDF string representation.
        /// </summary>
        public override string ToString() => ToPdfString();
    }
}
