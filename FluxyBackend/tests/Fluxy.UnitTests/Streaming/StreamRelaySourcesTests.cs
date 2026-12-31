using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Streaming.Utils;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Streaming
{
    /// <summary>
    /// Outbound source policy: manual bounded redirects, fixed user agent, no client headers,
    /// per-source headers timeout, content-type validation and local path resolution.
    /// </summary>
    public sealed class StreamRelaySourcesTests
    {
        [Fact]
        public async Task RedirectsAreFollowedManuallyUpToThreeHopsWithoutClientHeaders()
        {
            var handler = new ScriptedHandler();
            handler.Enqueue((_, _) => Task.FromResult(Redirect("https://cdn.example/next")));
            handler.Enqueue((_, _) => Task.FromResult(Redirect("/final.m3u8")));
            handler.Enqueue((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
            var sources = Build(handler, out _);

            var (response, result) = await sources.TryOpenAsync(
                "https://origin.example/live.m3u8",
                "bytes=10-19",
                CancellationToken.None);

            Assert.NotNull(response);
            Assert.Equal(HttpStatusCode.OK, response!.StatusCode);
            Assert.True(result.Succeeded);
            Assert.Equal("https://origin.example/live.m3u8", result.Source);
            Assert.Equal(3, handler.Requests.Count);
            Assert.All(handler.Requests, request =>
            {
                Assert.Equal(RelayLimits.OutboundUserAgent, request.UserAgent);
                Assert.Equal("bytes=10-19", request.Range);
                Assert.DoesNotContain("Cookie", request.HeaderNames);
                Assert.DoesNotContain("Authorization", request.HeaderNames);
                Assert.DoesNotContain("X-Client", request.HeaderNames);
            });
            Assert.Equal("https://cdn.example/next", handler.Requests[1].Uri);
            Assert.Equal("https://cdn.example/final.m3u8", handler.Requests[2].Uri);

            response.Dispose();
        }

        [Fact]
        public async Task MoreThanThreeRedirectsOrNonHttpLocationFailTheSource()
        {
            var handler = new ScriptedHandler();
            for (var index = 0; index < 4; index++)
            {
                var next = index + 1;
                handler.Enqueue((_, _) => Task.FromResult(Redirect($"https://cdn.example/hop{next}")));
            }

            var sources = Build(handler, out _);

            var (response, result) = await sources.TryOpenAsync(
                "https://origin.example/live",
                null,
                CancellationToken.None);

            Assert.Null(response);
            Assert.False(result.Succeeded);
            Assert.Equal(4, handler.Requests.Count);

            var nonHttp = new ScriptedHandler();
            nonHttp.Enqueue((_, _) => Task.FromResult(Redirect("ftp://cdn.example/file")));
            var nonHttpSources = Build(nonHttp, out _);

            var (nonHttpResponse, nonHttpResult) = await nonHttpSources.TryOpenAsync(
                "https://origin.example/live",
                null,
                CancellationToken.None);

            Assert.Null(nonHttpResponse);
            Assert.False(nonHttpResult.Succeeded);
        }

        [Fact]
        public async Task NonHttpOrCrLfSourceIsRejectedWithoutRequest()
        {
            var handler = new ScriptedHandler();
            var sources = Build(handler, out _);

            var (fileResponse, fileResult) = await sources.TryOpenAsync(
                "file:///etc/passwd",
                null,
                CancellationToken.None);
            var (crlfResponse, crlfResult) = await sources.TryOpenAsync(
                "https://origin.example/live\r\nX-Injected: 1",
                null,
                CancellationToken.None);

            Assert.Null(fileResponse);
            Assert.False(fileResult.Succeeded);
            Assert.Null(crlfResponse);
            Assert.False(crlfResult.Succeeded);
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task HeadersTimeoutFailsTheSourceWithoutCancellingTheSession()
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var handler = new ScriptedHandler();
            handler.Enqueue(async (_, token) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });
            var sources = Build(handler, out var time);
            var session = new CancellationTokenSource();

            var task = sources.TryOpenAsync("https://slow.example/live", null, session.Token);
            await started.Task;

            time.Advance(RelayLimits.SourceResponseTimeout);

            var (response, result) = await task;

            Assert.Null(response);
            Assert.False(result.Succeeded);
            Assert.False(session.IsCancellationRequested);
        }

        [Fact]
        public async Task SessionCancellationPropagates()
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var handler = new ScriptedHandler();
            handler.Enqueue(async (_, token) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });
            var sources = Build(handler, out _);
            using var session = new CancellationTokenSource();

            var task = sources.TryOpenAsync("https://slow.example/live", null, session.Token);
            await started.Task;
            session.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        }

        [Theory]
        [InlineData("video/mp2t", "video/mp2t")]
        [InlineData("video/mp4; charset=utf-8", "video/mp4; charset=utf-8")]
        [InlineData("not a media type", "application/octet-stream")]
        [InlineData("", "application/octet-stream")]
        [InlineData(null, "application/octet-stream")]
        [InlineData("video/mp4\r\nX: 1", "application/octet-stream")]
        public void ContentTypeIsValidatedWithOctetStreamFallback(string? raw, string expected)
        {
            Assert.Equal(expected, StreamRelaySources.NormalizeContentType(raw));
        }

        [Fact]
        public void LocalFileResolutionUsesContentRootForRelativePathsAndAbsoluteAsIs()
        {
            var root = Path.Combine(Path.GetTempPath(), "fluxy-relay-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            try
            {
                var file = Path.Combine(root, "video.mp4");
                File.WriteAllBytes(file, [1, 2, 3, 4, 5]);

                var sources = new StreamRelaySources(
                    new SingleHandlerFactory(new ScriptedHandler()),
                    new FakeEnvironment(root),
                    new FakeTimeProvider(),
                    NullLogger<StreamRelaySources>.Instance);

                Assert.True(sources.TryResolveLocalFile("video.mp4", out var relativePath, out var relativeLength));
                Assert.Equal(file, relativePath);
                Assert.Equal(5, relativeLength);

                Assert.True(sources.TryResolveLocalFile(file, out var absolutePath, out var absoluteLength));
                Assert.Equal(file, absolutePath);
                Assert.Equal(5, absoluteLength);

                Assert.False(sources.TryResolveLocalFile("missing.mp4", out _, out _));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        private static StreamRelaySources Build(ScriptedHandler handler, out FakeTimeProvider time)
        {
            time = new FakeTimeProvider();
            var root = Path.Combine(Path.GetTempPath(), "fluxy-relay-root-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            return new StreamRelaySources(
                new SingleHandlerFactory(handler),
                new FakeEnvironment(root),
                time,
                NullLogger<StreamRelaySources>.Instance);
        }

        private static HttpResponseMessage Redirect(string location)
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.TryAddWithoutValidation("Location", location);
            return response;
        }

        private sealed record RequestSnapshot(
            string Uri,
            string? UserAgent,
            string? Range,
            IReadOnlyList<string> HeaderNames);

        private sealed class ScriptedHandler : HttpMessageHandler
        {
            private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _scripts = new();

            public List<RequestSnapshot> Requests { get; } = [];

            public void Enqueue(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> script)
                => _scripts.Enqueue(script);

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                Requests.Add(new RequestSnapshot(
                    request.RequestUri?.ToString() ?? string.Empty,
                    request.Headers.TryGetValues("User-Agent", out var agents) ? agents.FirstOrDefault() : null,
                    request.Headers.TryGetValues("Range", out var ranges) ? ranges.FirstOrDefault() : null,
                    request.Headers.Select(header => header.Key).ToList()));

                return _scripts.Dequeue()(request, cancellationToken);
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

