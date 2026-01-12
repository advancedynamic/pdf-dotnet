namespace PdfLib.Content.QrCode
{
    /// <summary>
    /// QR code error correction levels.
    /// Higher levels can recover more data but require larger QR codes.
    /// </summary>
    public enum ErrorCorrectionLevel
    {
        /// <summary>
        /// Low - approximately 7% error recovery capacity.
        /// Produces the smallest QR codes.
        /// </summary>
        L = 0,

        /// <summary>
        /// Medium - approximately 15% error recovery capacity.
        /// Good balance between size and error recovery. Default level.
        /// </summary>
        M = 1,

        /// <summary>
        /// Quartile - approximately 25% error recovery capacity.
        /// </summary>
        Q = 2,

        /// <summary>
        /// High - approximately 30% error recovery capacity.
        /// Produces the largest QR codes but most resilient to damage.
        /// </summary>
        H = 3
    }
}
