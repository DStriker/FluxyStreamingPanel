using Fluxy.Application.Archive.Services;
using Fluxy.Application.Archive.Utils;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Archive.Enums;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Archive.Repositories;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Models;
using Fluxy.Core.Streams.ReadModels;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Streams.Rows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Archive
{
    /// <summary>
    /// Per-stream retention: ArchiveDays cutoff boundary, purge on 0/missing/non-permanent,
    /// active protection, orphan grace/startup cleanup, row-first file removal and error continuation.
    /// </summary>
    public sealed class ArchiveRetentionServiceTests : IDisposable
    {
        private static readonly DateTimeOffset Now =
            new(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);

        private readonly string _root;
        private readonly Guid _streamId = Guid.NewGuid();
        private readonly FakeArchiveRepository _archive = new();
        private readonly FakeStreams _streams = new();
        private readonly FakeTimeProvider _time = new(Now);
        private readonly StreamingOptions _options;
        private readonly ArchiveOutputStore _store;
        private readonly ArchiveRetentionService _retention;
        private readonly ServiceProvider _provider;

        public ArchiveRetentionServiceTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "fluxy-retention-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _options = new StreamingOptions
            {
                OutputRoot = _root,
                ArchiveOrphanGraceMinutes = 60
            };
            _store = new ArchiveOutputStore(_options);

            var services = new ServiceCollection();
            services.AddSingleton(_options);
            services.AddSingleton(_store);
            services.AddSingleton<TimeProvider>(_time);
            services.AddScoped<IVideoStreamRepository>(_ => _streams);
            services.AddScoped<IArchiveRecordingRepository>(_ => _archive);
            _provider = services.BuildServiceProvider();

            var scopes = _provider.GetRequiredService<IServiceScopeFactory>();
            var output = new StreamOutputStore(_options);
            var composer = new ArchiveRecordingComposer(
                scopes,
                _store,
                _options,
                _time,
                NullLogger<ArchiveRecordingComposer>.Instance);
            var supervisor = new ArchiveRecorderSupervisor(
                new NeverRunner(),
                output,
                _store,
                composer,
                new ActiveRelayRegistry(),
                scopes,
                _options,
                _time,
                NullLogger<ArchiveRecorderSupervisor>.Instance);
            _retention = new ArchiveRetentionService(
                scopes,
                _store,
                supervisor,
                _options,
                _time,
                NullLogger<ArchiveRetentionService>.Instance);
        }

        public void Dispose()
        {
            _provider.Dispose();

            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Fact]
        public async Task ExpiredRowsAreDeletedRowFirstAndBoundaryRecentAndActiveSurvive()
        {
            _streams.Rows[_streamId] = Stream(_streamId, VideoStreamType.Permanent, 2);
            var expired = Row(_streamId, Now.AddDays(-2).AddMinutes(-10), Now.AddDays(-2).AddMinutes(-1));
            var boundary = Row(_streamId, Now.AddDays(-2).AddMinutes(-1), Now.AddDays(-2));
            var recent = Row(_streamId, Now.AddDays(-1), Now.AddHours(-23));
            var active = Row(_streamId, Now.AddDays(-5), endedAt: null);
            _archive.Rows.AddRange([expired, boundary, recent, active]);
            var files = new[] { expired, boundary, recent, active }
                .ToDictionary(row => row.Id, row => CreateFiles(_streamId, row.Id));

            await _retention.RunSweepAsync(startup: false, TestContext.Current.CancellationToken);

            Assert.Equal(
                new[] { boundary.Id, recent.Id, active.Id }.OrderBy(id => id).ToArray(),
                _archive.Rows.Select(row => row.Id).OrderBy(id => id).ToArray());
            Assert.False(File.Exists(files[expired.Id]));
            Assert.False(File.Exists(files[expired.Id] + ".json"));
            Assert.True(File.Exists(files[boundary.Id]));
            Assert.True(File.Exists(files[recent.Id]));
            Assert.True(File.Exists(files[active.Id]));
        }

        [Fact]
        public async Task DisabledMissingAndNonPermanentStreamsPurgeCompletedRowsButKeepActive()
        {
            var disabled = Guid.NewGuid();
            var missing = Guid.NewGuid();
            var nonPermanent = Guid.NewGuid();
            _streams.Rows[disabled] = Stream(disabled, VideoStreamType.Permanent, 0);
            _streams.Rows[nonPermanent] = Stream(nonPermanent, VideoStreamType.OnDemand, 7);

            var disabledCompleted = Row(disabled, Now.AddMinutes(-10), Now.AddMinutes(-5));
            var disabledActive = Row(disabled, Now.AddMinutes(-20), null);
            var missingCompleted = Row(missing, Now.AddMinutes(-10), Now.AddMinutes(-5));
            var nonPermanentCompleted = Row(nonPermanent, Now.AddMinutes(-10), Now.AddMinutes(-5));
            _archive.Rows.AddRange([disabledCompleted, disabledActive, missingCompleted, nonPermanentCompleted]);

            await _retention.RunSweepAsync(startup: false, TestContext.Current.CancellationToken);

            Assert.Equal(disabledActive.Id, Assert.Single(_archive.Rows).Id);
        }

        [Fact]
        public async Task OrphanFilesHonorGraceAndStartupCleansImmediatelyWhileReferencedStay()
        {
            _streams.Rows[_streamId] = Stream(_streamId, VideoStreamType.Permanent, 7);
            var active = Row(_streamId, Now.AddHours(-5), endedAt: null);
            _archive.Rows.Add(active);
            var activeFile = CreateFiles(_streamId, active.Id);
            File.SetLastWriteTimeUtc(activeFile, Now.UtcDateTime.AddDays(-10));

            var oldOrphan = CreateOrphan(_streamId, Guid.NewGuid());
            File.SetLastWriteTimeUtc(oldOrphan, Now.UtcDateTime.AddMinutes(-61));
            var newOrphan = CreateOrphan(_streamId, Guid.NewGuid());
            File.SetLastWriteTimeUtc(newOrphan, Now.UtcDateTime.AddMinutes(-1));

            await _retention.RunSweepAsync(startup: false, TestContext.Current.CancellationToken);

            Assert.True(File.Exists(activeFile));
            Assert.False(File.Exists(oldOrphan));
            Assert.True(File.Exists(newOrphan));

            await _retention.RunSweepAsync(startup: true, TestContext.Current.CancellationToken);

            Assert.False(File.Exists(newOrphan));
            Assert.True(File.Exists(activeFile));
        }

        [Fact]
        public async Task FailedDeleteIsLoggedAndOtherRowsAndStreamsContinue()
        {
            var brokenId = Guid.NewGuid();
            var goodId = Guid.NewGuid();
            _archive.Rows.Add(Row(brokenId, Now.AddDays(-5), Now.AddDays(-4)) with { Id = brokenId });
            _archive.Rows.Add(Row(goodId, Now.AddDays(-5), Now.AddDays(-4)) with { Id = goodId });
            _streams.Rows[brokenId] = Stream(brokenId, VideoStreamType.Permanent, 0);
            _streams.Rows[goodId] = Stream(goodId, VideoStreamType.Permanent, 0);
            _archive.ThrowFor = brokenId;

            await _retention.RunSweepAsync(startup: true, TestContext.Current.CancellationToken);

            Assert.Equal(brokenId, Assert.Single(_archive.Rows).Id);
        }

        [Fact]
        public async Task StreamReadFailureSkipsPurgeAndKeepsRowsAndFiles()
        {
            var completed = Row(_streamId, Now.AddDays(-10), Now.AddDays(-9));
            _archive.Rows.Add(completed);
            var file = CreateFiles(_streamId, completed.Id);
            _streams.ThrowFor = _streamId;

            await _retention.RunSweepAsync(startup: false, TestContext.Current.CancellationToken);

            Assert.NotNull(_archive.Rows.SingleOrDefault(row => row.Id == completed.Id));
            Assert.True(File.Exists(file));
            Assert.True(File.Exists(file + ".json"));
        }

        [Fact]
        public async Task OrphanTempManifestIsCleanedWhileReferencedMediaAndManifestStay()
        {
            _streams.Rows[_streamId] = Stream(_streamId, VideoStreamType.Permanent, 7);
            var active = Row(_streamId, Now.AddHours(-1), endedAt: null);
            _archive.Rows.Add(active);
            var media = CreateFiles(_streamId, active.Id);
            var manifest = media + ".json";
            var temp = manifest + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temp, "{}");
            File.SetLastWriteTimeUtc(temp, Now.UtcDateTime.AddHours(-2));

            await _retention.RunSweepAsync(startup: false, TestContext.Current.CancellationToken);

            Assert.True(File.Exists(media));
            Assert.True(File.Exists(manifest));
            Assert.False(File.Exists(temp));
        }

        [Fact]
        public async Task HugeArchiveDaysDoesNotCrashTheSweepAndKeepsCompletedRows()
        {
            _streams.Rows[_streamId] = Stream(_streamId, VideoStreamType.Permanent, int.MaxValue);
            var completed = Row(_streamId, Now.AddDays(-10), Now.AddDays(-9));
            _archive.Rows.Add(completed);

            await _retention.RunSweepAsync(startup: false, TestContext.Current.CancellationToken);

            Assert.Single(_archive.Rows);
        }

        [Fact]
        public async Task StaleIngestDirectoryIsRemovedWhilePersistedRecorderDirectoryStays()
        {
            var stale = _store.IngestDirectory(Guid.NewGuid());
            var keptStream = Guid.NewGuid();
            var kept = _store.IngestDirectory(keptStream);
            Directory.CreateDirectory(stale);
            Directory.CreateDirectory(kept);
            _streams.RecorderStates.Add(new VideoStreamArchiveRecorderState
            {
                Id = keptStream,
                Type = VideoStreamType.Permanent,
                ArchiveRecorderPid = 123
            });

            await _retention.RunSweepAsync(startup: false, TestContext.Current.CancellationToken);

            Assert.False(Directory.Exists(stale));
            Assert.True(Directory.Exists(kept));
        }

        private string CreateFiles(Guid streamId, Guid recordingId)
        {
            Directory.CreateDirectory(_store.RecordingDirectory(streamId));
            var path = _store.RecordingPath(streamId, recordingId);
            File.WriteAllBytes(path, [1, 2, 3, 4]);
            File.WriteAllText(path + ".json", "{}");
            return path;
        }

        private string CreateOrphan(Guid streamId, Guid recordingId)
            => CreateFiles(streamId, recordingId);

        private static VideoStream Stream(Guid id, VideoStreamType type, int archiveDays) => new()
        {
            Id = id,
            Name = "S",
            Status = VideoStreamStatus.Running,
            Type = type,
            CategoryId = Guid.NewGuid(),
            CategoryName = "C",
            DelayMinutes = 0,
            ArchiveDays = archiveDays,
            Sources = ["https://example.test/a.ts"],
            Files = []
        };

        private static ArchiveRecording Row(
            Guid streamId,
            DateTimeOffset startedAt,
            DateTimeOffset? endedAt) => new()
        {
            Id = Guid.NewGuid(),
            StreamId = streamId,
            StartedAt = startedAt,
            EndedAt = endedAt,
            SizeBytes = endedAt is null ? 0 : 4,
            Kind = ArchiveRecordingKind.Hourly
        };

        private sealed class NeverRunner : IStreamProcessRunner
        {
            public Task<FfmpegAvailability> CheckAsync(CancellationToken cancellationToken = default)
                => Task.FromResult(FfmpegAvailability.Missing());
            public Task<IStreamProcessHandle> StartAsync(StreamProcessSpec spec, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();
            public Task<ManagedProcessInspection> InspectAsync(int pid, string outputMarker, CancellationToken cancellationToken = default)
                => Task.FromResult(ManagedProcessInspection.Missing(pid));
            public Task TerminateAsync(int pid, string outputMarker, CancellationToken cancellationToken = default)
                => Task.CompletedTask;
        }

        private sealed class FakeArchiveRepository : IArchiveRecordingRepository
        {
            public List<ArchiveRecording> Rows { get; } = [];

            public Guid? ThrowFor { get; set; }

            public Task AddAsync(ArchiveRecording recording, CancellationToken cancellationToken = default)
            {
                Rows.Add(recording);
                return Task.CompletedTask;
            }

            public Task<bool> FinalizeAsync(Guid id, DateTimeOffset endedAt, long sizeBytes, CancellationToken cancellationToken = default)
                => Task.FromResult(false);

            public Task<IReadOnlyList<ArchiveRecording>> ListCompletedOverlappingAsync(Guid streamId, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<ArchiveRecording>>([]);

            public Task<IReadOnlyList<ArchiveRecording>> ListActiveAsync(CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<ArchiveRecording>>(Rows.Where(row => row.EndedAt is null).ToList());

            public Task<IReadOnlyList<ArchiveRecording>> ListAllAsync(CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<ArchiveRecording>>(Rows.ToList());

            public Task<IReadOnlySet<Guid>> ListReferencedIdsAsync(Guid streamId, CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlySet<Guid>>(Rows.Where(row => row.StreamId == streamId).Select(row => row.Id).ToHashSet());

            public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
            {
                if (ThrowFor == id)
                {
                    throw new InvalidOperationException("forced delete failure");
                }

                return Task.FromResult(Rows.RemoveAll(row => row.Id == id) > 0);
            }

            public Task<int> DeleteForStreamAsync(Guid streamId, bool completedOnly, CancellationToken cancellationToken = default)
                => Task.FromResult(Rows.RemoveAll(row => row.StreamId == streamId && (!completedOnly || row.EndedAt is not null)));
        }

        private sealed class FakeStreams : IVideoStreamRepository
        {
            public Dictionary<Guid, VideoStream?> Rows { get; } = [];

            public Guid? ThrowFor { get; set; }

            public List<VideoStreamArchiveRecorderState> RecorderStates { get; } = [];

            public Task<VideoStream?> GetAsync(Guid id, CancellationToken cancellationToken = default)
            {
                if (ThrowFor == id)
                {
                    throw new InvalidOperationException("forced stream read failure");
                }

                return Task.FromResult(Rows.TryGetValue(id, out var row) ? row : null);
            }

            public Task<VideoStream?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<VideoStreamPage> GetPageAsync(int page, int pageSize, string? search, Guid? categoryId, VideoStreamStatus? status, VideoStreamType? type, VideoStreamSortField sortBy, VideoStreamSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> CategoryIsUsableAsync(Guid categoryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> IsNameTakenAsync(string name, Guid categoryId, Guid? exceptStream, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<VideoStreamImportRow>> GetImportRowsAsync(Guid categoryId, IReadOnlyCollection<string> names, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task UpdateRangeAsync(IReadOnlyList<VideoStreamBatchUpdate> updates, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Guid> AddAsync(VideoStreamWrite stream, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<Guid>> AddRangeAsync(IReadOnlyList<VideoStreamWrite> streams, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> UpdateAsync(Guid id, VideoStreamWrite stream, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<VideoStreamStatus?> SetStatusAsync(Guid id, VideoStreamStatus status, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<VideoStreamStatus?> SetRunningWithProcessAsync(Guid id, int? pid, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<VideoStreamStatus?> SetStoppedAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> SetProcessPidAsync(Guid id, int? pid, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> SetArchiveRecorderPidAsync(Guid id, int? pid, CancellationToken cancellationToken = default) => Task.FromResult(true);
            public Task<IReadOnlyList<VideoStreamArchiveRecorderState>> ReadArchiveRecorderStatesAsync(CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<VideoStreamArchiveRecorderState>>(RecorderStates.ToList());
            public Task<bool> ClearActiveSourceAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<VideoStreamProcessState>> ReadProcessStatesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<VideoStreamStatusCountRow>> ReadStatusCountsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }
    }
}
