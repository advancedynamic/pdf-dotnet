using System;
using System.Collections.Generic;
using PdfLib.Parser.Objects;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// PDF Cropper - Modify page boxes (MediaBox, CropBox, BleedBox, TrimBox, ArtBox).
    /// Properly preserves page content, resources, fonts, and images.
    /// </summary>
    /// <example>
    /// <code>
    /// var cropper = new Cropper("document.pdf");
    /// cropper.SetCropBox(50, 50, 545, 742)  // Add 50pt margins
    ///        .Save("cropped.pdf");
    ///
    /// // Or resize to standard size
    /// cropper.ResizeTo("A4")
    ///        .Save("resized.pdf");
    /// </code>
    /// </example>
    public sealed class Cropper
    {
        // Standard page sizes in points (72 points = 1 inch)
        public static readonly double[] SizeA0 = { 2384, 3370 };
        public static readonly double[] SizeA1 = { 1684, 2384 };
        public static readonly double[] SizeA2 = { 1191, 1684 };
        public static readonly double[] SizeA3 = { 842, 1191 };
        public static readonly double[] SizeA4 = { 595, 842 };
        public static readonly double[] SizeA5 = { 420, 595 };
        public static readonly double[] SizeA6 = { 298, 420 };
        public static readonly double[] SizeLetter = { 612, 792 };
        public static readonly double[] SizeLegal = { 612, 1008 };
        public static readonly double[] SizeTabloid = { 792, 1224 };

        // Position constants for cropping alignment
        public const string PositionCenter = "center";
        public const string PositionTopLeft = "top-left";
        public const string PositionTopRight = "top-right";
        public const string PositionBottomLeft = "bottom-left";
        public const string PositionBottomRight = "bottom-right";

        private static readonly Dictionary<string, double[]> Sizes = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "A0", SizeA0 },
            { "A1", SizeA1 },
            { "A2", SizeA2 },
            { "A3", SizeA3 },
            { "A4", SizeA4 },
            { "A5", SizeA5 },
            { "A6", SizeA6 },
            { "LETTER", SizeLetter },
            { "LEGAL", SizeLegal },
            { "TABLOID", SizeTabloid }
        };

        private LoadedDocument? _document;
        private readonly Dictionary<int, Dictionary<string, double[]>> _pageBoxes = new Dictionary<int, Dictionary<string, double[]>>();

        /// <summary>
        /// Creates a new Cropper instance.
        /// </summary>
        public Cropper()
        {
        }

        /// <summary>
        /// Creates a new Cropper instance with a file.
        /// </summary>
        public Cropper(string filePath)
        {
            LoadFile(filePath);
        }

        /// <summary>
        /// Load PDF from file.
        /// </summary>
        public Cropper LoadFile(string filePath)
        {
            return Use(LoadedDocument.FromFile(filePath));
        }

        /// <summary>
        /// Load PDF from string content.
        /// </summary>
        public Cropper LoadContent(string content)
        {
            return Use(LoadedDocument.FromString(content));
        }

        /// <summary>
        /// Load PDF from byte array. The array must not be changed afterwards.
        /// </summary>
        public Cropper LoadContent(byte[] content)
        {
            return Use(LoadedDocument.FromBytes(content));
        }

        /// <summary>
        /// Get total page count.
        /// </summary>
        public int GetPageCount()
        {
            return Document.PageCount;
        }

        /// <summary>
        /// Set MediaBox for pages.
        /// </summary>
        public Cropper SetMediaBox(double llx, double lly, double urx, double ury, object? pages = null)
        {
            return SetBox("MediaBox", llx, lly, urx, ury, pages);
        }

        /// <summary>
        /// Set CropBox for pages.
        /// </summary>
        public Cropper SetCropBox(double llx, double lly, double urx, double ury, object? pages = null)
        {
            return SetBox("CropBox", llx, lly, urx, ury, pages);
        }

        /// <summary>
        /// Set BleedBox for pages.
        /// </summary>
        public Cropper SetBleedBox(double llx, double lly, double urx, double ury, object? pages = null)
        {
            return SetBox("BleedBox", llx, lly, urx, ury, pages);
        }

        /// <summary>
        /// Set TrimBox for pages.
        /// </summary>
        public Cropper SetTrimBox(double llx, double lly, double urx, double ury, object? pages = null)
        {
            return SetBox("TrimBox", llx, lly, urx, ury, pages);
        }

        /// <summary>
        /// Set ArtBox for pages.
        /// </summary>
        public Cropper SetArtBox(double llx, double lly, double urx, double ury, object? pages = null)
        {
            return SetBox("ArtBox", llx, lly, urx, ury, pages);
        }

        /// <summary>
        /// Crop to specific dimensions.
        /// </summary>
        public Cropper CropTo(double width, double height, object? pages = null, string position = PositionCenter)
        {
            foreach (var number in PageSelection.Resolve(pages, Document.PageCount))
            {
                var box = GetMediaBox(number);
                var (x, y) = CalculateCropPosition(position, box[2] - box[0], box[3] - box[1], width, height);
                // A page cannot be larger than its MediaBox.
                SetBox("CropBox", box[0] + Math.Max(0, x), box[1] + Math.Max(0, y),
                    Math.Min(box[2], box[0] + x + width), Math.Min(box[3], box[1] + y + height), new[] { number });
            }

            return this;
        }

        /// <summary>
        /// Crop to standard size.
        /// </summary>
        public Cropper CropToSize(string size, object? pages = null, string position = PositionCenter)
        {
            var dimensions = GetPageSizeDimensions(size);
            if (dimensions == null)
            {
                throw new ArgumentException($"Unknown page size: {size}");
            }

            return CropTo(dimensions[0], dimensions[1], pages, position);
        }

        /// <summary>
        /// Resize pages to standard size (changes MediaBox).
        /// </summary>
        public Cropper ResizeTo(string size, object? pages = null)
        {
            var dimensions = GetPageSizeDimensions(size);
            if (dimensions == null)
            {
                throw new ArgumentException($"Unknown page size: {size}");
            }

            return ResizeToCustom(dimensions[0], dimensions[1], pages);
        }

        /// <summary>
        /// Resize pages to custom dimensions (changes MediaBox).
        /// </summary>
        public Cropper ResizeToCustom(double width, double height, object? pages = null)
        {
            return SetMediaBox(0, 0, width, height, pages);
        }

        /// <summary>
        /// Add uniform margin to all sides.
        /// </summary>
        public Cropper AddMargin(double margin, object? pages = null)
        {
            return AddMargins(margin, margin, margin, margin, pages);
        }

        /// <summary>
        /// Add different margins to each side.
        /// </summary>
        public Cropper AddMargins(double top, double right, double bottom, double left, object? pages = null)
        {
            foreach (var number in PageSelection.Resolve(pages, Document.PageCount))
            {
                var box = GetMediaBox(number);
                SetBox("CropBox", box[0] + left, box[1] + bottom, box[2] - right, box[3] - top, new[] { number });
            }

            return this;
        }

        /// <summary>
        /// Remove margins by expanding CropBox to MediaBox.
        /// </summary>
        public Cropper RemoveMargins(object? pages = null)
        {
            return AddMargins(0, 0, 0, 0, pages);
        }

        /// <summary>
        /// Get MediaBox for a specific page.
        /// </summary>
        public double[] GetMediaBox(int pageNum)
        {
            return GetBox("MediaBox", pageNum) ?? Document.GetMediaBox(pageNum);
        }

        /// <summary>
        /// Get all boxes for a specific page.
        /// </summary>
        public Dictionary<string, double[]> GetAllBoxes(int pageNum)
        {
            var boxes = new Dictionary<string, double[]>();
            foreach (var boxType in new[] { "MediaBox", "CropBox", "BleedBox", "TrimBox", "ArtBox" })
            {
                var box = GetBox(boxType, pageNum);
                if (box != null)
                {
                    boxes[boxType] = box;
                }
            }

            return boxes;
        }

        /// <summary>
        /// Get supported standard sizes.
        /// </summary>
        public static Dictionary<string, double[]> GetSupportedSizes()
        {
            return new Dictionary<string, double[]>(Sizes);
        }

        /// <summary>
        /// Get dimensions for a standard size.
        /// </summary>
        public static double[]? GetPageSizeDimensions(string size)
        {
            return Sizes.TryGetValue(size, out var dims) ? dims : null;
        }

        /// <summary>
        /// Clear all pending box modifications.
        /// </summary>
        public Cropper ClearBoxes()
        {
            _pageBoxes.Clear();
            return this;
        }

        /// <summary>
        /// Apply box modifications and return result.
        /// </summary>
        public SplitResult Apply()
        {
            return Document.Rewrite((writer, pages) =>
            {
                foreach (var page in _pageBoxes)
                {
                    foreach (var box in page.Value)
                        pages[page.Key - 1].Set(box.Key, PdfArray.FromNumbers(box.Value));
                }
            });
        }

        /// <summary>
        /// Apply box modifications and save to file.
        /// </summary>
        public bool Save(string outputPath)
        {
            return Apply().Save(outputPath);
        }

        /// <summary>
        /// Apply box modifications and save to file (alias for Save).
        /// </summary>
        public bool ApplyToFile(string outputPath)
        {
            return Save(outputPath);
        }

        private LoadedDocument Document => LoadedDocument.Require(_document);

        private Cropper Use(LoadedDocument document)
        {
            _document = document;
            _pageBoxes.Clear();
            return this;
        }

        private Cropper SetBox(string boxType, double llx, double lly, double urx, double ury, object? pages)
        {
            var numbers = PageSelection.Resolve(pages, Document.PageCount);
            var sum = llx + lly + urx + ury;
            if (double.IsNaN(sum) || double.IsInfinity(sum) || llx >= urx || lly >= ury)
                throw new ArgumentException($"{boxType} must enclose an area");
            foreach (var number in numbers)
            {
                if (!_pageBoxes.TryGetValue(number, out var boxes))
                    _pageBoxes[number] = boxes = new Dictionary<string, double[]>();
                boxes[boxType] = new[] { llx, lly, urx, ury };
            }

            return this;
        }

        /// <summary>Gets a box with the pending changes, or null if the page does not have it.</summary>
        private double[]? GetBox(string boxType, int pageNum)
        {
            Document.GetPage(pageNum);
            return _pageBoxes.TryGetValue(pageNum, out var boxes) && boxes.TryGetValue(boxType, out var box)
                ? box
                : Document.GetBox(pageNum, boxType);
        }

        private static (double llx, double lly) CalculateCropPosition(string position, double currentWidth, double currentHeight, double newWidth, double newHeight)
        {
            switch (position)
            {
                case PositionTopLeft:
                    return (0, currentHeight - newHeight);
                case PositionTopRight:
                    return (currentWidth - newWidth, currentHeight - newHeight);
                case PositionBottomLeft:
                    return (0, 0);
                case PositionBottomRight:
                    return (currentWidth - newWidth, 0);
                default: // center
                    return ((currentWidth - newWidth) / 2, (currentHeight - newHeight) / 2);
            }
        }
    }
}
