using System;

namespace PdfLib.Exception
{
    /// <summary>
    /// Exception thrown during PDF form operations.
    /// </summary>
    public class FormException : PdfException
    {
        public string? FieldName { get; }

        public FormException()
        {
        }

        public FormException(string message)
            : base(message)
        {
        }

        public FormException(string message, string fieldName)
            : base(message)
        {
            FieldName = fieldName;
        }

        public FormException(string message, System.Exception innerException)
            : base(message, innerException)
        {
        }

        public static FormException FieldNotFound(string fieldName)
            => new FormException($"Form field '{fieldName}' not found.", fieldName);

        public static FormException DuplicateFieldName(string fieldName)
            => new FormException($"Form field '{fieldName}' already exists.", fieldName);

        public static FormException InvalidFieldType(string fieldName, string expectedType, string actualType)
            => new FormException($"Field '{fieldName}' is {actualType}, expected {expectedType}.", fieldName);

        public static FormException InvalidValue(string fieldName, string reason)
            => new FormException($"Invalid value for field '{fieldName}': {reason}", fieldName);

        public static FormException FormNotFound()
            => new FormException("Document does not contain an interactive form (AcroForm).");

        public static FormException FlattenFailed(string reason)
            => new FormException($"Failed to flatten form: {reason}");
    }
}
