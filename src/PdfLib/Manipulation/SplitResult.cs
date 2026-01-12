using System;
using System.IO;
using System.Text;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// Result of a manipulation operation (split, crop, rotate, etc.) containing PDF content.
    /// Provides methods to save, retrieve, and inspect the PDF data.
    /// </summary>
    public sealed class SplitResult
    {
        private readonly byte[] _content;
        private int? _pageCount;

        /// <summary>
        /// Creates a new result from PDF content.
        /// </summary>
        public SplitResult(byte[] content)
        {
            _content = content ?? throw new ArgumentNullException(nameof(content));
        }

        /// <summary>
        /// Creates a new result from PDF content string.
        /// </summary>
        public SplitResult(string content)
        {
            if (string.IsNullOrEmpty(content))
            {
                throw new ArgumentNullException(nameof(content));
            }
            _content = Encoding.GetEncoding("ISO-8859-1").GetBytes(content);
        }

        /// <summary>
        /// Save the result to a file.
        /// </summary>
        public bool Save(string filePath)
        {
            try
            {
                File.WriteAllBytes(filePath, _content);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Get the raw PDF content as bytes.
        /// </summary>
        public byte[] GetBytes()
        {
            return _content;
        }

        /// <summary>
        /// Get the raw PDF content as string.
        /// </summary>
        public string GetContent()
        {
            return Encoding.GetEncoding("ISO-8859-1").GetString(_content);
        }

        /// <summary>
        /// Get the size of the PDF content in bytes.
        /// </summary>
        public int Size => _content.Length;

        /// <summary>
        /// Get the page count of the PDF.
        /// </summary>
        public int PageCount
        {
            get
            {
                if (_pageCount == null)
                {
                    _pageCount = CountPages();
                }
                return _pageCount.Value;
            }
        }

        /// <summary>
        /// Write the PDF content to a stream.
        /// </summary>
        public void WriteTo(Stream stream)
        {
            stream.Write(_content, 0, _content.Length);
        }

        private int CountPages()
        {
            // Simple page count extraction from PDF
            var content = GetContent();
            var count = 0;
            var index = 0;

            while ((index = content.IndexOf("/Type /Page", index, StringComparison.Ordinal)) != -1)
            {
                // Make sure it's not /Type /Pages
                var checkEnd = index + 15;
                if (checkEnd < content.Length)
                {
                    var substring = content.Substring(index, Math.Min(15, content.Length - index));
                    if (!substring.Contains("/Pages"))
                    {
                        count++;
                    }
                }
                else
                {
                    count++;
                }
                index++;
            }

            return Math.Max(1, count);
        }
    }
}
