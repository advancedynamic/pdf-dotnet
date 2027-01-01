namespace PdfLib.Archive
{
    /// <summary>How an attached file relates to the document (/AFRelationship).</summary>
    public enum AttachmentRelationship
    {
        /// <summary>Not known, or none of the others.</summary>
        Unspecified,

        /// <summary>The original from which the document was made.</summary>
        Source,

        /// <summary>Data shown in the document, for example the figures behind a chart.</summary>
        Data,

        /// <summary>The same content in another form, for example an invoice as XML.</summary>
        Alternative,

        /// <summary>Additional content.</summary>
        Supplement,
    }
}
