using PdfLib.Color;

namespace PdfLib.Content.QrCode
{
    /// <summary>
    /// Configuration options for QR code generation.
    /// </summary>
    public sealed class QrCodeOptions
    {
        /// <summary>
        /// Gets or sets the error correction level.
        /// Default is Medium (M).
        /// </summary>
        public ErrorCorrectionLevel ErrorCorrection { get; set; } = ErrorCorrectionLevel.M;

        /// <summary>
        /// Gets or sets the size of each module (dot) in PDF points.
        /// Default is 3.0 points.
        /// </summary>
        public double ModuleSize { get; set; } = 3.0;

        /// <summary>
        /// Gets or sets the quiet zone (margin) size in modules.
        /// QR code specification recommends at least 4 modules.
        /// Default is 4.
        /// </summary>
        public int QuietZone { get; set; } = 4;

        /// <summary>
        /// Gets or sets the foreground (dark module) color.
        /// Default is black.
        /// </summary>
        public IColor ForegroundColor { get; set; } = RgbColor.Black();

        /// <summary>
        /// Gets or sets the background (light module) color.
        /// Default is white.
        /// </summary>
        public IColor BackgroundColor { get; set; } = RgbColor.White();

        /// <summary>
        /// Gets or sets the character encoding for the QR code content.
        /// Default is UTF-8.
        /// </summary>
        public string CharacterSet { get; set; } = "UTF-8";

        /// <summary>
        /// Creates a new QrCodeOptions instance with default values.
        /// </summary>
        public static QrCodeOptions Default() => new QrCodeOptions();

        /// <summary>
        /// Creates options for a small QR code (module size 2, quiet zone 2).
        /// </summary>
        public static QrCodeOptions Small() => new QrCodeOptions
        {
            ModuleSize = 2.0,
            QuietZone = 2
        };

        /// <summary>
        /// Creates options for a large QR code (module size 5, quiet zone 4).
        /// </summary>
        public static QrCodeOptions Large() => new QrCodeOptions
        {
            ModuleSize = 5.0,
            QuietZone = 4
        };

        /// <summary>
        /// Creates options with high error correction for durability.
        /// </summary>
        public static QrCodeOptions HighErrorCorrection() => new QrCodeOptions
        {
            ErrorCorrection = ErrorCorrectionLevel.H
        };
    }
}
