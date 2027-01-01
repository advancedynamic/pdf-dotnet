using PdfLib.Exception;

namespace PdfLib.Archive
{
    /// <summary>Exception thrown if a document contains something that PDF/A does not allow.</summary>
    public class PdfAException : WriterException
    {
        /// <summary>Creates the exception.</summary>
        public PdfAException(string message)
            : base(message)
        {
        }

        /// <summary>Creates the exception with its cause.</summary>
        public PdfAException(string message, System.Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
