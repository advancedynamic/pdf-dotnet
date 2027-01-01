using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using PdfLib.Exception;

namespace PdfLib.Html
{
    /// <summary>HTTP over a socket, with one deadline for the whole request.</summary>
    internal sealed class SocketTransport : IHttpTransport
    {
        private const int MaxHeaderBytes = 65536;

        public HttpResponse Get(HttpRequest request)
        {
            // The timer can be a little earlier than the deadline.
            var isStopped = 0;
            using (var socket = new Socket(request.Address.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
            // Ends whatever is going on, also a TLS handshake that gets one byte at a time
            using (new Timer(_ =>
            {
                Interlocked.Exchange(ref isStopped, 1);
                socket.Dispose();
            }, null, request.Deadline.Remaining, Timeout.Infinite))
            {
                try
                {
                    socket.Connect(request.Address, request.Port);
                    using (var stream = Open(socket, request))
                    {
                        var isUsualPort = request.Port == (request.IsSecure ? 443 : 80);
                        var header = Encoding.ASCII.GetBytes("GET " + request.Target + " HTTP/1.1\r\nHost: " + request.Host +
                            (isUsualPort ? "" : ":" + request.Port.ToString(CultureInfo.InvariantCulture)) +
                            "\r\nUser-Agent: PdfLib/1.0\r\nAccept: */*\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n");
                        stream.Write(header, 0, header.Length);
                        return ReadResponse(stream, request);
                    }
                }
                catch (System.Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException ||
                    e is AuthenticationException || e is InvalidOperationException)
                {
                    throw new ConversionException(Volatile.Read(ref isStopped) == 1 || request.Deadline.IsOver
                        ? "The request took too long" : "Could not load from " + request.Host + ": " + e.Message, e);
                }
            }
        }

        private static Stream Open(Socket socket, HttpRequest request)
        {
            var stream = new NetworkStream(socket, false);
            if (!request.IsSecure)
                return stream;

            var secure = new SslStream(stream, false);
            try
            {
                // Lets the operating system choose the protocol and checks the certificate.
                secure.AuthenticateAsClient(request.Host.Trim('[', ']').TrimEnd('.'), null, SslProtocols.None, false);
                return secure;
            }
            catch
            {
                secure.Dispose();
                throw;
            }
        }

        private static HttpResponse ReadResponse(Stream stream, HttpRequest request)
        {
            var maxBytes = request.MaxBytes;
            var tooLarge = "The response is larger than " + maxBytes + " bytes";
            // Room for the sizes in a chunked body
            var limit = MaxHeaderBytes + (long)(maxBytes * 1.25) + 1024;
            var data = new MemoryStream();
            var buffer = new byte[65536];
            var status = 0;
            var bodyStart = 0;
            var headers = new Dictionary<string, string>();
            long contentLength = -1;
            int count;

            while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                _ = request.Deadline.Remaining;
                var searchStart = Math.Max(0, (int)data.Length - 3);
                data.Write(buffer, 0, count);
                if (status == 0)
                {
                    bodyStart = FindHeaderEnd(data, searchStart);
                    if (bodyStart < 0)
                    {
                        if (data.Length > MaxHeaderBytes)
                            throw new ConversionException("The response headers are too large");
                        continue;
                    }
                    status = ParseHeaders(Encoding.UTF8.GetString(data.GetBuffer(), 0, bodyStart - 4), headers);
                    if (headers.TryGetValue("content-length", out var value))
                    {
                        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out contentLength))
                            throw new ConversionException("The server sent no valid response");
                        if (contentLength > maxBytes)
                            throw new ConversionException(tooLarge);
                    }
                }
                if (data.Length > limit)
                    throw new ConversionException(tooLarge);
                if (contentLength >= 0 && data.Length - bodyStart >= contentLength)
                    break;
            }

            if (status == 0)
                throw new ConversionException("The server sent no valid response");
            var body = new byte[data.Length - bodyStart];
            Array.Copy(data.GetBuffer(), bodyStart, body, 0, body.Length);
            if (headers.TryGetValue("transfer-encoding", out var encoding) &&
                encoding.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                body = DecodeChunks(body);
            }
            else if (contentLength >= 0)
            {
                if (body.Length < contentLength)
                    throw new ConversionException("The response is incomplete");
                Array.Resize(ref body, (int)contentLength);
            }
            if (body.Length > maxBytes)
                throw new ConversionException(tooLarge);

            return new HttpResponse(status, headers, body);
        }

        private static int FindHeaderEnd(MemoryStream data, int start)
        {
            var bytes = data.GetBuffer();
            for (var i = start; i + 3 < data.Length; i++)
            {
                if (bytes[i] == '\r' && bytes[i + 1] == '\n' && bytes[i + 2] == '\r' && bytes[i + 3] == '\n')
                    return i + 4;
            }

            return -1;
        }

        private static int ParseHeaders(string data, Dictionary<string, string> headers)
        {
            var lines = data.Split(new[] { "\r\n" }, StringSplitOptions.None);
            var start = lines[0];
            if (start.Length < 12 || !(start.StartsWith("HTTP/1.0 ", StringComparison.Ordinal) || start.StartsWith("HTTP/1.1 ", StringComparison.Ordinal)) ||
                !int.TryParse(start.Substring(9, 3), NumberStyles.None, CultureInfo.InvariantCulture, out var status) || status < 100)
                throw new ConversionException("The server sent no valid response");

            for (var i = 1; i < lines.Length; i++)
            {
                var colon = lines[i].IndexOf(':');
                if (colon < 0)
                    continue;
                var name = Css.Trim(lines[i].Substring(0, colon)).ToLowerInvariant();
                if (!headers.ContainsKey(name))
                    headers[name] = Css.Trim(lines[i].Substring(colon + 1));
            }

            return status;
        }

        private static byte[] DecodeChunks(byte[] data)
        {
            var result = new MemoryStream();
            var position = 0;
            while (true)
            {
                long length = 0;
                var start = position;
                for (; position < data.Length && position < start + 8 && Uri.IsHexDigit((char)data[position]); position++)
                    length = length * 16 + Uri.FromHex((char)data[position]);
                var hasDigits = position > start;
                // The size can have extensions, which mean nothing here.
                while (position < data.Length && position < start + 300 && data[position] != '\r')
                    position++;
                if (!hasDigits || position + 1 >= data.Length || data[position] != '\r' || data[position + 1] != '\n')
                    throw new ConversionException("The response is incomplete");
                position += 2;
                if (length == 0)
                    return result.ToArray();
                if (position + length + 2 > data.Length)
                    throw new ConversionException("The response is incomplete");
                result.Write(data, position, (int)length);
                position += (int)length + 2;
            }
        }
    }
}
