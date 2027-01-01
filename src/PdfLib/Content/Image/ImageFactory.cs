using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace PdfLib.Content.Image
{
    /// <summary>
    /// Factory for creating Image objects from various sources.
    /// </summary>
    public static class ImageFactory
    {
        /// <summary>
        /// Loads an image from a file.
        /// </summary>
        public static Image FromFile(string path)
        {
            if (!File.Exists(path))
            {
                throw new ArgumentException($"Image file not found: {path}");
            }

            var data = File.ReadAllBytes(path);
            return FromBytes(data, path);
        }

        /// <summary>
        /// Loads an image from binary data.
        /// </summary>
        public static Image FromBytes(byte[] data, string filename = null)
        {
            var type = DetectImageType(data);

            switch (type)
            {
                case "jpeg":
                    return Image.FromJpegData(data);
                case "png":
                    return Image.FromPngData(data);
                default:
                    throw new ArgumentException(
                        filename != null
                            ? $"Unsupported image format in file: {filename}"
                            : "Unsupported image format");
            }
        }

        /// <summary>
        /// Loads a JPEG image from file.
        /// </summary>
        public static Image Jpeg(string path)
        {
            var data = File.ReadAllBytes(path);
            return Image.FromJpegData(data);
        }

        /// <summary>
        /// Loads a PNG image from file.
        /// </summary>
        public static Image Png(string path)
        {
            var data = File.ReadAllBytes(path);
            return Image.FromPngData(data);
        }

        /// <summary>
        /// Loads an image from a stream.
        /// </summary>
        public static Image FromStream(Stream stream)
        {
            using (var ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                return FromBytes(ms.ToArray());
            }
        }

        /// <summary>
        /// Loads an image from a URL asynchronously.
        /// </summary>
        public static async Task<Image> FromUrlAsync(string url)
        {
            using (var client = new HttpClient())
            {
                client.Timeout = TimeSpan.FromSeconds(30);
                var data = await client.GetByteArrayAsync(url).ConfigureAwait(false);
                return FromBytes(data, url);
            }
        }

        /// <summary>
        /// Creates a placeholder image (solid color).
        /// </summary>
        public static Image Placeholder(int width, int height, byte red = 200, byte green = 200, byte blue = 200)
        {
            Image.CheckDimensions(width, height);
            var data = new byte[width * height * 3];
            for (var i = 0; i < data.Length; i += 3)
            {
                data[i] = red;
                data[i + 1] = green;
                data[i + 2] = blue;
            }

            return Image.FromRawData(data, width, height, Image.ColorSpaceRgb, 8);
        }

        /// <summary>
        /// Detects image type from binary data.
        /// </summary>
        public static string DetectImageType(byte[] data)
        {
            if (data.Length < 8)
            {
                return "unknown";
            }

            // JPEG: FF D8 FF
            if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            {
                return "jpeg";
            }

            // PNG: 89 50 4E 47 0D 0A 1A 0A
            if (data[0] == 0x89 && data[1] == 'P' && data[2] == 'N' && data[3] == 'G' &&
                data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
            {
                return "png";
            }

            // GIF: GIF87a or GIF89a
            if (data[0] == 'G' && data[1] == 'I' && data[2] == 'F' &&
                (data[3] == '8' && (data[4] == '7' || data[4] == '9') && data[5] == 'a'))
            {
                return "gif";
            }

            // BMP: BM
            if (data[0] == 'B' && data[1] == 'M')
            {
                return "bmp";
            }

            // TIFF
            if ((data[0] == 'I' && data[1] == 'I' && data[2] == 0x2A && data[3] == 0x00) ||
                (data[0] == 'M' && data[1] == 'M' && data[2] == 0x00 && data[3] == 0x2A))
            {
                return "tiff";
            }

            // WebP: RIFF....WEBP
            if (data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' &&
                data.Length >= 12 && data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P')
            {
                return "webp";
            }

            return "unknown";
        }

        /// <summary>
        /// Checks if a file is a supported image format.
        /// </summary>
        public static bool IsSupported(string path)
        {
            if (!File.Exists(path))
            {
                return false;
            }

            var data = new byte[16];
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            {
                fs.Read(data, 0, 16);
            }

            var type = DetectImageType(data);
            return type == "jpeg" || type == "png";
        }

        /// <summary>
        /// Gets supported image formats.
        /// </summary>
        public static string[] GetSupportedFormats()
        {
            return new[] { "jpeg", "jpg", "png" };
        }
    }
}
