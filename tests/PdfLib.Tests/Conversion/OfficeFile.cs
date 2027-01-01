using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace PdfLib.Tests.Conversion
{
    /// <summary>Writes small Office files from XML fragments.</summary>
    internal static class OfficeFile
    {
        private const string W = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        private const string S = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"";
        private const string P = "xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\"" +
            " xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"";
        private const string R = "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";

        /// <summary>A PNG picture.</summary>
        public static readonly byte[] Png = Convert.FromBase64String(Html.HtmlImageTests.Png);

        /// <summary>Writes a ZIP archive. Later parts replace earlier ones with the same name.</summary>
        public static byte[] Write(params (string Name, object Content)[] parts)
        {
            using var stream = new MemoryStream();
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
            {
                foreach (var part in parts.GroupBy(part => part.Name).Select(group => group.Last()))
                {
                    using var entry = archive.CreateEntry(part.Name).Open();
                    var data = part.Content as byte[] ?? Encoding.UTF8.GetBytes((string)part.Content);
                    entry.Write(data, 0, data.Length);
                }
            }
            return stream.ToArray();
        }

        public static byte[] Docx(string body, string styles = "", params (string, object)[] parts) => Write(new (string, object)[]
        {
            ("word/document.xml", $"<w:document {W} {R}><w:body>{body}</w:body></w:document>"),
            ("word/styles.xml", $"<w:styles {W}>{styles}</w:styles>"),
        }.Concat(parts).ToArray());

        public static string Numbering(string content) => $"<w:numbering {W}>{content}</w:numbering>";

        /// <param name="rows">Rows of the only sheet.</param>
        /// <param name="parts">Other parts.</param>
        public static byte[] Xlsx(string rows, params (string, object)[] parts) => Write(new (string, object)[]
        {
            ("xl/workbook.xml", Workbook("<sheet name=\"Sheet\" sheetId=\"1\" r:id=\"rId1\"/>")),
            ("xl/_rels/workbook.xml.rels", Relationships("rId1|worksheet|worksheets/sheet1.xml")),
            ("xl/worksheets/sheet1.xml", Sheet(rows)),
        }.Concat(parts).ToArray());

        public static string Workbook(string sheets) => $"<workbook {S} {R}><sheets>{sheets}</sheets></workbook>";

        /// <param name="formats">Elements numFmts and cellXfs.</param>
        public static string XlsxStyles(string formats) => $"<styleSheet {S}>{formats}</styleSheet>";

        public static string Sheet(string rows) => $"<worksheet {S}><sheetData>{rows}</sheetData></worksheet>";

        public static string SharedStrings(string items) => $"<sst {S}>{items}</sst>";

        /// <param name="slides">Content of the spTree elements.</param>
        /// <param name="size">Size of the slides.</param>
        /// <param name="parts">Other parts.</param>
        public static byte[] Pptx(string[] slides, string size = "<p:sldSz cx=\"9144000\" cy=\"6858000\"/>", params (string, object)[] parts)
        {
            // Names in reversed order, so only the relationships are right.
            string Name(int index) => $"slides/slide{slides.Length - index}.xml";
            var list = string.Concat(slides.Select((_, i) => $"<p:sldId id=\"{256 + i}\" r:id=\"rId{i}\"/>"));
            return Write(new (string, object)[]
            {
                ("ppt/presentation.xml", $"<p:presentation {P} {R}><p:sldIdLst>{list}</p:sldIdLst>{size}</p:presentation>"),
                ("ppt/_rels/presentation.xml.rels", Relationships(slides.Select((_, i) => $"rId{i}|slide|{Name(i)}").ToArray())),
            }.Concat(slides.Select((shapes, i) => ("ppt/" + Name(i), (object)Slide(shapes)))).Concat(parts).ToArray());
        }

        /// <param name="shapes">The shapes.</param>
        /// <param name="root">"sld", "sldLayout" or "sldMaster".</param>
        /// <param name="background">XML in front of the shapes.</param>
        /// <param name="after">XML behind the shapes.</param>
        public static string Slide(string shapes, string root = "sld", string background = "", string after = "") =>
            $"<p:{root} {P} {R}><p:cSld>{background}<p:spTree>{shapes}</p:spTree></p:cSld>{after}</p:{root}>";

        /// <param name="items">ID, type and target, separated by |.</param>
        public static string Relationships(params string[] items) =>
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" + string.Concat(items.Select(item =>
            {
                var parts = item.Split('|');
                return $"<Relationship Id=\"{parts[0]}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/{parts[1]}\"" +
                    $" Target=\"{parts[2]}\"/>";
            })) + "</Relationships>";
    }
}
