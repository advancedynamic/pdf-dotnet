using System;
using System.Globalization;

namespace PdfLib.Color
{
    /// <summary>
    /// Grayscale color (DeviceGray color space).
    /// Value is stored as float in range 0-1 (0=black, 1=white).
    /// </summary>
    public sealed class GrayColor : IColor
    {
        /// <summary>
        /// Gets the gray value (0-1).
        /// </summary>
        public double Value { get; }

        /// <summary>
        /// Creates a grayscale color from 0-1 float value.
        /// </summary>
        public GrayColor(double gray)
        {
            Value = Math.Max(0.0, Math.Min(1.0, gray));
        }

        /// <summary>
        /// Creates from 0-255 integer value.
        /// </summary>
        public static GrayColor FromInt(int gray)
        {
            return new GrayColor(gray / 255.0);
        }

        /// <summary>
        /// Creates from 0-100 percentage.
        /// </summary>
        public static GrayColor FromPercent(double percent)
        {
            return new GrayColor(percent / 100);
        }

        // Named grays
        public static GrayColor Black() => new GrayColor(0);
        public static GrayColor White() => new GrayColor(1);
        public static GrayColor DarkGray() => new GrayColor(0.25);
        public static GrayColor MediumGray() => new GrayColor(0.5);
        public static GrayColor LightGray() => new GrayColor(0.75);

        /// <summary>
        /// Gets as 0-255 integer.
        /// </summary>
        public int ToInt()
        {
            return (int)Math.Round(Value * 255);
        }

        /// <summary>
        /// Gets as 0-100 percentage.
        /// </summary>
        public double ToPercent()
        {
            return Value * 100;
        }

        /// <inheritdoc/>
        public string ColorSpace => "DeviceGray";

        /// <inheritdoc/>
        public double[] GetComponents() => new[] { Value };

        /// <inheritdoc/>
        public string GetStrokeOperator()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:F4} G", Value);
        }

        /// <inheritdoc/>
        public string GetFillOperator()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:F4} g", Value);
        }

        /// <inheritdoc/>
        public RgbColor ToRgb()
        {
            return new RgbColor(Value, Value, Value);
        }

        /// <inheritdoc/>
        public CmykColor ToCmyk()
        {
            return new CmykColor(0, 0, 0, 1 - Value);
        }

        /// <inheritdoc/>
        public GrayColor ToGray() => this;

        /// <inheritdoc/>
        public string ToHex()
        {
            var value = (int)Math.Round(Value * 255);
            return string.Format("#{0:X2}{1:X2}{2:X2}", value, value, value);
        }

        /// <summary>
        /// Lightens the gray by a percentage.
        /// </summary>
        public GrayColor Lighten(double percent)
        {
            var amount = percent / 100;
            return new GrayColor(Math.Min(1, Value + (1 - Value) * amount));
        }

        /// <summary>
        /// Darkens the gray by a percentage.
        /// </summary>
        public GrayColor Darken(double percent)
        {
            var amount = percent / 100;
            return new GrayColor(Math.Max(0, Value * (1 - amount)));
        }

        /// <summary>
        /// Inverts the gray value.
        /// </summary>
        public GrayColor Invert()
        {
            return new GrayColor(1 - Value);
        }

        /// <inheritdoc/>
        public bool Equals(IColor? other)
        {
            if (other == null) return false;
            var gray = other.ToGray();
            return Math.Abs(Value - gray.Value) < 0.001;
        }

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            return obj is IColor color && Equals(color);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            return Value.GetHashCode();
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return $"Gray({Value:F2})";
        }
    }
}
