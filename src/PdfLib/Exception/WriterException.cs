using System;

namespace PdfLib.Exception
{
    /// <summary>
    /// Exception thrown during PDF writing operations.
    /// </summary>
    public class WriterException : PdfException
    {
        public WriterException()
        {
        }

        public WriterException(string message)
            : base(message)
        {
        }

        public WriterException(string message, System.Exception innerException)
            : base(message, innerException)
        {
        }

        public static WriterException InvalidObject(string reason)
            => new WriterException($"Cannot write invalid object: {reason}");

        public static WriterException StreamEncodingFailed(string filterName, string reason)
            => new WriterException($"Failed to encode stream with {filterName}: {reason}");

        public static WriterException FileWriteFailed(string path, string reason)
            => new WriterException($"Failed to write PDF to {path}: {reason}");

        public static WriterException InvalidState(string reason)
            => new WriterException($"Writer in invalid state: {reason}");
    }
}
