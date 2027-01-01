# PdfLib for .NET

A comprehensive PDF library for .NET supporting generation, parsing, and manipulation.

## Support

Please consider supporting this project by making a donation via PayPal: https://paypal.me/abahido

## Packages

| Package | Contents |
|---------|----------|
| `AdvanceDynamic.Pdf` | PDF generation and manipulation (`PdfLib` namespaces) |
| `AdvanceDynamic.Pdf.Rdlc` | Renders RDLC report definitions to PDF (`PdfLib.Rdlc`), .NET 10 and later |

```bash
dotnet add package AdvanceDynamic.Pdf
```

Versions follow [semantic versioning](https://semver.org/). Only the experimental ML-DSA signatures may change in any release.

To build local packages:

```bash
dotnet pack src/PdfLib -c Release -o artifacts
dotnet pack src/PdfLib.Rdlc -c Release -o artifacts
```

## Layout engine

`PdfLib.Layout` (.NET 8 and later) writes documents page by page with embedded, subsetted TrueType fonts
(full Unicode), wrapped text, PNG images with transparency, and any page size.

```csharp
using PdfLib.Layout;

var fonts = new FontLibrary()
    .Add("Body", TrueTypeFont.Load("MyFont-Regular.ttf"))
    .Add("Body", TrueTypeFont.Load("MyFont-Bold.ttf"), bold: true)
    .SetFallback("Body");

using var output = File.Create("hello.pdf");
using var document = new PdfDocumentStream(output, fonts);
var page = document.NewPage(595.28, 841.89);          // points, origin at the top left
var style = new PdfTextStyle { Family = "Body", Size = 12 };
var text = PdfTextBlock.Create(fonts, new[] { new PdfParagraph("x ≤ y", style) }, 400);
page.DrawText(text, 40, 40, 400);
```

No fonts are bundled. Register the families your documents use, or a fallback.

`PdfFlowDocument` flows paragraphs, tables and images over pages and draws a header and footer on each.
Tables wrap text, span rows and columns, and repeat their header rows.

```csharp
var table = new PdfTable(60, 400) { HeaderRows = 1 };     // column widths in points
var head = table.AddRow();
head.Add("No", style);
head.Add("Description", style, PdfAlign.Center);
var row = table.AddRow();
row.Add("1", style, PdfAlign.Right);
row.Add("A long text wraps inside its cell", style);

var flow = new PdfFlowDocument(fonts, 595.28, 841.89) { FooterHeight = 20 };
flow.Footer = (canvas, page) => canvas.DrawText(
    PdfTextBlock.Create(fonts, new[] { new PdfParagraph($"{page.PageNumber} / {page.TotalPages}", style) }, page.Width),
    page.X, page.Y, page.Width);
flow.Add(table);
using var file = File.Create("table.pdf");
flow.Save(file);
```

## HTML to PDF

`PdfLib.Html` converts HTML with CSS, without a browser.

```csharp
using PdfLib.Html;
using PdfLib.Page;

var converter = new HtmlConverter()
    .SetPageSize(PageSize.A4())
    .SetMargins(50, 50, 50, 50)
    .SetImageDirectory("/srv/app/images");      // local images are refused without this
var pdf = converter.Convert("<h1>Invoice</h1><p>Hello <b>World</b></p>");
pdf.Save("invoice.pdf");

foreach (var warning in converter.Warnings)     // missing images and characters, CSS without effect
    Console.WriteLine(warning);
```

It supports style sheets with selectors, `:nth-child`, `:not`, `::before` and `::after`, tables with spans and repeated
headers, lists, `inline-block`, `float`, `position: absolute`, borders, round corners, opacity, `transform`, `@page`, and
`position: fixed` with `counter(page)` for headers and footers. The margin and padding of `<body>` are on every page.
Flexbox and grid are laid out as normal blocks.

The standard fonts only have Western European characters. Use `RegisterFont` with a TrueType font for others.

Untrusted HTML can not read local files or reach the network. `AllowRemoteImages()` and `ConvertUrl()` only connect to
public servers. Documents that are too large or nested too deeply throw a `ConversionException`.
How deep depends on the stack of the thread, up to 256 elements. With 1 MB at least 120 nested inline blocks or 190 other blocks
are accepted, with 512 KB, as on macOS with .NET 8, about 80 or 150, and with 256 KB, as in some web servers, about 30 or 50.

## RDLC reports

```csharp
using PdfLib.Rdlc;

// Load once and cache: a report is immutable and can render on several threads.
var functions = new RdlcFunctions().Add("RowColor", args => "White");   // replaces Code.RowColor(...)
RdlcReport report;
using (var rdlc = File.OpenRead("Sales.rdlc"))
    report = RdlcReport.Load(rdlc, "Sales.rdlc", functions);

report.Render(
    output,
    new Dictionary<string, object> { ["Sales"] = dataTable },           // DataTable or IEnumerable
    new Dictionary<string, object?> { ["Period"] = DateTime.Today },
    new RdlcRenderOptions(fonts) { Overflow = RdlcOverflow.ShrinkToFit });
```

Content wider than the page continues on extra pages (`RdlcOverflow.Split`, the default) or is scaled down
(`ShrinkToFit`). Errors are reported as `RdlcException` with the report and element names.

By default a value that cannot be evaluated, or a character no font has, fails the rendering. With
`DataErrors = RdlcDataErrorHandling.Mark` the cell shows `#Error` (a box for the character) and `Render` returns
the warnings: report, element, row and reason, without data values. Problems with the definition, missing data
sets or fields, and unregistered functions always throw.

Supported: 2008/01, 2010/01 and 2016/01 definitions; textboxes (including simple HTML), tablixes with nested
row and column groups (including recursive ones), spans, sorting, filters and repeated headers, rectangles, lines, embedded PNG images,
page headers and footers, and a subset of VB expressions. The custom code block of a report is never compiled
or run.

Not supported: charts, subreports, gauges, maps, external or database images, background images and gradients,
page breaks, multiple columns or sections, vertical text, list paragraphs, and the `ReportItems`,
`Variables` and `User` collections.

## Quick Start

### Create a Simple PDF

```csharp
using PdfLib.Document;
using PdfLib.Page;

var pdf = PdfDocument.Create()
    .SetTitle("Hello World")
    .SetAuthor("Your Name")
    .AddPage(PageSize.A4());

// Add text to the current page
pdf.CurrentPage.AddText("Hello, World!", 100, 700);

// Save to file
pdf.Save("hello.pdf");

// Or get as byte array
byte[] bytes = pdf.Render();
```

### Create Multiple Pages

```csharp
var pdf = PdfDocument.Create()
    .AddPage(PageSize.A4())
    .AddPage(PageSize.Letter())
    .AddPage(PageSize.A4().Landscape());

// Add content to specific pages
pdf[0].AddText("Page 1 - A4 Portrait", 100, 700);
pdf[1].AddText("Page 2 - Letter", 100, 700);
pdf[2].AddText("Page 3 - A4 Landscape", 100, 500);

pdf.Save("multi-page.pdf");
```

### Custom Page Configuration

```csharp
var page = new Page(PageSize.Letter());

// Set rotation
page.SetRotation(90);

// Set crop box (for printing)
page.SetCropBox(PageBox.Create(500, 700, 50, 50));

// Add graphics
page.SetFillColor(0, 0, 1); // Blue
page.DrawRectangle(100, 600, 200, 100, fill: true);

// Add text
page.AddText("Rotated Page", 100, 500, new TextOptions
{
    FontSize = 24,
    ColorR = 1, // Red text
    ColorG = 0,
    ColorB = 0
});

PdfDocument.Create()
    .AddPageObject(page)
    .Save("custom-page.pdf");
```

### Fonts, Images and Links

The standard fonts cover the characters of Windows-1252. For everything else, load a TrueType font: it is embedded
with the characters that are used. Fonts whose license forbids embedding are refused.

```csharp
using PdfLib.Content.Image;
using PdfLib.Content.Text;
using PdfLib.Document;
using PdfLib.Font;
using PdfLib.Page;

var font = FontFactory.FromFile("NotoSans-Regular.ttf");
var page = new Page(PageSize.A4());

page.AddText("Ünïcode: Привет, Ελλάδα", 50, 750, new TextStyle(font, 18))
    .AddText("Times, €", 50, 720, new TextStyle(FontFactory.TimesRoman(), 12))
    .DrawImage(ImageFactory.FromFile("logo.png"), 50, 600, width: 120)
    .AddLink(50, 600, 120, 60, "https://example.com/");

// Graphics has the other drawing operations, here with transparency
page.Graphics.SaveState()
    .SetOpacity(0.5)
    .Rectangle(50, 400, 200, 100)
    .Fill()
    .RestoreState();

new PdfDocument().AddPageObject(page).Save("drawing.pdf");
```

### Page Sizes

```csharp
// ISO A Series
PageSize.A0() through PageSize.A6()

// ISO B Series
PageSize.B0() through PageSize.B6()

// US Sizes
PageSize.Letter()   // 8.5 x 11 in
PageSize.Legal()    // 8.5 x 14 in
PageSize.Tabloid()  // 11 x 17 in

// Custom Sizes
PageSize.FromMillimeters(210, 297);  // A4 in mm
PageSize.FromInches(8.5, 11);        // Letter in inches
PageSize.FromPoints(612, 792);       // Letter in points

// Orientation
PageSize.A4().Landscape();
PageSize.Letter().Portrait();
```

### Sign and Validate

```csharp
using PdfLib.Security;

PdfSigner.FromPfxFile("certificate.pfx", "password")
    .SetReason("Approval")
    .SetFieldPosition(100, 100, 200, 50)
    .Sign("contract.pdf", "signed.pdf");

var results = new SignatureValidator("signed.pdf")
    .AddTrustedRoot(rootCertificate)      // without a root, no signer is trusted
    .ValidateAll();
foreach (var result in results)
    Console.WriteLine($"{result.SignerName}: valid={result.IsValid}, trusted={result.CertificateTrusted}");
```

Check both values, and that the list is not empty. `IsValid` means that the signature is intact and that
nothing was added afterwards but further intact signatures and validation data. `CertificateTrusted` means that
the certificate leads to one of the given roots. `LaterChanges` and `Errors` tell what is wrong.

A further signature can have a visible appearance anywhere on a page, so look at who made each of them. A document
timestamp is in the list as well: `IsTimestamp` is true, and it says nothing about who signed.

Limits: revocation is not checked, and certificates of the operating system are not used. Signatures of encrypted
documents, and of files with damaged cross-reference data, are never valid. A form that was filled after signing
counts as changed, even if a certification allows it. Signing needs an RSA key and does not add timestamps.

### ML-DSA Signatures (Experimental)

ML-DSA is meant to withstand quantum computers. The PDF standard does not define such signatures yet, common PDF viewers
cannot validate them, and the format may change in any release. They are off until `MlDsa.Enable()` is called, which
holds for the whole process.

```csharp
using PdfLib.Security;
using PdfLib.Security.Experimental;

MlDsa.Enable();
var mlDsa = MlDsaCertificate.FromPemFiles("mldsa-cert.pem", "mldsa-key.pem"); // or FromPfxFile()

// An ordinary signature, which viewers validate, with an ML-DSA countersignature.
PdfSigner.FromPfxFile("certificate.pfx", "password").SetCounterSigner(mlDsa).Sign("contract.pdf", "signed.pdf");

var results = new SignatureValidator("signed.pdf")
    .AddTrustedRoot(rootCertificate)
    .AddTrustedRoot(mlDsaRootCertificate)
    .ValidateAll();
var isProtected = results.Count > 0 && results.All(result => result.IsValid && result.PostQuantum?.IsProtected == true);
```

Both certificates need the same subject. Anybody can remove the countersignature and the ordinary signature stays valid,
so check `IsProtected` if you depend on it. It is only true if the ML-DSA certificate leads to a trusted root through
ML-DSA certificates alone. `new PdfSigner(mlDsa)` signs with ML-DSA only; viewers report such a signature as invalid or
unknown. `MlDsa.GeneratePrivateKey()` makes a key for a certificate request. Timestamps with ML-DSA are not accepted.

### Read, Merge and Update

```csharp
using PdfLib.Manipulation;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

var parser = PdfParser.FromFile("input.pdf");
Console.WriteLine($"{parser.GetPageCount()} pages, repaired: {parser.WasRepaired}");

new Merger().AddFile("a.pdf").AddFile("b.pdf", "1-3,7").Save("merged.pdf");

// Append changes and leave the original bytes as they are.
var writer = new IncrementalWriter(File.ReadAllBytes("input.pdf"));
var page = parser.GetPageReference(0)!;
var changed = new PdfDictionary((PdfDictionary)writer.GetObject(page)!).Set("Rotate", PdfNumber.Int(90));
File.WriteAllBytes("rotated.pdf", writer.UpdateObject(page, changed).ToArray());
```

Damaged files are repaired when they are read or rewritten, but not when they are signed or updated. Merging keeps
links, annotations, bookmarks, form fields and layers. A form field whose name is taken already gets a number, such as
`name_2`.

### Extract Text and Tables

```csharp
using PdfLib.Extraction;

var extractor = TextExtractor.FromFile("invoice.pdf"); // A password can be the second argument.
string text = extractor.ExtractText(0);                // Pages start at 0.

foreach (var run in extractor.ExtractPositionedText(0))
    Console.WriteLine($"{run.X}, {run.Y}: {run.Text} ({run.FontName}, {run.FontSize} pt)");

foreach (var block in extractor.ExtractBlocks(0))
{
    if (block is TextTable table)
        Console.WriteLine($"{table.RowCount} rows, first cell: {table.GetCellText(0, 0)}");
    else
        Console.WriteLine(block.GetText());
}
```

The columns of an article are read one after the other, and tables are recognized from the positions of their cells.
`U+FFFD` stands for characters that the document does not identify. Fonts with Chinese, Japanese or Korean character
collections need a ToUnicode map or a Unicode encoding; otherwise a `ParserException` says so. Text in images is not
recognized.

### PDF to DOCX and XLSX

```csharp
using PdfLib.Conversion;

new PdfToDocxConverter().ConvertFileToFile("report.pdf", "report.docx");

var options = new PdfToXlsxOptions { SheetPerPage = true, Pages = new[] { 1, 2 } }; // Pages start at 1 here.
new PdfToXlsxConverter(options).ConvertFileToFile("invoice.pdf", "invoice.xlsx");
```

Only text and tables are converted, not images and drawings. In DOCX files wrapped lines are joined to paragraphs, unless
`PdfToDocxOptions.PreserveLayout` is set. In XLSX files plain numbers become numbers, and everything else stays text, so a
document can not place formulas in the workbook. Both options have a `Password`.

### DOCX, XLSX and PPTX to PDF

```csharp
using PdfLib.Conversion;
using PdfLib.Font;

var converter = new DocxToPdfConverter(new DocxToPdfOptions { MarginLeft = 50, MarginRight = 50 });
converter.RegisterFont("Calibri", FontFactory.FromFile("Carlito-Regular.ttf"), FontFactory.FromFile("Carlito-Bold.ttf"));
converter.ConvertFileToFile("letter.docx", "letter.pdf");
foreach (var warning in converter.Warnings)   // Missing characters and pictures that could not be read
    Console.WriteLine(warning);

new XlsxToPdfConverter(new XlsxToPdfOptions { Sheets = new[] { 1 } }).ConvertFileToFile("data.xlsx", "data.pdf");
new PptxToPdfConverter(new PptxToPdfOptions { SlidesPerPage = 4 }).ConvertFileToFile("slides.pptx", "handout.pdf");
```

`ConvertToDocument` returns a `PdfDocument` that can be changed before it is saved. Without registered fonts all text uses
Helvetica, Times or Courier, which only have the characters of Western European languages.

- DOCX: text, styles, lists, tables, text boxes, JPEG and PNG pictures. Headers, footers, notes and charts are left out. The
  page size and margins are those of the options.
- XLSX: values, dates, times and percentages, but no other formatting. Wide sheets continue on further pages.
- PPTX: text, tables, pictures and simple shapes, with the formats of layouts and masters. Rotation, effects, charts and
  SmartArt are not supported.

Files that exceed the `Limits` of the options (`OfficeLimits`) or have a DTD are refused.

### PDF/A and Attachments

`SetPdfA` writes a document as PDF/A-2b or PDF/A-3b, with XMP metadata and an sRGB output intent. This works for documents
made page by page as well as for the result of the HTML and Office converters:

```csharp
using PdfLib.Archive;
using PdfLib.Content.Text;
using PdfLib.Document;
using PdfLib.Font;

var document = PdfDocument.Create().SetTitle("Invoice 42").SetPdfA(PdfAConformance.PdfA3b).AddPage();
document.GetPage(1).AddText("Invoice 42", 50, 750, new TextStyle(FontFactory.FromFile("Roboto-Regular.ttf"), 20));
document.AttachFile(Attachment.FromFile("invoice.xml", "text/xml", AttachmentRelationship.Alternative));
document.Save("invoice.pdf");
```

Anything that PDF/A does not allow throws a `PdfAException` with the reason. Most often that is a standard font, because
all fonts have to be embedded, or a character that the font does not have. Form fields, CMYK colors and the `Table` class
are not supported in this mode, and existing files are not converted. For the converters,
register the fonts with `RegisterFont` and set `DefaultFontFamily` to one of them. Attachments need PDF/A-3b, or an ordinary PDF.

`AttachmentAdder` in `PdfLib.Manipulation` attaches files to an existing document. When a PDF/A file is changed, its claim
to conform to PDF/A is removed; only `Optimizer` keeps it. To sign such a file, give `PdfSigner` an embedded font with
`SetFont()` or make the signature invisible with `SetFieldPosition(0, 0, 0, 0)`.

### Change, Protect and Open Documents

`Stamper`, `Cropper`, `Rotator`, `PlaceholderReplacer` and `Optimizer` keep everything else in a document, such as
bookmarks, form fields and tags:

```csharp
using PdfLib.Manipulation;
using PdfLib.Parser;
using PdfLib.Security;

new Stamper().LoadContent(File.ReadAllBytes("report.pdf"))
    .AddWatermark("DRAFT")
    .AddPageNumbers()
    .Apply()
    .Save("stamped.pdf");

new Encryptor("report.pdf")
    .SetPasswords("reader", "author")
    .SetPermissions(PdfPermissions.Print)
    .Save("protected.pdf");

var parser = PdfParser.FromFile("protected.pdf", "reader");
File.WriteAllBytes("open.pdf", new Encryptor("protected.pdf", "author").RemoveEncryption());
```

AES-256 is the default. Files with RC4, AES-128 and AES-256 can be read with the user or the owner password. Other tools
refuse encrypted files until the encryption was removed, so that the protection never gets lost unnoticed. Permissions
are only a request to the reader.

Rewriting a document removes the values of its signatures, and `Optimizer` refuses signed files. Watermarks are drawn
behind the content, so a scanned page can hide them. Stamps can use the characters of the standard fonts only.

### Forms

```csharp
using PdfLib.Document;
using PdfLib.Form;

var document = new PdfDocument();
document.AddPage();
document.Form.AddTextField("name").SetPosition(50, 700).SetSize(200, 20);
document.Form.AddCheckbox("agree").SetPosition(50, 660);
document.Save("form.pdf");

new FormFiller(File.ReadAllBytes("form.pdf"))
    .SetFieldValue("name", "Alice")
    .SetFieldValue("agree", true)
    .Save("filled.pdf");

FormFlattener.FromFile("filled.pdf").Save("flat.pdf");
```

Filling and flattening append to the file, so the previous content is still in it. Text with characters that the
standard fonts do not have is left to the reader when a form is filled, and cannot be flattened. Encrypted files, and
files with damaged cross-reference data, are refused.

## Supported Frameworks

`AdvanceDynamic.Pdf` targets .NET Framework 4.8, .NET Standard 2.0, .NET 8 and .NET 10; the layout
engine is in the .NET 8 and .NET 10 builds only. `AdvanceDynamic.Pdf.Rdlc` targets .NET 10.

## Building from Source

Requires the .NET 10 SDK.

```bash
dotnet build
dotnet test -f net10.0
```

## License

MIT License - see LICENSE file for details.

## Contributing

Contributions are welcome. Pull requests need a test for each fix or feature.

## Related Projects

- [pdf-lib (PHP)](https://github.com/advancedynamic/pdf-lib) - The PHP version of this library
