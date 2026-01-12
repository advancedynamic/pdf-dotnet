using System;
using System.Globalization;

namespace PdfLib.Color
{
    /// <summary>
    /// CMYK color (DeviceCMYK color space).
    /// Components are stored as floats in range 0-1.
    /// Used for professional printing.
    /// </summary>
    public sealed class CmykColor : IColor
    {
        /// <summary>
        /// Gets the cyan component (0-1).
        /// </summary>
        public double Cyan { get; }

        /// <summary>
        /// Gets the magenta component (0-1).
        /// </summary>
        public double Magenta { get; }

        /// <summary>
        /// Gets the yellow component (0-1).
        /// </summary>
        public double Yellow { get; }

        /// <summary>
        /// Gets the black (key) component (0-1).
        /// </summary>
        public double Black { get; }

        /// <summary>
        /// Creates a CMYK color from 0-1 float values.
        /// </summary>
        public CmykColor(double cyan, double magenta, double yellow, double black)
        {
            Cyan = Math.Max(0.0, Math.Min(1.0, cyan));
            Magenta = Math.Max(0.0, Math.Min(1.0, magenta));
            Yellow = Math.Max(0.0, Math.Min(1.0, yellow));
            Black = Math.Max(0.0, Math.Min(1.0, black));
        }

        /// <summary>
        /// Creates from 0-100 percentage values.
        /// </summary>
        public static CmykColor FromPercent(double cyan, double magenta, double yellow, double black)
        {
            return new CmykColor(cyan / 100, magenta / 100, yellow / 100, black / 100);
        }

        // Named colors (print-optimized)
        public static CmykColor BlackColor() => new CmykColor(0, 0, 0, 1);
        public static CmykColor WhiteColor() => new CmykColor(0, 0, 0, 0);
        public static CmykColor RedColor() => new CmykColor(0, 1, 1, 0);
        public static CmykColor GreenColor() => new CmykColor(1, 0, 1, 0);
        public static CmykColor BlueColor() => new CmykColor(1, 1, 0, 0);
        public static CmykColor CyanColor() => new CmykColor(1, 0, 0, 0);
        public static CmykColor MagentaColor() => new CmykColor(0, 1, 0, 0);
        public static CmykColor YellowColor() => new CmykColor(0, 0, 1, 0);

        /// <summary>
        /// Gets CMYK values as 0-100 percentages.
        /// </summary>
        public (double Cyan, double Magenta, double Yellow, double Black) ToPercentTuple()
        {
            return (Cyan * 100, Magenta * 100, Yellow * 100, Black * 100);
        }

        /// <inheritdoc/>
        public string ColorSpace => "DeviceCMYK";

        /// <inheritdoc/>
        public double[] GetComponents() => new[] { Cyan, Magenta, Yellow, Black };

        /// <inheritdoc/>
        public string GetStrokeOperator()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0:F4} {1:F4} {2:F4} {3:F4} K",
                Cyan, Magenta, Yellow, Black);
        }

        /// <inheritdoc/>
        public string GetFillOperator()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0:F4} {1:F4} {2:F4} {3:F4} k",
                Cyan, Magenta, Yellow, Black);
        }

        /// <inheritdoc/>
        public RgbColor ToRgb()
        {
            var r = (1 - Cyan) * (1 - Black);
            var g = (1 - Magenta) * (1 - Black);
            var b = (1 - Yellow) * (1 - Black);

            return new RgbColor(r, g, b);
        }

        /// <inheritdoc/>
        public CmykColor ToCmyk() => this;

        /// <inheritdoc/>
        public GrayColor ToGray()
        {
            return ToRgb().ToGray();
        }

        /// <inheritdoc/>
        public string ToHex()
        {
            return ToRgb().ToHex();
        }

        /// <summary>
        /// Calculates total ink coverage (TAC).
        /// Print shops often require TAC less than 300%.
        /// </summary>
        public double GetTotalInkCoverage()
        {
            return (Cyan + Magenta + Yellow + Black) * 100;
        }

        /// <summary>
        /// Reduces ink coverage to a maximum percentage.
        /// Useful for print preparation.
        /// </summary>
        public CmykColor LimitInkCoverage(double maxPercent)
        {
            var current = GetTotalInkCoverage();

            if (current <= maxPercent)
            {
                return this;
            }

            var factor = maxPercent / current;
            return new CmykColor(
                Cyan * factor,
                Magenta * factor,
                Yellow * factor,
                Black * factor
            );
        }

        /// <inheritdoc/>
        public bool Equals(IColor? other)
        {
            if (other == null) return false;
            var cmyk = other.ToCmyk();
            const double epsilon = 0.001;

            return Math.Abs(Cyan - cmyk.Cyan) < epsilon
                && Math.Abs(Magenta - cmyk.Magenta) < epsilon
                && Math.Abs(Yellow - cmyk.Yellow) < epsilon
                && Math.Abs(Black - cmyk.Black) < epsilon;
        }

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            return obj is IColor color && Equals(color);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
#if NET8_0_OR_GREATER
            return HashCode.Combine(Cyan, Magenta, Yellow, Black);
#else
            unchecked
            {
                var hash = 17;
                hash = hash * 31 + Cyan.GetHashCode();
                hash = hash * 31 + Magenta.GetHashCode();
                hash = hash * 31 + Yellow.GetHashCode();
                hash = hash * 31 + Black.GetHashCode();
                return hash;
            }
#endif
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return $"CMYK({Cyan:F2}, {Magenta:F2}, {Yellow:F2}, {Black:F2})";
        }
    }
}
