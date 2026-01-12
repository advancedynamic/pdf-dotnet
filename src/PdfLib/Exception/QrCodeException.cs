using System;

namespace PdfLib.Exception
{
    /// <summary>
    /// Exception thrown when QR code generation fails.
    /// </summary>
    public class QrCodeException : PdfException
    {
        public QrCodeException()
        {
        }

        public QrCodeException(string message)
            : base(message)
        {
        }

        public QrCodeException(string message, System.Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
