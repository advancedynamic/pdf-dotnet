using System.Collections.Generic;
using PdfLib.Exception;

namespace PdfLib.Html
{
    /// <summary>Sends one HTTP request to an address that <see cref="HttpFetcher"/> has checked.</summary>
    internal interface IHttpTransport
    {
        /// <summary>Sends a GET request and reads the response. Redirects must not be followed.</summary>
        /// <exception cref="ConversionException">The request fails or exceeds a limit.</exception>
        HttpResponse Get(HttpRequest request);
    }

    internal sealed class HttpRequest
    {
        public HttpRequest(System.Net.IPAddress address, int port, bool isSecure, string host, string target, Deadline deadline, int maxBytes)
        {
            Address = address;
            Port = port;
            IsSecure = isSecure;
            Host = host;
            Target = target;
            Deadline = deadline;
            MaxBytes = maxBytes;
        }

        /// <summary>Gets the address to connect to. The host must not be resolved again.</summary>
        public System.Net.IPAddress Address { get; }

        public int Port { get; }

        /// <summary>Gets whether to use TLS.</summary>
        public bool IsSecure { get; }

        /// <summary>Gets the name for the Host header and the certificate.</summary>
        public string Host { get; }

        /// <summary>Gets the path and query.</summary>
        public string Target { get; }

        public Deadline Deadline { get; }

        public int MaxBytes { get; }
    }

    internal sealed class HttpResponse
    {
        public HttpResponse(int status, Dictionary<string, string> headers, byte[] body)
        {
            Status = status;
            Headers = headers;
            Body = body;
        }

        public int Status { get; }

        /// <summary>Gets the headers, with names in lower case.</summary>
        public Dictionary<string, string> Headers { get; }

        public byte[] Body { get; }

        public string GetHeader(string name) => Headers.TryGetValue(name, out var value) ? value : "";
    }

    /// <summary>The time at which a download has to end.</summary>
    internal sealed class Deadline
    {
        private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
        private readonly System.TimeSpan _timeout;

        public Deadline(System.TimeSpan timeout)
        {
            _timeout = timeout;
        }

        public bool IsOver => _watch.Elapsed >= _timeout;

        /// <summary>Gets the milliseconds that are left, at least 1.</summary>
        /// <exception cref="ConversionException">There are none.</exception>
        public int Remaining => IsOver
            ? throw new ConversionException("The request took too long")
            : (int)System.Math.Min(int.MaxValue, System.Math.Max(1, (_timeout - _watch.Elapsed).TotalMilliseconds));
    }
}
