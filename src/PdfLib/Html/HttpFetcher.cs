using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using PdfLib.Exception;

namespace PdfLib.Html
{
    /// <summary>
    /// Downloads files from public web servers. It is meant for URLs from untrusted sources: only http and https are
    /// allowed, without a user name in the URL. Host names are resolved first, and if any address is private, loopback,
    /// link-local or otherwise not public, the request is refused. The connection then uses the checked address, so a
    /// second DNS answer has no effect. Each redirect is checked in the same way. Size, time and number of redirects are
    /// limited. Proxy settings are not used.
    /// </summary>
    public sealed class HttpFetcher
    {
        // Strict, because parsers disagree about the host of unusual URLs
        private static readonly Regex UrlPattern = new Regex(
            @"^(https?)://([a-z0-9](?:[a-z0-9._-]*[a-z0-9])?\.?|\[[0-9a-f:.]+\])(?::([0-9]{1,5}))?(/[^#]*|\?[^#]*)?(?:#.*)?\z",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

        private static readonly Regex BasePattern = new Regex(
            @"^(https?:)(//[^/?#]*)([^?#]*)(\?[^#]*)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Ranges that are not public, with the number of bits that count.</summary>
        private static readonly (byte[] Network, int Bits)[] Blocked = new[]
        {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24",
            "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24",
            "224.0.0.0/3", "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20",
        }.Select(range => range.Split('/'))
            .Select(parts => (IPAddress.Parse(parts[0]).GetAddressBytes(), int.Parse(parts[1], CultureInfo.InvariantCulture)))
            .ToArray();

        private readonly int _maxBytes;
        private readonly TimeSpan _timeout;
        private readonly int _maxRedirects;
        private readonly IHttpTransport _transport;
        private readonly Func<string, IPAddress[]> _resolver;

        /// <summary>Creates a fetcher that allows 10 MB, 15 seconds and 3 redirects.</summary>
        public HttpFetcher()
            : this(10_000_000, TimeSpan.FromSeconds(15))
        {
        }

        /// <summary>Creates a fetcher with other limits.</summary>
        /// <param name="maxBytes">Largest response in bytes.</param>
        /// <param name="timeout">Time for a download, including redirects.</param>
        /// <param name="maxRedirects">Number of redirects to follow.</param>
        public HttpFetcher(int maxBytes, TimeSpan timeout, int maxRedirects = 3)
            : this(maxBytes, timeout, maxRedirects, new SocketTransport(), Dns.GetHostAddresses)
        {
        }

        internal HttpFetcher(
            int maxBytes, TimeSpan timeout, int maxRedirects, IHttpTransport transport, Func<string, IPAddress[]> resolver)
        {
            _maxBytes = maxBytes;
            _timeout = timeout;
            _maxRedirects = maxRedirects;
            _transport = transport;
            _resolver = resolver;
        }

        /// <summary>Downloads a file.</summary>
        /// <returns>The URL after all redirects, the content type and the content.</returns>
        /// <exception cref="ConversionException">The download is refused, fails or exceeds a limit.</exception>
        public (string Url, string ContentType, byte[] Body) Fetch(string url)
        {
            var deadline = new Deadline(_timeout);
            for (var i = 0; i <= _maxRedirects; i++)
            {
                var match = UrlPattern.Match(url);
                if (!match.Success)
                    throw new ConversionException("Only http and https URLs without user name are allowed: " + StyleSheet.Shorten(url, 200));
                var isSecure = match.Groups[1].Length == 5;
                var host = match.Groups[2].Value.ToLowerInvariant();
                var port = match.Groups[3].Success
                    ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture)
                    : isSecure ? 443 : 80;
                if (port < 1 || port > 65535)
                    throw new ConversionException("Invalid port in URL: " + port);
                var target = match.Groups[4].Value;
                if (!target.StartsWith("/", StringComparison.Ordinal))
                    target = "/" + target;

                var response = _transport.Get(
                    new HttpRequest(FindAddress(host), port, isSecure, host, EscapeUrl(target), deadline, _maxBytes));
                switch (response.Status)
                {
                    case 200:
                        if (response.Body.Length > _maxBytes)
                            throw new ConversionException("The response is larger than " + _maxBytes + " bytes");
                        return (url, response.GetHeader("content-type"), response.Body);
                    case 301:
                    case 302:
                    case 303:
                    case 307:
                    case 308:
                        var location = response.GetHeader("location");
                        if (location.Length == 0)
                            throw new ConversionException("The server sent a redirect without a target: " + url);
                        url = ResolveUrl(url, location);
                        break;
                    default:
                        throw new ConversionException("The server answered with status " + response.Status + ": " + url);
                }
            }

            throw new ConversionException("More than " + _maxRedirects + " redirects");
        }

        /// <summary>Checks if an IP address belongs to a public server.</summary>
        internal static bool IsPublicAddress(IPAddress address)
        {
            var bytes = address.GetAddressBytes();
            // Of IPv6, only 2000::/3 is assigned to public addresses
            if (bytes.Length == 16 && (bytes[0] & 0xE0) != 0x20)
                return false;

            foreach (var (network, bits) in Blocked)
            {
                if (network.Length != bytes.Length)
                    continue;
                var isInside = true;
                for (var i = 0; i * 8 < bits; i++)
                {
                    var mask = bits - i * 8 >= 8 ? 0xFF : 0xFF << (8 - bits % 8) & 0xFF;
                    isInside &= (bytes[i] & mask) == (network[i] & mask);
                }
                if (isInside)
                    return false;
            }

            return true;
        }

        /// <summary>Checks if a URL starts with a scheme.</summary>
        internal static bool HasScheme(string url)
        {
            for (var i = 0; i < url.Length; i++)
            {
                var c = url[i];
                if (c == ':')
                    return i > 0;
                var isLetter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                if (!isLetter && (i == 0 || !((c >= '0' && c <= '9') || c == '+' || c == '.' || c == '-')))
                    return false;
            }

            return false;
        }

        /// <summary>Resolves a relative URL.</summary>
        internal static string ResolveUrl(string baseUrl, string url)
        {
            url = Css.Trim(url).Split('#')[0];
            if (HasScheme(url))
                return url;
            var match = BasePattern.Match(baseUrl);
            if (!match.Success)
                throw new ConversionException("Not a http or https URL: " + baseUrl);
            var scheme = match.Groups[1].Value;
            var server = scheme + match.Groups[2].Value;
            var path = match.Groups[3].Value;
            if (url.StartsWith("//", StringComparison.Ordinal))
                return scheme + url;
            if (url.Length == 0 || url[0] == '?')
                return server + (path.Length == 0 ? "/" : path) + (url.Length == 0 ? match.Groups[4].Value : url);

            var queryStart = url.IndexOf('?');
            var query = queryStart < 0 ? "" : url.Substring(queryStart);
            url = queryStart < 0 ? url : url.Substring(0, queryStart);
            if (url[0] != '/')
                url = path.Substring(0, Math.Max(0, path.LastIndexOf('/'))) + "/" + url;

            var segments = new List<string>();
            var last = "";
            foreach (var segment in url.TrimStart('/').Split('/'))
            {
                last = segment;
                if (segment == "..")
                {
                    if (segments.Count > 0)
                        segments.RemoveAt(segments.Count - 1);
                }
                else if (segment != ".")
                {
                    segments.Add(segment);
                }
            }
            if (last == "." || last == "..")
                segments.Add("");

            return server + "/" + string.Join("/", segments) + query;
        }

        /// <summary>Escapes spaces, control characters and everything that is not ASCII.</summary>
        internal static string EscapeUrl(string url)
        {
            if (url.All(c => c > ' ' && c <= '~'))
                return url;
            var result = new StringBuilder(url.Length + 16);
            foreach (var value in Encoding.UTF8.GetBytes(url))
            {
                if (value > ' ' && value <= '~')
                    result.Append((char)value);
                else
                    result.Append('%').Append(value.ToString("X2", CultureInfo.InvariantCulture));
            }

            return result.ToString();
        }

        private IPAddress FindAddress(string host)
        {
            IPAddress[] addresses;
            if (host[0] == '[')
            {
                addresses = IPAddress.TryParse(host.Substring(1, host.Length - 2), out var literal)
                    ? new[] { literal } : Array.Empty<IPAddress>();
            }
            else
            {
                try
                {
                    addresses = _resolver(host);
                }
                catch (System.Exception e) when (e is SocketException || e is ArgumentException)
                {
                    throw new ConversionException("Could not resolve host: " + host, e);
                }
            }
            if (addresses.Length == 0)
                throw new ConversionException("Could not resolve host: " + host);
            if (!addresses.All(IsPublicAddress))
                throw new ConversionException("The address of the host is not public: " + host);

            return addresses.OrderBy(address => address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).First();
        }
    }
}
