using System;
using PdfLib.Parser.Objects;

namespace PdfLib.Page
{
    /// <summary>
    /// Represents a PDF page box (MediaBox, CropBox, BleedBox, TrimBox, ArtBox).
    /// </summary>
    public sealed class PageBox
    {
        /// <summary>
        /// Gets the lower-left X coordinate.
        /// </summary>
        public double LowerLeftX { get; }

        /// <summary>
        /// Gets the lower-left Y coordinate.
        /// </summary>
        public double LowerLeftY { get; }

        /// <summary>
        /// Gets the upper-right X coordinate.
        /// </summary>
        public double UpperRightX { get; }

        /// <summary>
        /// Gets the upper-right Y coordinate.
        /// </summary>
        public double UpperRightY { get; }

        /// <summary>
        /// Gets the width of the box.
        /// </summary>
        public double Width => UpperRightX - LowerLeftX;

        /// <summary>
        /// Gets the height of the box.
        /// </summary>
        public double Height => UpperRightY - LowerLeftY;

        /// <summary>
        /// Creates a page box from coordinates.
        /// </summary>
        public PageBox(double lowerLeftX, double lowerLeftY, double upperRightX, double upperRightY)
        {
            LowerLeftX = lowerLeftX;
            LowerLeftY = lowerLeftY;
            UpperRightX = upperRightX;
            UpperRightY = upperRightY;
        }

        /// <summary>
        /// Creates a page box with specified width and height, starting from origin.
        /// </summary>
        public static PageBox Create(double width, double height, double offsetX = 0, double offsetY = 0)
        {
            return new PageBox(offsetX, offsetY, offsetX + width, offsetY + height);
        }

        /// <summary>
        /// Creates a page box from a PageSize.
        /// </summary>
        public static PageBox FromPageSize(PageSize size)
        {
            return new PageBox(0, 0, size.Width, size.Height);
        }

        /// <summary>
        /// Creates an inset version of this box.
        /// </summary>
        public PageBox Inset(double margin)
        {
            return new PageBox(
                LowerLeftX + margin,
                LowerLeftY + margin,
                UpperRightX - margin,
                UpperRightY - margin
            );
        }

        /// <summary>
        /// Creates an inset version with different margins.
        /// </summary>
        public PageBox Inset(double left, double bottom, double right, double top)
        {
            return new PageBox(
                LowerLeftX + left,
                LowerLeftY + bottom,
                UpperRightX - right,
                UpperRightY - top
            );
        }

        /// <summary>
        /// Converts to a PDF array [llx lly urx ury].
        /// </summary>
        public PdfArray ToArray()
        {
            return PdfArray.Rectangle(LowerLeftX, LowerLeftY, UpperRightX, UpperRightY);
        }

        /// <summary>
        /// Creates a PageBox from a PDF array.
        /// </summary>
        public static PageBox FromArray(PdfArray array)
        {
            if (array.Count < 4)
                throw new ArgumentException("Array must have at least 4 elements.");

            var values = array.ToDoubleArray();
            return new PageBox(values[0], values[1], values[2], values[3]);
        }

        /// <summary>
        /// Returns the rectangle as [llx, lly, urx, ury].
        /// </summary>
        public double[] ToRectangle()
        {
            return new[] { LowerLeftX, LowerLeftY, UpperRightX, UpperRightY };
        }

        public override string ToString()
        {
            return $"[{LowerLeftX} {LowerLeftY} {UpperRightX} {UpperRightY}]";
        }
    }
}
