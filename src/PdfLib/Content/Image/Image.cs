using System;
using System.IO;
using System.IO.Compression;
using PdfLib.Parser.Objects;

namespace PdfLib.Content.Image
{
    /// <summary>
    /// Represents an image that can be embedded in a PDF.
    /// </summary>
    public sealed class Image
    {
        /// <summary>
        /// DeviceGray color space.
        /// </summary>
        public const string ColorSpaceGray = "DeviceGray";

        /// <summary>
        /// DeviceRGB color space.
        /// </summary>
        public const string ColorSpaceRgb = "DeviceRGB";

        /// <summary>
        /// DeviceCMYK color space.
        /// </summary>
        public const string ColorSpaceCmyk = "DeviceCMYK";

        /// <summary>
        /// No filter.
        /// </summary>
        public const string FilterNone = "";

        /// <summary>
        /// FlateDecode filter.
        /// </summary>
        public const string FilterFlate = "FlateDecode";

        /// <summary>
        /// DCTDecode filter (JPEG).
        /// </summary>
        public const string FilterDct = "DCTDecode";

        /// <summary>
        /// ASCII85Decode filter.
        /// </summary>
        public const string FilterAscii85 = "ASCII85Decode";

        private readonly int _width;
        private readonly int _height;
        private readonly int _bitsPerComponent;
        private readonly string _colorSpace;
        private readonly byte[] _data;
        private readonly string _filter;
        private byte[] _softMask;
        private int[] _decode;

        private Image(int width, int height, int bitsPerComponent, string colorSpace, byte[] data, string filter = "")
        {
            _width = width;
            _height = height;
            _bitsPerComponent = bitsPerComponent;
            _colorSpace = colorSpace;
            _data = data;
            _filter = filter;
        }

        /// <summary>
        /// Creates an image from raw pixel data.
        /// </summary>
        public static Image FromRawData(byte[] data, int width, int height, string colorSpace = ColorSpaceRgb, int bitsPerComponent = 8)
        {
            return new Image(width, height, bitsPerComponent, colorSpace, data, FilterNone);
        }

        /// <summary>
        /// Creates an image from JPEG data (already compressed).
        /// </summary>
        public static Image FromJpegData(byte[] jpegData)
        {
            var info = ParseJpegHeader(jpegData);

            var image = new Image(
                info.Width,
                info.Height,
                info.BitsPerComponent,
                info.ColorSpace,
                jpegData,
                FilterDct);

            if (info.ColorSpace == ColorSpaceCmyk)
            {
                image._decode = new[] { 1, 0, 1, 0, 1, 0, 1, 0 };
            }

            return image;
        }

        /// <summary>
        /// Creates an image from PNG data.
        /// </summary>
        public static Image FromPngData(byte[] pngData)
        {
            var info = ParsePngHeader(pngData);

            var image = new Image(
                info.Width,
                info.Height,
                info.BitsPerComponent,
                info.ColorSpace,
                info.Data,
                FilterFlate);

            if (info.SoftMask != null)
            {
                image._softMask = info.SoftMask;
            }

            return image;
        }

        /// <summary>
        /// Gets the width.
        /// </summary>
        public int Width => _width;

        /// <summary>
        /// Gets the height.
        /// </summary>
        public int Height => _height;

        /// <summary>
        /// Gets the bits per component.
        /// </summary>
        public int BitsPerComponent => _bitsPerComponent;

        /// <summary>
        /// Gets the color space.
        /// </summary>
        public string ColorSpace => _colorSpace;

        /// <summary>
        /// Gets the image data.
        /// </summary>
        public byte[] Data => _data;

        /// <summary>
        /// Gets the filter.
        /// </summary>
        public string Filter => _filter;

        /// <summary>
        /// Gets whether the image has a soft mask.
        /// </summary>
        public bool HasSoftMask => _softMask != null;

        /// <summary>
        /// Gets the soft mask data.
        /// </summary>
        public byte[] SoftMaskData => _softMask;

        /// <summary>
        /// Gets the aspect ratio (width / height).
        /// </summary>
        public double AspectRatio => (double)_width / _height;

        /// <summary>
        /// Converts to PDF stream object.
        /// </summary>
        public PdfStream ToPdfStream()
        {
            var dict = new PdfDictionary();
            dict.Set("Type", PdfName.Create("XObject"));
            dict.Set("Subtype", PdfName.Create("Image"));
            dict.Set("Width", PdfNumber.FromInt(_width));
            dict.Set("Height", PdfNumber.FromInt(_height));
            dict.Set("BitsPerComponent", PdfNumber.FromInt(_bitsPerComponent));
            dict.Set("ColorSpace", PdfName.Create(_colorSpace));

            var data = _data;
            var filter = _filter;

            if (filter == FilterNone)
            {
                var compressed = Compress(data);
                if (compressed != null)
                {
                    data = compressed;
                    filter = FilterFlate;
                }
            }

            if (!string.IsNullOrEmpty(filter))
            {
                dict.Set("Filter", PdfName.Create(filter));
            }

            if (_decode != null)
            {
                var decodeArray = new PdfArray();
                foreach (var v in _decode)
                {
                    decodeArray.Add(PdfNumber.FromInt(v));
                }
                dict.Set("Decode", decodeArray);
            }

            return new PdfStream(dict, data);
        }

        /// <summary>
        /// Creates soft mask stream.
        /// </summary>
        public PdfStream CreateSoftMaskStream()
        {
            if (_softMask == null)
            {
                return null;
            }

            var dict = new PdfDictionary();
            dict.Set("Type", PdfName.Create("XObject"));
            dict.Set("Subtype", PdfName.Create("Image"));
            dict.Set("Width", PdfNumber.FromInt(_width));
            dict.Set("Height", PdfNumber.FromInt(_height));
            dict.Set("BitsPerComponent", PdfNumber.FromInt(_bitsPerComponent));
            dict.Set("ColorSpace", PdfName.Create("DeviceGray"));
            dict.Set("Filter", PdfName.Create(FilterFlate));

            return new PdfStream(dict, _softMask);
        }

        private static byte[] Compress(byte[] data)
        {
            using (var output = new MemoryStream())
            {
                // Write zlib header
                output.WriteByte(0x78);
                output.WriteByte(0x9C);

                using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true))
                {
                    deflate.Write(data, 0, data.Length);
                }

                // Calculate Adler-32 checksum
                var adler = ComputeAdler32(data);
                output.WriteByte((byte)((adler >> 24) & 0xFF));
                output.WriteByte((byte)((adler >> 16) & 0xFF));
                output.WriteByte((byte)((adler >> 8) & 0xFF));
                output.WriteByte((byte)(adler & 0xFF));

                return output.ToArray();
            }
        }

        private static uint ComputeAdler32(byte[] data)
        {
            uint a = 1, b = 0;
            foreach (var bt in data)
            {
                a = (a + bt) % 65521;
                b = (b + a) % 65521;
            }
            return (b << 16) | a;
        }

        private static JpegInfo ParseJpegHeader(byte[] data)
        {
            if (data.Length < 2 || data[0] != 0xFF || data[1] != 0xD8)
            {
                throw new ArgumentException("Invalid JPEG data");
            }

            var pos = 2;
            var len = data.Length;

            while (pos < len)
            {
                if (data[pos] != 0xFF)
                {
                    throw new ArgumentException("Invalid JPEG marker");
                }

                var marker = data[pos + 1];
                pos += 2;

                // Start of Frame markers
                if ((marker >= 0xC0 && marker <= 0xC3) || (marker >= 0xC5 && marker <= 0xC7) ||
                    (marker >= 0xC9 && marker <= 0xCB) || (marker >= 0xCD && marker <= 0xCF))
                {
                    var bitsPerComponent = data[pos + 2];
                    var height = (data[pos + 3] << 8) | data[pos + 4];
                    var width = (data[pos + 5] << 8) | data[pos + 6];
                    var components = data[pos + 7];

                    string colorSpace;
                    switch (components)
                    {
                        case 1:
                            colorSpace = ColorSpaceGray;
                            break;
                        case 3:
                            colorSpace = ColorSpaceRgb;
                            break;
                        case 4:
                            colorSpace = ColorSpaceCmyk;
                            break;
                        default:
                            throw new ArgumentException($"Unsupported JPEG components: {components}");
                    }

                    return new JpegInfo
                    {
                        Width = width,
                        Height = height,
                        BitsPerComponent = bitsPerComponent,
                        ColorSpace = colorSpace
                    };
                }

                // Skip marker
                if (marker == 0xD8 || marker == 0xD9 || (marker >= 0xD0 && marker <= 0xD7))
                {
                    continue;
                }

                // Read segment length
                var segmentLength = (data[pos] << 8) | data[pos + 1];
                pos += segmentLength;
            }

            throw new ArgumentException("Could not parse JPEG header");
        }

        private static PngInfo ParsePngHeader(byte[] data)
        {
            // Check PNG signature
            if (data.Length < 8 || data[0] != 0x89 || data[1] != 'P' || data[2] != 'N' || data[3] != 'G')
            {
                throw new ArgumentException("Invalid PNG data");
            }

            var pos = 8;
            var len = data.Length;

            var width = 0;
            var height = 0;
            var bitDepth = 0;
            var colorType = 0;
            var interlace = 0;

            using (var idatStream = new MemoryStream())
            {
                byte[] palette = null;
                byte[] transparency = null;

                while (pos < len)
                {
                    var chunkLength = (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3];
                    var chunkType = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);

                    switch (chunkType)
                    {
                        case "IHDR":
                            width = (data[pos + 8] << 24) | (data[pos + 9] << 16) | (data[pos + 10] << 8) | data[pos + 11];
                            height = (data[pos + 12] << 24) | (data[pos + 13] << 16) | (data[pos + 14] << 8) | data[pos + 15];
                            bitDepth = data[pos + 16];
                            colorType = data[pos + 17];
                            interlace = data[pos + 20];
                            break;

                        case "PLTE":
                            palette = new byte[chunkLength];
                            Array.Copy(data, pos + 8, palette, 0, chunkLength);
                            break;

                        case "tRNS":
                            transparency = new byte[chunkLength];
                            Array.Copy(data, pos + 8, transparency, 0, chunkLength);
                            break;

                        case "IDAT":
                            idatStream.Write(data, pos + 8, chunkLength);
                            break;

                        case "IEND":
                            goto endOfChunks;
                    }

                    pos += 12 + chunkLength;
                }

            endOfChunks:

                if (interlace != 0)
                {
                    throw new ArgumentException("Interlaced PNGs are not supported");
                }

                // Decompress image data
                var compressedData = idatStream.ToArray();
                var rawData = Decompress(compressedData);

                // Decode PNG data
                return DecodePngData(rawData, width, height, bitDepth, colorType, palette, transparency);
            }
        }

        private static byte[] Decompress(byte[] data)
        {
            // Skip zlib header (2 bytes)
            using (var input = new MemoryStream(data, 2, data.Length - 2))
            using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                deflate.CopyTo(output);
                return output.ToArray();
            }
        }

        private static PngInfo DecodePngData(byte[] rawData, int width, int height, int bitDepth, int colorType, byte[] palette, byte[] transparency)
        {
            int channels;
            switch (colorType)
            {
                case 0: channels = 1; break; // Grayscale
                case 2: channels = 3; break; // RGB
                case 3: channels = 1; break; // Indexed
                case 4: channels = 2; break; // Grayscale + Alpha
                case 6: channels = 4; break; // RGBA
                default: throw new ArgumentException($"Unsupported PNG color type: {colorType}");
            }

            var bitsPerPixel = channels * bitDepth;
            var bytesPerPixel = (int)Math.Ceiling(bitsPerPixel / 8.0);
            var bytesPerRow = (int)Math.Ceiling(width * bitsPerPixel / 8.0);

            using (var decodedStream = new MemoryStream())
            using (var alphaStream = new MemoryStream())
            {
                var prevRow = new byte[bytesPerRow];
                var pos = 0;

                for (var y = 0; y < height; y++)
                {
                    var filterType = rawData[pos];
                    var row = new byte[bytesPerRow];
                    Array.Copy(rawData, pos + 1, row, 0, bytesPerRow);
                    pos += 1 + bytesPerRow;

                    row = ApplyPngFilter(filterType, row, prevRow, bytesPerPixel);
                    prevRow = row;

                    switch (colorType)
                    {
                        case 0:
                        case 2:
                        case 3:
                            decodedStream.Write(row, 0, row.Length);
                            break;

                        case 4: // Grayscale + Alpha
                            for (var x = 0; x < width; x++)
                            {
                                var offset = x * 2;
                                decodedStream.WriteByte(row[offset]);
                                alphaStream.WriteByte(row[offset + 1]);
                            }
                            break;

                        case 6: // RGBA
                            for (var x = 0; x < width; x++)
                            {
                                var offset = x * 4;
                                decodedStream.Write(row, offset, 3);
                                alphaStream.WriteByte(row[offset + 3]);
                            }
                            break;
                    }
                }

                var decodedData = decodedStream.ToArray();

                // Determine color space
                string colorSpace;
                switch (colorType)
                {
                    case 0:
                    case 4:
                        colorSpace = ColorSpaceGray;
                        break;
                    default:
                        colorSpace = ColorSpaceRgb;
                        break;
                }

                // Expand indexed color
                if (colorType == 3 && palette != null)
                {
                    using (var expandedStream = new MemoryStream())
                    {
                        foreach (var index in decodedData)
                        {
                            var paletteIndex = index * 3;
                            expandedStream.Write(palette, paletteIndex, 3);
                        }
                        decodedData = expandedStream.ToArray();
                    }
                }

                // Compress for PDF
                var compressedData = Compress(decodedData);

                var result = new PngInfo
                {
                    Width = width,
                    Height = height,
                    BitsPerComponent = bitDepth,
                    ColorSpace = colorSpace,
                    Data = compressedData
                };

                if (alphaStream.Length > 0)
                {
                    result.SoftMask = Compress(alphaStream.ToArray());
                }

                return result;
            }
        }

        private static byte[] ApplyPngFilter(int filterType, byte[] row, byte[] prevRow, int bytesPerPixel)
        {
            var len = row.Length;
            var result = new byte[len];

            for (var i = 0; i < len; i++)
            {
                var x = row[i];
                var a = i >= bytesPerPixel ? result[i - bytesPerPixel] : 0;
                var b = prevRow[i];
                var c = i >= bytesPerPixel ? prevRow[i - bytesPerPixel] : 0;

                int value;
                switch (filterType)
                {
                    case 0: value = x; break; // None
                    case 1: value = x + a; break; // Sub
                    case 2: value = x + b; break; // Up
                    case 3: value = x + (a + b) / 2; break; // Average
                    case 4: value = x + PaethPredictor(a, b, c); break; // Paeth
                    default: value = x; break;
                }

                result[i] = (byte)(value & 0xFF);
            }

            return result;
        }

        private static int PaethPredictor(int a, int b, int c)
        {
            var p = a + b - c;
            var pa = Math.Abs(p - a);
            var pb = Math.Abs(p - b);
            var pc = Math.Abs(p - c);

            if (pa <= pb && pa <= pc) return a;
            if (pb <= pc) return b;
            return c;
        }

        private class JpegInfo
        {
            public int Width;
            public int Height;
            public int BitsPerComponent;
            public string ColorSpace;
        }

        private class PngInfo
        {
            public int Width;
            public int Height;
            public int BitsPerComponent;
            public string ColorSpace;
            public byte[] Data;
            public byte[] SoftMask;
        }
    }
}
