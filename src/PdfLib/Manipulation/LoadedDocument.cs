using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Manipulation
{
    /// <summary>The document that a manipulation class works on. It is never changed itself.</summary>
    internal sealed class LoadedDocument
    {
        private readonly List<PageNode> _pages;

        private LoadedDocument(byte[] content)
        {
            Content = content;
            Reader = DocumentReader.Open(content);
            _pages = PageTree.Collect(Reader);
        }

        public byte[] Content { get; }

        public DocumentReader Reader { get; }

        public int PageCount => _pages.Count;

        public static LoadedDocument FromFile(string path)
        {
            if (!File.Exists(path))
                throw new ArgumentException($"PDF file not found: {path}");
            return FromBytes(File.ReadAllBytes(path));
        }

        public static LoadedDocument FromString(string content)
        {
            if (string.IsNullOrEmpty(content))
                throw new ArgumentException("Invalid PDF content");
            return FromBytes(Encoding.GetEncoding("ISO-8859-1").GetBytes(content));
        }

        public static LoadedDocument FromBytes(byte[] content)
        {
            if (content == null || content.Length < 5 || Encoding.ASCII.GetString(content, 0, 5) != "%PDF-")
                throw new ArgumentException("Invalid PDF content");
            return new LoadedDocument(content);
        }

        /// <summary>Gets the document, or throws if none was loaded yet.</summary>
        public static LoadedDocument Require(LoadedDocument? document)
        {
            return document
                ?? throw new InvalidOperationException("No PDF loaded. Call LoadFile() or LoadContent() first.");
        }

        /// <summary>Gets a page by its 1-based number.</summary>
        public PageNode GetPage(int number)
        {
            return number >= 1 && number <= _pages.Count
                ? _pages[number - 1]
                : throw new ArgumentException($"Invalid page number: {number}");
        }

        public int GetRotation(int number)
        {
            var value = GetAttribute(number, "Rotate") is PdfNumber rotation ? rotation.Value % 360 : 0;
            return ((int)Math.Round(value / 90) * 90 + 360) % 360;
        }

        /// <summary>Gets a box as left, bottom, right and top, or null if the page does not have it.</summary>
        public double[]? GetBox(int number, string name)
        {
            var values = Reader.GetItems(GetAttribute(number, name))
                .Select(item => Reader.Resolve(item)).OfType<PdfNumber>().Select(item => item.Value).ToArray();
            if (values.Length != 4)
                return null;
            var box = new[]
            {
                Math.Min(values[0], values[2]), Math.Min(values[1], values[3]),
                Math.Max(values[0], values[2]), Math.Max(values[1], values[3]),
            };
            return box[0] < box[2] && box[1] < box[3] ? box : null;
        }

        /// <summary>Gets the MediaBox. Readers use Letter if it is missing.</summary>
        public double[] GetMediaBox(int number) => GetBox(number, "MediaBox") ?? new double[] { 0, 0, 612, 792 };

        /// <summary>Gets the part of the page that is displayed.</summary>
        public double[] GetVisibleBox(int number)
        {
            var media = GetMediaBox(number);
            if (!(GetBox(number, "CropBox") is { } crop))
                return media;
            var box = new[]
            {
                Math.Max(media[0], crop[0]), Math.Max(media[1], crop[1]),
                Math.Min(media[2], crop[2]), Math.Min(media[3], crop[3]),
            };
            return box[0] < box[2] && box[1] < box[3] ? box : media;
        }

        /// <summary>Gets the content of a page, or null if it cannot be decoded.</summary>
        public byte[]? GetContent(int number)
        {
            var contents = Reader.Resolve(GetPage(number).Dictionary.Get("Contents"));
            var streams = contents is PdfArray array ? array.Select(item => Reader.Resolve(item)) : new[] { contents };
            using var result = new MemoryStream();
            try
            {
                foreach (var stream in streams.OfType<StreamSlice>())
                {
                    var data = Reader.Decode(stream);
                    result.Write(data, 0, data.Length);
                    result.WriteByte((byte)'\n');
                }
            }
            catch (System.Exception e) when (e is Exception.PdfException || e is NotSupportedException || e is InvalidDataException)
            {
                return null;
            }

            return result.ToArray();
        }

        /// <summary>Writes the whole document again after <paramref name="change"/> has worked on the new pages.</summary>
        public SplitResult Rewrite(Action<PdfWriter, IReadOnlyList<PdfDictionary>> change)
        {
            var writer = new PdfWriter();
            var pages = new ObjectCopier(Reader, writer).CopyDocument();
            change(writer, pages);
            return new SplitResult(writer.ToArray());
        }

        private PdfObject? GetAttribute(int number, string name)
        {
            var page = GetPage(number);
            return Reader.Resolve(page.Dictionary.Get(name))
                ?? (page.Inherited.TryGetValue(name, out var value) ? Reader.Resolve(value) : null);
        }
    }
}
