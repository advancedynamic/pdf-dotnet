using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfLib.Archive
{
    /// <summary>A file embedded in a document.</summary>
    /// <example>
    /// <code>
    /// document.AttachFile(Attachment.FromFile("invoice.xml", "text/xml", AttachmentRelationship.Alternative));
    /// </code>
    /// </example>
    public sealed class Attachment
    {
        private const int MaxNameLength = 255;

        private static readonly Regex MimePattern = new Regex(
            @"\A[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]{0,62}/[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]{0,62}\z", RegexOptions.CultureInvariant);

        private Attachment(string name, byte[] data, string mimeType, AttachmentRelationship relationship, string? description,
            DateTimeOffset? modificationDate)
        {
            if (!IsFileName(name))
                throw new ArgumentException("The name must be a plain file name without directories", nameof(name));
            if (mimeType == null || !MimePattern.IsMatch(mimeType))
                throw new ArgumentException("An attachment needs a MIME type such as \"text/xml\"", nameof(mimeType));
            if (!Enum.IsDefined(typeof(AttachmentRelationship), relationship))
                throw new ArgumentOutOfRangeException(nameof(relationship));
            if (description != null && !IsValidText(description))
                throw new ArgumentException("The description is not valid Unicode", nameof(description));

            Name = name;
            Data = data ?? throw new ArgumentNullException(nameof(data));
            MimeType = mimeType;
            Relationship = relationship;
            Description = description;
            ModificationDate = modificationDate;
        }

        /// <summary>Gets the file name.</summary>
        public string Name { get; }

        /// <summary>Gets the content.</summary>
        public byte[] Data { get; }

        /// <summary>Gets the MIME type.</summary>
        public string MimeType { get; }

        /// <summary>Gets how the file relates to the document.</summary>
        public AttachmentRelationship Relationship { get; }

        /// <summary>Gets the description.</summary>
        public string? Description { get; }

        /// <summary>Gets when the file was changed.</summary>
        public DateTimeOffset? ModificationDate { get; }

        /// <summary>Creates an attachment from its content. The array must not be changed afterwards.</summary>
        /// <param name="name">File name without directories</param>
        /// <param name="data">Content of the file</param>
        /// <param name="mimeType">Type such as "text/xml"</param>
        /// <param name="relationship">How the file relates to the document</param>
        /// <param name="description">Text that readers show next to the name</param>
        /// <param name="modificationDate">When the file was changed</param>
        public static Attachment FromBytes(string name, byte[] data, string mimeType,
            AttachmentRelationship relationship = AttachmentRelationship.Unspecified, string? description = null,
            DateTimeOffset? modificationDate = null)
        {
            return new Attachment(name, data, mimeType, relationship, description, modificationDate);
        }

        /// <summary>Creates an attachment from a file.</summary>
        /// <param name="path">Path of the file</param>
        /// <param name="mimeType">Type such as "text/xml"</param>
        /// <param name="relationship">How the file relates to the document</param>
        /// <param name="description">Text that readers show next to the name</param>
        /// <param name="name">File name to show, if different from that of the file</param>
        public static Attachment FromFile(string path, string mimeType,
            AttachmentRelationship relationship = AttachmentRelationship.Unspecified, string? description = null, string? name = null)
        {
            var data = File.ReadAllBytes(path);
            var date = new DateTimeOffset(File.GetLastWriteTimeUtc(path));
            return new Attachment(name ?? Path.GetFileName(path), data, mimeType, relationship, description, date);
        }

        private static bool IsFileName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Trim('.').Length == 0 || !IsValidText(name))
                return false;
            var length = 0;
            foreach (var c in name)
            {
                if (char.IsControl(c) || c == '/' || c == '\\' || c == ':')
                    return false;
                if (!char.IsLowSurrogate(c))
                    length++;
            }

            return length <= MaxNameLength;
        }

        /// <summary>Checks that there are no halves of surrogate pairs.</summary>
        private static bool IsValidText(string text)
        {
            try
            {
                new UTF8Encoding(false, true).GetByteCount(text);
                return true;
            }
            catch (EncoderFallbackException)
            {
                return false;
            }
        }
    }
}
