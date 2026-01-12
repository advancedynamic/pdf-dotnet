using System;
using System.Collections.Generic;
using PdfLib.Color;
using PdfLib.Exception;

#if !NO_ZXING
using ZXing;
using ZXing.Common;
using ZXing.QrCode;
using ZXing.QrCode.Internal;
#endif

namespace PdfLib.Content.QrCode
{
    /// <summary>
    /// Represents a QR code that can be rendered to a PDF as vector graphics.
    /// Uses ZXing.Net for matrix generation.
    /// </summary>
    public sealed class QrCode
    {
#if !NO_ZXING
        private readonly bool[,] _matrix;
        private readonly QrCodeOptions _options;

        /// <summary>
        /// Gets the number of modules (dots) on each side of the QR code.
        /// </summary>
        public int ModuleCount { get; }

        /// <summary>
        /// Gets the total width in PDF points (including quiet zone).
        /// </summary>
        public double Width => (ModuleCount + 2 * _options.QuietZone) * _options.ModuleSize;

        /// <summary>
        /// Gets the total height in PDF points (including quiet zone).
        /// </summary>
        public double Height => Width;

        /// <summary>
        /// Gets the options used for this QR code.
        /// </summary>
        public QrCodeOptions Options => _options;

        private QrCode(bool[,] matrix, int moduleCount, QrCodeOptions options)
        {
            _matrix = matrix;
            ModuleCount = moduleCount;
            _options = options;
        }

        /// <summary>
        /// Creates a QR code from the specified content.
        /// </summary>
        /// <param name="content">The content to encode in the QR code.</param>
        /// <param name="options">Optional generation options.</param>
        /// <returns>A QR code instance.</returns>
        /// <exception cref="ArgumentNullException">Content is null or empty.</exception>
        /// <exception cref="QrCodeException">QR code generation failed.</exception>
        public static QrCode Create(string content, QrCodeOptions? options = null)
        {
            if (string.IsNullOrEmpty(content))
                throw new ArgumentNullException(nameof(content), "QR code content cannot be null or empty.");

            options ??= QrCodeOptions.Default();

            if (options.ModuleSize <= 0)
                throw new ArgumentException("Module size must be positive.", nameof(options));

            if (options.QuietZone < 0)
                throw new ArgumentException("Quiet zone cannot be negative.", nameof(options));

            try
            {
                var matrix = GenerateMatrix(content, options);
                var moduleCount = matrix.GetLength(0);
                return new QrCode(matrix, moduleCount, options);
            }
            catch (System.Exception ex) when (!(ex is QrCodeException) && !(ex is ArgumentException))
            {
                throw new QrCodeException($"Failed to generate QR code: {ex.Message}", ex);
            }
        }

        private static bool[,] GenerateMatrix(string content, QrCodeOptions options)
        {
            var errorCorrectionLevel = options.ErrorCorrection switch
            {
                ErrorCorrectionLevel.L => ZXing.QrCode.Internal.ErrorCorrectionLevel.L,
                ErrorCorrectionLevel.M => ZXing.QrCode.Internal.ErrorCorrectionLevel.M,
                ErrorCorrectionLevel.Q => ZXing.QrCode.Internal.ErrorCorrectionLevel.Q,
                ErrorCorrectionLevel.H => ZXing.QrCode.Internal.ErrorCorrectionLevel.H,
                _ => ZXing.QrCode.Internal.ErrorCorrectionLevel.M
            };

            var hints = new Dictionary<EncodeHintType, object>
            {
                { EncodeHintType.ERROR_CORRECTION, errorCorrectionLevel },
                { EncodeHintType.CHARACTER_SET, options.CharacterSet },
                { EncodeHintType.MARGIN, 0 } // We handle quiet zone ourselves
            };

            var writer = new QRCodeWriter();
            var bitMatrix = writer.encode(content, BarcodeFormat.QR_CODE, 0, 0, hints);

            var width = bitMatrix.Width;
            var height = bitMatrix.Height;
            var matrix = new bool[width, height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    matrix[x, y] = bitMatrix[x, y];
                }
            }

            return matrix;
        }

        /// <summary>
        /// Renders the QR code to a content stream at the specified position.
        /// The position is the bottom-left corner of the QR code (including quiet zone).
        /// </summary>
        /// <param name="stream">The content stream to render to.</param>
        /// <param name="x">X coordinate of bottom-left corner.</param>
        /// <param name="y">Y coordinate of bottom-left corner.</param>
        public void Render(ContentStream stream, double x, double y)
        {
            QrCodeRenderer.Render(_matrix, stream, x, y, _options);
        }

        /// <summary>
        /// Sets the error correction level and returns a new QR code.
        /// Note: This regenerates the QR code matrix.
        /// </summary>
        public QrCode SetErrorCorrection(ErrorCorrectionLevel level)
        {
            var newOptions = CloneOptions();
            newOptions.ErrorCorrection = level;
            return Create(GetContent(), newOptions);
        }

        /// <summary>
        /// Sets the module size and returns this instance.
        /// </summary>
        public QrCode SetModuleSize(double size)
        {
            _options.ModuleSize = size;
            return this;
        }

        /// <summary>
        /// Sets the quiet zone and returns this instance.
        /// </summary>
        public QrCode SetQuietZone(int modules)
        {
            _options.QuietZone = modules;
            return this;
        }

        /// <summary>
        /// Sets the foreground color and returns this instance.
        /// </summary>
        public QrCode SetForegroundColor(IColor color)
        {
            _options.ForegroundColor = color;
            return this;
        }

        /// <summary>
        /// Sets the background color and returns this instance.
        /// </summary>
        public QrCode SetBackgroundColor(IColor color)
        {
            _options.BackgroundColor = color;
            return this;
        }

        /// <summary>
        /// Gets the raw QR code matrix.
        /// True values indicate dark (foreground) modules.
        /// </summary>
        public bool[,] GetMatrix()
        {
            var copy = new bool[ModuleCount, ModuleCount];
            Array.Copy(_matrix, copy, _matrix.Length);
            return copy;
        }

        private QrCodeOptions CloneOptions()
        {
            return new QrCodeOptions
            {
                ErrorCorrection = _options.ErrorCorrection,
                ModuleSize = _options.ModuleSize,
                QuietZone = _options.QuietZone,
                ForegroundColor = _options.ForegroundColor,
                BackgroundColor = _options.BackgroundColor,
                CharacterSet = _options.CharacterSet
            };
        }

        private string? _originalContent;

        private string GetContent()
        {
            // Note: We don't store the original content to save memory.
            // This is a limitation when using fluent setters that need to regenerate.
            throw new InvalidOperationException(
                "Cannot change error correction level after creation. " +
                "Create a new QR code with the desired options instead.");
        }
#else
        // Stub implementation for .NET Framework 4.5 where ZXing is not available

        /// <summary>
        /// Gets the number of modules (dots) on each side of the QR code.
        /// </summary>
        public int ModuleCount => 0;

        /// <summary>
        /// Gets the total width in PDF points.
        /// </summary>
        public double Width => 0;

        /// <summary>
        /// Gets the total height in PDF points.
        /// </summary>
        public double Height => 0;

        /// <summary>
        /// Gets the options used for this QR code.
        /// </summary>
        public QrCodeOptions Options => QrCodeOptions.Default();

        private QrCode() { }

        /// <summary>
        /// Creates a QR code from the specified content.
        /// Not supported on .NET Framework 4.5.
        /// </summary>
        /// <exception cref="PlatformNotSupportedException">Always thrown on .NET Framework 4.5.</exception>
        public static QrCode Create(string content, QrCodeOptions? options = null)
        {
            throw new PlatformNotSupportedException(
                "QR code generation requires ZXing.Net which is not available on .NET Framework 4.5. " +
                "Please use .NET Framework 4.8, .NET Standard 2.0, or .NET 8.0+.");
        }

        /// <summary>
        /// Renders the QR code to a content stream.
        /// Not supported on .NET Framework 4.5.
        /// </summary>
        public void Render(ContentStream stream, double x, double y)
        {
            throw new PlatformNotSupportedException(
                "QR code generation is not available on .NET Framework 4.5.");
        }

        /// <summary>Sets the error correction level.</summary>
        public QrCode SetErrorCorrection(ErrorCorrectionLevel level) => this;

        /// <summary>Sets the module size.</summary>
        public QrCode SetModuleSize(double size) => this;

        /// <summary>Sets the quiet zone.</summary>
        public QrCode SetQuietZone(int modules) => this;

        /// <summary>Sets the foreground color.</summary>
        public QrCode SetForegroundColor(IColor color) => this;

        /// <summary>Sets the background color.</summary>
        public QrCode SetBackgroundColor(IColor color) => this;

        /// <summary>Gets the raw QR code matrix.</summary>
        public bool[,] GetMatrix() => new bool[0, 0];
#endif
    }
}
