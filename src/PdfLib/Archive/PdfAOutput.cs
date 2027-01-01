using PdfLib.Document;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Archive
{
    /// <summary>Adds the metadata and the output intent that make a document PDF/A.</summary>
    internal static class PdfAOutput
    {
        public static void Write(PdfWriter writer, PdfDictionary catalog, PdfAConformance conformance, Metadata metadata)
        {
            if (catalog.Has("AcroForm"))
                throw new PdfAException("Form fields are not supported in PDF/A, because their fonts are not embedded");

            catalog.Set("Metadata", writer.AddObject(CreateMetadata(XmpMetadata.Create(metadata, conformance))));

            var profile = StreamWriter.CreateCompressedStream(SrgbProfile.Create());
            profile.Set("N", PdfNumber.Int(3));
            catalog.Set("OutputIntents", new PdfArray(writer.AddObject(new PdfDictionary()
                .Set("Type", PdfName.Create("OutputIntent"))
                .Set("S", PdfName.Create("GTS_PDFA1"))
                .Set("OutputConditionIdentifier", PdfString.Literal(SrgbProfile.Name))
                .Set("Info", PdfString.Literal(SrgbProfile.Name))
                .Set("RegistryName", PdfString.Literal("http://www.color.org"))
                .Set("DestOutputProfile", writer.AddObject(profile)))));
        }

        /// <summary>Creates a metadata stream. It is not compressed, so that other programs can find it.</summary>
        public static PdfStream CreateMetadata(byte[] xmp) => new PdfStream(new PdfDictionary()
            .Set("Type", PdfName.Create("Metadata"))
            .Set("Subtype", PdfName.Create("XML")), xmp);
    }
}
