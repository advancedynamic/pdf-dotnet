namespace PdfLib.Archive
{
    /// <summary>Supported parts and levels of PDF/A (ISO 19005).</summary>
    public enum PdfAConformance
    {
        /// <summary>ISO 19005-2, level B. Files cannot be attached.</summary>
        PdfA2b,

        /// <summary>ISO 19005-3, level B. Files of any kind can be attached.</summary>
        PdfA3b,
    }
}
