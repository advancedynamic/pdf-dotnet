using System;

namespace PdfLib.Parser.Objects
{
    /// <summary>
    /// Represents a PDF indirect object reference.
    /// References point to indirect objects elsewhere in the document.
    /// </summary>
    public sealed class PdfReference : PdfObject, IEquatable<PdfReference>
    {
        /// <summary>
        /// Gets the object number.
        /// </summary>
        public int ObjectNumber { get; }

        /// <summary>
        /// Gets the generation number.
        /// </summary>
        public int Generation { get; }

        /// <summary>
        /// Creates a new PDF reference.
        /// </summary>
        public PdfReference(int objectNumber, int generation = 0)
        {
            if (objectNumber < 0)
                throw new ArgumentOutOfRangeException(nameof(objectNumber), "Object number must be non-negative.");
            if (generation < 0)
                throw new ArgumentOutOfRangeException(nameof(generation), "Generation must be non-negative.");

            ObjectNumber = objectNumber;
            Generation = generation;
        }

        /// <inheritdoc />
        public override string TypeName => "reference";

        /// <inheritdoc />
        public override string ToPdfString() => $"{ObjectNumber} {Generation} R";

        /// <inheritdoc />
        public override object GetValue() => (ObjectNumber, Generation);

        /// <summary>
        /// Gets the indirect object definition string (e.g., "5 0 obj").
        /// </summary>
        public string ToObjectDefinition() => $"{ObjectNumber} {Generation} obj";

        /// <summary>
        /// Creates a PDF reference.
        /// </summary>
        public static PdfReference Create(int objectNumber, int generation = 0)
            => new PdfReference(objectNumber, generation);

        /// <summary>
        /// Parses a reference string (e.g., "5 0 R").
        /// </summary>
        public static PdfReference Parse(string s)
        {
            var parts = s.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || parts[2].ToUpperInvariant() != "R")
                throw new FormatException($"Invalid reference format: {s}");

            return new PdfReference(int.Parse(parts[0]), int.Parse(parts[1]));
        }

        public bool Equals(PdfReference? other)
        {
            if (other is null) return false;
            return ObjectNumber == other.ObjectNumber && Generation == other.Generation;
        }

        public override bool Equals(object? obj) => Equals(obj as PdfReference);

        public override int GetHashCode()
        {
#if NET8_0_OR_GREATER
            return HashCode.Combine(ObjectNumber, Generation);
#else
            unchecked
            {
                return (ObjectNumber * 397) ^ Generation;
            }
#endif
        }

        public static bool operator ==(PdfReference? left, PdfReference? right)
        {
            if (left is null) return right is null;
            return left.Equals(right);
        }

        public static bool operator !=(PdfReference? left, PdfReference? right) => !(left == right);
    }
}
