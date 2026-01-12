using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// PDF Splitter - Extract and split pages from PDFs.
    /// Properly preserves page content, resources, fonts, and images.
    /// </summary>
    /// <example>
    /// <code>
    /// var splitter = new Splitter("document.pdf");
    /// splitter.ExtractPage(3).Save("page3.pdf");
    /// splitter.SplitByPageCount(5, "./chunks/");
    /// </code>
    /// </example>
    public sealed class Splitter
    {
        private byte[] _content;
        private string _version = "1.7";
        private bool _loaded;

        /// <summary>
        /// Creates a new Splitter instance.
        /// </summary>
        public Splitter()
        {
        }

        /// <summary>
        /// Creates a new Splitter instance with a file.
        /// </summary>
        public Splitter(string filePath)
        {
            LoadFile(filePath);
        }

        /// <summary>
        /// Load PDF from file.
        /// </summary>
        public Splitter LoadFile(string filePath)
        {
            if (!File.Exists(filePath))
            {
                throw new ArgumentException($"PDF file not found: {filePath}");
            }

            var content = File.ReadAllBytes(filePath);
            return LoadContent(content);
        }

        /// <summary>
        /// Load PDF from string content.
        /// </summary>
        public Splitter LoadContent(string content)
        {
            if (string.IsNullOrEmpty(content))
            {
                throw new ArgumentException("Invalid PDF content");
            }

            return LoadContent(Encoding.GetEncoding("ISO-8859-1").GetBytes(content));
        }

        /// <summary>
        /// Load PDF from byte array.
        /// </summary>
        public Splitter LoadContent(byte[] content)
        {
            if (content == null || content.Length < 5)
            {
                throw new ArgumentException("Invalid PDF content");
            }

            var header = Encoding.ASCII.GetString(content, 0, Math.Min(5, content.Length));
            if (!header.StartsWith("%PDF-"))
            {
                throw new ArgumentException("Invalid PDF content");
            }

            _content = content;
            _loaded = true;

            // Extract version
            var versionStr = Encoding.ASCII.GetString(content, 5, Math.Min(3, content.Length - 5));
            if (versionStr.Length >= 3 && char.IsDigit(versionStr[0]))
            {
                _version = versionStr.Substring(0, 3);
            }

            return this;
        }

        /// <summary>
        /// Get total page count.
        /// </summary>
        public int GetPageCount()
        {
            EnsureLoaded();
            var merger = new Merger();
            merger.AddContent(_content, "all");

            // Parse page count from content
            var parser = new SimplePdfParser(_content);
            return parser.GetPageCount();
        }

        /// <summary>
        /// Extract a single page.
        /// </summary>
        /// <param name="pageNumber">1-indexed page number</param>
        public SplitResult ExtractPage(int pageNumber)
        {
            return ExtractPages(new[] { pageNumber });
        }

        /// <summary>
        /// Extract specific pages.
        /// </summary>
        /// <param name="pages">Page numbers (1-indexed) or range string</param>
        public SplitResult ExtractPages(int[] pages)
        {
            EnsureLoaded();

            var merger = new Merger();
            merger.SetVersion(_version);
            merger.AddContent(_content, pages);

            return new SplitResult(merger.Merge());
        }

        /// <summary>
        /// Extract pages by range string.
        /// </summary>
        /// <param name="range">Range string like "1-5", "1,3,5", "1-3,5,7-9"</param>
        public SplitResult ExtractPages(string range)
        {
            EnsureLoaded();

            var merger = new Merger();
            merger.SetVersion(_version);
            merger.AddContent(_content, range);

            return new SplitResult(merger.Merge());
        }

        /// <summary>
        /// Split into individual page files.
        /// </summary>
        /// <param name="outputDir">Output directory</param>
        /// <param name="prefix">File prefix</param>
        /// <returns>Created file paths</returns>
        public Dictionary<int, string> SplitToFiles(string outputDir, string prefix = "page_")
        {
            EnsureLoaded();

            if (!Directory.Exists(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }

            var files = new Dictionary<int, string>();
            var pageCount = GetPageCount();

            for (var i = 1; i <= pageCount; i++)
            {
                var filename = Path.Combine(outputDir, $"{prefix}{i}.pdf");
                ExtractPage(i).Save(filename);
                files[i] = filename;
            }

            return files;
        }

        /// <summary>
        /// Split by page count (chunks).
        /// </summary>
        /// <param name="pagesPerChunk">Pages per output file</param>
        /// <returns>Array of results</returns>
        public SplitResult[] SplitByPageCount(int pagesPerChunk)
        {
            EnsureLoaded();

            if (pagesPerChunk < 1)
            {
                throw new ArgumentException("Pages per chunk must be at least 1");
            }

            var chunks = new List<SplitResult>();
            var pageCount = GetPageCount();

            for (var i = 1; i <= pageCount; i += pagesPerChunk)
            {
                var end = Math.Min(i + pagesPerChunk - 1, pageCount);
                var pages = Enumerable.Range(i, end - i + 1).ToArray();
                chunks.Add(ExtractPages(pages));
            }

            return chunks.ToArray();
        }

        /// <summary>
        /// Split at specific page numbers.
        /// </summary>
        /// <param name="splitPoints">Page numbers where splits occur</param>
        /// <returns>Array of results</returns>
        public SplitResult[] SplitAtPages(int[] splitPoints)
        {
            EnsureLoaded();

            var sortedPoints = splitPoints.OrderBy(x => x).ToArray();
            var pageCount = GetPageCount();
            var chunks = new List<SplitResult>();
            var start = 1;

            foreach (var splitPoint in sortedPoints)
            {
                if (splitPoint > start && splitPoint <= pageCount)
                {
                    var pages = Enumerable.Range(start, splitPoint - start).ToArray();
                    chunks.Add(ExtractPages(pages));
                    start = splitPoint;
                }
            }

            // Remaining pages
            if (start <= pageCount)
            {
                var pages = Enumerable.Range(start, pageCount - start + 1).ToArray();
                chunks.Add(ExtractPages(pages));
            }

            return chunks.ToArray();
        }

        /// <summary>
        /// Extract odd pages only.
        /// </summary>
        public SplitResult ExtractOddPages()
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            var oddPages = new List<int>();

            for (var i = 1; i <= pageCount; i += 2)
            {
                oddPages.Add(i);
            }

            return ExtractPages(oddPages.ToArray());
        }

        /// <summary>
        /// Extract even pages only.
        /// </summary>
        public SplitResult ExtractEvenPages()
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            var evenPages = new List<int>();

            for (var i = 2; i <= pageCount; i += 2)
            {
                evenPages.Add(i);
            }

            return ExtractPages(evenPages.ToArray());
        }

        /// <summary>
        /// Extract pages in reverse order.
        /// </summary>
        public SplitResult ExtractReversed()
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            var reversed = Enumerable.Range(1, pageCount).Reverse().ToArray();

            return ExtractPages(reversed);
        }

        /// <summary>
        /// Extract first N pages.
        /// </summary>
        public SplitResult ExtractFirst(int count)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            count = Math.Min(count, pageCount);
            var pages = Enumerable.Range(1, count).ToArray();

            return ExtractPages(pages);
        }

        /// <summary>
        /// Extract last N pages.
        /// </summary>
        public SplitResult ExtractLast(int count)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            count = Math.Min(count, pageCount);
            var pages = Enumerable.Range(pageCount - count + 1, count).ToArray();

            return ExtractPages(pages);
        }

        /// <summary>
        /// Extract a range of pages.
        /// </summary>
        /// <param name="from">Start page (1-indexed, inclusive)</param>
        /// <param name="to">End page (1-indexed, inclusive)</param>
        public SplitResult ExtractRange(int from, int to)
        {
            EnsureLoaded();

            var pageCount = GetPageCount();
            from = Math.Max(1, from);
            to = Math.Min(to, pageCount);

            if (from > to)
            {
                throw new ArgumentException($"Invalid range: {from} to {to}");
            }

            var pages = Enumerable.Range(from, to - from + 1).ToArray();
            return ExtractPages(pages);
        }

        private void EnsureLoaded()
        {
            if (!_loaded)
            {
                throw new InvalidOperationException("No PDF loaded. Call LoadFile() or LoadContent() first.");
            }
        }
    }
}
