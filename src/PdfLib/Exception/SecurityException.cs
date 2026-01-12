using System;

namespace PdfLib.Exception
{
    /// <summary>
    /// Exception thrown during PDF security operations (encryption, signatures).
    /// </summary>
    public class SecurityException : PdfException
    {
        public SecurityException()
        {
        }

        public SecurityException(string message)
            : base(message)
        {
        }

        public SecurityException(string message, System.Exception innerException)
            : base(message, innerException)
        {
        }

        public static SecurityException InvalidPassword()
            => new SecurityException("Invalid password. Cannot decrypt document.");

        public static SecurityException EncryptionNotSupported(string algorithm)
            => new SecurityException($"Encryption algorithm '{algorithm}' is not supported.");

        public static SecurityException DecryptionFailed(string reason)
            => new SecurityException($"Failed to decrypt document: {reason}");

        public static SecurityException PermissionDenied(string operation)
            => new SecurityException($"Permission denied for operation: {operation}");

        public static SecurityException SignatureFailed(string reason)
            => new SecurityException($"Digital signature failed: {reason}");

        public static SecurityException InvalidCertificate(string reason)
            => new SecurityException($"Invalid certificate: {reason}");

        public static SecurityException CertificateExpired()
            => new SecurityException("Certificate has expired.");

        public static SecurityException SignatureVerificationFailed(string reason)
            => new SecurityException($"Signature verification failed: {reason}");
    }
}
