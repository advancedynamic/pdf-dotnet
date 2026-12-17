using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PdfLib.Layout
{
    /// <summary>
    /// Writes a PDF to a stream page by page. Each page is compressed and written when the next one
    /// starts, so memory does not grow with the number of pages. Not thread safe: use one per document.
    /// </summary>
    public sealed class PdfDocumentStream : IDisposable
    {
        private readonly Stream _output;
        private long _written;
        private readonly FontLibrary _fonts;
        private readonly List<long> _offsets = new List<long> { 0 };
        private readonly List<int> _pages = new List<int>();
        private readonly Dictionary<TrueTypeFont, EmbeddedFont> _used = new Dictionary<TrueTypeFont, EmbeddedFont>();
        private readonly Dictionary<PngImage, (string Name, int Id)> _images = new Dictionary<PngImage, (string, int)>();
        private readonly int _pagesId;
        private readonly int _resourcesId;
        private PdfPageCanvas? _page;
        private bool _completed;

        /// <summary>Starts a document on <paramref name="output"/>. The stream is left open.</summary>
        public PdfDocumentStream(Stream output, FontLibrary fonts)
        {
            _output = output ?? throw new ArgumentNullException(nameof(output));
            _fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));
            Raw("%PDF-1.7\n");
            RawBytes(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' });
            _pagesId = Reserve();
            _resourcesId = Reserve();
        }

        /// <summary>Document title.</summary>
        public string? Title { get; set; }

        /// <summary>Number of pages started so far.</summary>
        public int PageCount => _pages.Count + (_page == null ? 0 : 1);

        internal FontLibrary Fonts => _fonts;

        /// <summary>Finishes the current page and starts a new one of the given size in points.</summary>
        public PdfPageCanvas NewPage(double width, double height)
        {
            if (_completed) throw new InvalidOperationException("The document is already complete.");
            if (!(width > 0) || !(height > 0) || width > 14400 || height > 14400)
                throw new ArgumentOutOfRangeException(nameof(width), "Page sides must be between 0 and 14400 points.");
            FlushPage();
            _page = new PdfPageCanvas(this, width, height);
            return _page;
        }

        /// <summary>Writes fonts, the page tree and the cross-reference table.</summary>
        public void Complete()
        {
            if (_completed) return;
            if (_page == null && _pages.Count == 0) NewPage(595.28, 841.89);
            FlushPage();
            _completed = true;

            var fontEntries = new StringBuilder();
            foreach (var font in _used.Values)
            {
                WriteFont(font);
                fontEntries.Append('/').Append(font.Name).Append(' ').Append(font.Id).Append(" 0 R ");
            }

            var images = new StringBuilder();
            foreach (var image in _images.Values)
                images.Append('/').Append(image.Name).Append(' ').Append(image.Id).Append(" 0 R ");

            Object(_resourcesId, "<</Font <<" + fontEntries + ">> /XObject <<" + images + ">>>>");

            var kids = new StringBuilder();
            foreach (var page in _pages)
                kids.Append(page).Append(" 0 R ");
            Object(_pagesId, "<</Type /Pages /Kids [" + kids + "] /Count " + _pages.Count + ">>");

            int catalog = Reserve();
            Object(catalog, "<</Type /Catalog /Pages " + _pagesId + " 0 R>>");
            int info = Reserve();
            Object(info, "<</Producer (PdfLib)" + (string.IsNullOrEmpty(Title) ? "" : " /Title " + HexText(Title!)) + ">>");

            long xref = _written;
            Raw("xref\n0 " + _offsets.Count + "\n0000000000 65535 f \n");
            for (int i = 1; i < _offsets.Count; i++)
                Raw(_offsets[i].ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
            Raw("trailer\n<</Size " + _offsets.Count + " /Root " + catalog + " 0 R /Info " + info + " 0 R>>\nstartxref\n" +
                xref.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n");
            _output.Flush();
        }

        /// <summary>Completes the document.</summary>
        public void Dispose() => Complete();

        internal EmbeddedFont Use(TrueTypeFont font)
        {
            if (!_used.TryGetValue(font, out var embedded))
                _used[font] = embedded = new EmbeddedFont(font, "F" + (_used.Count + 1), Reserve());
            return embedded;
        }

        internal string Use(PngImage image)
        {
            if (_images.TryGetValue(image, out var existing)) return existing.Name;

            int mask = 0;
            if (image.Alpha != null)
            {
                mask = Reserve();
                Stream(mask, "/Type /XObject /Subtype /Image /Width " + image.Width + " /Height " + image.Height +
                             " /ColorSpace /DeviceGray /BitsPerComponent 8", image.Alpha);
            }

            int id = Reserve();
            Stream(id, "/Type /XObject /Subtype /Image /Width " + image.Width + " /Height " + image.Height +
                       " /ColorSpace /" + (image.Components == 3 ? "DeviceRGB" : "DeviceGray") + " /BitsPerComponent 8" +
                       (mask == 0 ? "" : " /SMask " + mask + " 0 R"), image.Samples);
            var name = "Im" + (_images.Count + 1);
            _images[image] = (name, id);
            return name;
        }

        private void FlushPage()
        {
            if (_page == null) return;
            var page = _page;
            _page = null;
            page.Closed = true;

            int content = Reserve();
            Stream(content, "", Encoding.ASCII.GetBytes(page.Content.ToString()));
            int id = Reserve();
            Object(id, "<</Type /Page /Parent " + _pagesId + " 0 R /MediaBox [0 0 " + PdfPageCanvas.N(page.Width) + " " +
                       PdfPageCanvas.N(page.Height) + "] /Resources " + _resourcesId + " 0 R /Contents " + content + " 0 R>>");
            _pages.Add(id);
        }

        private void WriteFont(EmbeddedFont embedded)
        {
            var font = embedded.Font;
            var glyphs = new SortedDictionary<int, int>(embedded.Glyphs);

            // A six letter tag marks the font as a subset.
            int seed = _used.Count * 31 + int.Parse(embedded.Name.Substring(1), CultureInfo.InvariantCulture);
            var tag = new char[6];
            for (int i = 0; i < 6; i++, seed /= 26)
                tag[i] = (char)('A' + (seed + i) % 26);
            var name = new string(tag) + "+" + font.PostScriptName;

            int file = Reserve();
            var program = font.Subset(glyphs.Keys);
            Stream(file, "/Length1 " + program.Length, program);

            int descriptor = Reserve();
            var box = font.BoundingBox;
            Object(descriptor, "<</Type /FontDescriptor /FontName /" + name + " /Flags " + (font.ItalicAngle != 0 ? 68 : 4) +
                               " /FontBBox [" + box[0] + " " + box[1] + " " + box[2] + " " + box[3] + "] /ItalicAngle " +
                               PdfPageCanvas.N(font.ItalicAngle) + " /Ascent " + (int)(font.Ascent * 1000) + " /Descent " +
                               -(int)(font.Descent * 1000) + " /CapHeight " + (int)(font.CapHeight * 1000) +
                               " /StemV 80 /FontFile2 " + file + " 0 R>>");

            var widths = new StringBuilder();
            foreach (var glyph in glyphs.Keys)
                widths.Append(glyph).Append(" [").Append(font.Width(glyph)).Append("] ");

            int descendant = Reserve();
            Object(descendant, "<</Type /Font /Subtype /CIDFontType2 /BaseFont /" + name +
                               " /CIDSystemInfo <</Registry (Adobe) /Ordering (Identity) /Supplement 0>> /FontDescriptor " +
                               descriptor + " 0 R /CIDToGIDMap /Identity /W [" + widths + "]>>");

            var cmap = new StringBuilder(
                "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n" +
                "/CIDSystemInfo <</Registry (Adobe) /Ordering (UCS) /Supplement 0>> def\n" +
                "/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
            var entries = new List<KeyValuePair<int, int>>(glyphs);
            for (int i = 0; i < entries.Count; i += 100)
            {
                int count = Math.Min(100, entries.Count - i);
                cmap.Append(count).Append(" beginbfchar\n");
                for (int k = i; k < i + count; k++)
                {
                    cmap.Append('<').Append(entries[k].Key.ToString("X4")).Append("> <");
                    foreach (var c in char.ConvertFromUtf32(entries[k].Value))
                        cmap.Append(((int)c).ToString("X4"));
                    cmap.Append(">\n");
                }

                cmap.Append("endbfchar\n");
            }

            cmap.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
            int unicode = Reserve();
            Stream(unicode, "", Encoding.ASCII.GetBytes(cmap.ToString()));

            Object(embedded.Id, "<</Type /Font /Subtype /Type0 /BaseFont /" + name + " /Encoding /Identity-H /DescendantFonts [" +
                                descendant + " 0 R] /ToUnicode " + unicode + " 0 R>>");
        }

        private static string HexText(string text)
        {
            var sb = new StringBuilder("<FEFF");
            foreach (var c in text)
                sb.Append(((int)c).ToString("X4"));
            return sb.Append('>').ToString();
        }

        private int Reserve()
        {
            _offsets.Add(0);
            return _offsets.Count - 1;
        }

        private void Object(int id, string body)
        {
            _offsets[id] = _written;
            Raw(id + " 0 obj\n" + body + "\nendobj\n");
        }

        private void Stream(int id, string dictionary, byte[] data)
        {
            var compressed = Deflate(data);
            _offsets[id] = _written;
            Raw(id + " 0 obj\n<<" + dictionary + " /Filter /FlateDecode /Length " + compressed.Length + ">>\nstream\n");
            RawBytes(compressed);
            Raw("\nendstream\nendobj\n");
        }

        private static byte[] Deflate(byte[] data)
        {
            using (var buffer = new MemoryStream())
            {
                buffer.WriteByte(0x78);
                buffer.WriteByte(0x9C);
                using (var deflate = new DeflateStream(buffer, CompressionLevel.Optimal, true))
                    deflate.Write(data, 0, data.Length);
                uint a = 1, b = 0;
                foreach (var value in data)
                {
                    a = (a + value) % 65521;
                    b = (b + a) % 65521;
                }

                uint adler = (b << 16) | a;
                buffer.WriteByte((byte)(adler >> 24));
                buffer.WriteByte((byte)(adler >> 16));
                buffer.WriteByte((byte)(adler >> 8));
                buffer.WriteByte((byte)adler);
                return buffer.ToArray();
            }
        }

        private void Raw(string text) => RawBytes(Encoding.ASCII.GetBytes(text));

        private void RawBytes(byte[] bytes)
        {
            _output.Write(bytes, 0, bytes.Length);
            _written += bytes.Length;
        }

        internal sealed class EmbeddedFont
        {
            public EmbeddedFont(TrueTypeFont font, string name, int id)
            {
                Font = font;
                Name = name;
                Id = id;
            }

            public TrueTypeFont Font { get; }
            public string Name { get; }
            public int Id { get; }

            /// <summary>Glyph id to the code point it was used for.</summary>
            public Dictionary<int, int> Glyphs { get; } = new Dictionary<int, int>();
        }
    }
}
