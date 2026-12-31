using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.GeoIp.Interfaces;
using Fluxy.Core.GeoIp.ReadModels;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streaming.Repositories;
using Fluxy.Core.Streaming.Utils;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Interfaces;
using Fluxy.Core.Streams.ReadModels;
using Fluxy.Core.Streams.Utils;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Models;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Subscriptions.Rows;
using Fluxy.Core.Subscriptions.Utils;
using Fluxy.Core.Users.Utils;
using Fluxy.UnitTests.PublicAccess;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Streaming
{
    /// <summary>
    /// StreamRelayService branch rules: visibility boundary, stream-type gates, deferred P3b
    /// kinds, redirect path, failover/ActiveSource/stream-problem mapping and VOD/series range.
    /// </summary>
    public sealed class StreamRelayServiceTests
    {
        private static readonly DateTimeOffset Now =
            new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

        private static readonly Guid SubscriptionId =
            Guid.Parse("11111111-1111-1111-1111-111111111111");

        [Fact]
        public async Task InvisibleOrMalformedTargetIsUnknownIdWithNoConnection()
        {
            var harness = Harness();
            harness.Subscriptions.Detail = Detail();
            harness.Streaming.Target = null;

            var invisible = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Video, Guid.NewGuid().ToString("D")),
                TestContext.Current.CancellationToken);
            var malformed = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Video, "not-a-guid"),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.NotFound, invisible.Kind);
            Assert.Equal(ApiRequestFailureReason.UnknownId, invisible.FailureReason);
            Assert.Equal(RelayOutcomeKind.NotFound, malformed.Kind);
            Assert.Equal(ApiRequestFailureReason.UnknownId, malformed.FailureReason);
            Assert.Empty(harness.Connections.Requests);
        }

        [Fact]
        public async Task PlanEffectiveBouquetsAndGeneratedTargetsAreDelegatedAfterTheTypeGate()
        {
            var harness = Harness();
            var planBouquet = Guid.NewGuid();
            var storedBouquet = Guid.NewGuid();
            harness.Subscriptions.Detail = Detail(
                storedBouquets: [storedBouquet],
                derivedBouquets: [planBouquet]);
            var streamId = Guid.NewGuid();
            harness.Streaming.Target = new RelayTarget
            {
                Kind = RelayTargetKind.Video,
                Id = streamId,
                Mode = RelayDeliveryMode.Generated,
                Sources = ["https://cdn.example/live.ts"]
            };

            var outcome = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Video, streamId.ToString("D")),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.NotFound, outcome.Kind);
            Assert.Equal(ApiRequestFailureReason.StreamUnavailable, outcome.FailureReason);
            Assert.Equal([planBouquet], harness.Streaming.LastBouquetIds);
            Assert.Empty(harness.Connections.Requests);
            Assert.Empty(harness.Problems.Problems);
            Assert.Empty(harness.Streaming.ActiveSourceUpdates);
            var call = Assert.Single(harness.Generated.Calls);
            Assert.Equal(streamId, call.Target.Id);
            Assert.Equal(RelayStreamType.MpegTs, call.StreamType);
            Assert.Equal(2, call.MaxConnections);
        }

        [Fact]
        public async Task UnknownOrForbiddenStreamTypeIsAuthFailedBeforeConnection()
        {
            var harness = Harness();
            harness.Subscriptions.Detail = Detail(outputFormats: SubscriptionOutputFormat.MpegTs);
            var streamId = Guid.NewGuid();
            harness.Streaming.Target = new RelayTarget
            {
                Kind = RelayTargetKind.Video,
                Id = streamId,
                Mode = RelayDeliveryMode.Relay,
                Sources = ["https://cdn.example/live.ts"]
            };

            var unknown = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Video, streamId.ToString("D"), streamType: "mp4"),
                TestContext.Current.CancellationToken);
            var forbidden = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Video, streamId.ToString("D"), streamType: "hls"),
                TestContext.Current.CancellationToken);

            Assert.Equal(ApiRequestFailureReason.AuthFailed, unknown.FailureReason);
            Assert.Equal(ApiRequestFailureReason.AuthFailed, forbidden.FailureReason);
            Assert.Empty(harness.Connections.Requests);
        }

        [Fact]
        public async Task RedirectAnswers302WithoutOpeningAConnectionOrConsumingASlot()
        {
            var harness = Harness();
            harness.Subscriptions.Detail = Detail();
            var streamId = Guid.NewGuid();
            harness.Streaming.Target = new RelayTarget
            {
                Kind = RelayTargetKind.Video,
                Id = streamId,
                Mode = RelayDeliveryMode.Redirect,
                Sources = ["https://cdn.example/live/channel.m3u8"]
            };
            harness.Connections.LimitReached = true;

            var outcome = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Video, streamId.ToString("D"), streamType: "hls"),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.Redirect, outcome.Kind);
            Assert.Equal("https://cdn.example/live/channel.m3u8", outcome.Location);
            Assert.Empty(harness.Connections.Requests);
            Assert.Empty(harness.Problems.Problems);
        }

        [Fact]
        public async Task InvalidRedirectSourceIsStreamUnavailableWithoutConnection()
        {
            var harness = Harness();
            harness.Subscriptions.Detail = Detail();
            var streamId = Guid.NewGuid();
            harness.Streaming.Target = new RelayTarget
            {
                Kind = RelayTargetKind.Audio,
                Id = streamId,
                Mode = RelayDeliveryMode.Redirect,
                Sources = ["/relative/only"]
            };

            var outcome = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Audio, streamId.ToString("D")),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.NotFound, outcome.Kind);
            Assert.Equal(ApiRequestFailureReason.StreamUnavailable, outcome.FailureReason);
            Assert.Empty(harness.Connections.Requests);
        }

        [Fact]
        public async Task InvalidRedirectSourceIsStreamUnavailableBeforeEffectiveTypeCapability()
        {
            var harness = Harness();
            harness.Subscriptions.Detail = Detail(outputFormats: SubscriptionOutputFormat.Hls);
            var streamId = Guid.NewGuid();
            harness.Streaming.Target = new RelayTarget
            {
                Kind = RelayTargetKind.Video,
                Id = streamId,
                Mode = RelayDeliveryMode.Redirect,
                Sources = ["/relative/only"]
            };

            var relative = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Video, streamId.ToString("D"), streamType: "hls"),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.NotFound, relative.Kind);
            Assert.Equal(ApiRequestFailureReason.StreamUnavailable, relative.FailureReason);
            Assert.Empty(harness.Connections.Requests);

            harness.Streaming.Target = harness.Streaming.Target with { Sources = [] };
            var missing = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Video, streamId.ToString("D"), streamType: "hls"),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.NotFound, missing.Kind);
            Assert.Equal(ApiRequestFailureReason.StreamUnavailable, missing.FailureReason);
            Assert.Empty(harness.Connections.Requests);
        }

        [Fact]
        public async Task OnDemandHlsFallsBackToTsRelaysRawBytesAndUpdatesActiveSourceConditionally()
        {
            var harness = Harness();
            harness.Subscriptions.Detail = Detail(
                outputFormats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls);
            var streamId = Guid.NewGuid();
            var source = "https://cdn.example/live/raw";
            harness.Streaming.Target = new RelayTarget
            {
                Kind = RelayTargetKind.Video,
                Id = streamId,
                Mode = RelayDeliveryMode.Relay,
                Sources = [source],
                ActiveSource = "https://cdn.example/live/old"
            };
            harness.Http.Enqueue(_ => Task.FromResult(ContentResponse("raw-bytes", "video/mp2t")));

            var outcome = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Video, streamId.ToString("D"), streamType: "hls"),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.Stream, outcome.Kind);
            var session = outcome.Session!;
            Assert.Equal(200, session.StatusCode);
            Assert.Equal("video/mp2t", session.ContentType);
            Assert.Null(session.ContentLength);
            Assert.False(session.AcceptRanges);
            Assert.Single(harness.Connections.Requests);
            Assert.Equal(ConnectionStreamKind.VideoStream, harness.Connections.Requests[0].StreamKind);
            Assert.Equal(harness.Streaming.ActiveSourceUpdates.Single().Source, source);

            await using (var buffer = new MemoryStream())
            {
                await session.Body.CopyToAsync(buffer, TestContext.Current.CancellationToken);
                Assert.Equal("raw-bytes", Encoding.UTF8.GetString(buffer.ToArray()));
            }

            await session.DisposeAsync();
            Assert.Single(harness.Connections.Completed);
            Assert.Single(harness.Http.Requests);
            Assert.Equal(RelayLimits.OutboundUserAgent, harness.Http.Requests[0].UserAgent);
            Assert.Null(harness.Http.Requests[0].Range);

            // Same stored active source: no second update is written.
            harness.Streaming.Target = harness.Streaming.Target with { ActiveSource = source };
            harness.Http.Enqueue(_ => Task.FromResult(ContentResponse("again", "video/mp2t")));
            var second = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Video, streamId.ToString("D"), streamType: "ts"),
                TestContext.Current.CancellationToken);
            await second.Session!.DisposeAsync();
            Assert.Single(harness.Streaming.ActiveSourceUpdates);
        }

        [Fact]
        public async Task ExhaustionRecordsStreamProblemForVideoAndWarningOnlyForAudio()
        {
            var harness = Harness();
            harness.Subscriptions.Detail = Detail();
            var videoId = Guid.NewGuid();
            harness.Streaming.Target = new RelayTarget
            {
                Kind = RelayTargetKind.Video,
                Id = videoId,
                Mode = RelayDeliveryMode.Relay,
                Sources = ["https://cdn.example/one", "https://cdn.example/two"]
            };
            harness.Http.Enqueue(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)));
            harness.Http.Enqueue(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));

            var video = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Video, videoId.ToString("D")),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.NotFound, video.Kind);
            Assert.Equal(ApiRequestFailureReason.StreamUnavailable, video.FailureReason);
            var problem = Assert.Single(harness.Problems.Problems);
            Assert.Equal(videoId, problem.StreamId);
            Assert.Equal("No on-demand source answered.", problem.ErrorMessage);
            Assert.Single(harness.Connections.Completed);

            var audioId = Guid.NewGuid();
            harness.Streaming.Target = new RelayTarget
            {
                Kind = RelayTargetKind.Audio,
                Id = audioId,
                Mode = RelayDeliveryMode.Relay,
                Sources = ["https://cdn.example/audio"]
            };
            harness.Http.Enqueue(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)));

            var audio = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Audio, audioId.ToString("D")),
                TestContext.Current.CancellationToken);

            Assert.Equal(ApiRequestFailureReason.StreamUnavailable, audio.FailureReason);
            Assert.Single(harness.Problems.Problems);
            Assert.Equal(2, harness.Connections.Completed.Count);
        }

        [Fact]
        public async Task VodLocalFileServes200_206And416WithConnectionEnded()
        {
            var harness = Harness();
            harness.Subscriptions.Detail = Detail();
            var vodId = Guid.NewGuid();
            var root = Path.Combine(Path.GetTempPath(), "fluxy-vod-range-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var file = Path.Combine(root, "movie.mp4");
            await File.WriteAllBytesAsync(
                file,
                Encoding.ASCII.GetBytes("0123456789"),
                TestContext.Current.CancellationToken);

            try
            {
                harness.Streaming.Target = new RelayTarget
                {
                    Kind = RelayTargetKind.Vod,
                    Id = vodId,
                    Mode = RelayDeliveryMode.Relay,
                    Sources = [file]
                };

                var full = await harness.Service.OpenAsync(
                    Request(RelayTargetKind.Vod, vodId.ToString("D")),
                    TestContext.Current.CancellationToken);
                Assert.Equal(200, full.Session!.StatusCode);
                Assert.Equal(10, full.Session.ContentLength);
                Assert.True(full.Session.AcceptRanges);
                Assert.Equal("video/mp4", full.Session.ContentType);
                await full.Session.DisposeAsync();

                var partial = await harness.Service.OpenAsync(
                    Request(RelayTargetKind.Vod, vodId.ToString("D"), range: "bytes=2-5"),
                    TestContext.Current.CancellationToken);
                Assert.Equal(206, partial.Session!.StatusCode);
                Assert.Equal(4, partial.Session.ContentLength);
                Assert.Equal("bytes 2-5/10", partial.Session.ContentRange);
                var slice = new byte[4];
                var filled = 0;

                while (filled < slice.Length)
                {
                    var read = await partial.Session.Body.ReadAsync(
                        slice.AsMemory(filled),
                        TestContext.Current.CancellationToken);

                    if (read == 0)
                    {
                        break;
                    }

                    filled += read;
                }

                Assert.Equal("2345", Encoding.ASCII.GetString(slice, 0, filled));
                await partial.Session.DisposeAsync();

                var unsatisfiable = await harness.Service.OpenAsync(
                    Request(RelayTargetKind.Vod, vodId.ToString("D"), range: "bytes=50-60"),
                    TestContext.Current.CancellationToken);
                Assert.Equal(RelayOutcomeKind.RangeNotSatisfiable, unsatisfiable.Kind);
                Assert.Equal("bytes */10", unsatisfiable.ContentRange);

                Assert.Equal(ConnectionStreamKind.Vod, harness.Connections.Requests[0].StreamKind);
                Assert.Equal(ConnectionStreamKind.Vod, harness.Connections.Requests[1].StreamKind);
                Assert.Equal(3, harness.Connections.Completed.Count);
                Assert.Empty(harness.Problems.Problems);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task VodHttpForwardingSendsCanonicalRangeAndNeverFabricates206()
        {
            var harness = Harness();
            harness.Subscriptions.Detail = Detail();
            var vodId = Guid.NewGuid();
            var source = "https://cdn.example/vod.mp4";
            harness.Streaming.Target = new RelayTarget
            {
                Kind = RelayTargetKind.Vod,
                Id = vodId,
                Mode = RelayDeliveryMode.Relay,
                Sources = [source]
            };

            var partialResponse = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent([1, 2, 3, 4])
            };
            partialResponse.Content.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
            partialResponse.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 3, 10);
            partialResponse.Content.Headers.ContentLength = 4;
            harness.Http.Enqueue(_ => Task.FromResult(partialResponse));

            var partial = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Vod, vodId.ToString("D"), range: "bytes=0-3"),
                TestContext.Current.CancellationToken);

            Assert.Equal(206, partial.Session!.StatusCode);
            Assert.Equal("bytes 0-3/10", partial.Session.ContentRange);
            Assert.Equal(4, partial.Session.ContentLength);
            Assert.True(partial.Session.AcceptRanges);
            Assert.Equal("bytes=0-3", harness.Http.Requests[0].Range);
            await partial.Session.DisposeAsync();

            harness.Http.Enqueue(_ =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([1, 2, 3, 4, 5, 6, 7, 8, 9, 10])
                };
                response.Content.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
                return Task.FromResult(response);
            });

            var full = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Vod, vodId.ToString("D"), range: "bytes=0-3"),
                TestContext.Current.CancellationToken);

            Assert.Equal(200, full.Session!.StatusCode);
            Assert.Null(full.Session.ContentRange);
            Assert.Equal(10, full.Session.ContentLength);
            Assert.True(full.Session.AcceptRanges);
            Assert.Equal("bytes=0-3", harness.Http.Requests[1].Range);
            await full.Session.DisposeAsync();

            harness.Http.Enqueue(_ =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable);
                response.Content = new ByteArrayContent([]);
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(10);
                return Task.FromResult(response);
            });

            var unsatisfiable = await harness.Service.OpenAsync(
                Request(RelayTargetKind.Vod, vodId.ToString("D"), range: "bytes=50-60"),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.RangeNotSatisfiable, unsatisfiable.Kind);
            Assert.Equal("bytes */10", unsatisfiable.ContentRange);
            Assert.Equal(3, harness.Connections.Completed.Count);
        }

        private static TestHarness Harness()
        {
            var subscriptions = new FakeSubscriptionRepository();
            var streaming = new FakeStreamingRepository();
            var registry = new ActiveRelayRegistry();
            var connections = new FakeConnectionService(registry);
            var problems = new FakeStreamProblemService();
            var time = new FakeTimeProvider(Now);
            var http = new QueueHandler();
            var environment = new FakeEnvironment(Path.GetTempPath());
            var sources = new StreamRelaySources(
                new SingleHandlerFactory(http),
                environment,
                time,
                NullLogger<StreamRelaySources>.Instance);
            var generated = new FakeGeneratedStreamService();
            var service = new StreamRelayService(
                subscriptions,
                streaming,
                connections,
                registry,
                sources,
                problems,
                generated,
                NullLogger<StreamRelayService>.Instance);

            return new TestHarness(
                subscriptions,
                streaming,
                connections,
                problems,
                http,
                generated,
                service);
        }

        private static RelayRequest Request(
            RelayTargetKind kind,
            string targetId,
            string? streamType = null,
            string? range = null)
            => new()
            {
                SubscriptionId = SubscriptionId,
                TargetKind = kind,
                TargetId = targetId,
                StreamType = streamType,
                RawRangeHeader = range,
                ClientAddress = "203.0.113.5",
                UserAgent = "Player/1.0"
            };

        private static SubscriptionDetail Detail(
            IReadOnlyList<Guid>? storedBouquets = null,
            IReadOnlyList<Guid>? derivedBouquets = null,
            SubscriptionOutputFormat outputFormats = SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls)
            => new()
            {
                Id = SubscriptionId,
                UserId = Guid.Parse("33333333-3333-3333-3333-333333333333"),
                Username = "owner",
                Status = SubscriptionStatus.Active,
                IsRestreamer = false,
                IpWhitelist = [],
                UserAgentWhitelist = [],
                IsIspLock = false,
                IsCountryLock = false,
                IsTrial = false,
                OutputFormats = outputFormats,
                IsStbLock = false,
                BouquetIds = storedBouquets ?? [],
                CreatedAt = Now.AddDays(-1),
                Derived = derivedBouquets is null
                    ? null
                    : new SubscriptionDerivedValues
                    {
                        MaxConnections = 2,
                        IsRestreamer = false,
                        OutputFormats = outputFormats,
                        IsStbLock = false,
                        IsCountryLock = false,
                        IsTrial = false,
                        SupportsPlaylist = true,
                        SupportsMag = true,
                        SupportsEnigma2 = true,
                        BouquetIds = derivedBouquets
                    }
            };

        private static HttpResponseMessage ContentResponse(string body, string contentType)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body))
            };
            response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            return response;
        }

        private sealed record TestHarness(
            FakeSubscriptionRepository Subscriptions,
            FakeStreamingRepository Streaming,
            FakeConnectionService Connections,
            FakeStreamProblemService Problems,
            QueueHandler Http,
            FakeGeneratedStreamService Generated,
            StreamRelayService Service);

        private sealed record RequestSnapshot(string? UserAgent, string? Range);

        private sealed class QueueHandler : HttpMessageHandler
        {
            private readonly Queue<Func<HttpRequestMessage, Task<HttpResponseMessage>>> _scripts = new();

            public List<RequestSnapshot> Requests { get; } = [];

            public void Enqueue(Func<HttpRequestMessage, Task<HttpResponseMessage>> script)
                => _scripts.Enqueue(script);

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                Requests.Add(new RequestSnapshot(
                    request.Headers.TryGetValues("User-Agent", out var agents) ? agents.FirstOrDefault() : null,
                    request.Headers.TryGetValues("Range", out var ranges) ? ranges.FirstOrDefault() : null));

                return _scripts.Dequeue()(request);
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

        private sealed class FakeStreamingRepository : IStreamingRepository
        {
            public RelayTarget? Target { get; set; }

            public IReadOnlyCollection<Guid> LastBouquetIds { get; private set; } = [];

            public List<(RelayTargetKind Kind, Guid Id, string Source)> ActiveSourceUpdates { get; } = [];

            public Task<RelayTarget?> FindVisibleTargetAsync(
                RelayTargetKind kind,
                Guid id,
                IReadOnlyCollection<Guid> bouquetIds,
                CancellationToken cancellationToken = default)
            {
                LastBouquetIds = bouquetIds;
                return Task.FromResult(
                    Target is not null && Target.Id == id && Target.Kind == kind
                        ? Target
                        : null);
            }

            public Task<bool> SetActiveSourceIfChangedAsync(
                RelayTargetKind kind,
                Guid streamId,
                string activeSource,
                CancellationToken cancellationToken = default)
            {
                ActiveSourceUpdates.Add((kind, streamId, activeSource));
                return Task.FromResult(true);
            }

            public Task<Fluxy.Core.Archive.Models.ArchiveStreamTarget?> FindArchiveTargetAsync(
                Guid id,
                IReadOnlyCollection<Guid> bouquetIds,
                CancellationToken cancellationToken = default)
                => Task.FromResult<Fluxy.Core.Archive.Models.ArchiveStreamTarget?>(null);
        }

        private sealed class FakeConnectionService : IRelayConnectionService
        {
            private readonly IActiveRelayRegistry _registry;

            public FakeConnectionService(IActiveRelayRegistry registry) => _registry = registry;

            public bool LimitReached { get; set; }

            public List<RelayConnectionRequest> Requests { get; } = [];

            public List<Guid> Completed { get; } = [];

            public Task<RelayConnectionAttempt> TryOpenAsync(
                RelayConnectionRequest request,
                CancellationToken cancellationToken = default)
            {
                if (LimitReached)
                {
                    return Task.FromResult(RelayConnectionAttempt.LimitReached());
                }

                Requests.Add(request);
                var id = Guid.NewGuid();
                _registry.TryRegister(id, request.SubscriptionId, request.StreamId, request.StreamKind, out _);
                return Task.FromResult(RelayConnectionAttempt.Open(id));
            }

            public Task CompleteAsync(Guid connectionId, CancellationToken cancellationToken = default)
            {
                Completed.Add(connectionId);
                _registry.Unregister(connectionId);
                return Task.CompletedTask;
            }
        }

        private sealed class FakeGeneratedStreamService : IGeneratedStreamService
        {
            public List<(RelayRequest Request, RelayTarget Target, int? MaxConnections, RelayStreamType StreamType)>
                Calls { get; } = [];

            public Task<RelayOutcome> OpenAsync(
                RelayRequest request,
                RelayTarget target,
                int? maxConnections,
                RelayStreamType streamType,
                CancellationToken cancellationToken = default)
            {
                Calls.Add((request, target, maxConnections, streamType));
                return Task.FromResult(RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable));
            }

            public Task<RelaySession?> OpenSegmentAsync(
                RelayRequest request,
                string segment,
                CancellationToken cancellationToken = default)
                => Task.FromResult<RelaySession?>(null);
        }

        private sealed class FakeStreamProblemService : IStreamProblemService
        {
            public List<NewStreamProblem> Problems { get; } = [];

            public Task<StreamProblemPage> GetPageAsync(
                int page,
                int pageSize,
                string? search,
                Guid? streamId,
                DateTimeOffset? dateFrom,
                DateTimeOffset? dateTo,
                StreamProblemSortField sortBy,
                StreamProblemSortOrder sortOrder,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<long> ClearAllAsync(CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task RecordAsync(NewStreamProblem problem, CancellationToken cancellationToken = default)
            {
                Problems.Add(problem);
                return Task.CompletedTask;
            }
        }
    }
}
