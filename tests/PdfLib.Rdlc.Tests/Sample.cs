using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using PdfLib.Layout;
using PdfLib.Rdlc;
using UglyToad.PdfPig;

namespace PdfLib.Rdlc.Tests
{
    /// <summary>A neutral report written for the tests.</summary>
    internal static class Sample
    {
        public static readonly FontLibrary Fonts = LoadFonts();

        private static FontLibrary LoadFonts()
        {
            TrueTypeFont Font(string style) =>
                TrueTypeFont.Load(Path.Combine(AppContext.BaseDirectory, "fonts", "Roboto-" + style + ".ttf"));
            return new FontLibrary()
                .Add("Roboto", Font("Regular")).Add("Roboto", Font("Bold"), bold: true)
                .Add("Roboto", Font("Italic"), italic: true).Add("Roboto", Font("BoldItalic"), true, true)
                .Add("SourceCodePro", TrueTypeFont.Load(Path.Combine(AppContext.BaseDirectory, "fonts", "SourceCodePro-Regular.ttf")))
                .SetFallback("Roboto", "SourceCodePro");
        }

        private static string Box(string name, string value, string style = "", string runStyle = "", string extra = "") =>
            $"<Textbox Name=\"{name}\"><CanGrow>true</CanGrow><Paragraphs><Paragraph><TextRuns><TextRun><Value>{Escape(value)}</Value>" +
            $"<Style><FontFamily>Missing Family</FontFamily>{runStyle}</Style></TextRun></TextRuns></Paragraph></Paragraphs>{extra}" +
            $"<Style><Border><Style>Solid</Style><Color>LightGrey</Color></Border>{style}<PaddingLeft>2pt</PaddingLeft></Style></Textbox>";

        private static string Escape(string value) => System.Security.SecurityElement.Escape(value)!;

        private static string Cell(string content) => "<TablixCell><CellContents>" + content + "</CellContents></TablixCell>";

        private static string Row(params string[] cells) =>
            "<TablixRow><Height>0.25in</Height><TablixCells>" + string.Concat(cells.Select(Cell)) + "</TablixCells></TablixRow>";

        private static string Columns(params string[] widths) =>
            "<TablixColumns>" + string.Concat(widths.Select(w => "<TablixColumn><Width>" + w + "</Width></TablixColumn>")) +
            "</TablixColumns>";

        private static string Report(string body, string bodyHeight, string footer = "", string extra = "",
            string schema = "2010/01", string pageWidth = "21cm") =>
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            $"<Report xmlns=\"http://schemas.microsoft.com/sqlserver/reporting/{schema}/reportdefinition\">" +
            "<Language>id-ID</Language>" +
            "<DataSets><DataSet Name=\"Rows\"><Fields>" +
            string.Concat(new[] { "Group", "Name", "Year", "Amount", "Id", "ParentId" }.Select(f => $"<Field Name=\"{f}\"><DataField>{f}</DataField></Field>")) +
            "</Fields></DataSet></DataSets>" +
            "<ReportParameters><ReportParameter Name=\"Date\"><DataType>DateTime</DataType></ReportParameter></ReportParameters>" +
            extra +
            $"<Body><ReportItems>{body}</ReportItems><Height>{bodyHeight}</Height></Body>" +
            $"<Page><PageFooter><Height>1cm</Height><PrintOnFirstPage>true</PrintOnFirstPage><PrintOnLastPage>true</PrintOnLastPage><ReportItems>{footer}</ReportItems></PageFooter>" +
            $"<PageWidth>{pageWidth}</PageWidth><PageHeight>29.7cm</PageHeight><LeftMargin>1cm</LeftMargin><RightMargin>1cm</RightMargin>" +
            "<TopMargin>1cm</TopMargin><BottomMargin>1cm</BottomMargin></Page></Report>";

        /// <summary>A table with a repeated header row, one detail row and a total.</summary>
        public static string Table(string firstWidth = "3cm", string nameExpression = "=Replace(Fields!Name.Value, \";\", vbCrLf)",
            string schema = "2010/01", string? group = null, string? parent = null)
        {
            var details = group == null ? "<Group Name=\"Details\"/>" :
                "<Group Name=\"Details\"><GroupExpressions><GroupExpression>" + group + "</GroupExpression></GroupExpressions>" +
                (parent == null ? "" : "<Parent>" + parent + "</Parent>") + "</Group>";
            var tablix =
                "<Tablix Name=\"main\"><TablixBody>" + Columns(firstWidth, "8cm", "4cm") + "<TablixRows>" +
                Row(Box("h1", "No"), Box("h2", "Uraian"), Box("h3", "Jumlah")) +
                Row(Box("c1", "=RowNumber(Nothing)"), Box("c2", nameExpression),
                    Box("c3", "=Fields!Amount.Value", runStyle: "<Format>N0</Format>")) +
                Row(Box("t1", "Total"), Box("t2", "=CountRows()"), Box("t3", "=Sum(Fields!Amount.Value)", runStyle: "<Format>N0</Format>")) +
                "</TablixRows></TablixBody>" +
                "<TablixColumnHierarchy><TablixMembers><TablixMember/><TablixMember/><TablixMember/></TablixMembers></TablixColumnHierarchy>" +
                "<TablixRowHierarchy><TablixMembers>" +
                "<TablixMember><KeepWithGroup>After</KeepWithGroup><RepeatOnNewPage>true</RepeatOnNewPage></TablixMember>" +
                "<TablixMember>" + details + "</TablixMember>" +
                "<TablixMember><KeepWithGroup>Before</KeepWithGroup></TablixMember>" +
                "</TablixMembers></TablixRowHierarchy><DataSetName>Rows</DataSetName></Tablix>";
            var footer = Box("pages", "=\"Halaman \" & Globals!PageNumber & \" dari \" & Globals!TotalPages",
                extra: "<Top>0cm</Top><Height>0.6cm</Height><Width>10cm</Width>");
            return Report(tablix, "2cm", footer, schema: schema);
        }

        /// <summary>A row header followed by columns too wide for one page.</summary>
        public static string RowHeaders(bool repeat) =>
            Report("<Tablix Name=\"wide\"><TablixBody>" + Columns("12cm", "12cm") + "<TablixRows>" +
                   Row(Box("a", "=\"kiri \" & Fields!Name.Value"), Box("b", "=\"kanan \" & Fields!Name.Value")) +
                   "</TablixRows></TablixBody>" +
                   "<TablixColumnHierarchy><TablixMembers><TablixMember/><TablixMember/></TablixMembers></TablixColumnHierarchy>" +
                   "<TablixRowHierarchy><TablixMembers><TablixMember><Group Name=\"Lines\"/><TablixHeader><Size>3cm</Size><CellContents>" +
                   Box("side", "=\"kepala \" & Fields!Name.Value") + "</CellContents></TablixHeader></TablixMember></TablixMembers></TablixRowHierarchy>" +
                   (repeat ? "<RepeatRowHeaders>true</RepeatRowHeaders>" : "") +
                   "<DataSetName>Rows</DataSetName></Tablix>", "2cm");

        /// <summary>A header row that repeats for each group.</summary>
        public static string Grouped() =>
            Report("<Tablix Name=\"grouped\"><TablixBody>" + Columns("8cm") + "<TablixRows>" +
                   Row(Box("head", "=\"Judul \" & Fields!Group.Value")) + Row(Box("line", "=Fields!Name.Value")) +
                   "</TablixRows></TablixBody>" +
                   "<TablixColumnHierarchy><TablixMembers><TablixMember/></TablixMembers></TablixColumnHierarchy>" +
                   "<TablixRowHierarchy><TablixMembers><TablixMember><Group Name=\"Groups\"><GroupExpressions><GroupExpression>=Fields!Group.Value</GroupExpression></GroupExpressions></Group>" +
                   "<TablixMembers><TablixMember><KeepWithGroup>After</KeepWithGroup><RepeatOnNewPage>true</RepeatOnNewPage></TablixMember>" +
                   "<TablixMember><Group Name=\"Lines\"/></TablixMember></TablixMembers></TablixMember></TablixMembers></TablixRowHierarchy>" +
                   "<DataSetName>Rows</DataSetName></Tablix>", "2cm");

        /// <summary>A matrix with a dynamic column group and a row group with a spanning header.</summary>
        public static string Matrix()
        {
            var tablix =
                "<Tablix Name=\"matrix\"><TablixCorner><TablixCornerRows><TablixCornerRow><TablixCornerCell><CellContents>" +
                Box("corner", "Kelompok") + "</CellContents></TablixCornerCell></TablixCornerRow></TablixCornerRows></TablixCorner>" +
                "<TablixBody>" + Columns("3cm") + "<TablixRows>" + Row(Box("value", "=Sum(Fields!Amount.Value)")) +
                "</TablixRows></TablixBody>" +
                "<TablixColumnHierarchy><TablixMembers><TablixMember><Group Name=\"Years\"><GroupExpressions><GroupExpression>=Fields!Year.Value</GroupExpression></GroupExpressions></Group>" +
                "<SortExpressions><SortExpression><Value>=Fields!Year.Value</Value></SortExpression></SortExpressions>" +
                "<TablixHeader><Size>0.3in</Size><CellContents>" + Box("year", "=\"T\" & Fields!Year.Value") +
                "</CellContents></TablixHeader></TablixMember></TablixMembers></TablixColumnHierarchy>" +
                "<TablixRowHierarchy><TablixMembers><TablixMember><Group Name=\"Groups\"><GroupExpressions><GroupExpression>=Fields!Group.Value</GroupExpression></GroupExpressions></Group>" +
                "<TablixHeader><Size>3cm</Size><CellContents>" + Box("group", "=Fields!Group.Value") +
                "</CellContents></TablixHeader></TablixMember></TablixMembers></TablixRowHierarchy>" +
                "<DataSetName>Rows</DataSetName></Tablix>";
            return Report(tablix, "3cm");
        }

        public static string Image() =>
            Report("<Image Name=\"logo\"><Source>Embedded</Source><Value>dot</Value><Sizing>FitProportional</Sizing>" +
                   "<Height>2cm</Height><Width>4cm</Width></Image>", "3cm",
                extra: "<EmbeddedImages><EmbeddedImage Name=\"dot\"><MIMEType>image/png</MIMEType><ImageData>" +
                       Convert.ToBase64String(Png(4, 4)) + "</ImageData></EmbeddedImage></EmbeddedImages>");

        /// <summary>A table whose cells exercise spans, filtering, sorting, visibility, markup and style expressions.</summary>
        public static string Features()
        {
            var tablix =
                "<Tablix Name=\"features\"><TablixBody>" + Columns("4cm", "4cm") + "<TablixRows>" +
                "<TablixRow><Height>0.3in</Height><TablixCells><TablixCell><CellContents>" + Box("wide", "Judul lebar sekali") +
                "<ColSpan>2</ColSpan></CellContents></TablixCell><TablixCell/></TablixCells></TablixRow>" +
                "<TablixRow><Height>0.3in</Height><TablixCells><TablixCell><CellContents>" + Box("tall", "Tinggi") +
                "<RowSpan>2</RowSpan></CellContents></TablixCell>" + Cell(Box("first", "atas")) + "</TablixCells></TablixRow>" +
                "<TablixRow><Height>0.3in</Height><TablixCells><TablixCell/>" + Cell(Box("second", "bawah")) + "</TablixCells></TablixRow>" +
                Row(Box("name", "=Fields!Name.Value",
                        runStyle: "<FontWeight>=IIf(Fields!Amount.Value = 3000, \"Bold\", \"Normal\")</FontWeight>"),
                    Box("hidden", "rahasia", extra: "<Visibility><Hidden>=True</Hidden></Visibility>")) +
                "</TablixRows></TablixBody>" +
                "<TablixColumnHierarchy><TablixMembers><TablixMember/><TablixMember/></TablixMembers></TablixColumnHierarchy>" +
                "<TablixRowHierarchy><TablixMembers><TablixMember/><TablixMember/><TablixMember/>" +
                "<TablixMember><Group Name=\"Details\"><Filters><Filter><FilterExpression>=Fields!Amount.Value</FilterExpression>" +
                "<Operator>GreaterThan</Operator><FilterValues><FilterValue>=1000</FilterValue></FilterValues></Filter></Filters></Group>" +
                "<SortExpressions><SortExpression><Value>=Fields!Amount.Value</Value><Direction>Descending</Direction></SortExpression></SortExpressions>" +
                "</TablixMember></TablixMembers></TablixRowHierarchy><DataSetName>Rows</DataSetName></Tablix>";
            return Report(tablix, "4cm");
        }

        /// <summary>Wraps the body and page in ReportSections, as designers for 2010 and later do.</summary>
        public static string Sectioned(string rdlc) =>
            rdlc.Replace("<Body>", "<ReportSections><ReportSection><Body>").Replace("</Page></Report>", "</Page></ReportSection></ReportSections></Report>");

        public static string Markup(string html) =>
            Body(Textbox(html).Replace("<TextRun>", "<TextRun><MarkupType>HTML</MarkupType>"));

        public static string Body(string items) => Report(items, "5cm");

        public static string Textbox(string value) => Box("text", value, extra: "<Height>1cm</Height><Width>15cm</Width>");

        /// <summary>An RGBA image whose right half is transparent.</summary>
        public static byte[] Png(int width, int height)
        {
            var raw = new MemoryStream();
            for (int y = 0; y < height; y++)
            {
                raw.WriteByte(0);
                for (int x = 0; x < width; x++)
                    raw.Write(new byte[] { 200, 30, 30, (byte)(x < width / 2 ? 255 : 0) });
            }

            var data = new MemoryStream();
            using (var zlib = new ZLibStream(data, CompressionMode.Compress, true))
                zlib.Write(raw.ToArray());

            var png = new MemoryStream();
            png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            void Chunk(string type, byte[] body)
            {
                var length = BitConverter.GetBytes(body.Length);
                Array.Reverse(length);
                png.Write(length);
                png.Write(Encoding.ASCII.GetBytes(type));
                png.Write(body);
                png.Write(new byte[4]);
            }

            var header = new byte[13];
            header[3] = (byte)width;
            header[7] = (byte)height;
            header[8] = 8;
            header[9] = 6;
            Chunk("IHDR", header);
            Chunk("IDAT", data.ToArray());
            Chunk("IEND", Array.Empty<byte>());
            return png.ToArray();
        }

        public static DataTable Data(int rows, Func<int, string>? name = null)
        {
            var table = new DataTable();
            table.Columns.Add("Group");
            table.Columns.Add("Name");
            table.Columns.Add("Year", typeof(int));
            table.Columns.Add("Amount", typeof(decimal));
            for (int i = 1; i <= rows; i++)
                table.Rows.Add("G" + (i % 2), name?.Invoke(i) ?? "Baris " + i, 2025 + i % 3, i * 1000m);
            return table;
        }

        public static byte[] Render(string rdlc, object data, RdlcFunctions? functions = null,
            Action<RdlcRenderOptions>? configure = null)
        {
            var report = Load(rdlc, functions);
            return Render(report, data, configure);
        }

        public static byte[] Render(RdlcReport report, object data, Action<RdlcRenderOptions>? configure = null)
        {
            var options = new RdlcRenderOptions(Fonts);
            configure?.Invoke(options);
            var output = new MemoryStream();
            report.Render(output, new Dictionary<string, object> { ["Rows"] = data },
                new Dictionary<string, object?> { ["Date"] = new DateTime(2026, 1, 31) }, options);
            return output.ToArray();
        }

        public static RdlcReport Load(string rdlc, RdlcFunctions? functions = null) =>
            RdlcReport.Load(new MemoryStream(Encoding.UTF8.GetBytes(rdlc)), "sample.rdlc", functions);

        public static List<string> Pages(byte[] pdf)
        {
            using var document = PdfDocument.Open(pdf);
            return document.GetPages().Select(p => string.Join(" ", p.GetWords().Select(w => w.Text))).ToList();
        }

        public static string Text(byte[] pdf) => string.Join("\n", Pages(pdf));
    }
}
