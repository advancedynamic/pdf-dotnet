using System;
using System.Globalization;

namespace PdfLib.Parser.Objects
{
    /// <summary>
    /// Represents a PDF numeric object (integer or real).
    /// </summary>
    public sealed class PdfNumber : PdfObject
    {
        private readonly double _value;
        private readonly bool _isInteger;

        /// <summary>
        /// Gets the numeric value as a double.
        /// </summary>
        public double Value => _value;

        /// <summary>
        /// Gets whether this is an integer value.
        /// </summary>
        public bool IsInteger => _isInteger;

        /// <summary>
        /// Gets the value as an integer.
        /// </summary>
        public int IntValue => (int)_value;

        /// <summary>
        /// Gets the value as a long.
        /// </summary>
        public long LongValue => (long)_value;

        /// <summary>
        /// Gets the value as a float.
        /// </summary>
        public float FloatValue => (float)_value;

        private PdfNumber(double value, bool isInteger)
        {
            _value = value;
            _isInteger = isInteger;
        }

        /// <inheritdoc />
        public override string TypeName => _isInteger ? "integer" : "real";

        /// <inheritdoc />
        public override string ToPdfString()
        {
            if (_isInteger)
            {
                return ((long)_value).ToString(CultureInfo.InvariantCulture);
            }

            // Format with up to 6 decimal places, removing trailing zeros
            var result = _value.ToString("0.######", CultureInfo.InvariantCulture);
            return result;
        }

        /// <inheritdoc />
        public override object GetValue() => _isInteger ? (object)IntValue : _value;

        /// <summary>
        /// Creates a PdfNumber from an integer.
        /// </summary>
        public static PdfNumber Int(int value) => new PdfNumber(value, true);

        /// <summary>
        /// Creates a PdfNumber from an integer (alias for Int).
        /// </summary>
        public static PdfNumber FromInt(int value) => new PdfNumber(value, true);

        /// <summary>
        /// Creates a PdfNumber from a long.
        /// </summary>
        public static PdfNumber Int(long value) => new PdfNumber(value, true);

        /// <summary>
        /// Creates a PdfNumber from a long (alias for Int).
        /// </summary>
        public static PdfNumber FromInt(long value) => new PdfNumber(value, true);

        /// <summary>
        /// Creates a PdfNumber from a double.
        /// </summary>
        public static PdfNumber Real(double value) => new PdfNumber(value, false);

        /// <summary>
        /// Creates a PdfNumber from a float.
        /// </summary>
        public static PdfNumber Real(float value) => new PdfNumber(value, false);

        /// <summary>
        /// Creates a PdfNumber, automatically determining if it's an integer.
        /// </summary>
        public static PdfNumber Create(double value)
        {
            var isInteger = Math.Abs(value % 1) < double.Epsilon;
            return new PdfNumber(value, isInteger);
        }

        /// <summary>
        /// Parses a PDF number from a string.
        /// </summary>
        public static PdfNumber Parse(string s)
        {
            if (s.Contains("."))
            {
                return Real(double.Parse(s, CultureInfo.InvariantCulture));
            }
            return Int(long.Parse(s, CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Implicit conversion from int.
        /// </summary>
        public static implicit operator PdfNumber(int value) => Int(value);

        /// <summary>
        /// Implicit conversion from double.
        /// </summary>
        public static implicit operator PdfNumber(double value) => Real(value);

        /// <summary>
        /// Implicit conversion to double.
        /// </summary>
        public static implicit operator double(PdfNumber num) => num.Value;

        /// <summary>
        /// Implicit conversion to int.
        /// </summary>
        public static implicit operator int(PdfNumber num) => num.IntValue;
    }
}
