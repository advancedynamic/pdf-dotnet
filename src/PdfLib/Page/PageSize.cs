using System;

namespace PdfLib.Page
{
    /// <summary>
    /// Represents a page size with width and height in points.
    /// 1 point = 1/72 inch.
    /// </summary>
    public sealed class PageSize
    {
        /// <summary>
        /// Gets the width in points.
        /// </summary>
        public double Width { get; }

        /// <summary>
        /// Gets the height in points.
        /// </summary>
        public double Height { get; }

        /// <summary>
        /// Creates a page size with the specified dimensions.
        /// </summary>
        public PageSize(double width, double height)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));

            Width = width;
            Height = height;
        }

        /// <summary>
        /// Creates a landscape version of this page size.
        /// </summary>
        public PageSize Landscape()
        {
            return Width > Height ? this : new PageSize(Height, Width);
        }

        /// <summary>
        /// Creates a portrait version of this page size.
        /// </summary>
        public PageSize Portrait()
        {
            return Height > Width ? this : new PageSize(Height, Width);
        }

        /// <summary>
        /// Checks if this is a landscape orientation.
        /// </summary>
        public bool IsLandscape => Width > Height;

        /// <summary>
        /// Checks if this is a portrait orientation.
        /// </summary>
        public bool IsPortrait => Height > Width;

        // ISO A Series (ISO 216)
        public static PageSize A0() => new PageSize(2384, 3370);   // 841 x 1189 mm
        public static PageSize A1() => new PageSize(1684, 2384);   // 594 x 841 mm
        public static PageSize A2() => new PageSize(1191, 1684);   // 420 x 594 mm
        public static PageSize A3() => new PageSize(842, 1191);    // 297 x 420 mm
        public static PageSize A4() => new PageSize(595, 842);     // 210 x 297 mm
        public static PageSize A5() => new PageSize(420, 595);     // 148 x 210 mm
        public static PageSize A6() => new PageSize(298, 420);     // 105 x 148 mm

        // ISO B Series
        public static PageSize B0() => new PageSize(2835, 4008);   // 1000 x 1414 mm
        public static PageSize B1() => new PageSize(2004, 2835);   // 707 x 1000 mm
        public static PageSize B2() => new PageSize(1417, 2004);   // 500 x 707 mm
        public static PageSize B3() => new PageSize(1001, 1417);   // 353 x 500 mm
        public static PageSize B4() => new PageSize(709, 1001);    // 250 x 353 mm
        public static PageSize B5() => new PageSize(499, 709);     // 176 x 250 mm
        public static PageSize B6() => new PageSize(354, 499);     // 125 x 176 mm

        // US Sizes
        public static PageSize Letter() => new PageSize(612, 792);      // 8.5 x 11 in
        public static PageSize Legal() => new PageSize(612, 1008);      // 8.5 x 14 in
        public static PageSize Tabloid() => new PageSize(792, 1224);    // 11 x 17 in
        public static PageSize Ledger() => new PageSize(1224, 792);     // 17 x 11 in
        public static PageSize Executive() => new PageSize(522, 756);   // 7.25 x 10.5 in
        public static PageSize Statement() => new PageSize(396, 612);   // 5.5 x 8.5 in
        public static PageSize Folio() => new PageSize(612, 936);       // 8.5 x 13 in

        // Japanese JIS B Series
        public static PageSize JisB0() => new PageSize(2920, 4127);
        public static PageSize JisB1() => new PageSize(2064, 2920);
        public static PageSize JisB2() => new PageSize(1460, 2064);
        public static PageSize JisB3() => new PageSize(1032, 1460);
        public static PageSize JisB4() => new PageSize(729, 1032);
        public static PageSize JisB5() => new PageSize(516, 729);
        public static PageSize JisB6() => new PageSize(363, 516);

        /// <summary>
        /// Creates a custom page size from millimeters.
        /// </summary>
        public static PageSize FromMillimeters(double widthMm, double heightMm)
        {
            return new PageSize(widthMm * 72 / 25.4, heightMm * 72 / 25.4);
        }

        /// <summary>
        /// Creates a custom page size from inches.
        /// </summary>
        public static PageSize FromInches(double widthIn, double heightIn)
        {
            return new PageSize(widthIn * 72, heightIn * 72);
        }

        /// <summary>
        /// Creates a custom page size from points.
        /// </summary>
        public static PageSize FromPoints(double width, double height)
        {
            return new PageSize(width, height);
        }

        /// <summary>
        /// Gets the width in millimeters.
        /// </summary>
        public double WidthMm => Width * 25.4 / 72;

        /// <summary>
        /// Gets the height in millimeters.
        /// </summary>
        public double HeightMm => Height * 25.4 / 72;

        /// <summary>
        /// Gets the width in inches.
        /// </summary>
        public double WidthInches => Width / 72;

        /// <summary>
        /// Gets the height in inches.
        /// </summary>
        public double HeightInches => Height / 72;

        public override string ToString()
        {
            return $"{Width} x {Height} pt ({WidthMm:F1} x {HeightMm:F1} mm)";
        }
    }
}
