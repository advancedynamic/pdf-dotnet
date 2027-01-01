namespace PdfLib.Exception
{
    /// <summary>A document cannot be opened without a password, or with the one that was given.</summary>
    public class InvalidPasswordException : SecurityException
    {
        /// <summary>Creates a new exception.</summary>
        public InvalidPasswordException(string message) : base(message)
        {
        }
    }
}
