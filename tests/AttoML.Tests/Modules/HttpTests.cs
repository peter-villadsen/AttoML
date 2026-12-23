using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Xunit;
using AttoML.Interpreter.Runtime;

namespace AttoML.Tests.Modules
{
    /// <summary>Sends requests to a server on this machine, so that no internet access is needed.</summary>
    public class HttpTests : AttoMLTestBase, IClassFixture<HttpTests.EchoServer>
    {
        /// <summary>Answers with a description of the request: a line for the method, path and headers, then the body.</summary>
        public sealed class EchoServer : IDisposable
        {
            private readonly HttpListener _listener;
            public string Url { get; }

            public EchoServer()
            {
                for (int attempt = 1; ; attempt++)
                {
                    var listener = new HttpListener();
                    var url = $"http://localhost:{FreePort()}";
                    listener.Prefixes.Add(url + "/");
                    try
                    {
                        listener.Start();
                        (_listener, Url) = (listener, url);
                        break;
                    }
                    catch (HttpListenerException) when (attempt < 5)
                    {
                        // Another program took the port first
                    }
                }
                _ = Task.Run(ServeAsync);
            }

            private static int FreePort()
            {
                var probe = new TcpListener(IPAddress.Loopback, 0);
                probe.Start();
                var port = ((IPEndPoint)probe.LocalEndpoint).Port;
                probe.Stop();
                return port;
            }

            private async Task ServeAsync()
            {
                while (true)
                {
                    HttpListenerContext context;
                    try
                    {
                        context = await _listener.GetContextAsync();
                    }
                    catch (Exception) when (!_listener.IsListening)
                    {
                        return; // disposed
                    }
                    var request = context.Request;
                    using var reader = new StreamReader(request.InputStream);
                    var headers = string.Join("", request.Headers.AllKeys.Select(k => $"{k}: {request.Headers[k]}\n"));
                    var answer = $"{request.HttpMethod} {request.RawUrl}\n{headers}\n{await reader.ReadToEndAsync()}";
                    if (request.RawUrl == "/missing") context.Response.StatusCode = 404;
                    using var writer = new StreamWriter(context.Response.OutputStream);
                    await writer.WriteAsync(answer);
                }
            }

            public void Dispose() => _listener.Close();
        }

        private readonly string _url;

        public HttpTests(EchoServer server) => _url = server.Url;

        private Value Run(string code)
        {
            var (_, ev, expr, _) = CompileAndInitialize(code);
            return ev.Eval(expr!, ev.GlobalEnv);
        }

        private string RunString(string code) => Assert.IsType<StringVal>(Run(code)).Value;

        [Fact]
        public void HttpGet_ReturnsString()
        {
            Assert.StartsWith("GET /get?x=1\n", RunString($"Http.get \"{_url}/get?x=1\""));
        }

        [Fact]
        public void HttpPost_WithBody_ReturnsString()
        {
            var answer = RunString($"Http.post \"{_url}/post\" \"test data\"");
            Assert.StartsWith("POST /post\n", answer);
            Assert.Contains("Content-Type: text/plain", answer);
            Assert.EndsWith("\n\ntest data", answer);
        }

        [Fact]
        public void HttpPostJson_ReturnsString()
        {
            var answer = RunString($"Http.postJson \"{_url}/post\" \"{{\\\"key\\\": \\\"value\\\"}}\"");
            Assert.StartsWith("POST /post\n", answer);
            Assert.Contains("Content-Type: application/json", answer);
            Assert.EndsWith("\n\n{\"key\": \"value\"}", answer);
        }

        [Fact]
        public void HttpGetWithHeaders_ReturnsString()
        {
            var answer = RunString($@"
                let headers = [(""User-Agent"", ""AttoML/1.0""), (""Accept"", ""application/json"")] in
                Http.getWithHeaders ""{_url}/headers"" headers");
            Assert.StartsWith("GET /headers\n", answer);
            Assert.Contains("User-Agent: AttoML/1.0\n", answer);
            Assert.Contains("Accept: application/json\n", answer);
        }

        [Theory]
        [InlineData("Http.get \"URL\"")]
        [InlineData("Http.post \"URL\" \"text\"")]
        [InlineData("Http.postJson \"URL\" \"{}\"")]
        [InlineData("Http.getWithHeaders \"URL\" [(\"Accept\", \"text/plain\")]")]
        public void ErrorResponse_ThrowsHttpException(string code)
        {
            var ex = Assert.Throws<AttoException>(() => Run(code.Replace("URL", _url + "/missing")));
            var exVal = Assert.IsType<AdtVal>(ex.Exn);
            Assert.Equal("Http", exVal.Ctor);
            Assert.Contains("404", Assert.IsType<StringVal>(exVal.Payload).Value);
        }

        [Fact]
        public void HttpGet_InvalidUrl_ThrowsHttpException()
        {
            // The domain .invalid is reserved and never exists
            var ex = Assert.Throws<AttoException>(() => Run("Http.get \"http://attoml.invalid\""));
            Assert.Equal("Http", Assert.IsType<AdtVal>(ex.Exn).Ctor);
        }

        [Fact]
        public void HttpModuleExists()
        {
            Assert.IsType<ClosureVal>(Run("Http.get"));
        }
    }
}
