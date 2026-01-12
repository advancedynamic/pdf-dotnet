using System;
using System.Globalization;

namespace PdfLib.Color
{
    /// <summary>
    /// RGB color (DeviceRGB color space).
    /// Components are stored as floats in range 0-1.
    /// </summary>
    public sealed class RgbColor : IColor
    {
        /// <summary>
        /// Gets the red component (0-1).
        /// </summary>
        public double Red { get; }

        /// <summary>
        /// Gets the green component (0-1).
        /// </summary>
        public double Green { get; }

        /// <summary>
        /// Gets the blue component (0-1).
        /// </summary>
        public double Blue { get; }

        /// <summary>
        /// Creates an RGB color from 0-1 float values.
        /// </summary>
        public RgbColor(double red, double green, double blue)
        {
            Red = Math.Max(0.0, Math.Min(1.0, red));
            Green = Math.Max(0.0, Math.Min(1.0, green));
            Blue = Math.Max(0.0, Math.Min(1.0, blue));
        }

        /// <summary>
        /// Creates from 0-255 integer values.
        /// </summary>
        public static RgbColor FromInt(int red, int green, int blue)
        {
            return new RgbColor(red / 255.0, green / 255.0, blue / 255.0);
        }

        /// <summary>
        /// Creates from 0-1 double values.
        /// </summary>
        public static RgbColor FromDouble(double red, double green, double blue)
        {
            return new RgbColor(red, green, blue);
        }

        /// <summary>
        /// Creates from hex string (e.g., "#FF0000", "FF0000", "#F00").
        /// </summary>
        public static RgbColor FromHex(string hex)
        {
            hex = hex.TrimStart('#');

            if (hex.Length == 3)
            {
                hex = $"{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}";
            }

            if (hex.Length != 6)
            {
                throw new ArgumentException($"Invalid hex color: {hex}");
            }

            var red = int.Parse(hex.Substring(0, 2), NumberStyles.HexNumber);
            var green = int.Parse(hex.Substring(2, 2), NumberStyles.HexNumber);
            var blue = int.Parse(hex.Substring(4, 2), NumberStyles.HexNumber);

            return FromInt(red, green, blue);
        }

        /// <summary>
        /// Creates from HSL values.
        /// </summary>
        /// <param name="hue">0-360</param>
        /// <param name="saturation">0-100</param>
        /// <param name="lightness">0-100</param>
        public static RgbColor FromHsl(double hue, double saturation, double lightness)
        {
            var h = hue / 360.0;
            var s = saturation / 100.0;
            var l = lightness / 100.0;

            if (Math.Abs(s) < 0.0001)
            {
                return new RgbColor(l, l, l);
            }

            var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            var p = 2 * l - q;

            var r = HueToRgb(p, q, h + 1.0 / 3);
            var g = HueToRgb(p, q, h);
            var b = HueToRgb(p, q, h - 1.0 / 3);

            return new RgbColor(r, g, b);
        }

        private static double HueToRgb(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 1.0 / 2) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }

        // Named colors
        public static RgbColor Black() => new RgbColor(0, 0, 0);
        public static RgbColor White() => new RgbColor(1, 1, 1);
        public static RgbColor PureRed() => new RgbColor(1, 0, 0);
        public static RgbColor PureGreen() => new RgbColor(0, 1, 0);
        public static RgbColor PureBlue() => new RgbColor(0, 0, 1);
        public static RgbColor Yellow() => new RgbColor(1, 1, 0);
        public static RgbColor Cyan() => new RgbColor(0, 1, 1);
        public static RgbColor Magenta() => new RgbColor(1, 0, 1);
        public static RgbColor Gray(double value = 0.5) => new RgbColor(value, value, value);

        /// <summary>
        /// Gets RGB values as 0-255 integers.
        /// </summary>
        public (int Red, int Green, int Blue) ToIntTuple()
        {
            return (
                (int)Math.Round(Red * 255),
                (int)Math.Round(Green * 255),
                (int)Math.Round(Blue * 255)
            );
        }

        /// <inheritdoc/>
        public string ColorSpace => "DeviceRGB";

        /// <inheritdoc/>
        public double[] GetComponents() => new[] { Red, Green, Blue };

        /// <inheritdoc/>
        public string GetStrokeOperator()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:F4} {1:F4} {2:F4} RG", Red, Green, Blue);
        }

        /// <inheritdoc/>
        public string GetFillOperator()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:F4} {1:F4} {2:F4} rg", Red, Green, Blue);
        }

        /// <inheritdoc/>
        public RgbColor ToRgb() => this;

        /// <inheritdoc/>
        public CmykColor ToCmyk()
        {
            var k = 1 - Math.Max(Red, Math.Max(Green, Blue));

            if (Math.Abs(k - 1.0) < 0.0001)
            {
                return new CmykColor(0, 0, 0, 1);
            }

            var c = (1 - Red - k) / (1 - k);
            var m = (1 - Green - k) / (1 - k);
            var y = (1 - Blue - k) / (1 - k);

            return new CmykColor(c, m, y, k);
        }

        /// <inheritdoc/>
        public GrayColor ToGray()
        {
            // ITU-R BT.709 luminance formula
            var gray = 0.2126 * Red + 0.7152 * Green + 0.0722 * Blue;
            return new GrayColor(gray);
        }

        /// <inheritdoc/>
        public string ToHex()
        {
            return string.Format("#{0:X2}{1:X2}{2:X2}",
                (int)Math.Round(Red * 255),
                (int)Math.Round(Green * 255),
                (int)Math.Round(Blue * 255));
        }

        /// <summary>
        /// Lightens the color by a percentage.
        /// </summary>
        public RgbColor Lighten(double percent)
        {
            var factor = 1 + (percent / 100);
            return new RgbColor(
                Math.Min(1, Red * factor),
                Math.Min(1, Green * factor),
                Math.Min(1, Blue * factor)
            );
        }

        /// <summary>
        /// Darkens the color by a percentage.
        /// </summary>
        public RgbColor Darken(double percent)
        {
            var factor = 1 - (percent / 100);
            return new RgbColor(
                Math.Max(0, Red * factor),
                Math.Max(0, Green * factor),
                Math.Max(0, Blue * factor)
            );
        }

        /// <summary>
        /// Gets the complementary color.
        /// </summary>
        public RgbColor Complement()
        {
            return new RgbColor(1 - Red, 1 - Green, 1 - Blue);
        }

        /// <summary>
        /// Mixes with another color.
        /// </summary>
        public RgbColor Mix(IColor other, double weight = 0.5)
        {
            var rgb = other.ToRgb();
            var w = Math.Max(0, Math.Min(1, weight));

            return new RgbColor(
                Red * (1 - w) + rgb.Red * w,
                Green * (1 - w) + rgb.Green * w,
                Blue * (1 - w) + rgb.Blue * w
            );
        }

        /// <inheritdoc/>
        public bool Equals(IColor? other)
        {
            if (other == null) return false;
            var rgb = other.ToRgb();
            const double epsilon = 0.001;

            return Math.Abs(Red - rgb.Red) < epsilon
                && Math.Abs(Green - rgb.Green) < epsilon
                && Math.Abs(Blue - rgb.Blue) < epsilon;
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
            return HashCode.Combine(Red, Green, Blue);
#else
            unchecked
            {
                var hash = 17;
                hash = hash * 31 + Red.GetHashCode();
                hash = hash * 31 + Green.GetHashCode();
                hash = hash * 31 + Blue.GetHashCode();
                return hash;
            }
#endif
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return $"RGB({Red:F2}, {Green:F2}, {Blue:F2})";
        }
    }
}
