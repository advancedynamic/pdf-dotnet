using System.Collections.Generic;
using PdfLib.Archive;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// Attaches files to an existing document. Attachments that it already has are kept, and so is everything else, except
    /// for signatures, whose values are removed, and the claim to conform to PDF/A.
    /// </summary>
    /// <example>
    /// <code>
    /// new AttachmentAdder("report.pdf")
    ///     .Add(Attachment.FromFile("figures.csv", "text/csv", AttachmentRelationship.Data))
    ///     .Save("report-with-figures.pdf");
    /// </code>
    /// </example>
    public sealed class AttachmentAdder
    {
        private readonly List<Attachment> _attachments = new List<Attachment>();
        private LoadedDocument? _document;

        /// <summary>Creates an instance without a document.</summary>
        public AttachmentAdder()
        {
        }

        /// <summary>Creates an instance for a file.</summary>
        public AttachmentAdder(string filePath)
        {
            LoadFile(filePath);
        }

        /// <summary>Loads a document from a file.</summary>
        public AttachmentAdder LoadFile(string filePath) => Use(LoadedDocument.FromFile(filePath));

        /// <summary>Loads a document. The array must not be changed afterwards.</summary>
        public AttachmentAdder LoadContent(byte[] content) => Use(LoadedDocument.FromBytes(content));

        /// <summary>Adds a file.</summary>
        public AttachmentAdder Add(Attachment attachment)
        {
            _attachments.Add(attachment ?? throw new System.ArgumentNullException(nameof(attachment)));
            return this;
        }

        /// <summary>Gets the document with the attachments.</summary>
        /// <exception cref="Exception.WriterException">If two attachments have the same name.</exception>
        public SplitResult Apply() => LoadedDocument.Require(_document)
            .Rewrite((writer, pages) => AttachmentWriter.Write(writer, _attachments));

        /// <summary>Writes the document with the attachments to a file.</summary>
        public bool Save(string outputPath) => Apply().Save(outputPath);

        private AttachmentAdder Use(LoadedDocument document)
        {
            _document = document;
            return this;
        }
    }
}
