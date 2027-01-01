using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using PdfLib.Exception;
using PdfLib.Html;
using Xunit;

namespace PdfLib.Tests.Html
{
    public class HttpFetcherTests
    {
        private readonly List<string> _requests = new List<string>();

        [Theory]
        [InlineData("file:///etc/hosts")]
        [InlineData("/etc/hosts")]
        [InlineData("data:text/html,x")]
        [InlineData("ftp://public.test/")]
        [InlineData("http://user:pass@public.test/")]
        [InlineData("http://public.test\\@private.test/")]
        [InlineData("http://public.test:0/")]
        [InlineData("http://public.test:99999/")]
        [InlineData("http://public.test\nX: y/")]
        [InlineData("http://127.0.0.1/")]
        [InlineData("http://10.1.2.3/")]
        [InlineData("http://172.31.0.1/")]
        [InlineData("http://192.168.0.1/")]
        [InlineData("http://169.254.169.254/latest/meta-data/")]
        [InlineData("http://100.64.0.1/")]
        [InlineData("http://0.0.0.0/")]
        [InlineData("http://224.0.0.1/")]
        [InlineData("http://255.255.255.255/")]
        [InlineData("http://[::1]/")]
        [InlineData("http://[fd00::1]/")]
        [InlineData("http://[fe80::1]/")]
        [InlineData("http://[::ffff:127.0.0.1]/")]
        [InlineData("http://[64:ff9b::7f00:1]/")]
        [InlineData("http://[2002:7f00:1::]/")]
        [InlineData("http://[2001:db8::1]/")]
        [InlineData("http://private.test/")]
        [InlineData("http://mixed.test/")]
        [InlineData("http://unknown.test/")]
        public void RefusedUrls(string url)
        {
            new Action(() => CreateFetcher().Fetch(url)).Should().Throw<ConversionException>();
            _requests.Should().BeEmpty();
        }

        [Theory]
        [InlineData("http://localhost/")]
        [InlineData("http://2130706433/")]
        [InlineData("http://0x7f.1/")]
        [InlineData("http://127.1/")]
        public void SystemResolverFindsLoopbackInUnusualNotation(string url) =>
            new Action(() => new HttpFetcher(1000, TimeSpan.FromSeconds(2)).Fetch(url)).Should().Throw<ConversionException>()
                .Which.Message.Should().MatchRegex("not public|Could not resolve");

        [Theory]
        [InlineData("172.15.255.255")]
        [InlineData("172.32.0.1")]
        [InlineData("100.128.0.1")]
        [InlineData("198.17.0.1")]
        [InlineData("223.255.255.255")]
        [InlineData("2606:4700:4700::1111")]
        [InlineData("2001:4860:4860::8888")]
        public void PublicAddresses(string address) => HttpFetcher.IsPublicAddress(IPAddress.Parse(address)).Should().BeTrue();

        [Fact]
        public void ConnectsToTheCheckedAddress()
        {
            var response = CreateFetcher(Ok("hello")).Fetch("https://public.test:8443/a b?q=\u00E9#frag");

            Encoding.ASCII.GetString(response.Body).Should().Be("hello");
            _requests.Should().Equal("8.8.8.8 8443 tls public.test /a%20b?q=%C3%A9");
        }

        [Fact]
        public void LineBreaksCanNotAddHeaders()
        {
            CreateFetcher(Ok("")).Fetch("http://public.test/a\r\nX: y\n");
            _requests.Should().Equal("8.8.8.8 80 - public.test /a%0D%0AX:%20y%0A");
        }

        [Fact]
        public void FollowsAndChecksRedirects()
        {
            CreateFetcher(Redirect("//other.test/x/y"), Redirect("../z"), Ok("done")).Fetch("http://public.test/").Url
                .Should().Be("http://other.test/z");
            _requests.Should().Equal("8.8.8.8 80 - public.test /", "1.1.1.1 80 - other.test /x/y", "1.1.1.1 80 - other.test /z");
        }

        [Theory]
        [InlineData("http://127.0.0.1/")]
        [InlineData("http://private.test/")]
        [InlineData("file:///etc/hosts")]
        [InlineData("")]
        public void RefusedRedirects(string target)
        {
            new Action(() => CreateFetcher(Redirect(target), Ok("secret")).Fetch("http://public.test/"))
                .Should().Throw<ConversionException>();
            _requests.Should().HaveCount(1);
        }

        [Fact]
        public void RedirectLimit()
        {
            new Action(() => CreateFetcher(Enumerable.Repeat(Redirect("/again"), 10).ToArray()).Fetch("http://public.test/"))
                .Should().Throw<ConversionException>();
            _requests.Should().HaveCount(4);
        }

        [Fact]
        public void ErrorStatusAndSize()
        {
            foreach (var response in new[] { new HttpResponse(404, new Dictionary<string, string>(), new byte[1]), Ok(new string('x', 1001)) })
                new Action(() => CreateFetcher(response).Fetch("http://public.test/")).Should().Throw<ConversionException>();
        }

        [Theory]
        [InlineData("https://example.com", "a.png", "https://example.com/a.png")]
        [InlineData("https://example.com/dir/", "a.png", "https://example.com/dir/a.png")]
        [InlineData("https://example.com/dir/page.html?x=/y", "a.png?b", "https://example.com/dir/a.png?b")]
        [InlineData("https://example.com/a/b/c", "../../../d/./e", "https://example.com/d/e")]
        [InlineData("https://example.com/a/b", "/c", "https://example.com/c")]
        [InlineData("https://example.com/a/b?x", "?y", "https://example.com/a/b?y")]
        [InlineData("https://example.com/a", "//other.com/x", "https://other.com/x")]
        [InlineData("https://example.com/a", "http://other.com/x#f", "http://other.com/x")]
        public void ResolveUrl(string baseUrl, string url, string expected) => HttpFetcher.ResolveUrl(baseUrl, url).Should().Be(expected);

        [Fact]
        public void ConvertUrlUsesCharsetAndBaseOfTheResponse()
        {
            var page = new HttpResponse(200, new Dictionary<string, string> { ["content-type"] = "text/html; charset=ISO-8859-1" },
                new byte[] { (byte)'<', (byte)'p', (byte)'>', 0xE9 }.Concat(Encoding.ASCII.GetBytes(" <img src='i.png' alt='ALT'>")).ToArray());

            var converter = new HtmlConverter().SetHttpFetcher(CreateFetcher(page));
            var content = Encoding.ASCII.GetString(converter.ConvertUrl("http://public.test/dir/page").Pages[0].Graphics.GetBytes());
            content.Should().Contain("ALT");
            _requests.Should().HaveCount(1);
            converter.Warnings.Should().ContainSingle().Which.Should().Contain("not allowed");

            var image = new HttpResponse(200, new Dictionary<string, string>(), Convert.FromBase64String(HtmlImageTests.Png));
            converter = new HtmlConverter().AllowRemoteImages().SetHttpFetcher(CreateFetcher(page, image));
            content = Encoding.ASCII.GetString(converter.ConvertUrl("http://public.test/dir/page").Pages[0].Graphics.GetBytes());
            content.Should().Contain(" Do");
            _requests.Last().Should().Be("8.8.8.8 80 - public.test /dir/i.png");
            converter.Warnings.Should().BeEmpty();
        }

        [Fact]
        public void RemotePageNeverReadsLocalImages()
        {
            var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pdflib-remote-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            try
            {
                System.IO.File.WriteAllBytes(directory + "/local.png", Convert.FromBase64String(HtmlImageTests.Png));
                var converter = new HtmlConverter().SetImageDirectory(directory)
                    .SetHttpFetcher(CreateFetcher(Ok("<img src='local.png'><img src='file:///local.png'><img src='" + directory + "/local.png'>")));

                Encoding.ASCII.GetString(converter.ConvertUrl("http://public.test/").Pages[0].Graphics.GetBytes()).Should().NotContain(" Do");
                converter.Warnings.Should().HaveCount(3);
            }
            finally
            {
                System.IO.Directory.Delete(directory, true);
            }
        }

        [Theory]
        [InlineData("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 5\r\n\r\nhelloEXTRA", "hello")]
        [InlineData("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n3\r\nabc\r\nA;x=1\r\n0123456789\r\n0\r\n\r\n", "abc0123456789")]
        [InlineData("HTTP/1.0 200 OK\r\n\r\nuntil the end", "until the end")]
        public void ReadsResponses(string response, string body) =>
            Encoding.ASCII.GetString(GetFromServer(response).Body).Should().Be(body);

        [Fact]
        public void RefusesLargeIncompleteAndInvalidResponses()
        {
            foreach (var response in new[]
            {
                "HTTP/1.1 200 OK\r\nContent-Length: 999999999\r\n\r\n",
                "HTTP/1.1 200 OK\r\nContent-Length: -1\r\n\r\n",
                "HTTP/1.1 200 OK\r\n\r\n" + new string('x', 200_000),
                "HTTP/1.1 200 OK\r\nContent-Length: 10\r\n\r\nabc",
                "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nab",
                "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\nFFFFFFFF\r\nab\r\n0\r\n\r\n",
                "SSH-2.0-x\r\n\r\n",
                "",
                "HTTP/1.1 200 OK" + string.Concat(Enumerable.Repeat("\r\nX: " + new string('y', 1000), 100)),
            })
            {
                new Action(() => GetFromServer(response)).Should().Throw<ConversionException>(response.Substring(0, Math.Min(60, response.Length)));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SlowServerHitsTheDeadline(bool isSecure)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            new Action(() => GetFromServer("HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\n" + new string('x', 50), 0.6, true, isSecure))
                .Should().Throw<ConversionException>().WithMessage("*too long*");
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(4));
        }

        private static HttpResponse GetFromServer(string response, double timeout = 5, bool isSlow = false, bool isSecure = false)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var server = Task.Run(() =>
                {
                    try
                    {
                        using (var client = listener.AcceptTcpClient())
                        using (var stream = client.GetStream())
                        {
                            stream.Read(new byte[4096], 0, 4096).Should().BePositive();
                            var bytes = Encoding.ASCII.GetBytes(response);
                            for (var i = 0; isSlow && i < bytes.Length; i++)
                            {
                                // In a TLS handshake, the start of a long record
                                stream.Write(isSecure ? new byte[] { i == 0 ? (byte)0x16 : i == 1 || i == 2 ? (byte)3 : (byte)0x20 } : new[] { bytes[i] }, 0, 1);
                                Thread.Sleep(50);
                            }
                            if (!isSlow)
                                stream.Write(bytes, 0, bytes.Length);
                        }
                    }
                    catch (System.Exception e) when (e is System.IO.IOException || e is SocketException || e is InvalidOperationException)
                    {
                        // The client closed the connection
                    }
                });
                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                return new SocketTransport().Get(
                    new HttpRequest(IPAddress.Loopback, port, isSecure, "example.test", "/", new Deadline(TimeSpan.FromSeconds(timeout)), 50_000));
            }
            finally
            {
                listener.Stop();
            }
        }

        private HttpFetcher CreateFetcher(params HttpResponse[] responses)
        {
            _requests.Clear();
            return new HttpFetcher(1000, TimeSpan.FromSeconds(5), 3, new Transport(_requests, responses), host =>
            {
                switch (host)
                {
                    case "public.test": return new[] { IPAddress.Parse("8.8.8.8") };
                    case "other.test": return new[] { IPAddress.Parse("2606:4700:4700::1111"), IPAddress.Parse("1.1.1.1") };
                    case "private.test": return new[] { IPAddress.Parse("192.168.1.1") };
                    case "mixed.test": return new[] { IPAddress.Parse("8.8.8.8"), IPAddress.IPv6Loopback };
                    default: throw new SocketException((int)SocketError.HostNotFound);
                }
            });
        }

        private static HttpResponse Ok(string body) => new HttpResponse(200, new Dictionary<string, string>(), Encoding.ASCII.GetBytes(body));

        private static HttpResponse Redirect(string target) =>
            new HttpResponse(302, new Dictionary<string, string> { ["location"] = target }, Array.Empty<byte>());

        private sealed class Transport : IHttpTransport
        {
            private readonly List<string> _requests;
            private readonly Queue<HttpResponse> _responses;

            public Transport(List<string> requests, IEnumerable<HttpResponse> responses)
            {
                _requests = requests;
                _responses = new Queue<HttpResponse>(responses);
            }

            public HttpResponse Get(HttpRequest request)
            {
                _requests.Add(request.Address + " " + request.Port + " " + (request.IsSecure ? "tls" : "-") + " " + request.Host + " " + request.Target);
                return _responses.Dequeue();
            }
        }
    }
}
