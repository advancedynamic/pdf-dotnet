using System;

namespace PdfLib.Rdlc
{
    /// <summary>A report could not be loaded or rendered.</summary>
    public sealed class RdlcException : System.Exception
    {
        /// <summary>Creates the error for one element of one report.</summary>
        public RdlcException(string reportName, string element, string problem, System.Exception? inner = null)
            : base(reportName + ": " + element + ": " + problem, inner)
        {
            ReportName = reportName;
            Element = element;
            Problem = problem;
        }

        /// <summary>Name given to <see cref="RdlcReport.Load(System.IO.Stream, string, RdlcFunctions?)"/>.</summary>
        public string ReportName { get; }

        /// <summary>Report element that caused the error.</summary>
        public string Element { get; }

        /// <summary>The problem without the location.</summary>
        public string Problem { get; }
    }
}
