using System.Text;
using Fluxy.Application.Archive.Services;
using Fluxy.Application.Archive.Utils;
using Fluxy.Core.Archive.Enums;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Archive.Repositories;
using Fluxy.Core.Archive.Utils;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streaming.Repositories;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.UnitTests.PublicAccess;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Archive
{
    /// <summary>
    /// Timeshift validation order and reason mapping, contiguous coverage, outward chunk snapping,
    /// Range 200/206/416, malformed/multiple Range, corrupt manifest fail-closed and the single
    /// Timeshift connection request.
    /// </summary>
    public sealed class TimeshiftServiceTests : IDisposable
    {
        private static readonly DateTimeOffset Now =
            new(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);

        private static readonly Guid SubscriptionId = Guid.NewGuid();
        private static readonly Guid BouquetId = Guid.NewGuid();

        private readonly string _root;
        private readonly Guid _streamId = Guid.NewGuid();
        private readonly FakeTimeProvider _time = new(Now);
        private readonly StreamingOptions _options;
        private readonly ArchiveOutputStore _store;
        private readonly Harness _harness;

        public TimeshiftServiceTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "fluxy-timeshift-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _options = new StreamingOptions { OutputRoot = _root };
            _store = new ArchiveOutputStore(_options);
            _harness = new Harness(_store, _time, _streamId, _options);
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Fact]
        public async Task ValidWindowSnapsOutwardAcrossRecordingsAndServesRange206WithTimeshiftConnection()
        {
            SeedChunkRecording(
                new DateTimeOffset(2026, 1, 10, 9, 59, 58, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 10, 10, 0, 30, TimeSpan.Zero),
                "AAAA");
            SeedChunkRecording(
                new DateTimeOffset(2026, 1, 10, 10, 0, 30, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 10, 10, 1, 5, TimeSpan.Zero),
                "BBBB");

            var outcome = await _harness.Service.OpenAsync(
                Request(duration: "1", startDate: "2026-01-10T10:00:00Z", range: "bytes=3-5"),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.Stream, outcome.Kind);
            var session = outcome.Session!;
            Assert.Equal(206, session.StatusCode);
            Assert.Equal("video/mp2t", session.ContentType);
            Assert.Equal(3, session.ContentLength);
            Assert.Equal("bytes 3-5/8", session.ContentRange);
            Assert.True(session.AcceptRanges);

            var bytes = await ReadAllAsync(session.Body, session.ContentLength!.Value);
            Assert.Equal("ABB", Encoding.ASCII.GetString(bytes));

            var request = Assert.Single(_harness.Connections.Requests);
            Assert.Equal(ConnectionStreamKind.Timeshift, request.StreamKind);
            Assert.Equal(_streamId, request.StreamId);
            Assert.Equal(4321, request.BroadcastPid);
            Assert.Equal(7, request.MaxConnections);
            Assert.Equal("203.0.113.5", request.Ip);

            await session.DisposeAsync();
            Assert.Single(_harness.Connections.Completed);
        }

        [Fact]
        public async Task NoRangeServesFullLogicalWindow200AndMalformedOrMultipleRangeIsIgnored()
        {
            SeedChunkRecording(
                new DateTimeOffset(2026, 1, 10, 9, 59, 58, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 10, 10, 0, 30, TimeSpan.Zero),
                "AAAA");
            SeedChunkRecording(
                new DateTimeOffset(2026, 1, 10, 10, 0, 30, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 10, 10, 1, 5, TimeSpan.Zero),
                "BBBB");

            foreach (var range in new[] { null, "nonsense", "bytes=0-1,3-4", "bytes=5-3" })
            {
                var outcome = await _harness.Service.OpenAsync(
                    Request(range: range),
                    TestContext.Current.CancellationToken);

                Assert.Equal(RelayOutcomeKind.Stream, outcome.Kind);
                var session = outcome.Session!;
                Assert.Equal(200, session.StatusCode);
                Assert.Null(session.ContentRange);
                Assert.Equal(8, session.ContentLength);
                Assert.True(session.AcceptRanges);
                Assert.Equal("AAAABBBB", Encoding.ASCII.GetString(
                    await ReadAllAsync(session.Body, 8)));
                await session.DisposeAsync();
            }
        }

        [Fact]
        public async Task UnsatisfiableRangeAnswers416WithoutConnectionRow()
        {
            SeedChunkRecording(
                new DateTimeOffset(2026, 1, 10, 10, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 10, 10, 1, 5, TimeSpan.Zero),
                "AAAA");

            var outcome = await _harness.Service.OpenAsync(
                Request(range: "bytes=8-9"),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.RangeNotSatisfiable, outcome.Kind);
            Assert.Equal("bytes */4", outcome.ContentRange);
            Assert.Empty(_harness.Connections.Requests);
            Assert.Empty(_harness.Connections.Completed);
        }

        [Fact]
        public async Task FutureGapAndUncoveredWindowsFailClosedBeforeAnyConnection()
        {
            SeedChunkRecording(
                new DateTimeOffset(2026, 1, 10, 10, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 10, 10, 0, 20, TimeSpan.Zero),
                "AAAA");
            SeedChunkRecording(
                new DateTimeOffset(2026, 1, 10, 10, 0, 30, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 10, 10, 1, 5, TimeSpan.Zero),
                "BBBB");

            var future = await _harness.Service.OpenAsync(
                Request(duration: "1", startDate: "2026-01-10T11:59:30Z"),
                TestContext.Current.CancellationToken);
            var gap = await _harness.Service.OpenAsync(
                Request(duration: "1", startDate: "2026-01-10T10:00:00Z"),
                TestContext.Current.CancellationToken);
            var uncovered = await _harness.Service.OpenAsync(
                Request(duration: "1", startDate: "2026-01-10T09:00:00Z"),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.NotFound, future.Kind);
            Assert.Equal(ApiRequestFailureReason.StreamUnavailable, future.FailureReason);
            Assert.Equal(ApiRequestFailureReason.StreamUnavailable, gap.FailureReason);
            Assert.Equal(ApiRequestFailureReason.StreamUnavailable, uncovered.FailureReason);
            Assert.Empty(_harness.Connections.Requests);
        }

        [Fact]
        public async Task CorruptOrMissingManifestFailsClosedBeforeConnection()
        {
            var row = SeedChunkRecording(
                new DateTimeOffset(2026, 1, 10, 10, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 10, 10, 1, 5, TimeSpan.Zero),
                "AAAA");
            File.WriteAllText(_store.ManifestPath(_streamId, row.Id), "not json");

            var outcome = await _harness.Service.OpenAsync(
                Request(), TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.NotFound, outcome.Kind);
            Assert.Equal(ApiRequestFailureReason.StreamUnavailable, outcome.FailureReason);
            Assert.Empty(_harness.Connections.Requests);
        }

        [Fact]
        public async Task VisibilityCapabilityAndParameterRefusalsMapToNeutralReasonsWithoutConnection()
        {
            _harness.Streaming.Target = null;
            var unknown = await _harness.Service.OpenAsync(
                Request(), TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.UnknownId, unknown.FailureReason);

            _harness.Streaming.Target = new ArchiveStreamTarget { Id = _streamId, ProcessPid = 4321 };
            var malformedId = await _harness.Service.OpenAsync(
                Request() with { TargetId = "not-a-guid" },
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.UnknownId, malformedId.FailureReason);

            _harness.Subscriptions.Detail = _harness.Detail with { OutputFormats = SubscriptionOutputFormat.Hls };
            var noTs = await _harness.Service.OpenAsync(
                Request(), TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.AuthFailed, noTs.FailureReason);

            _harness.Subscriptions.Detail = _harness.Detail;
            foreach (var request in new[]
            {
                Request(duration: "0"),
                Request(duration: "10081"),
                Request(duration: "x"),
                Request(startDate: "2026-01-10"),
                Request(startDate: "2026-13-10T10:00:00Z")
            })
            {
                var refusal = await _harness.Service.OpenAsync(
                    request,
                    TestContext.Current.CancellationToken);
                Assert.Equal(ApiRequestFailureReason.AuthFailed, refusal.FailureReason);
            }

            Assert.Empty(_harness.Connections.Requests);
        }

        [Fact]
        public async Task ConnectionLimitRefusalOpensNoRow()
        {
            SeedChunkRecording(
                new DateTimeOffset(2026, 1, 10, 10, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 10, 10, 2, 0, TimeSpan.Zero),
                "AAAA");
            _harness.Connections.LimitReached = true;

            var outcome = await _harness.Service.OpenAsync(
                Request(), TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.NotFound, outcome.Kind);
            Assert.Equal(ApiRequestFailureReason.TooManyConnections, outcome.FailureReason);
            Assert.Empty(_harness.Connections.Requests);
        }

        [Fact]
        public async Task OffsetStartDateIsHonoredAsAbsoluteInstant()
        {
            SeedChunkRecording(
                new DateTimeOffset(2026, 1, 10, 10, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 10, 10, 2, 0, TimeSpan.Zero),
                "AAAA");

            var outcome = await _harness.Service.OpenAsync(
                Request(startDate: "2026-01-10T12:00:00+02:00"),
                TestContext.Current.CancellationToken);

            Assert.Equal(RelayOutcomeKind.Stream, outcome.Kind);
            await outcome.Session!.DisposeAsync();
        }

        private TimeshiftRequest Request(
            string duration = "1",
            string startDate = "2026-01-10T10:00:00Z",
            string? range = null) => new()
        {
            SubscriptionId = SubscriptionId,
            TargetId = _streamId.ToString("D"),
            DurationMinutes = duration,
            StartDate = startDate,
            RawRangeHeader = range,
            ClientAddress = "203.0.113.5",
            UserAgent = "Player/1.0"
        };

        private ArchiveRecording SeedChunkRecording(
            DateTimeOffset start,
            DateTimeOffset end,
            string bytes)
        {
            var recordingId = Guid.NewGuid();
            var data = Encoding.ASCII.GetBytes(bytes);
            Directory.CreateDirectory(_store.RecordingDirectory(_streamId));
            File.WriteAllBytes(_store.RecordingPath(_streamId, recordingId), data);
            var manifest = new ArchiveManifest
            {
                Version = 1,
                RecordingId = recordingId,
                StreamId = _streamId,
                Chunks =
                [
                    new ArchiveChunk
                    {
                        Start = start,
                        End = end,
                        ByteOffset = 0,
                        ByteLength = data.Length
                    }
                ]
            };
            _store.WriteManifestAsync(_streamId, recordingId, manifest).GetAwaiter().GetResult();
            var row = new ArchiveRecording
            {
                Id = recordingId,
                StreamId = _streamId,
                StartedAt = start,
                EndedAt = end,
                SizeBytes = data.Length,
                Kind = ArchiveRecordingKind.Hourly
            };
            _harness.Archive.Rows.Add(row);
            return row;
        }

        private static async Task<byte[]> ReadAllAsync(Stream body, long length)
        {
            using var memory = new MemoryStream();
            var buffer = new byte[7];

            while (memory.Length < length)
            {
                var read = await body.ReadAsync(
                    buffer.AsMemory(0, (int)Math.Min(buffer.Length, length - memory.Length)),
                    TestContext.Current.CancellationToken);

                if (read == 0)
                {
                    break;
                }

                memory.Write(buffer, 0, read);
            }

            return memory.ToArray();
        }

        private sealed class Harness
        {
            public Harness(
                ArchiveOutputStore store,
                TimeProvider time,
                Guid streamId,
                StreamingOptions options)
            {
                _ = streamId;
                _ = options;

                Detail = new SubscriptionDetail
                {
                    Id = SubscriptionId,
                    UserId = Guid.NewGuid(),
                    Username = "owner",
                    Status = SubscriptionStatus.Active,
                    IsRestreamer = false,
                    IpWhitelist = [],
                    UserAgentWhitelist = [],
                    IsIspLock = false,
                    IsCountryLock = false,
                    IsTrial = false,
                    OutputFormats = SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls,
                    IsStbLock = false,
                    BouquetIds = [BouquetId],
                    CreatedAt = Now.AddDays(-1),
                    MaxConnections = 7
                };
                Subscriptions.Detail = Detail;
                Streaming.Target = new ArchiveStreamTarget { Id = streamId, ProcessPid = 4321 };
                Connections.Registry = Registry;
                Service = new TimeshiftService(
                    Subscriptions,
                    Streaming,
                    Archive,
                    Connections,
                    Registry,
                    store,
                    time,
                    NullLogger<TimeshiftService>.Instance);
            }

            public Fluxy.Application.Streaming.Services.ActiveRelayRegistry Registry { get; } = new();

            public SubscriptionDetail Detail { get; }

            public FakeSubscriptionRepository Subscriptions { get; } = new();

            public FakeStreamingRepository Streaming { get; } = new();

            public FakeArchiveRepository Archive { get; } = new();

            public FakeConnections Connections { get; } = new();

            public TimeshiftService Service { get; }
        }

        private sealed class FakeStreamingRepository : IStreamingRepository
        {
            public ArchiveStreamTarget? Target { get; set; }

            public Task<RelayTarget?> FindVisibleTargetAsync(RelayTargetKind kind, Guid id, IReadOnlyCollection<Guid> bouquetIds, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<ArchiveStreamTarget?> FindArchiveTargetAsync(Guid id, IReadOnlyCollection<Guid> bouquetIds, CancellationToken cancellationToken = default)
                => Task.FromResult(Target is not null && Target.Id == id ? Target : null);

            public Task<bool> SetActiveSourceIfChangedAsync(RelayTargetKind kind, Guid streamId, string activeSource, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();
        }

        private sealed class FakeArchiveRepository : IArchiveRecordingRepository
        {
            public List<ArchiveRecording> Rows { get; } = [];

            public Task<IReadOnlyList<ArchiveRecording>> ListCompletedOverlappingAsync(Guid streamId, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<ArchiveRecording>>(
                    Rows.Where(row => row.StreamId == streamId
                        && row.EndedAt is not null
                        && row.StartedAt < end
                        && row.EndedAt > start)
                        .OrderBy(row => row.StartedAt)
                        .ThenBy(row => row.Id)
                        .ToList());

            public Task AddAsync(ArchiveRecording recording, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> FinalizeAsync(Guid id, DateTimeOffset endedAt, long sizeBytes, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<ArchiveRecording>> ListActiveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<ArchiveRecording>> ListAllAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlySet<Guid>> ListReferencedIdsAsync(Guid streamId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> DeleteForStreamAsync(Guid streamId, bool completedOnly, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class FakeConnections : IRelayConnectionService
        {
            public Fluxy.Application.Streaming.Services.ActiveRelayRegistry Registry { get; set; } = new();

            public bool LimitReached { get; set; }

            public List<RelayConnectionRequest> Requests { get; } = [];

            public List<Guid> Completed { get; } = [];

            public Task<RelayConnectionAttempt> TryOpenAsync(RelayConnectionRequest request, CancellationToken cancellationToken = default)
            {
                if (LimitReached)
                {
                    return Task.FromResult(RelayConnectionAttempt.LimitReached());
                }

                Requests.Add(request);
                var id = Guid.NewGuid();
                Registry.TryRegister(id, request.SubscriptionId, request.StreamId, request.StreamKind, out _);
                return Task.FromResult(RelayConnectionAttempt.Open(id));
            }

            public Task CompleteAsync(Guid connectionId, CancellationToken cancellationToken = default)
            {
                Registry.Unregister(connectionId);
                Completed.Add(connectionId);
                return Task.CompletedTask;
            }
        }
    }
}
