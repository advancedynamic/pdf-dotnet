namespace PdfLib.Exception
{
    /// <summary>
    /// Exception thrown if a document can not be converted, for example because it is too large.
    /// </summary>
    public class ConversionException : PdfException
    {
        /// <summary>Creates the exception.</summary>
        public ConversionException(string message)
            : base(message)
        {
        }

        /// <summary>Creates the exception with its cause.</summary>
        public ConversionException(string message, System.Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
