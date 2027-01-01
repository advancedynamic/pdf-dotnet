using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PdfLib.Parser;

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
        private LoadedDocument? _document;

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
            return Use(LoadedDocument.FromFile(filePath));
        }

        /// <summary>
        /// Load PDF from string content.
        /// </summary>
        public Splitter LoadContent(string content)
        {
            return Use(LoadedDocument.FromString(content));
        }

        /// <summary>
        /// Load PDF from byte array. The array must not be changed afterwards.
        /// </summary>
        public Splitter LoadContent(byte[] content)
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
            var merger = new Merger();
            merger.SetVersion(Document.Reader.Version);
            merger.AddContent(Document.Content, pages);

            return new SplitResult(merger.Merge());
        }

        /// <summary>
        /// Extract pages by range string.
        /// </summary>
        /// <param name="range">Range string like "1-5", "1,3,5", "1-3,5,7-9"</param>
        public SplitResult ExtractPages(string range)
        {
            var merger = new Merger();
            merger.SetVersion(Document.Reader.Version);
            merger.AddContent(Document.Content, range);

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
            var pageCount = GetPageCount();
            var reversed = Enumerable.Range(1, pageCount).Reverse().ToArray();

            return ExtractPages(reversed);
        }

        /// <summary>
        /// Extract first N pages.
        /// </summary>
        public SplitResult ExtractFirst(int count)
        {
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

        private LoadedDocument Document => LoadedDocument.Require(_document);

        private Splitter Use(LoadedDocument document)
        {
            _document = document;
            return this;
        }
    }
}
