using System;

namespace PdfLib.Color
{
    /// <summary>
    /// Interface for PDF color values.
    /// PDF supports multiple color spaces:
    /// - DeviceGray: Single value 0-1 (black to white)
    /// - DeviceRGB: Three values 0-1 (red, green, blue)
    /// - DeviceCMYK: Four values 0-1 (cyan, magenta, yellow, black)
    /// </summary>
    public interface IColor : IEquatable<IColor>
    {
        /// <summary>
        /// Gets the color space name for PDF output.
        /// </summary>
        string ColorSpace { get; }

        /// <summary>
        /// Gets the color components as array of floats (0-1).
        /// </summary>
        double[] GetComponents();

        /// <summary>
        /// Gets the PDF operator for setting stroke color.
        /// </summary>
        string GetStrokeOperator();

        /// <summary>
        /// Gets the PDF operator for setting fill color.
        /// </summary>
        string GetFillOperator();

        /// <summary>
        /// Converts to RGB color.
        /// </summary>
        RgbColor ToRgb();

        /// <summary>
        /// Converts to CMYK color.
        /// </summary>
        CmykColor ToCmyk();

        /// <summary>
        /// Converts to Grayscale.
        /// </summary>
        GrayColor ToGray();

        /// <summary>
        /// Gets CSS-compatible hex color string.
        /// </summary>
        string ToHex();
    }
}
