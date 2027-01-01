using System.Collections.Generic;
using PdfLib.Parser.Objects;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// PDF Rotator - Rotate PDF pages.
    /// Everything else in the document stays as it is, except for signatures, whose values are removed.
    /// </summary>
    /// <example>
    /// <code>
    /// var rotator = new Rotator("document.pdf");
    /// rotator.RotatePages(90)  // Rotate all pages 90 clockwise
    ///        .Save("rotated.pdf");
    ///
    /// // Or rotate specific pages
    /// rotator.RotatePage(1, 90)
    ///        .RotatePage(3, 180)
    ///        .Save("rotated.pdf");
    /// </code>
    /// </example>
    public sealed class Rotator
    {
        private LoadedDocument? _document;
        private readonly Dictionary<int, int> _rotations = new Dictionary<int, int>();

        /// <summary>
        /// Creates a new Rotator instance.
        /// </summary>
        public Rotator()
        {
        }

        /// <summary>
        /// Creates a new Rotator instance with a file.
        /// </summary>
        public Rotator(string filePath)
        {
            LoadFile(filePath);
        }

        /// <summary>
        /// Load PDF from file.
        /// </summary>
        public Rotator LoadFile(string filePath)
        {
            return Use(LoadedDocument.FromFile(filePath));
        }

        /// <summary>
        /// Load PDF from string content.
        /// </summary>
        public Rotator LoadContent(string content)
        {
            return Use(LoadedDocument.FromString(content));
        }

        /// <summary>
        /// Load PDF from byte array. The array must not be changed afterwards.
        /// </summary>
        public Rotator LoadContent(byte[] content)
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
        /// Rotate a single page.
        /// </summary>
        /// <param name="pageNum">1-indexed page number</param>
        /// <param name="degrees">Rotation in degrees (0, 90, 180, 270)</param>
        public Rotator RotatePage(int pageNum, int degrees)
        {
            Document.GetPage(pageNum);

            _rotations[pageNum] = NormalizeRotation(degrees);
            return this;
        }

        /// <summary>
        /// Rotate multiple pages.
        /// </summary>
        /// <param name="degrees">Rotation in degrees</param>
        /// <param name="pages">Page numbers or "all"</param>
        public Rotator RotatePages(int degrees, object? pages = null)
        {
            var pageCount = GetPageCount();
            var pageNumbers = PageSelection.Resolve(pages, pageCount);
            var normalizedDegrees = NormalizeRotation(degrees);

            foreach (var pageNum in pageNumbers)
            {
                _rotations[pageNum] = normalizedDegrees;
            }

            return this;
        }

        /// <summary>
        /// Rotate all pages 90 degrees clockwise.
        /// </summary>
        public Rotator RotateClockwise(object? pages = null)
        {
            return RotatePages(90, pages);
        }

        /// <summary>
        /// Rotate all pages 90 degrees counter-clockwise (270 degrees).
        /// </summary>
        public Rotator RotateCounterClockwise(object? pages = null)
        {
            return RotatePages(270, pages);
        }

        /// <summary>
        /// Rotate all pages 180 degrees (upside down).
        /// </summary>
        public Rotator RotateUpsideDown(object? pages = null)
        {
            return RotatePages(180, pages);
        }

        /// <summary>
        /// Rotate odd pages only.
        /// </summary>
        public Rotator RotateOddPages(int degrees)
        {
            var pageCount = GetPageCount();
            var normalizedDegrees = NormalizeRotation(degrees);

            for (var i = 1; i <= pageCount; i += 2)
            {
                _rotations[i] = normalizedDegrees;
            }

            return this;
        }

        /// <summary>
        /// Rotate even pages only.
        /// </summary>
        public Rotator RotateEvenPages(int degrees)
        {
            var pageCount = GetPageCount();
            var normalizedDegrees = NormalizeRotation(degrees);

            for (var i = 2; i <= pageCount; i += 2)
            {
                _rotations[i] = normalizedDegrees;
            }

            return this;
        }

        /// <summary>
        /// Reset rotation for a specific page.
        /// </summary>
        public Rotator ResetPageRotation(int pageNum)
        {
            Document.GetPage(pageNum);

            _rotations[pageNum] = 0;
            return this;
        }

        /// <summary>
        /// Reset all rotations to 0.
        /// </summary>
        public Rotator ResetAllRotations()
        {
            var pageCount = GetPageCount();
            for (var i = 1; i <= pageCount; i++)
            {
                _rotations[i] = 0;
            }

            return this;
        }

        /// <summary>
        /// Get rotation for a specific page.
        /// </summary>
        /// <param name="pageNum">1-indexed page number</param>
        /// <returns>Rotation in degrees</returns>
        public int GetPageRotation(int pageNum)
        {
            Document.GetPage(pageNum);

            // Check if we have a pending rotation
            if (_rotations.TryGetValue(pageNum, out var rotation))
            {
                return rotation;
            }

            return Document.GetRotation(pageNum);
        }

        /// <summary>
        /// Get all pending rotations.
        /// </summary>
        public Dictionary<int, int> GetAllRotations()
        {
            return new Dictionary<int, int>(_rotations);
        }

        /// <summary>
        /// Clear pending rotations.
        /// </summary>
        public Rotator ClearRotations()
        {
            _rotations.Clear();
            return this;
        }

        /// <summary>
        /// Apply rotations and return result.
        /// </summary>
        public SplitResult Apply()
        {
            return Document.Rewrite((writer, pages) =>
            {
                foreach (var rotation in _rotations)
                    pages[rotation.Key - 1].Set("Rotate", PdfNumber.Int(rotation.Value));
            });
        }

        /// <summary>
        /// Apply rotations and save to file.
        /// </summary>
        public bool Save(string outputPath)
        {
            return Apply().Save(outputPath);
        }

        /// <summary>
        /// Apply rotations and save to file (alias for Save).
        /// </summary>
        public bool ApplyToFile(string outputPath)
        {
            return Save(outputPath);
        }

        private LoadedDocument Document => LoadedDocument.Require(_document);

        private Rotator Use(LoadedDocument document)
        {
            _document = document;
            _rotations.Clear();
            return this;
        }

        /// <summary>
        /// Normalize rotation to valid PDF values (0, 90, 180, 270).
        /// </summary>
        private int NormalizeRotation(int degrees)
        {
            // Normalize to 0-359
            degrees = degrees % 360;
            if (degrees < 0)
            {
                degrees += 360;
            }

            // Round to nearest 90
            if (degrees < 45) return 0;
            if (degrees < 135) return 90;
            if (degrees < 225) return 180;
            if (degrees < 315) return 270;

            return 0;
        }
    }
}
