using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using PdfLib.Content.Image;
using PdfLib.Exception;

namespace PdfLib.Html
{
    /// <summary>Loads the images of a document within configured limits.</summary>
    internal sealed class ImageLoader
    {
        private const int MaxBytes = 20_000_000;
        /// <summary>Largest image. All images of a document can have four times as many pixels.</summary>
        public const long MaxPixels = 25_000_000;
        private const int MaxDownloads = 100;
        private const int MaxLinks = 40;

        private static readonly TimeSpan MaxDownloadTime = TimeSpan.FromSeconds(60);

        private static readonly StringComparison PathComparison = Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private readonly IReadOnlyList<string> _directories;
        private readonly string? _baseUrl;
        private readonly HttpFetcher? _fetcher;
        private readonly Dictionary<string, Image?> _images = new Dictionary<string, Image?>(StringComparer.Ordinal);
        private readonly List<string> _warnings = new List<string>();
        private readonly Stopwatch _downloadTime = new Stopwatch();
        private int _downloads;
        private long _pixels;

        /// <param name="directories">Directories that local images are confined to, empty to allow none.</param>
        /// <param name="baseUrl">URL for relative sources.</param>
        /// <param name="fetcher">Null to allow no downloads.</param>
        public ImageLoader(IReadOnlyList<string> directories, string? baseUrl, HttpFetcher? fetcher)
        {
            _directories = directories;
            _baseUrl = baseUrl;
            _fetcher = fetcher;
        }

        public IReadOnlyList<string> Warnings => _warnings;

        /// <summary>Loads an image. The result is null, and there is a warning, if that is not possible.</summary>
        public Image? Load(string source)
        {
            if (_images.TryGetValue(source, out var image))
                return image;
            try
            {
                image = Decode(Read(Css.Trim(source)));
                _pixels += (long)image.Width * image.Height;
                if (_pixels > 4 * MaxPixels)
                    throw new ConversionException("The images of the document are too large");
            }
            catch (ConversionException e)
            {
                image = null;
                _warnings.Add("Image " + StyleSheet.Shorten(TextRun.Clean(StyleSheet.Shorten(source, 400)), 200) + ": " + e.Message);
            }

            return _images[source] = image;
        }

        /// <summary>Decodes a JPEG or PNG image after checking its size.</summary>
        /// <exception cref="ConversionException">The image is not usable.</exception>
        public static Image Decode(byte[] data)
        {
            if (ImageFactory.DetectImageType(data) == "png" && data.Length >= 24)
            {
                long Get(int start) => ((long)data[start] << 24) | ((long)data[start + 1] << 16) | ((long)data[start + 2] << 8) | data[start + 3];
                CheckSize(Get(16), Get(20));
            }

            try
            {
                var image = ImageFactory.FromBytes(data);
                CheckSize(image.Width, image.Height);
                return image;
            }
            catch (System.Exception e) when (!(e is ConversionException))
            {
                // Broken files must not stop the conversion, whatever the decoder does
                throw new ConversionException("not a supported image: " + e.Message, e);
            }
        }

        private static void CheckSize(long width, long height)
        {
            if (width > MaxPixels || height > MaxPixels || width * height > MaxPixels)
                throw new ConversionException("more than " + MaxPixels + " pixels");
        }

        private byte[] Read(string source)
        {
            if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                return ReadDataUri(source);
            if (source.StartsWith("//", StringComparison.Ordinal) || source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                source.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || (_baseUrl != null && !HttpFetcher.HasScheme(source)))
                return Download(source);
            return ReadFile(source);
        }

        private static byte[] ReadDataUri(string source)
        {
            if (source.Length > MaxBytes * 1.4)
                throw new ConversionException("the data is too large");
            var comma = source.IndexOf(',');
            if (comma < 0)
                throw new ConversionException("invalid data URI");

            var data = Unescape(source.Substring(comma + 1));
            var type = source.Substring(0, comma).Replace(" ", "");
            if (!type.EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                return data;
            try
            {
                var text = string.Concat(Css.Words(System.Text.Encoding.ASCII.GetString(data))).TrimEnd('=');
                return Convert.FromBase64String(text.PadRight((text.Length + 3) / 4 * 4, '='));
            }
            catch (FormatException e)
            {
                throw new ConversionException("invalid data URI", e);
            }
        }

        /// <summary>Replaces the percent escapes of a URL.</summary>
        private static byte[] Unescape(string text)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(text);
            var length = 0;
            for (var i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == '%' && i + 2 < bytes.Length && Uri.IsHexDigit((char)bytes[i + 1]) && Uri.IsHexDigit((char)bytes[i + 2]))
                {
                    bytes[length++] = (byte)(Uri.FromHex((char)bytes[i + 1]) * 16 + Uri.FromHex((char)bytes[i + 2]));
                    i += 2;
                }
                else
                {
                    bytes[length++] = bytes[i];
                }
            }
            Array.Resize(ref bytes, length);
            return bytes;
        }

        private byte[] Download(string source)
        {
            if (_fetcher == null)
                throw new ConversionException("remote images are not allowed, see HtmlConverter.AllowRemoteImages()");
            if (++_downloads > MaxDownloads || _downloadTime.Elapsed > MaxDownloadTime)
                throw new ConversionException("too many or too slow downloads");

            _downloadTime.Start();
            try
            {
                return _fetcher.Fetch(HttpFetcher.ResolveUrl(_baseUrl ?? "http://invalid/", source)).Body;
            }
            finally
            {
                _downloadTime.Stop();
            }
        }

        private byte[] ReadFile(string source)
        {
            if (_directories.Count == 0)
                throw new ConversionException("local images are not allowed, see HtmlConverter.SetImageDirectory()");
            try
            {
                return ReadFile(FindFile(source));
            }
            catch (System.Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException ||
                e is NotSupportedException || e is System.Security.SecurityException)
            {
                throw new ConversionException("the file can not be read", e);
            }

            static byte[] ReadFile(string path)
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length > MaxBytes)
                        throw new ConversionException("the file is larger than " + MaxBytes + " bytes");
                    var data = new byte[stream.Length];
                    var length = 0;
                    int count;
                    while (length < data.Length && (count = stream.Read(data, length, data.Length - length)) > 0)
                        length += count;
                    Array.Resize(ref data, length);
                    return data;
                }
            }
        }

        /// <summary>Finds a file by its path in one of the directories, or its absolute path.</summary>
        private string FindFile(string source)
        {
            var file = UseSystemSeparator(System.Text.Encoding.UTF8.GetString(Unescape(source.Split('?')[0])));
            if (file.IndexOf('\0') >= 0)
                throw new ConversionException("only paths below an image directory are allowed");

            var candidates = new List<string>();
            var allowed = new List<string>();
            foreach (var directory in _directories)
            {
                var start = UseSystemSeparator(directory).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
                candidates.Add(start + file.TrimStart('/', '\\'));
                if (file.StartsWith(start, PathComparison))
                    candidates.Insert(0, file);
                allowed.Add(Resolve(directory)!.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar);
            }
            // An absolute path on Windows also looks like one with a scheme.
            if (candidates.Count == _directories.Count && HttpFetcher.HasScheme(source))
                throw new ConversionException("only paths below an image directory are allowed");

            var isFound = false;
            foreach (var candidate in candidates)
            {
                // Nothing outside of the directories is touched, except for links that are in them.
                var path = Path.GetFullPath(candidate);
                if (!allowed.Concat(_directories.Select(directory => Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) +
                    Path.DirectorySeparatorChar)).Any(directory => path.StartsWith(directory, PathComparison)))
                {
                    isFound = true;
                    continue;
                }
#if !NETCOREAPP
                if (HasLink(path, allowed))
                {
                    isFound = true;
                    continue;
                }
#endif
                var resolved = Resolve(path);
                if (resolved == null || !File.Exists(resolved))
                    continue;
                if (allowed.Any(directory => resolved.StartsWith(directory, PathComparison)))
                    return resolved;
                isFound = true;
            }

            throw new ConversionException(isFound ? "only paths below an image directory are allowed" : "file not found");
        }

        /// <summary>Windows accepts both separators, and HTML mostly has slashes.</summary>
        private static string UseSystemSeparator(string path) => path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);

        /// <summary>
        /// Gets a path without links. The result is null if it does not exist. Older frameworks can not read links, so the
        /// path is returned as it is, and <see cref="FindFile"/> refuses links below the directories.
        /// </summary>
        private static string? Resolve(string path)
        {
            path = Path.GetFullPath(path);
#if NETCOREAPP
            for (var count = 0; count <= MaxLinks; count++)
            {
                var root = Path.GetPathRoot(path) ?? "";
                var current = root;
                string? target = null;
                var parts = path.Substring(root.Length).Split(new[] { Path.DirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < parts.Length && target == null; i++)
                {
                    var parent = current;
                    current = Path.Combine(current, parts[i]);
                    if (!File.Exists(current) && !Directory.Exists(current))
                        return null;
                    if (new FileInfo(current).LinkTarget is string link)
                        target = Path.GetFullPath(Path.Combine(new[] { parent, link }.Concat(parts.Skip(i + 1)).ToArray()));
                }
                if (target == null)
                    return current;
                path = target;
            }

            return null;
#else
            return path;
#endif
        }

#if !NETCOREAPP
        /// <summary>Checks if a path leads through a link below the directory that it is in.</summary>
        private static bool HasLink(string path, List<string> directories)
        {
            var start = directories.Where(directory => path.StartsWith(directory, PathComparison)).Min(directory => directory.Length);
            for (var end = start; end < path.Length; end++)
            {
                end = path.IndexOf(Path.DirectorySeparatorChar, end);
                if (end < 0)
                    end = path.Length;
                var part = path.Substring(0, end);
                if (!File.Exists(part) && !Directory.Exists(part))
                {
                    // A link to nothing does not exist either.
                    return false;
                }
                if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                    return true;
            }

            return false;
        }
#endif
    }
}
