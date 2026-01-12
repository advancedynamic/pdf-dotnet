using System;
using System.Security.Cryptography.X509Certificates;

namespace PdfLib.Security
{
    /// <summary>
    /// Contains information extracted from an X.509 certificate.
    /// </summary>
    public sealed class CertificateInfo
    {
        /// <summary>
        /// Gets the subject distinguished name.
        /// </summary>
        public string Subject { get; }

        /// <summary>
        /// Gets the issuer distinguished name.
        /// </summary>
        public string Issuer { get; }

        /// <summary>
        /// Gets the common name (CN) from the subject.
        /// </summary>
        public string? CommonName { get; }

        /// <summary>
        /// Gets the organization (O) from the subject.
        /// </summary>
        public string? Organization { get; }

        /// <summary>
        /// Gets the email address from the subject.
        /// </summary>
        public string? Email { get; }

        /// <summary>
        /// Gets the serial number.
        /// </summary>
        public string SerialNumber { get; }

        /// <summary>
        /// Gets the thumbprint (SHA-1 hash).
        /// </summary>
        public string Thumbprint { get; }

        /// <summary>
        /// Gets the valid from date.
        /// </summary>
        public DateTime NotBefore { get; }

        /// <summary>
        /// Gets the valid to date.
        /// </summary>
        public DateTime NotAfter { get; }

        /// <summary>
        /// Gets whether the certificate is currently valid.
        /// </summary>
        public bool IsValid => DateTime.Now >= NotBefore && DateTime.Now <= NotAfter;

        /// <summary>
        /// Gets whether this is a self-signed certificate.
        /// </summary>
        public bool IsSelfSigned => Subject == Issuer;

        /// <summary>
        /// Gets the key usage flags.
        /// </summary>
        public X509KeyUsageFlags KeyUsage { get; }

        /// <summary>
        /// Gets whether the certificate can be used for digital signatures.
        /// </summary>
        public bool CanSign => (KeyUsage & X509KeyUsageFlags.DigitalSignature) != 0 ||
                               (KeyUsage & X509KeyUsageFlags.NonRepudiation) != 0 ||
                               KeyUsage == X509KeyUsageFlags.None;

        /// <summary>
        /// Creates certificate info from an X509Certificate2.
        /// </summary>
        public CertificateInfo(X509Certificate2 certificate)
        {
            if (certificate == null)
                throw new ArgumentNullException(nameof(certificate));

            Subject = certificate.Subject;
            Issuer = certificate.Issuer;
            SerialNumber = certificate.SerialNumber;
            Thumbprint = certificate.Thumbprint;
            NotBefore = certificate.NotBefore;
            NotAfter = certificate.NotAfter;

            // Parse subject components
            CommonName = GetSubjectComponent(certificate.Subject, "CN=");
            Organization = GetSubjectComponent(certificate.Subject, "O=");
            Email = GetSubjectComponent(certificate.Subject, "E=") ??
                    GetSubjectComponent(certificate.Subject, "emailAddress=");

            // Get key usage
            foreach (var ext in certificate.Extensions)
            {
                if (ext is X509KeyUsageExtension keyUsageExt)
                {
                    KeyUsage = keyUsageExt.KeyUsages;
                    break;
                }
            }
        }

        /// <summary>
        /// Loads certificate info from a PFX file.
        /// </summary>
        public static CertificateInfo FromPfxFile(string path, string? password = null)
        {
            var cert = new X509Certificate2(path, password, X509KeyStorageFlags.Exportable);
            return new CertificateInfo(cert);
        }

        /// <summary>
        /// Loads certificate info from a DER/CER file.
        /// </summary>
        public static CertificateInfo FromCertFile(string path)
        {
            var cert = new X509Certificate2(path);
            return new CertificateInfo(cert);
        }

        /// <summary>
        /// Loads certificate info from raw bytes.
        /// </summary>
        public static CertificateInfo FromBytes(byte[] data, string? password = null)
        {
            var cert = password != null
                ? new X509Certificate2(data, password, X509KeyStorageFlags.Exportable)
                : new X509Certificate2(data);
            return new CertificateInfo(cert);
        }

        /// <summary>
        /// Gets the display name for the certificate.
        /// </summary>
        public string GetDisplayName()
        {
            if (!string.IsNullOrEmpty(CommonName))
                return CommonName;
            if (!string.IsNullOrEmpty(Organization))
                return Organization;
            if (!string.IsNullOrEmpty(Email))
                return Email;
            return Subject;
        }

        private static string? GetSubjectComponent(string subject, string prefix)
        {
            var start = subject.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
                return null;

            start += prefix.Length;
            var end = subject.IndexOf(',', start);
            if (end < 0)
                end = subject.Length;

            var value = subject.Substring(start, end - start).Trim();

            // Handle quoted values
            if (value.StartsWith("\"") && value.EndsWith("\""))
                value = value.Substring(1, value.Length - 2);

            return value;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return $"{GetDisplayName()} (Valid: {NotBefore:d} - {NotAfter:d})";
        }
    }
}
