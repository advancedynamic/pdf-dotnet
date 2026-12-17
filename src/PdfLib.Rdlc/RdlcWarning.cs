using System.Collections.Generic;

namespace PdfLib.Rdlc
{
    /// <summary>What to do when a value cannot be evaluated or a character has no glyph.</summary>
    public enum RdlcDataErrorHandling
    {
        /// <summary>Fail the rendering with an <see cref="RdlcException"/>.</summary>
        Throw,

        /// <summary>
        /// Print "#Error" for the value, or a box for the character, record a warning and continue.
        /// </summary>
        Mark
    }

    /// <summary>A problem that did not stop the rendering. It never contains data values.</summary>
    public sealed class RdlcWarning
    {
        internal RdlcWarning(string reportName, string element, string? dataSet, int? row, string reason)
        {
            ReportName = reportName;
            Element = element;
            DataSet = dataSet;
            Row = row;
            Reason = reason;
        }

        /// <summary>Name of the report.</summary>
        public string ReportName { get; }

        /// <summary>Report element, for example "Textbox total".</summary>
        public string Element { get; }

        /// <summary>Data set of the row, when the problem belongs to one row.</summary>
        public string? DataSet { get; }

        /// <summary>1-based position of the row in the supplied data, when the problem belongs to one row.</summary>
        public int? Row { get; }

        /// <summary>
        /// What went wrong. It may quote the report's own expression, or the code point of a missing character.
        /// </summary>
        public string Reason { get; }

        /// <inheritdoc />
        public override string ToString() =>
            ReportName + ": " + Element + (Row == null ? "" : ", " + DataSet + " row " + Row) + ": " + Reason;
    }

    /// <summary>Outcome of one rendering.</summary>
    public sealed class RdlcRenderResult
    {
        internal RdlcRenderResult(int pageCount, IReadOnlyList<RdlcWarning> warnings, int warningCount)
        {
            PageCount = pageCount;
            Warnings = warnings;
            WarningCount = warningCount;
        }

        /// <summary>Number of pages written.</summary>
        public int PageCount { get; }

        /// <summary>The first 1,000 distinct warnings.</summary>
        public IReadOnlyList<RdlcWarning> Warnings { get; }

        /// <summary>Number of distinct warnings, including those not kept.</summary>
        public int WarningCount { get; }
    }
}
