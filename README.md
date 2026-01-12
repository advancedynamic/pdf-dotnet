# PdfLib for .NET

A comprehensive PDF library for .NET supporting generation, parsing, and manipulation.

## Support

Please consider supporting this project by making a donation via PayPal: https://paypal.me/abahido

## Features

- **PDF Generation** - Create PDFs from scratch with text, graphics, and images
- **Page Management** - Multiple page sizes, rotation, and page boxes
- **Cross-Platform** - Works on Windows, macOS, and Linux
- **Multi-Target** - Supports .NET Framework 4.5+, .NET Standard 2.0, and .NET 8.0

## Installation

```bash
# Via .NET CLI
dotnet add package PdfLib

# Via Package Manager
Install-Package PdfLib
```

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

var pdf = PdfDocument.Create()
    .AddPageObject(page)
    .Save("custom-page.pdf");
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

## Supported Frameworks

| Framework | Version |
|-----------|---------|
| .NET Framework | 4.5, 4.8 |
| .NET Standard | 2.0 |
| .NET | 6.0, 7.0, 8.0 |

## Building from Source

### Prerequisites

- .NET SDK 8.0 or later
- For .NET Framework targets: Windows with .NET Framework SDK

### Build

```bash
# Restore and build
dotnet restore
dotnet build

# Run tests
dotnet test

# Create NuGet package
dotnet pack -c Release
```

## Roadmap

- [x] Core PDF structure and writing
- [x] Page sizes and boxes
- [x] Basic text rendering
- [x] Graphics primitives
- [ ] PDF parsing
- [ ] Font embedding
- [ ] Image support (JPEG, PNG)
- [ ] Form fields
- [ ] Digital signatures
- [ ] PDF/A compliance

## License

MIT License - see LICENSE file for details.

## Contributing

Contributions are welcome! Please read our contributing guidelines before submitting pull requests.

## Related Projects

- [pdf-lib (PHP)](../pdf-lib) - The PHP version of this library
