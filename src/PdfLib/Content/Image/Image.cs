using System;
using System.IO;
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

        private const int MaxDimension = 65535;
        private const long MaxPixels = 100_000_000;

        private readonly int _width;
        private readonly int _height;
        private readonly int _bitsPerComponent;
        private readonly string _colorSpace;
        private readonly byte[] _data;
        private readonly string _filter;
        private byte[] _softMask;
        private int _softMaskBits = 8;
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
        /// Creates an image from raw pixel data. Each row starts at a full byte.
        /// </summary>
        /// <exception cref="ArgumentException">The amount of data does not match the dimensions.</exception>
        public static Image FromRawData(byte[] data, int width, int height, string colorSpace = ColorSpaceRgb, int bitsPerComponent = 8)
        {
            CheckDimensions(width, height);
            var components = colorSpace == ColorSpaceGray ? 1 : colorSpace == ColorSpaceRgb ? 3 : colorSpace == ColorSpaceCmyk ? 4
                : throw new ArgumentException($"Unsupported color space: {colorSpace}");
            if (Array.IndexOf(new[] { 1, 2, 4, 8, 16 }, bitsPerComponent) < 0)
            {
                throw new ArgumentException($"Unsupported bits per component: {bitsPerComponent}");
            }

            var expected = ((long)width * components * bitsPerComponent + 7) / 8 * height;
            if (data.Length != expected)
            {
                throw new ArgumentException($"Image data has {data.Length} bytes, but its dimensions require {expected}");
            }

            return new Image(width, height, bitsPerComponent, colorSpace, data, FilterNone);
        }

        /// <summary>
        /// Creates an image from JPEG data (already compressed).
        /// </summary>
        /// <exception cref="ArgumentException">The header is damaged or PDF does not support this kind of JPEG.</exception>
        public static Image FromJpegData(byte[] jpegData)
        {
            var (width, height, colorSpace, isAdobe) = ParseJpegHeader(jpegData);
            var image = new Image(width, height, 8, colorSpace, jpegData, FilterDct);

            // Adobe applications store CMYK values inverted
            if (colorSpace == ColorSpaceCmyk && isAdobe)
            {
                image._decode = new[] { 1, 0, 1, 0, 1, 0, 1, 0 };
            }

            return image;
        }

        /// <summary>
        /// Creates an image from PNG data. Palettes are resolved to RGB, transparency becomes a soft mask.
        /// </summary>
        /// <exception cref="ArgumentException">The data is damaged or interlaced.</exception>
        public static Image FromPngData(byte[] pngData)
        {
            var decoder = new PngDecoder(pngData);
            var (colors, alpha) = decoder.Decode();

            return new Image(decoder.Width, decoder.Height, decoder.BitsPerComponent, decoder.ColorSpace, colors, FilterFlate)
            {
                _softMask = alpha,
                _softMaskBits = decoder.AlphaBits,
            };
        }

        /// <summary>
        /// Rejects dimensions that are empty or not reasonable to process.
        /// </summary>
        internal static void CheckDimensions(long width, long height)
        {
            if (width < 1 || height < 1)
            {
                throw new ArgumentException($"Invalid image dimensions: {width} x {height}");
            }
            if (width > MaxDimension || height > MaxDimension || width * height > MaxPixels)
            {
                throw new ArgumentException($"Image is too large: {width} x {height}");
            }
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
                data = Writer.StreamWriter.FlateEncode(data);
                filter = FilterFlate;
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

            return new PdfStream(dict, data, true);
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
            dict.Set("BitsPerComponent", PdfNumber.FromInt(_softMaskBits));
            dict.Set("ColorSpace", PdfName.Create("DeviceGray"));
            dict.Set("Filter", PdfName.Create(FilterFlate));

            return new PdfStream(dict, _softMask, true);
        }

        private static (int Width, int Height, string ColorSpace, bool IsAdobe) ParseJpegHeader(byte[] data)
        {
            if (data.Length < 2 || data[0] != 0xFF || data[1] != 0xD8)
            {
                throw new ArgumentException("Invalid JPEG data");
            }

            var position = 2;
            var isAdobe = false;
            while (position + 4 <= data.Length)
            {
                if (data[position] != 0xFF)
                {
                    throw new ArgumentException("Invalid JPEG marker");
                }
                // Markers may be preceded by any number of fill bytes
                if (data[position + 1] == 0xFF)
                {
                    position++;
                    continue;
                }

                var marker = data[position + 1];
                position += 2;
                if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD8))
                {
                    continue;
                }
                if (marker == 0xD9 || marker == 0xDA)
                {
                    break; // End of image or start of pixel data
                }

                var length = (data[position] << 8) | data[position + 1];
                if (length < 2 || length > data.Length - position)
                {
                    throw new ArgumentException("JPEG segment exceeds the data");
                }
                var start = position + 2;
                var size = length - 2;
                position += length;

                if (marker == 0xEE && size >= 5 && System.Text.Encoding.ASCII.GetString(data, start, 5) == "Adobe")
                {
                    isAdobe = true;
                }

                // Start of frame (0xC4, 0xC8 and 0xCC have other meanings)
                if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                {
                    var (width, height, colorSpace) = ParseJpegFrame(marker, data, start, size);
                    return (width, height, colorSpace, isAdobe);
                }
            }

            throw new ArgumentException("Could not parse JPEG header");
        }

        private static (int Width, int Height, string ColorSpace) ParseJpegFrame(int marker, byte[] data, int start, int size)
        {
            if (marker > 0xC2)
            {
                throw new ArgumentException("Lossless and arithmetic JPEG data is not supported");
            }
            if (size < 6 || size < 6 + 3 * data[start + 5])
            {
                throw new ArgumentException("JPEG frame header is truncated");
            }
            if (data[start] != 8)
            {
                throw new ArgumentException($"Unsupported JPEG precision: {data[start]} bits");
            }

            var height = (data[start + 1] << 8) | data[start + 2];
            var width = (data[start + 3] << 8) | data[start + 4];
            CheckDimensions(width, height);

            switch (data[start + 5])
            {
                case 1: return (width, height, ColorSpaceGray);
                case 3: return (width, height, ColorSpaceRgb);
                case 4: return (width, height, ColorSpaceCmyk);
                default: throw new ArgumentException($"Unsupported JPEG components: {data[start + 5]}");
            }
        }
    }
}
