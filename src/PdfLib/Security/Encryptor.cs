using System;
using System.IO;
using PdfLib.Exception;
using PdfLib.Manipulation;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Security
{
    /// <summary>
    /// Protects documents with passwords, or removes the protection. The document is written again, so
    /// the values of its signatures are removed.
    /// </summary>
    /// <example>
    /// <code>
    /// new Encryptor("report.pdf")
    ///     .SetPasswords("reader", "author")
    ///     .SetPermissions(PdfPermissions.Print)
    ///     .Save("protected.pdf");
    ///
    /// File.WriteAllBytes("open.pdf", new Encryptor("protected.pdf", "author").RemoveEncryption());
    /// </code>
    /// </example>
    public sealed class Encryptor
    {
        private DocumentReader? _reader;
        private EncryptionAlgorithm _algorithm = EncryptionAlgorithm.AES_256;
        private PdfPermissions _permissions = PdfPermissions.All;
        private string _userPassword = "";
        private string _ownerPassword = "";

        /// <summary>Creates a new encryptor.</summary>
        public Encryptor()
        {
        }

        /// <summary>Creates a new encryptor for a file.</summary>
        /// <param name="filePath">Path of the file</param>
        /// <param name="password">User or owner password if the file is encrypted already</param>
        public Encryptor(string filePath, string? password = null)
        {
            LoadFile(filePath, password);
        }

        /// <summary>Loads a file.</summary>
        public Encryptor LoadFile(string filePath, string? password = null)
        {
            if (!File.Exists(filePath))
                throw new ArgumentException($"PDF file not found: {filePath}");
            return LoadContent(File.ReadAllBytes(filePath), password);
        }

        /// <summary>Loads a document from memory. The array must not be changed afterwards.</summary>
        public Encryptor LoadContent(byte[] content, string? password = null)
        {
            if (content == null || content.Length == 0)
                throw new ArgumentException("Invalid PDF content");
            _reader = DocumentReader.Open(content, password);
            return this;
        }

        /// <summary>
        /// Sets the passwords. The user password opens the document, and the owner password also allows
        /// everything. Without an owner password the user password is used for both.
        /// </summary>
        public Encryptor SetPasswords(string userPassword, string ownerPassword = "")
        {
            _userPassword = userPassword ?? throw new ArgumentNullException(nameof(userPassword));
            _ownerPassword = ownerPassword ?? throw new ArgumentNullException(nameof(ownerPassword));
            return this;
        }

        /// <summary>Sets what users without the owner password may do.</summary>
        public Encryptor SetPermissions(PdfPermissions permissions)
        {
            _permissions = permissions;
            return this;
        }

        /// <summary>Sets the algorithm. The default is AES-256.</summary>
        public Encryptor SetAlgorithm(EncryptionAlgorithm algorithm)
        {
            _algorithm = algorithm;
            return this;
        }

        /// <summary>Gets the encrypted document.</summary>
        public byte[] Encrypt()
        {
            if (_userPassword.Length == 0 && _ownerPassword.Length == 0)
                throw new SecurityException("Set a password first. Everybody could open the document without one.");

            var writer = Copy();
            var documentId = writer.FirstId ??= StandardSecurity.Random(16);
            writer.Encryption = new StandardEncryption(_algorithm, _userPassword, _ownerPassword, _permissions, documentId);
            var version = _algorithm switch
            {
                EncryptionAlgorithm.AES_256 => "1.7",
                EncryptionAlgorithm.AES_128 => "1.6",
                _ => "1.4",
            };
            if (string.CompareOrdinal(writer.Version, version) < 0)
                writer.Version = version;
            if (_algorithm == EncryptionAlgorithm.AES_256 && string.CompareOrdinal(writer.Version, "2.0") < 0)
                DeclareExtension(writer);
            return writer.ToArray();
        }

        /// <summary>Encrypts and writes the document to a file.</summary>
        public void Save(string outputPath) => File.WriteAllBytes(outputPath, Encrypt());

        /// <summary>Gets the document without encryption.</summary>
        public byte[] RemoveEncryption() => Copy().ToArray();

        private PdfWriter Copy()
        {
            var reader = _reader ?? throw new InvalidOperationException("No PDF loaded. Call LoadFile() or LoadContent() first.");
            var writer = new PdfWriter();
            new ObjectCopier(reader, writer, mayDecrypt: true).CopyDocument();
            return writer;
        }

        /// <summary>Announces AES-256 in files before PDF 2.0.</summary>
        private static void DeclareExtension(PdfWriter writer)
        {
            var catalog = (PdfDictionary)writer.GetObject(writer.Root!)!;
            var current = catalog.Get("Extensions");
            if (current is PdfReference reference)
                current = writer.GetObject(reference);
            var extensions = current is PdfDictionary known ? new PdfDictionary(known) : new PdfDictionary();
            extensions.Set("ADBE", new PdfDictionary()
                .Set("BaseVersion", PdfName.Create("1.7"))
                .Set("ExtensionLevel", PdfNumber.Int(8)));
            catalog.Set("Extensions", extensions);
        }
    }
}
