#if !NO_ZXING
namespace PdfLib.Content.QrCode
{
    /// <summary>
    /// Renders QR code matrix to PDF vector graphics.
    /// Uses optimized horizontal run-length encoding for smaller output.
    /// </summary>
    internal static class QrCodeRenderer
    {
        /// <summary>
        /// Renders the QR matrix to a content stream as filled rectangles.
        /// </summary>
        /// <param name="matrix">The QR code matrix (true = dark module).</param>
        /// <param name="stream">The content stream to render to.</param>
        /// <param name="x">X coordinate of bottom-left corner.</param>
        /// <param name="y">Y coordinate of bottom-left corner.</param>
        /// <param name="options">QR code options.</param>
        public static void Render(bool[,] matrix, ContentStream stream, double x, double y, QrCodeOptions options)
        {
            var moduleCount = matrix.GetLength(0);
            var moduleSize = options.ModuleSize;
            var quietZone = options.QuietZone;
            var totalSize = (moduleCount + 2 * quietZone) * moduleSize;

            // Save graphics state
            stream.SaveState();

            // Draw background rectangle (quiet zone + QR area)
            stream.SetFillColor(options.BackgroundColor);
            stream.Rectangle(x, y, totalSize, totalSize);
            stream.Fill();

            // Set foreground color for modules
            stream.SetFillColor(options.ForegroundColor);

            // Calculate offset for quiet zone
            var offsetX = x + quietZone * moduleSize;
            var offsetY = y + quietZone * moduleSize;

            // Render using horizontal run-length optimization
            // This merges consecutive dark modules into single rectangles
            RenderOptimized(matrix, stream, offsetX, offsetY, moduleCount, moduleSize);

            // Restore graphics state
            stream.RestoreState();
        }

        /// <summary>
        /// Renders with horizontal run-length optimization.
        /// Merges consecutive dark modules in each row into single rectangles.
        /// </summary>
        private static void RenderOptimized(bool[,] matrix, ContentStream stream,
            double offsetX, double offsetY, int moduleCount, double moduleSize)
        {
            // PDF coordinate system has Y increasing upward, but QR matrix
            // has row 0 at the top. We need to flip the Y coordinate.
            for (int row = 0; row < moduleCount; row++)
            {
                int col = 0;
                while (col < moduleCount)
                {
                    // Skip white modules
                    if (!matrix[col, row])
                    {
                        col++;
                        continue;
                    }

                    // Found a dark module, count consecutive dark modules
                    int runStart = col;
                    while (col < moduleCount && matrix[col, row])
                    {
                        col++;
                    }
                    int runLength = col - runStart;

                    // Calculate rectangle position
                    // Y is flipped: top row (0) should be at highest Y position
                    var rectX = offsetX + runStart * moduleSize;
                    var rectY = offsetY + (moduleCount - 1 - row) * moduleSize;
                    var rectWidth = runLength * moduleSize;
                    var rectHeight = moduleSize;

                    // Draw the rectangle
                    stream.Rectangle(rectX, rectY, rectWidth, rectHeight);
                }
            }

            // Fill all rectangles at once
            stream.Fill();
        }
    }
}
#endif
