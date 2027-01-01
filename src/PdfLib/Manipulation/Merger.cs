using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using PdfLib.Exception;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Manipulation
{
    /// <summary>
    /// Combines pages of several documents, with their bookmarks, form fields and layers.
    /// Form fields whose name is taken by an earlier document get a number, such as "name_2".
    /// </summary>
    /// <example>
    /// <code>
    /// var merger = new Merger();
    /// merger.AddFile("doc1.pdf")
    ///       .AddFile("doc2.pdf", new[] { 1, 3, 5 })
    ///       .AddFile("doc3.pdf", "1-10")
    ///       .Save("merged.pdf");
    /// </code>
    /// </example>
    public sealed class Merger
    {
        private readonly List<PdfSource> _sources = new List<PdfSource>();
        private string _version = "1.7";

        private class PdfSource
        {
            public byte[] Content { get; set; } = new byte[0];
            public object? Pages { get; set; } // "all", int[], or string range
        }

        /// <summary>
        /// Add a PDF file to merge.
        /// </summary>
        /// <param name="filePath">Path to PDF file</param>
        /// <param name="pages">Page numbers (1-indexed) or "all"</param>
        public Merger AddFile(string filePath, object? pages = null)
        {
            if (!File.Exists(filePath))
            {
                throw new ArgumentException($"PDF file not found: {filePath}");
            }

            var content = File.ReadAllBytes(filePath);
            return AddContent(content, pages ?? "all");
        }

        /// <summary>
        /// Add PDF content to merge.
        /// </summary>
        /// <param name="content">Raw PDF content</param>
        /// <param name="pages">Page numbers (1-indexed) or "all"</param>
        public Merger AddContent(byte[] content, object? pages = null)
        {
            if (content == null || content.Length < 5)
            {
                throw new ArgumentException("Invalid PDF content");
            }

            // Check PDF header
            var header = Encoding.ASCII.GetString(content, 0, Math.Min(5, content.Length));
            if (!header.StartsWith("%PDF-"))
            {
                throw new ArgumentException("Invalid PDF content");
            }

            _sources.Add(new PdfSource
            {
                Content = content,
                Pages = pages ?? "all"
            });

            return this;
        }

        /// <summary>
        /// Add PDF content string to merge.
        /// </summary>
        public Merger AddContent(string content, object? pages = null)
        {
            if (string.IsNullOrEmpty(content))
            {
                throw new ArgumentException("Invalid PDF content");
            }

            return AddContent(Encoding.GetEncoding("ISO-8859-1").GetBytes(content), pages);
        }

        /// <summary>
        /// Set output PDF version.
        /// </summary>
        public Merger SetVersion(string version)
        {
            _version = version;
            return this;
        }

        /// <summary>
        /// Get source count.
        /// </summary>
        public int SourceCount => _sources.Count;

        /// <summary>
        /// Clear all sources.
        /// </summary>
        public Merger Clear()
        {
            _sources.Clear();
            return this;
        }

        /// <summary>
        /// Merge all sources and return PDF content.
        /// </summary>
        public byte[] Merge()
        {
            if (_sources.Count == 0)
            {
                throw new InvalidOperationException("No PDF sources to merge");
            }

            var writer = new PdfWriter { Version = _version };
            writer.Root = writer.ReserveObject();
            var tree = writer.ReserveObject();
            var kids = new PdfArray();
            var forms = new FormMerger(writer);
            var outlines = new OutlineMerger(writer);
            var layers = new LayerMerger(writer);
            foreach (var source in _sources)
            {
                var reader = DocumentReader.Open(source.Content);
                var copier = new ObjectCopier(reader, writer);
                var numbers = PageSelection.Resolve(source.Pages, copier.PageCount).ToList();
                var pages = copier.CopyPages(numbers.Select(number => number - 1), tree);
                foreach (var page in pages)
                    kids.Add(page);

                var isComplete = numbers.Count == copier.PageCount && numbers.Distinct().Count() == numbers.Count;
                var part = new MergeSource(reader, copier, writer, isComplete);
                part.ReplaceNamedDestinations(pages);
                forms.Add(part);
                outlines.Add(part);
                layers.Add(part);
            }

            if (kids.Count == 0)
                throw new WriterException("None of the selected pages exists");

            var pageTree = new PdfDictionary();
            pageTree.Set("Type", PdfName.Create("Pages"));
            pageTree.Set("Kids", kids);
            pageTree.Set("Count", PdfNumber.Int(kids.Count));
            writer.SetObject(tree, pageTree);

            var catalog = new PdfDictionary();
            catalog.Set("Type", PdfName.Create("Catalog"));
            catalog.Set("Pages", tree);
            if (forms.Build() is { } form)
                catalog.Set("AcroForm", form);
            if (forms.BuildScripts() is { } scripts)
                catalog.Set("Names", new PdfDictionary().Set("JavaScript", scripts));
            if (outlines.Build() is { } outline)
                catalog.Set("Outlines", outline);
            if (layers.Build() is { } properties)
                catalog.Set("OCProperties", properties);
            writer.SetObject(writer.Root, catalog);

            var info = new PdfDictionary();
            info.Set("Producer", PdfString.Literal("PdfLib Merger"));
            info.Set("CreationDate", PdfString.Literal(
                "D:" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z"));
            writer.Info = writer.AddObject(info);
            return writer.ToArray();
        }

        /// <summary>
        /// Merge and save to file.
        /// </summary>
        public bool Save(string outputPath)
        {
            var content = Merge();
            try
            {
                File.WriteAllBytes(outputPath, content);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Merge and save to file (alias for Save).
        /// </summary>
        public bool MergeToFile(string outputPath)
        {
            return Save(outputPath);
        }
    }
}
