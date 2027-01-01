#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace PdfLib.Content.Image
{
    /// <summary>
    /// Converts PNG files to the sample layout of PDF images.
    /// </summary>
    /// <remarks>
    /// The file is untrusted. Pixel data is decompressed, converted and compressed again row by row, so memory use
    /// does not depend on the size of the image, and data beyond the declared dimensions is rejected.
    /// </remarks>
    internal sealed class PngDecoder
    {
        private const int Gray = 0;
        private const int Rgb = 2;
        private const int Indexed = 3;
        private const int GrayAlpha = 4;
        private const int RgbAlpha = 6;

        /// <summary>Bounds the decoding time: a small file can expand a thousandfold.</summary>
        private const long MaxDecodedSize = 128 * 1024 * 1024;

        private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        private readonly byte[] _data;
        private readonly MemoryStream _compressed = new MemoryStream();
        private byte[] _palette = Array.Empty<byte>();
        private byte[] _transparency = Array.Empty<byte>();
        private int _bitDepth;
        private int _colorType;

        /// <exception cref="ArgumentException">The file is damaged or not supported.</exception>
        public PngDecoder(byte[] data)
        {
            _data = data;
            ReadChunks();
        }

        public int Width { get; private set; }

        public int Height { get; private set; }

        public string ColorSpace =>
            _colorType == Gray || _colorType == GrayAlpha ? Image.ColorSpaceGray : Image.ColorSpaceRgb;

        /// <summary>Gets the bits per component of the colors.</summary>
        public int BitsPerComponent => _colorType == Indexed ? 8 : _bitDepth;

        /// <summary>Gets the bits per component of the alpha samples.</summary>
        public int AlphaBits => HasAlphaChannel ? _bitDepth : 8;

        private bool HasAlphaChannel => _colorType == GrayAlpha || _colorType == RgbAlpha;

        private int Channels =>
            _colorType == Rgb ? 3 : _colorType == GrayAlpha ? 2 : _colorType == RgbAlpha ? 4 : 1;

        private int BitsPerPixel => Channels * _bitDepth;

        private long RowSize => ((long)Width * BitsPerPixel + 7) / 8;

        /// <summary>Gets the samples, each part compressed for the FlateDecode filter.</summary>
        /// <exception cref="ArgumentException">The pixel data is damaged.</exception>
        public (byte[] Colors, byte[]? Alpha) Decode()
        {
            var pixelSize = Math.Max(1, BitsPerPixel >> 3);
            var hasAlpha = HasAlphaChannel || _transparency.Length > 0;
            var previous = new byte[RowSize];
            var row = new byte[RowSize];

            using (var colors = new ZlibWriter())
            using (var alpha = new ZlibWriter())
            using (var source = OpenPixels())
            {
                for (var y = 0; y < Height; y++)
                {
                    var filter = ReadPixels(source, row);
                    RemoveFilter(filter, row, previous, pixelSize);
                    SplitRow(row, colors, hasAlpha ? alpha : null);
                    (row, previous) = (previous, row);
                }
                if (Read(source, new byte[1], 0, 1) > 0)
                    throw new ArgumentException("PNG data has more pixels than declared");

                return (colors.Finish(), hasAlpha ? alpha.Finish() : null);
            }
        }

        private void ReadChunks()
        {
            if (_data.Length < Signature.Length || !Signature.SequenceEqual(_data.Take(Signature.Length)))
                throw new ArgumentException("Invalid PNG data");

            long position = Signature.Length;
            string type;
            var isFirst = true;
            do
            {
                if (_data.Length - position < 12)
                    throw new ArgumentException("PNG data is truncated");
                var size = ReadInteger(_data, (int)position);
                type = System.Text.Encoding.ASCII.GetString(_data, (int)position + 4, 4);
                if (size > _data.Length - position - 12)
                    throw new ArgumentException("PNG data is truncated");
                var start = (int)position + 8;
                position += 12 + size;

                if (isFirst != (type == "IHDR"))
                    throw new ArgumentException("PNG data must start with one header");
                isFirst = false;

                switch (type)
                {
                    case "IHDR":
                        ReadHeader(Slice(start, (int)size));
                        break;
                    case "PLTE":
                        if (size == 0 || size % 3 != 0 || size > 768)
                            throw new ArgumentException("PNG data has an invalid palette");
                        _palette = Slice(start, (int)size);
                        break;
                    case "tRNS":
                        _transparency = Slice(start, (int)size);
                        break;
                    case "IDAT":
                        _compressed.Write(_data, start, (int)size);
                        break;
                    case "IEND":
                        break;
                    default:
                        // An upper case first letter marks chunks that must be understood.
                        if ((_data[start - 4] & 0x20) == 0)
                            throw new ArgumentException("PNG data has an unknown critical chunk");
                        break;
                }
            }
            while (type != "IEND");

            CheckPaletteAndTransparency();
        }

        private void ReadHeader(byte[] header)
        {
            if (header.Length != 13)
                throw new ArgumentException("PNG data has an invalid header");

            var width = ReadInteger(header, 0);
            var height = ReadInteger(header, 4);
            _bitDepth = header[8];
            _colorType = header[9];

            int[] depths;
            switch (_colorType)
            {
                case Gray: depths = new[] { 1, 2, 4, 8, 16 }; break;
                case Indexed: depths = new[] { 1, 2, 4, 8 }; break;
                case Rgb:
                case GrayAlpha:
                case RgbAlpha: depths = new[] { 8, 16 }; break;
                default: throw new ArgumentException($"Unsupported PNG color type: {_colorType}");
            }
            if (!depths.Contains(_bitDepth))
                throw new ArgumentException($"Unsupported PNG bit depth: {_bitDepth}");
            if (header[10] != 0 || header[11] != 0)
                throw new ArgumentException("Unsupported PNG compression or filter method");
            if (header[12] != 0)
                throw new ArgumentException("Interlaced PNGs are not supported");

            Image.CheckDimensions(width, height);
            Width = (int)width;
            Height = (int)height;
            if (RowSize * Height > MaxDecodedSize)
                throw new ArgumentException($"PNG image is too large: {width} x {height}");
        }

        private void CheckPaletteAndTransparency()
        {
            if (_compressed.Length < 2)
                throw new ArgumentException("PNG data has no pixels");
            if (_colorType == Indexed && _palette.Length == 0)
                throw new ArgumentException("PNG data has no palette");

            var isValid = _colorType == Gray ? _transparency.Length == 2
                : _colorType == Rgb ? _transparency.Length == 6
                : _colorType == Indexed && _transparency.Length <= _palette.Length / 3;
            if (_transparency.Length > 0 && !isValid)
                throw new ArgumentException("PNG data has invalid transparency");
        }

        private DeflateStream OpenPixels()
        {
            var header = _compressed.GetBuffer();
            if ((header[0] & 0x0F) != 8 || ((header[0] << 8) | header[1]) % 31 != 0 || (header[1] & 0x20) != 0)
                throw new ArgumentException("Could not decompress PNG data");
            _compressed.Position = 2;
            return new DeflateStream(_compressed, CompressionMode.Decompress);
        }

        /// <summary>Reads a row and returns its filter type.</summary>
        private static int ReadPixels(Stream source, byte[] row)
        {
            var filter = new byte[1];
            if (Read(source, filter, 0, 1) < 1 || Read(source, row, 0, row.Length) < row.Length)
                throw new ArgumentException("PNG data has fewer pixels than declared");
            return filter[0];
        }

        private static int Read(Stream source, byte[] buffer, int offset, int count)
        {
            var total = 0;
            try
            {
                while (total < count)
                {
                    var read = source.Read(buffer, offset + total, count - total);
                    if (read == 0)
                        break;
                    total += read;
                }
            }
            catch (InvalidDataException error)
            {
                throw new ArgumentException("Could not decompress PNG data", error);
            }

            return total;
        }

        /// <summary>Undoes the filter of a row in place.</summary>
        private static void RemoveFilter(int type, byte[] row, byte[] previous, int pixelSize)
        {
            switch (type)
            {
                case 0: // None
                    break;
                case 1: // Sub
                    for (var i = pixelSize; i < row.Length; i++)
                        row[i] += row[i - pixelSize];
                    break;
                case 2: // Up
                    for (var i = 0; i < row.Length; i++)
                        row[i] += previous[i];
                    break;
                case 3: // Average
                    for (var i = 0; i < row.Length; i++)
                        row[i] += (byte)(((i >= pixelSize ? row[i - pixelSize] : 0) + previous[i]) >> 1);
                    break;
                case 4: // Paeth
                    for (var i = 0; i < row.Length; i++)
                    {
                        int left = i >= pixelSize ? row[i - pixelSize] : 0;
                        int up = previous[i];
                        int upLeft = i >= pixelSize ? previous[i - pixelSize] : 0;
                        var toLeft = Math.Abs(up - upLeft);
                        var toUp = Math.Abs(left - upLeft);
                        var toUpLeft = Math.Abs(left + up - 2 * upLeft);
                        row[i] += (byte)(toLeft <= toUp && toLeft <= toUpLeft ? left : toUp <= toUpLeft ? up : upLeft);
                    }
                    break;
                default:
                    throw new ArgumentException($"PNG data has an unknown filter type: {type}");
            }
        }

        /// <summary>Separates a row into color samples and alpha samples.</summary>
        private void SplitRow(byte[] row, ZlibWriter colors, ZlibWriter? alpha)
        {
            if (_colorType == Indexed)
            {
                var resolved = new byte[Width * 3];
                var opacity = new byte[Width];
                for (var x = 0; x < Width; x++)
                {
                    var index = GetSample(row, x);
                    // Viewers show indexes outside the palette as black.
                    if (index * 3 < _palette.Length)
                        Array.Copy(_palette, index * 3, resolved, x * 3, 3);
                    opacity[x] = index < _transparency.Length ? _transparency[index] : (byte)0xFF;
                }
                colors.Write(resolved, 0, resolved.Length);
                alpha?.Write(opacity, 0, opacity.Length);
                return;
            }

            if (HasAlphaChannel)
            {
                var sampleSize = _bitDepth >> 3;
                var colorSize = (Channels - 1) * sampleSize;
                var rowColors = new byte[Width * colorSize];
                var rowAlpha = new byte[Width * sampleSize];
                for (int x = 0, position = 0; x < Width; x++)
                {
                    for (var i = 0; i < colorSize; i++)
                        rowColors[x * colorSize + i] = row[position++];
                    for (var i = 0; i < sampleSize; i++)
                        rowAlpha[x * sampleSize + i] = row[position++];
                }
                colors.Write(rowColors, 0, rowColors.Length);
                alpha?.Write(rowAlpha, 0, rowAlpha.Length);
                return;
            }

            colors.Write(row, 0, row.Length);
            if (alpha != null)
            {
                var opacity = MatchTransparentColor(row);
                alpha.Write(opacity, 0, opacity.Length);
            }
        }

        /// <summary>Creates alpha samples for a row with a single transparent color.</summary>
        private byte[] MatchTransparentColor(byte[] row)
        {
            var alpha = new byte[Width];
            if (_bitDepth < 8)
            {
                var transparent = (_transparency[0] << 8) | _transparency[1];
                for (var x = 0; x < Width; x++)
                    alpha[x] = GetSample(row, x) == transparent ? (byte)0 : (byte)0xFF;
                return alpha;
            }

            var color = _bitDepth == 16 ? _transparency : _transparency.Where((_, index) => index % 2 == 1).ToArray();
            for (var x = 0; x < Width; x++)
            {
                var isEqual = true;
                for (var i = 0; i < color.Length; i++)
                    isEqual &= row[x * color.Length + i] == color[i];
                alpha[x] = isEqual ? (byte)0 : (byte)0xFF;
            }

            return alpha;
        }

        /// <summary>Gets a sample of a row with one channel of up to 8 bits.</summary>
        private int GetSample(byte[] row, int x)
        {
            var perByte = 8 / _bitDepth;
            return (row[x / perByte] >> (8 - _bitDepth * (x % perByte + 1))) & ((1 << _bitDepth) - 1);
        }

        private byte[] Slice(int start, int length)
        {
            var result = new byte[length];
            Array.Copy(_data, start, result, 0, length);
            return result;
        }

        private static long ReadInteger(byte[] data, int offset) =>
            ((long)data[offset] << 24) | ((long)data[offset + 1] << 16) | ((long)data[offset + 2] << 8) | data[offset + 3];

        /// <summary>Compresses data in the format of the FlateDecode filter.</summary>
        private sealed class ZlibWriter : IDisposable
        {
            private readonly MemoryStream _output = new MemoryStream();
            private readonly DeflateStream _deflate;
            private uint _low = 1;
            private uint _high;

            public ZlibWriter()
            {
                _output.WriteByte(0x78);
                _output.WriteByte(0x9C);
                _deflate = new DeflateStream(_output, CompressionLevel.Optimal, true);
            }

            public void Write(byte[] data, int offset, int count)
            {
                _deflate.Write(data, offset, count);
                for (var i = offset; i < offset + count; i++)
                {
                    _low = (_low + data[i]) % 65521;
                    _high = (_high + _low) % 65521;
                }
            }

            public byte[] Finish()
            {
                _deflate.Dispose();
                var checksum = (_high << 16) | _low;
                for (var shift = 24; shift >= 0; shift -= 8)
                    _output.WriteByte((byte)(checksum >> shift));
                return _output.ToArray();
            }

            public void Dispose() => _deflate.Dispose();
        }
    }
}
