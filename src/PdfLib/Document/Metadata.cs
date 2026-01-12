using System;
using PdfLib.Parser.Objects;

namespace PdfLib.Document
{
    /// <summary>
    /// Represents PDF document metadata (Info dictionary).
    /// </summary>
    public sealed class Metadata
    {
        /// <summary>
        /// Gets or sets the document title.
        /// </summary>
        public string? Title { get; set; }

        /// <summary>
        /// Gets or sets the document author.
        /// </summary>
        public string? Author { get; set; }

        /// <summary>
        /// Gets or sets the document subject.
        /// </summary>
        public string? Subject { get; set; }

        /// <summary>
        /// Gets or sets the document keywords.
        /// </summary>
        public string? Keywords { get; set; }

        /// <summary>
        /// Gets or sets the creating application.
        /// </summary>
        public string? Creator { get; set; }

        /// <summary>
        /// Gets or sets the PDF producer.
        /// </summary>
        public string? Producer { get; set; }

        /// <summary>
        /// Gets or sets the creation date.
        /// </summary>
        public DateTime? CreationDate { get; set; }

        /// <summary>
        /// Gets or sets the modification date.
        /// </summary>
        public DateTime? ModDate { get; set; }

        /// <summary>
        /// Gets or sets the trapped status.
        /// </summary>
        public string? Trapped { get; set; }

        /// <summary>
        /// Creates empty metadata.
        /// </summary>
        public Metadata()
        {
            Producer = "PdfLib for .NET";
            CreationDate = DateTime.Now;
            ModDate = DateTime.Now;
        }

        /// <summary>
        /// Gets whether the metadata is empty (no user-specified values).
        /// </summary>
        public bool IsEmpty =>
            string.IsNullOrEmpty(Title) &&
            string.IsNullOrEmpty(Author) &&
            string.IsNullOrEmpty(Subject) &&
            string.IsNullOrEmpty(Keywords) &&
            string.IsNullOrEmpty(Creator) &&
            string.IsNullOrEmpty(Trapped);

        /// <summary>
        /// Converts the metadata to a PDF Info dictionary.
        /// </summary>
        public PdfDictionary ToDictionary()
        {
            var dict = new PdfDictionary();

            if (!string.IsNullOrEmpty(Title))
                dict.Set("Title", PdfString.Utf16Be(Title));

            if (!string.IsNullOrEmpty(Author))
                dict.Set("Author", PdfString.Utf16Be(Author));

            if (!string.IsNullOrEmpty(Subject))
                dict.Set("Subject", PdfString.Utf16Be(Subject));

            if (!string.IsNullOrEmpty(Keywords))
                dict.Set("Keywords", PdfString.Utf16Be(Keywords));

            if (!string.IsNullOrEmpty(Creator))
                dict.Set("Creator", PdfString.Utf16Be(Creator));

            if (!string.IsNullOrEmpty(Producer))
                dict.Set("Producer", PdfString.Utf16Be(Producer));

            if (CreationDate.HasValue)
                dict.Set("CreationDate", PdfString.Literal(FormatPdfDate(CreationDate.Value)));

            if (ModDate.HasValue)
                dict.Set("ModDate", PdfString.Literal(FormatPdfDate(ModDate.Value)));

            if (!string.IsNullOrEmpty(Trapped))
                dict.Set("Trapped", PdfName.Create(Trapped));

            return dict;
        }

        /// <summary>
        /// Creates metadata from a PDF Info dictionary.
        /// </summary>
        public static Metadata FromDictionary(PdfDictionary dict)
        {
            var metadata = new Metadata();

            var title = dict.GetAs<PdfString>("Title");
            if (title != null) metadata.Title = title.GetTextValue();

            var author = dict.GetAs<PdfString>("Author");
            if (author != null) metadata.Author = author.GetTextValue();

            var subject = dict.GetAs<PdfString>("Subject");
            if (subject != null) metadata.Subject = subject.GetTextValue();

            var keywords = dict.GetAs<PdfString>("Keywords");
            if (keywords != null) metadata.Keywords = keywords.GetTextValue();

            var creator = dict.GetAs<PdfString>("Creator");
            if (creator != null) metadata.Creator = creator.GetTextValue();

            var producer = dict.GetAs<PdfString>("Producer");
            if (producer != null) metadata.Producer = producer.GetTextValue();

            var creationDate = dict.GetAs<PdfString>("CreationDate");
            if (creationDate != null) metadata.CreationDate = ParsePdfDate(creationDate.Value);

            var modDate = dict.GetAs<PdfString>("ModDate");
            if (modDate != null) metadata.ModDate = ParsePdfDate(modDate.Value);

            var trapped = dict.GetAs<PdfName>("Trapped");
            if (trapped != null) metadata.Trapped = trapped.Value;

            return metadata;
        }

        /// <summary>
        /// Formats a DateTime as a PDF date string.
        /// </summary>
        public static string FormatPdfDate(DateTime date)
        {
            var offset = TimeZoneInfo.Local.GetUtcOffset(date);
            var sign = offset >= TimeSpan.Zero ? '+' : '-';
            var absOffset = offset.Duration();

            return $"D:{date:yyyyMMddHHmmss}{sign}{absOffset.Hours:D2}'{absOffset.Minutes:D2}'";
        }

        /// <summary>
        /// Parses a PDF date string.
        /// </summary>
        public static DateTime? ParsePdfDate(string pdfDate)
        {
            if (string.IsNullOrEmpty(pdfDate))
                return null;

            try
            {
                // Remove "D:" prefix if present
                if (pdfDate.StartsWith("D:"))
                    pdfDate = pdfDate.Substring(2);

                // Parse the date components
                var year = int.Parse(pdfDate.Substring(0, 4));
                var month = pdfDate.Length >= 6 ? int.Parse(pdfDate.Substring(4, 2)) : 1;
                var day = pdfDate.Length >= 8 ? int.Parse(pdfDate.Substring(6, 2)) : 1;
                var hour = pdfDate.Length >= 10 ? int.Parse(pdfDate.Substring(8, 2)) : 0;
                var minute = pdfDate.Length >= 12 ? int.Parse(pdfDate.Substring(10, 2)) : 0;
                var second = pdfDate.Length >= 14 ? int.Parse(pdfDate.Substring(12, 2)) : 0;

                return new DateTime(year, month, day, hour, minute, second);
            }
            catch
            {
                return null;
            }
        }
    }
}
