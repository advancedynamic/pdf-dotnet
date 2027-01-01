namespace PdfLib.Exception
{
    /// <summary>
    /// Exception thrown if a font is damaged, not supported or must not be embedded.
    /// </summary>
    public class FontException : PdfException
    {
        /// <summary>Creates the exception.</summary>
        public FontException(string message)
            : base(message)
        {
        }

        /// <summary>Creates the exception with its cause.</summary>
        public FontException(string message, System.Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
