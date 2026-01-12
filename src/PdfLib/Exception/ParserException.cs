using System;

namespace PdfLib.Exception
{
    /// <summary>
    /// Exception thrown during PDF parsing operations.
    /// </summary>
    public class ParserException : PdfException
    {
        public long? Position { get; }

        public ParserException()
        {
        }

        public ParserException(string message)
            : base(message)
        {
        }

        public ParserException(string message, long position)
            : base($"{message} at position {position}")
        {
            Position = position;
        }

        public ParserException(string message, System.Exception innerException)
            : base(message, innerException)
        {
        }

        public static ParserException InvalidHeader()
            => new ParserException("Invalid PDF header. File does not start with %PDF-");

        public static ParserException InvalidVersion(string version)
            => new ParserException($"Invalid PDF version: {version}. Expected format: X.Y");

        public static ParserException UnsupportedVersion(string version)
            => new ParserException($"Unsupported PDF version: {version}. Supported versions: 1.0-2.0");

        public static ParserException TrailerNotFound()
            => new ParserException("PDF trailer not found. File may be corrupted.");

        public static ParserException XrefNotFound()
            => new ParserException("Cross-reference table not found.");

        public static ParserException InvalidXref(string reason)
            => new ParserException($"Invalid cross-reference table: {reason}");

        public static ParserException ObjectNotFound(int objectNumber, int generation)
            => new ParserException($"Object {objectNumber} {generation} not found in document.");

        public static ParserException InvalidObject(string reason, long position)
            => new ParserException($"Invalid object: {reason}", position);

        public static ParserException UnexpectedToken(string expected, string found, long position)
            => new ParserException($"Unexpected token: expected {expected}, found {found}", position);

        public static ParserException StreamError(string reason)
            => new ParserException($"Stream error: {reason}");

        public static ParserException UnsupportedFilter(string filterName)
            => new ParserException($"Unsupported stream filter: {filterName}");

        public static ParserException CorruptedFile(string reason)
            => new ParserException($"PDF file is corrupted: {reason}");
    }
}
