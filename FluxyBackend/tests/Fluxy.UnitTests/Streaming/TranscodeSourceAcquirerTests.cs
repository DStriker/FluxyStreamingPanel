using System.Net;
using System.Text;
using Fluxy.Application.Streaming.Services;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Streaming
{
    public sealed class TranscodeSourceAcquirerTests : IDisposable
    {
        private readonly string _root;
        private readonly FakeEnvironment _environment;
        private readonly Handler _handler = new();
        private readonly TranscodeSourceAcquirer _acquirer;

        public TranscodeSourceAcquirerTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "fluxy-acquirer-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _environment = new FakeEnvironment(_root);
            _acquirer = new TranscodeSourceAcquirer(
                new SingleHandlerFactory(_handler),
                _environment,
                new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero)),
                NullLogger<TranscodeSourceAcquirer>.Instance);
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Fact]
        public async Task LocalSourceResolvesReadableFileAndReturnsFailureWhenMissing()
        {
            File.WriteAllBytes(Path.Combine(_root, "movie.mp4"), [1, 2, 3]);
            var temp = Path.Combine(_root, "run");

            var found = await _acquirer.AcquireAsync("movie.mp4", temp, TestContext.Current.CancellationToken);
            Assert.True(found.Succeeded);
            Assert.Equal(Path.GetFullPath(Path.Combine(_root, "movie.mp4")), found.InputPath);

            var missing = await _acquirer.AcquireAsync("missing.mp4", temp, TestContext.Current.CancellationToken);
            Assert.False(missing.Succeeded);
            Assert.Equal("source_unavailable", missing.FailureCode);
            Assert.Empty(_handler.Requests);
        }

        [Fact]
        public async Task HttpSourceDownloadsOnlyTwoHundredAndFollowsBoundedRedirects()
        {
            var temp = Path.Combine(_root, "run");
            _handler.Enqueue(request =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.Found);
                response.Headers.Location = new Uri("https://cdn.example/final.bin");
                return response;
            });
            _handler.Enqueue(request =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Encoding.UTF8.GetBytes("video-bytes"))
                };
                return response;
            });

            var result = await _acquirer.AcquireAsync(
                "https://cdn.example/start.bin",
                temp,
                TestContext.Current.CancellationToken);

            Assert.True(result.Succeeded);
            Assert.Equal(Path.Combine(temp, "source.bin"), result.InputPath);
            Assert.Equal("video-bytes", await File.ReadAllTextAsync(result.InputPath!, TestContext.Current.CancellationToken));
            Assert.Equal(2, _handler.Requests.Count);
        }

        [Fact]
        public async Task HttpSourceRedirectOverLimitOrNon200Fails()
        {
            var temp = Path.Combine(_root, "run");
            _handler.Enqueue(_ => Redirect("https://cdn.example/1"));
            _handler.Enqueue(_ => Redirect("https://cdn.example/2"));
            _handler.Enqueue(_ => Redirect("https://cdn.example/3"));
            _handler.Enqueue(_ => Redirect("https://cdn.example/4"));

            var tooMany = await _acquirer.AcquireAsync(
                "https://cdn.example/start",
                temp,
                TestContext.Current.CancellationToken);
            Assert.False(tooMany.Succeeded);
            Assert.Equal("source_unavailable", tooMany.FailureCode);

            _handler.Clear();
            _handler.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

            var notFound = await _acquirer.AcquireAsync(
                "https://cdn.example/start",
                temp,
                TestContext.Current.CancellationToken);
            Assert.False(notFound.Succeeded);
            Assert.Equal("source_unavailable", notFound.FailureCode);
        }

        [Fact]
        public async Task UnsupportedSchemeFailsWithoutAnyRequest()
        {
            var result = await _acquirer.AcquireAsync(
                "ftp://cdn.example/movie.mp4",
                Path.Combine(_root, "run"),
                TestContext.Current.CancellationToken);

            Assert.False(result.Succeeded);
            Assert.Equal("source_unavailable", result.FailureCode);
            Assert.Empty(_handler.Requests);
        }

        private static HttpResponseMessage Redirect(string location)
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri(location);
            return response;
        }

        private sealed class Handler : HttpMessageHandler
        {
            private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _scripts = new();

            public List<HttpRequestMessage> Requests { get; } = [];

            public void Enqueue(Func<HttpRequestMessage, HttpResponseMessage> script) => _scripts.Enqueue(script);

            public void Clear()
            {
                Requests.Clear();
                _scripts.Clear();
            }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                Requests.Add(request);
                return Task.FromResult(_scripts.Dequeue()(request));
            }
        }

        private sealed class SingleHandlerFactory : IHttpClientFactory
        {
            private readonly HttpMessageHandler _handler;

            public SingleHandlerFactory(HttpMessageHandler handler) => _handler = handler;

            public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
        }

        private sealed class FakeEnvironment : IHostEnvironment
        {
            public FakeEnvironment(string root) => ContentRootPath = root;

            public string EnvironmentName { get; set; } = "Testing";

            public string ApplicationName { get; set; } = "Fluxy.Tests";

            public string ContentRootPath { get; set; }

            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }
    }
}
