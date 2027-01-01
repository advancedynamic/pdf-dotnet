using System.Collections.Generic;
using PdfLib.Page;

namespace PdfLib.Conversion
{
    /// <summary>Options for the conversion from PPTX to PDF.</summary>
    public sealed class PptxToPdfOptions
    {
        /// <summary>
        /// Gets or sets whether the pages are as large as the slides. The page size, the margins and the slide numbers of
        /// these options are then not used.
        /// </summary>
        public bool UseSlideSize { get; set; } = true;

        /// <summary>Gets or sets the page size into which the slides are fitted. The default is A4.</summary>
        public PageSize? PageSize { get; set; }

        /// <summary>Gets or sets whether the pages are wider than high.</summary>
        public bool Landscape { get; set; } = true;

        /// <summary>Gets or sets the left margin in points.</summary>
        public double MarginLeft { get; set; } = 20;

        /// <summary>Gets or sets the right margin in points.</summary>
        public double MarginRight { get; set; } = 20;

        /// <summary>Gets or sets the top margin in points.</summary>
        public double MarginTop { get; set; } = 20;

        /// <summary>Gets or sets the bottom margin in points.</summary>
        public double MarginBottom { get; set; } = 20;

        /// <summary>Gets or sets whether the number of each slide is written below it.</summary>
        public bool ShowSlideNumbers { get; set; } = true;

        /// <summary>
        /// Gets or sets the number of slides on a page: 1, 2, 4, 6 or 9. With more than one, <see cref="UseSlideSize"/> has no
        /// effect.
        /// </summary>
        public int SlidesPerPage { get; set; } = 1;

        /// <summary>
        /// Gets or sets the slides to convert, starting at 1. Slides that do not exist are left out. The default is all slides.
        /// </summary>
        public IReadOnlyCollection<int>? Slides { get; set; }

        /// <summary>Gets or sets the font of text for which the presentation does not choose one.</summary>
        public string DefaultFontFamily { get; set; } = "Helvetica";

        /// <summary>Gets or sets the font size in points of text for which the presentation does not choose one.</summary>
        public double DefaultFontSize { get; set; } = 18;

        /// <summary>Gets or sets the limits for the size of the file and the result.</summary>
        public OfficeLimits Limits { get; set; } = new OfficeLimits();

        /// <summary>Gets or sets the PDF version.</summary>
        public string PdfVersion { get; set; } = "1.4";
    }
}
