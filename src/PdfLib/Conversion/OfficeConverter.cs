using System;
using System.Collections.Generic;
using System.IO;
using PdfLib.Document;
using PdfLib.Font;
using PdfLib.Html;

namespace PdfLib.Conversion
{
    /// <summary>What the converters from Office files to PDF have in common.</summary>
    public abstract class OfficeConverter
    {
        private readonly string _type;

        private protected OfficeConverter(string type)
        {
            _type = type;
        }

        /// <summary>Gets messages about pictures and characters that are missing in the last document.</summary>
        public IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

        private protected FontResolver Fonts { get; } = new FontResolver();

        /// <summary>
        /// Registers a font for a family name used in the file. Other families are mapped to Helvetica, Times or Courier,
        /// which only have the characters of Western European languages.
        /// </summary>
        /// <param name="family">Name of the family.</param>
        /// <param name="regular">The font, see <see cref="FontFactory.FromFile"/>.</param>
        /// <param name="bold">Font for bold text. Missing styles use the regular font.</param>
        /// <param name="italic">Font for italic text.</param>
        /// <param name="boldItalic">Font for bold and italic text.</param>
        public void RegisterFont(string family, IFont regular, IFont? bold = null, IFont? italic = null, IFont? boldItalic = null) =>
            Fonts.Register(
                family ?? throw new ArgumentNullException(nameof(family)), regular ?? throw new ArgumentNullException(nameof(regular)),
                bold, italic, boldItalic);

        /// <summary>Converts a file to a document, which can be changed before it is saved.</summary>
        /// <exception cref="Exception.ConversionException">The file is not valid or exceeds a limit.</exception>
        public PdfDocument ConvertToDocument(byte[] file)
        {
            using var reader = new OfficeFileReader(file, _type, Limits);
            Warnings = Array.Empty<string>();
            var warnings = new List<string>();
            PdfDocument result;
            try
            {
                result = Convert(reader, warnings);
            }
            catch (InsufficientExecutionStackException e)
            {
                throw new Exception.ConversionException("The document is nested too deeply for the stack of this thread", e);
            }

            warnings.InsertRange(0, reader.Warnings);
            Warnings = warnings;
            return result.SetVersion(PdfVersion);
        }

        /// <summary>Converts a file to PDF.</summary>
        /// <exception cref="Exception.ConversionException">The file is not valid or exceeds a limit.</exception>
        public byte[] Convert(byte[] file) => ConvertToDocument(file).Render();

        /// <summary>Converts a file to PDF.</summary>
        /// <exception cref="FileNotFoundException">The file does not exist.</exception>
        /// <exception cref="Exception.ConversionException">The file is not valid or exceeds a limit.</exception>
        public byte[] ConvertFile(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException(_type + " file not found", path);

            return Convert(File.ReadAllBytes(path));
        }

        /// <summary>Converts a file to PDF and writes the result to a file.</summary>
        public void ConvertToFile(byte[] file, string outputPath) => File.WriteAllBytes(outputPath, Convert(file));

        /// <summary>Converts a file to PDF and writes the result to another file.</summary>
        public void ConvertFileToFile(string path, string outputPath) => File.WriteAllBytes(outputPath, ConvertFile(path));

        private protected abstract OfficeLimits Limits { get; }

        private protected abstract string PdfVersion { get; }

        private protected abstract PdfDocument Convert(OfficeFileReader file, List<string> warnings);

        private protected static void AddMissing(List<string> warnings, IReadOnlyCollection<int> characters)
        {
            if (FontResolver.DescribeMissing(characters) is string missing)
                warnings.Add(missing);
        }
    }
}
