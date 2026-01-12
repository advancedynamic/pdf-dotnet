using System;

namespace PdfLib.Exception
{
    /// <summary>
    /// Base exception for all PDF library exceptions.
    /// </summary>
    public class PdfException : System.Exception
    {
        public PdfException()
        {
        }

        public PdfException(string message)
            : base(message)
        {
        }

        public PdfException(string message, System.Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
