using System;

namespace PdfLib.Security
{
    /// <summary>
    /// What readers should allow users without the owner password. This is only a request:
    /// whoever can open a document can also copy or change it with other software.
    /// </summary>
    [Flags]
    public enum PdfPermissions
    {
        /// <summary>Nothing but reading</summary>
        None = 0,
        /// <summary>Print the document</summary>
        Print = 1 << 2,
        /// <summary>Change the content</summary>
        Modify = 1 << 3,
        /// <summary>Copy text and graphics</summary>
        Copy = 1 << 4,
        /// <summary>Add or change annotations and form fields</summary>
        AnnotForms = 1 << 5,
        /// <summary>Fill in form fields</summary>
        FillForms = 1 << 8,
        /// <summary>Extract text for accessibility</summary>
        ExtractForAccessibility = 1 << 9,
        /// <summary>Insert, remove and rotate pages</summary>
        Assemble = 1 << 10,
        /// <summary>Print in high quality</summary>
        PrintHighQuality = 1 << 11,
        /// <summary>Everything</summary>
        All = Print | Modify | Copy | AnnotForms | FillForms | ExtractForAccessibility | Assemble | PrintHighQuality
    }

    /// <summary>Encryption algorithms.</summary>
    public enum EncryptionAlgorithm
    {
        /// <summary>RC4 with a 40-bit key (PDF 1.1). It is broken; use it only for very old readers.</summary>
        RC4_40,
        /// <summary>RC4 with a 128-bit key (PDF 1.4). It is broken; use it only for very old readers.</summary>
        RC4_128,
        /// <summary>AES with a 128-bit key (PDF 1.6)</summary>
        AES_128,
        /// <summary>AES with a 256-bit key (PDF 2.0)</summary>
        AES_256
    }
}
