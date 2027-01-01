using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using static PdfLib.Conversion.OfficeFileWriter;

namespace PdfLib.Conversion
{
    /// <summary>Text with one format. Tabs become tab stops.</summary>
    internal sealed class DocxRun
    {
        public DocxRun(string text, double fontSize, bool isBold, bool isItalic)
        {
            Text = text;
            FontSize = fontSize;
            IsBold = isBold;
            IsItalic = isItalic;
        }

        public string Text { get; }

        public double FontSize { get; }

        public bool IsBold { get; }

        public bool IsItalic { get; }
    }

    /// <summary>A paragraph. All distances are in points.</summary>
    internal sealed class DocxParagraph
    {
        public List<DocxRun> Runs { get; } = new List<DocxRun>();

        /// <summary>Gets the tab stops, from the left margin.</summary>
        public List<double> TabStops { get; } = new List<double>();

        public double IndentLeft { get; set; }

        public bool HasSpaceAfter { get; set; } = true;
    }

    /// <summary>Writes DOCX files with paragraphs and simple tables.</summary>
    internal sealed class DocxWriter
    {
        private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

        /// <summary>The space between the margins in twentieths of a point, which is divided by the columns of a table.</summary>
        private const int TableWidth = 9000;

        private readonly List<Action<XmlWriter>> _blocks = new List<Action<XmlWriter>>();

        public void AddParagraph(DocxParagraph paragraph) => _blocks.Add(writer => WriteParagraph(writer, paragraph));

        public void AddPageBreak() => _blocks.Add(writer =>
        {
            Start(writer, "p");
            Start(writer, "r");
            WriteElement(writer, "br", ("type", "page"));
            writer.WriteEndElement();
            writer.WriteEndElement();
        });

        /// <summary>Adds a table with one paragraph in each cell. All rows have the same number of cells.</summary>
        public void AddTable(List<List<DocxParagraph>> rows) => _blocks.Add(writer => WriteTable(writer, rows));

        /// <summary>Gets the file.</summary>
        /// <param name="options">The page size, the default font and the properties of the document.</param>
        public byte[] ToArray(PdfToDocxOptions options)
        {
            using var file = new OfficeFileWriter();
            file.AddContentTypes(
                ("word/document.xml", "wordprocessingml.document.main"), ("word/styles.xml", "wordprocessingml.styles"));
            file.AddProperties("word/document.xml", options.Title, options.Author);
            file.AddRelationships("word/_rels/document.xml.rels", ("styles", "styles.xml"));
            file.Add("word/styles.xml", writer => WriteStyles(writer, options));
            file.Add("word/document.xml", writer =>
            {
                Start(writer, "document");
                Start(writer, "body");
                foreach (var block in _blocks)
                    block(writer);

                Start(writer, "sectPr");
                WriteElement(writer, "pgSz", ("w", Twips(options.PageSize.Width)), ("h", Twips(options.PageSize.Height)));
                WriteElement(
                    writer, "pgMar", ("top", "1440"), ("right", "1440"), ("bottom", "1440"), ("left", "1440"),
                    ("header", "720"), ("footer", "720"), ("gutter", "0"));
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();
            });
            return file.ToArray();
        }

        private static void WriteStyles(XmlWriter writer, PdfToDocxOptions options)
        {
            var font = Clean(options.FontName);
            Start(writer, "styles");
            Start(writer, "docDefaults");
            Start(writer, "rPrDefault");
            Start(writer, "rPr");
            WriteElement(writer, "rFonts", ("ascii", font), ("hAnsi", font), ("cs", font));
            WriteFontSize(writer, options.FontSize);
            writer.WriteEndElement();
            writer.WriteEndElement();
            Start(writer, "pPrDefault");
            Start(writer, "pPr");
            WriteElement(writer, "spacing", ("after", "200"), ("line", "276"), ("lineRule", "auto"));
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndElement();
            Start(writer, "style");
            WriteAttributes(writer, ("type", "paragraph"), ("default", "1"), ("styleId", "Normal"));
            WriteElement(writer, "name", ("val", "Normal"));
            WriteElement(writer, "qFormat");
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WriteParagraph(XmlWriter writer, DocxParagraph paragraph)
        {
            Start(writer, "p");
            // The schema requires this order.
            if (paragraph.TabStops.Count > 0 || !paragraph.HasSpaceAfter || paragraph.IndentLeft > 0)
            {
                Start(writer, "pPr");
                if (paragraph.TabStops.Count > 0)
                {
                    Start(writer, "tabs");
                    foreach (var position in paragraph.TabStops)
                        WriteElement(writer, "tab", ("val", "left"), ("pos", Twips(position)));
                    writer.WriteEndElement();
                }
                if (!paragraph.HasSpaceAfter)
                    WriteElement(writer, "spacing", ("after", "0"));
                if (paragraph.IndentLeft > 0)
                    WriteElement(writer, "ind", ("left", Twips(paragraph.IndentLeft)));
                writer.WriteEndElement();
            }

            foreach (var run in paragraph.Runs)
                WriteRun(writer, run);
            writer.WriteEndElement();
        }

        private static void WriteRun(XmlWriter writer, DocxRun run)
        {
            Start(writer, "r");
            Start(writer, "rPr");
            if (run.IsBold)
                WriteElement(writer, "b");
            if (run.IsItalic)
                WriteElement(writer, "i");
            WriteFontSize(writer, run.FontSize);
            writer.WriteEndElement();

            var parts = Clean(run.Text).Split('\t');
            for (var i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                    WriteElement(writer, "tab");
                if (parts[i].Length == 0)
                    continue;
                Start(writer, "t");
                if (parts[i][0] == ' ' || parts[i][parts[i].Length - 1] == ' ' || parts[i].Contains("  "))
                    writer.WriteAttributeString("xml", "space", null, "preserve");
                writer.WriteString(parts[i]);
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }

        /// <summary>The format allows 1 to 1638 points, in steps of half a point.</summary>
        private static void WriteFontSize(XmlWriter writer, double points)
        {
            var size = Number((long)Math.Max(2, Math.Min(3276, Math.Round(points * 2, MidpointRounding.AwayFromZero))));
            WriteElement(writer, "sz", ("val", size));
            WriteElement(writer, "szCs", ("val", size));
        }

        private static void WriteTable(XmlWriter writer, List<List<DocxParagraph>> rows)
        {
            var columnCount = rows.Max(row => row.Count);
            var width = Number(TableWidth / columnCount);
            Start(writer, "tbl");
            Start(writer, "tblPr");
            WriteElement(writer, "tblW", ("w", "5000"), ("type", "pct"));
            Start(writer, "tblBorders");
            foreach (var side in new[] { "top", "left", "bottom", "right", "insideH", "insideV" })
                WriteElement(writer, side, ("val", "single"), ("sz", "4"), ("space", "0"), ("color", "auto"));
            writer.WriteEndElement();
            writer.WriteEndElement();
            Start(writer, "tblGrid");
            for (var i = 0; i < columnCount; i++)
                WriteElement(writer, "gridCol", ("w", width));
            writer.WriteEndElement();

            foreach (var row in rows)
            {
                Start(writer, "tr");
                foreach (var cell in row)
                {
                    Start(writer, "tc");
                    Start(writer, "tcPr");
                    WriteElement(writer, "tcW", ("w", width), ("type", "dxa"));
                    writer.WriteEndElement();
                    WriteParagraph(writer, cell);
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
            }
            writer.WriteEndElement();

            // Without a paragraph between them, two tables would become one.
            WriteParagraph(writer, new DocxParagraph { HasSpaceAfter = false });
        }

        private static string Twips(double points) => Number((long)(points * 20));

        private static void Start(XmlWriter writer, string name) => writer.WriteStartElement("w", name, W);

        private static void WriteElement(XmlWriter writer, string name, params (string Name, string Value)[] attributes)
        {
            Start(writer, name);
            WriteAttributes(writer, attributes);
            writer.WriteEndElement();
        }

        private static void WriteAttributes(XmlWriter writer, params (string Name, string Value)[] attributes)
        {
            foreach (var (name, value) in attributes)
                writer.WriteAttributeString("w", name, W, value);
        }
    }
}
