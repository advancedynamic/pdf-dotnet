using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PdfLib.Layout
{
    /// <summary>
    /// A PNG decoded to 8 bit colour samples and an optional alpha channel.
    /// Immutable, so one instance can be reused by several documents.
    /// </summary>
    public sealed class PngImage
    {
        private const int MaxPixels = 40_000_000;

        /// <summary>Width in pixels.</summary>
        public int Width { get; private set; }

        /// <summary>Height in pixels.</summary>
        public int Height { get; private set; }

        internal int Components { get; private set; }
        internal byte[] Samples { get; private set; } = new byte[0];
        internal byte[]? Alpha { get; private set; }

        private PngImage()
        {
        }

        /// <summary>Decodes a PNG file.</summary>
        public static PngImage Load(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.Length < 33 || data[0] != 0x89 || data[1] != 'P' || data[2] != 'N' || data[3] != 'G')
                throw new InvalidDataException("Not a PNG image.");

            int width = 0, height = 0, depth = 0, type = 0, interlace = 0;
            byte[]? palette = null, transparency = null;
            var idat = new MemoryStream();
            for (int p = 8; p + 8 <= data.Length;)
            {
                int length = Read32(data, p);
                string chunk = Encoding.ASCII.GetString(data, p + 4, 4);
                if (length < 0 || length > data.Length - p - 12) throw new InvalidDataException("PNG is truncated.");
                int body = p + 8;
                if (chunk == "IHDR")
                {
                    width = Read32(data, body);
                    height = Read32(data, body + 4);
                    depth = data[body + 8];
                    type = data[body + 9];
                    interlace = data[body + 12];
                }
                else if (chunk == "PLTE") palette = Slice(data, body, length);
                else if (chunk == "tRNS") transparency = Slice(data, body, length);
                else if (chunk == "IDAT") idat.Write(data, body, length);
                else if (chunk == "IEND") break;
                p = body + length + 4;
            }

            if (width <= 0 || height <= 0 || (long)width * height > MaxPixels)
                throw new InvalidDataException("PNG dimensions are missing or too large.");
            if (interlace != 0) throw new NotSupportedException("Interlaced PNG is not supported.");
            int channels = type == 0 || type == 3 ? 1 : type == 2 ? 3 : type == 4 ? 2 : type == 6 ? 4 : 0;
            if (channels == 0 || (depth != 1 && depth != 2 && depth != 4 && depth != 8 && depth != 16))
                throw new InvalidDataException("Unsupported PNG colour type or bit depth.");
            if (type == 3 && palette == null) throw new InvalidDataException("PNG palette is missing.");

            int bitsPerPixel = channels * depth;
            int stride = (width * bitsPerPixel + 7) / 8;
            int bpp = Math.Max(1, bitsPerPixel / 8);
            var raw = Unfilter(Inflate(idat.ToArray(), (stride + 1) * height), stride, height, bpp);

            int colors = type == 2 || type == 6 || type == 3 ? 3 : 1;
            bool hasAlpha = type == 4 || type == 6 || transparency != null;
            var samples = new byte[width * height * colors];
            var alpha = hasAlpha ? new byte[width * height] : null;
            var value = new int[4];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    for (int c = 0; c < channels; c++)
                    {
                        int i = x * channels + c;
                        if (depth == 8) value[c] = raw[y * stride + i];
                        else if (depth == 16) value[c] = (raw[y * stride + i * 2] << 8) | raw[y * stride + i * 2 + 1];
                        else value[c] = (raw[y * stride + i * depth / 8] >> (8 - depth - i * depth % 8)) & ((1 << depth) - 1);
                    }

                    int pixel = y * width + x, a = 255;
                    if (type == 3)
                    {
                        int entry = value[0] * 3;
                        if (entry + 2 >= palette!.Length) throw new InvalidDataException("PNG palette index out of range.");
                        Array.Copy(palette, entry, samples, pixel * 3, 3);
                        if (transparency != null && value[0] < transparency.Length) a = transparency[value[0]];
                    }
                    else
                    {
                        for (int c = 0; c < colors; c++)
                            samples[pixel * colors + c] = To8(value[c], depth);
                        if (type == 4) a = To8(value[1], depth);
                        else if (type == 6) a = To8(value[3], depth);
                        else if (transparency != null)
                        {
                            bool match = true;
                            for (int c = 0; c < colors; c++)
                                match &= value[c] == ((transparency[c * 2] << 8) | transparency[c * 2 + 1]);
                            a = match ? 0 : 255;
                        }
                    }

                    if (alpha != null) alpha[pixel] = (byte)a;
                }
            }

            return new PngImage { Width = width, Height = height, Components = colors, Samples = samples, Alpha = alpha };
        }

        private static byte To8(int v, int depth) =>
            depth == 16 ? (byte)(v >> 8) : depth == 8 ? (byte)v : (byte)(v * 255 / ((1 << depth) - 1));

        private static int Read32(byte[] d, int p) => (d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3];

        private static byte[] Slice(byte[] d, int offset, int length)
        {
            var copy = new byte[length];
            Array.Copy(d, offset, copy, 0, length);
            return copy;
        }

        private static byte[] Inflate(byte[] zlib, int expected)
        {
            var output = new byte[expected];
            int total = 0;
            using (var input = new MemoryStream(zlib, 2, Math.Max(0, zlib.Length - 2)))
            using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
            {
                int read;
                while (total < expected && (read = deflate.Read(output, total, expected - total)) > 0)
                    total += read;
            }

            if (total != expected) throw new InvalidDataException("PNG pixel data is truncated.");
            return output;
        }

        private static byte[] Unfilter(byte[] data, int stride, int height, int bpp)
        {
            var result = new byte[stride * height];
            for (int y = 0; y < height; y++)
            {
                int filter = data[y * (stride + 1)];
                for (int x = 0; x < stride; x++)
                {
                    int a = x >= bpp ? result[y * stride + x - bpp] : 0;
                    int b = y > 0 ? result[(y - 1) * stride + x] : 0;
                    int c = x >= bpp && y > 0 ? result[(y - 1) * stride + x - bpp] : 0;
                    int predictor;
                    switch (filter)
                    {
                        case 0: predictor = 0; break;
                        case 1: predictor = a; break;
                        case 2: predictor = b; break;
                        case 3: predictor = (a + b) / 2; break;
                        case 4:
                            int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                            predictor = pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
                            break;
                        default: throw new InvalidDataException("Unknown PNG filter.");
                    }

                    result[y * stride + x] = (byte)(data[y * (stride + 1) + 1 + x] + predictor);
                }
            }

            return result;
        }
    }
}
