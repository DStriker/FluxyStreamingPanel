using System.Text;
using Fluxy.Application.Archive.Services;
using Fluxy.Application.Archive.Utils;
using Fluxy.Core.Archive.Enums;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Archive.Repositories;
using Fluxy.Core.Content.Commands;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Models;
using Fluxy.Core.Streams.ReadModels;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Streams.Rows;
using Fluxy.UnitTests.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fluxy.UnitTests.Archive
{
    /// <summary>
    /// Composer chunk commit rules: highest active chunk excluded while running, flush commits
    /// complete chunks, invalid sequences fail, EPG/hourly/cap splits create new files, and the
    /// manifest/media stay consistent.
    /// </summary>
    public sealed class ArchiveRecordingComposerTests : IDisposable
    {
        private static readonly DateTimeOffset RecorderStart =
            new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

        private readonly string _root;
        private readonly Guid _streamId = Guid.NewGuid();
        private readonly Harness _harness;

        public ArchiveRecordingComposerTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "fluxy-composer-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _harness = new Harness(_root);
        }

        public void Dispose()
        {
            _harness.Dispose();

            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Fact]
        public async Task FlushCommitsAllCompleteChunksFinalizesRowAndDeletesIngestChunks()
        {
            WriteCsv(
                ("chunk_000000.ts", "AAAA", 0, 2),
                ("chunk_000001.ts", "BBBBBB", 2, 4));

            using var flush = new CancellationTokenSource();
            flush.Cancel();
            var result = await _harness.Composer.RunAsync(Context(), flush.Token);

            Assert.False(result.Failed);
            var row = Assert.Single(_harness.Archive.Rows);
            Assert.NotNull(row.EndedAt);
            Assert.Equal(RecorderStart.AddSeconds(4), row.EndedAt);
            Assert.Equal(10, row.SizeBytes);
            Assert.Equal(ArchiveRecordingKind.Hourly, row.Kind);
            Assert.Equal("AAAABBBB" + "BB", Encoding.ASCII.GetString(File.ReadAllBytes(_harness.Store.RecordingPath(_streamId, row.Id))));

            Assert.True(_harness.Store.TryLoadValidRecording(_streamId, row.Id, out _, out var manifest, out var total));
            Assert.Equal(10, total);
            Assert.Equal(2, manifest!.Chunks.Length);
            Assert.Equal(0, manifest.Chunks[0].ByteOffset);
            Assert.Equal(4, manifest.Chunks[1].ByteOffset);
            Assert.False(File.Exists(Path.Combine(_harness.Store.IngestDirectory(_streamId), "chunk_000000.ts")));
            Assert.False(File.Exists(Path.Combine(_harness.Store.IngestDirectory(_streamId), "chunk_000001.ts")));
        }

        [Fact]
        public async Task HighestNumberedChunkStaysExcludedWhileRecorderIsAlive()
        {
            WriteCsv(
                ("chunk_000000.ts", "FIRST", 0, 2),
                ("chunk_000001.ts", "SECOND", 2, 4));

            using var flush = new CancellationTokenSource();
            var task = _harness.Composer.RunAsync(Context(), flush.Token);

            await WaitUntilAsync(() =>
                _harness.Archive.Rows.Count == 1
                && _harness.Store.TryLoadValidRecording(_streamId, _harness.Archive.Rows[0].Id, out _, out var manifest, out _)
                && manifest!.Chunks.Length == 1);

            var active = Assert.Single(_harness.Archive.Rows);
            Assert.Null(active.EndedAt);
            Assert.Equal(5, new FileInfo(_harness.Store.RecordingPath(_streamId, active.Id)).Length);
            Assert.True(File.Exists(Path.Combine(_harness.Store.IngestDirectory(_streamId), "chunk_000001.ts")));

            flush.Cancel();
            var result = await task;

            Assert.False(result.Failed);
            var finalized = Assert.Single(_harness.Archive.Rows);
            Assert.Equal(RecorderStart.AddSeconds(4), finalized.EndedAt);
            Assert.Equal(11, finalized.SizeBytes);
            Assert.Equal("FIRSTSECOND", Encoding.ASCII.GetString(File.ReadAllBytes(_harness.Store.RecordingPath(_streamId, finalized.Id))));
        }

        [Fact]
        public async Task UnreadableCsvFailsRunAndFinalizesLastCommittedChunk()
        {
            WriteCsv(
                ("chunk_000000.ts", "FIRST", 0, 2),
                ("chunk_000001.ts", "SECOND", 2, 4));

            using var flush = new CancellationTokenSource();
            var task = _harness.Composer.RunAsync(Context(), flush.Token);

            await WaitUntilAsync(() =>
                _harness.Archive.Rows.Count == 1
                && _harness.Store.TryLoadValidRecording(_streamId, _harness.Archive.Rows[0].Id, out _, out var manifest, out _)
                && manifest!.Chunks.Length == 1);

            var csvPath = Path.Combine(_harness.Store.IngestDirectory(_streamId), "segments.csv");

            try
            {
                // Replacing the CSV with a directory is an unreadable path on every OS, avoiding
                // Windows-specific FileShare.None locking semantics in this regression test.
                File.Delete(csvPath);
                Directory.CreateDirectory(csvPath);
                var result = await task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

                Assert.True(result.Failed);
                var finalized = Assert.Single(_harness.Archive.Rows);
                Assert.NotNull(finalized.EndedAt);
                Assert.Equal(RecorderStart.AddSeconds(2), finalized.EndedAt);
                Assert.Equal(5, finalized.SizeBytes);
                Assert.Equal("FIRST", Encoding.ASCII.GetString(File.ReadAllBytes(_harness.Store.RecordingPath(_streamId, finalized.Id))));
                Assert.True(_harness.Store.TryLoadValidRecording(_streamId, finalized.Id, out _, out var manifest, out _));
                Assert.Single(manifest!.Chunks);
            }
            finally
            {
                flush.Cancel();
            }
        }

        [Fact]
        public async Task InvalidNonMonotonicCsvSequenceFailsRunWithoutRows()
        {
            WriteCsv(
                ("chunk_000000.ts", "AAAA", 0, 2),
                ("chunk_000001.ts", "BBBB", 1, 3));

            using var flush = new CancellationTokenSource();
            flush.Cancel();
            var result = await _harness.Composer.RunAsync(Context(), flush.Token);

            Assert.True(result.Failed);
            Assert.Empty(_harness.Archive.Rows);
        }

        [Fact]
        public async Task IncompleteFinalChunkIsDiscardedOnFlush()
        {
            var ingest = _harness.Store.PrepareIngestDirectory(_streamId);
            File.WriteAllBytes(Path.Combine(ingest, "chunk_000000.ts"), Encoding.ASCII.GetBytes("GOOD"));
            WriteCsvLines(
                "chunk_000000.ts,0,2",
                "chunk_000001.ts,2,4",
                "garbage line");

            using var flush = new CancellationTokenSource();
            flush.Cancel();
            var result = await _harness.Composer.RunAsync(Context(), flush.Token);

            Assert.False(result.Failed);
            var row = Assert.Single(_harness.Archive.Rows);
            Assert.Equal(RecorderStart.AddSeconds(2), row.EndedAt);
            Assert.Equal(4, row.SizeBytes);
            Assert.True(_harness.Store.TryLoadValidRecording(_streamId, row.Id, out _, out var manifest, out _));
            Assert.Single(manifest!.Chunks);
        }

        [Fact]
        public async Task EpgChangeSplitsFilesWithSnapshotMetadata()
        {
            var sourceId = Guid.NewGuid();
            var first = Programme(sourceId, "channel", RecorderStart, RecorderStart.AddSeconds(2), "A");
            var second = Programme(sourceId, "channel", RecorderStart.AddSeconds(2), RecorderStart.AddSeconds(4), "B");
            _harness.Stream = _harness.Stream with { EpgSourceId = sourceId, EpgChannelKey = "channel" };
            _harness.Epg.Lookup = instant => instant < RecorderStart.AddSeconds(2) ? first : second;
            WriteCsv(
                ("chunk_000000.ts", "AAAA", 0, 2),
                ("chunk_000001.ts", "BBBB", 2, 4));

            using var flush = new CancellationTokenSource();
            flush.Cancel();
            var result = await _harness.Composer.RunAsync(Context(), flush.Token);

            Assert.False(result.Failed);
            Assert.Equal(2, _harness.Archive.Rows.Count);
            Assert.All(_harness.Archive.Rows, row => Assert.Equal(ArchiveRecordingKind.EpgProgramme, row.Kind));
            Assert.Equal("A", _harness.Archive.Rows[0].ProgrammeTitle);
            Assert.Equal(first.Id, _harness.Archive.Rows[0].ProgrammeEpgDataId);
            Assert.Equal("B", _harness.Archive.Rows[1].ProgrammeTitle);
            Assert.Equal(second.Id, _harness.Archive.Rows[1].ProgrammeEpgDataId);
            Assert.Equal(RecorderStart.AddSeconds(2), _harness.Archive.Rows[0].EndedAt);
            Assert.Equal(RecorderStart.AddSeconds(4), _harness.Archive.Rows[1].EndedAt);
            Assert.Equal("AAAA", Encoding.ASCII.GetString(File.ReadAllBytes(_harness.Store.RecordingPath(_streamId, _harness.Archive.Rows[0].Id))));
            Assert.Equal("BBBB", Encoding.ASCII.GetString(File.ReadAllBytes(_harness.Store.RecordingPath(_streamId, _harness.Archive.Rows[1].Id))));
        }

        [Fact]
        public async Task EpgGapFallsBackToHourlyAndLaterProgrammeStartsNewFile()
        {
            var sourceId = Guid.NewGuid();
            var programme = Programme(sourceId, "channel", RecorderStart, RecorderStart.AddSeconds(10), "A");
            _harness.Stream = _harness.Stream with { EpgSourceId = sourceId, EpgChannelKey = "channel" };
            _harness.Epg.Lookup = instant => instant == RecorderStart.AddSeconds(2) ? null : programme;
            WriteCsv(
                ("chunk_000000.ts", "AAAAAAAA", 0, 2),
                ("chunk_000001.ts", "BBBB", 2, 4),
                ("chunk_000002.ts", "CCCC", 4, 6));

            using var flush = new CancellationTokenSource();
            flush.Cancel();
            var result = await _harness.Composer.RunAsync(Context(), flush.Token);

            Assert.False(result.Failed);
            Assert.Equal(3, _harness.Archive.Rows.Count);
            Assert.Equal(ArchiveRecordingKind.EpgProgramme, _harness.Archive.Rows[0].Kind);
            Assert.Equal(ArchiveRecordingKind.Hourly, _harness.Archive.Rows[1].Kind);
            Assert.Null(_harness.Archive.Rows[1].ProgrammeTitle);
            Assert.Equal(ArchiveRecordingKind.EpgProgramme, _harness.Archive.Rows[2].Kind);
            Assert.NotEqual(_harness.Archive.Rows[0].Id, _harness.Archive.Rows[2].Id);
        }

        [Fact]
        public async Task HourlyHourBoundaryStartsNewFile()
        {
            _harness.Archive.Rows.Clear();
            var start = new DateTimeOffset(2026, 1, 1, 10, 59, 59, TimeSpan.Zero);
            WriteCsv(
                ("chunk_000000.ts", "AAAA", 0, 2),
                ("chunk_000001.ts", "BBBB", 2, 4));

            using var flush = new CancellationTokenSource();
            flush.Cancel();
            var result = await _harness.Composer.RunAsync(Context(start), flush.Token);

            Assert.False(result.Failed);
            Assert.Equal(2, _harness.Archive.Rows.Count);
            Assert.Equal(ArchiveRecordingKind.Hourly, _harness.Archive.Rows[0].Kind);
            Assert.Equal(ArchiveRecordingKind.Hourly, _harness.Archive.Rows[1].Kind);
            Assert.NotEqual(_harness.Archive.Rows[0].StartedAt.Hour, _harness.Archive.Rows[1].StartedAt.Hour);
        }

        [Fact]
        public async Task MaxDurationCapStartsNewRecordingWithTheSameBucketMetadata()
        {
            _harness.Options.ArchiveMaxRecordingMinutes = 1;
            WriteCsv(
                ("chunk_000000.ts", "AAAA", 0, 2),
                ("chunk_000001.ts", "BBBB", 60, 62));

            using var flush = new CancellationTokenSource();
            flush.Cancel();
            var result = await _harness.Composer.RunAsync(Context(), flush.Token);

            Assert.False(result.Failed);
            Assert.Equal(2, _harness.Archive.Rows.Count);
            Assert.NotEqual(_harness.Archive.Rows[0].Id, _harness.Archive.Rows[1].Id);
            Assert.Equal(ArchiveRecordingKind.Hourly, _harness.Archive.Rows[0].Kind);
            Assert.Equal(ArchiveRecordingKind.Hourly, _harness.Archive.Rows[1].Kind);
            Assert.Equal(_harness.Archive.Rows[0].StartedAt.Hour, _harness.Archive.Rows[1].StartedAt.Hour);
            Assert.Equal(RecorderStart.AddSeconds(2), _harness.Archive.Rows[0].EndedAt);
            Assert.Equal(RecorderStart.AddSeconds(62), _harness.Archive.Rows[1].EndedAt);
            Assert.Equal("BBBB", Encoding.ASCII.GetString(File.ReadAllBytes(_harness.Store.RecordingPath(_streamId, _harness.Archive.Rows[1].Id))));
        }

        private ArchiveComposerContext Context(DateTimeOffset? start = null) => new()
        {
            StreamId = _streamId,
            IngestDirectory = _harness.Store.IngestDirectory(_streamId),
            RecorderStartedAtUtc = start ?? RecorderStart
        };

        private void WriteCsv(params (string Name, string Bytes, double Start, double End)[] chunks)
        {
            var ingest = _harness.Store.PrepareIngestDirectory(_streamId);

            foreach (var chunk in chunks)
            {
                File.WriteAllBytes(Path.Combine(ingest, chunk.Name), Encoding.ASCII.GetBytes(chunk.Bytes));
            }

            WriteCsvLines(chunks.Select(chunk => $"{chunk.Name},{chunk.Start},{chunk.End}").ToArray());
        }

        private void WriteCsvLines(params string[] lines)
        {
            var ingest = _harness.Store.IngestDirectory(_streamId);
            Directory.CreateDirectory(ingest);
            File.WriteAllText(
                Path.Combine(ingest, "segments.csv"),
                string.Join("\n", lines) + "\n");
        }

        private static EpgData Programme(
            Guid sourceId,
            string channel,
            DateTimeOffset start,
            DateTimeOffset end,
            string title) => new()
        {
            Id = Guid.NewGuid(),
            SourceId = sourceId,
            ChannelId = channel,
            Title = title,
            StartDate = start,
            EndDate = end
        };

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);

            while (DateTime.UtcNow < deadline)
            {
                if (condition())
                {
                    return;
                }

                await Task.Delay(15);
            }

            Assert.Fail("Condition was not reached in time.");
        }

        private sealed class Harness : IDisposable
        {
            private readonly ServiceProvider _provider;

            public Harness(string root)
            {
                Options = new StreamingOptions
                {
                    OutputRoot = root,
                    ArchiveComposerPollMilliseconds = 15
                };
                Store = new ArchiveOutputStore(Options);
                Provider = new ServiceCollection();
                Provider.AddSingleton(Options);
                Provider.AddSingleton(Store);
                Provider.AddSingleton<TimeProvider>(TimeProvider.System);
                Provider.AddSingleton<Fluxy.Core.Settings.Interfaces.ISettingsSnapshotProvider>(
                    new FakeSettingsSnapshotProvider());
                Provider.AddScoped<IVideoStreamRepository>(_ => new FakeStreams(this));
                Provider.AddScoped<IEpgDataRepository>(_ => Epg);
                Provider.AddScoped<IArchiveRecordingRepository>(_ => Archive);
                Provider.AddScoped<IUnitOfWork>(_ => new FakeUnitOfWork());
                Provider.AddScoped<ArchiveBucketPolicy>();
                _provider = Provider.BuildServiceProvider();
                Composer = new ArchiveRecordingComposer(
                    _provider.GetRequiredService<IServiceScopeFactory>(),
                    Store,
                    Options,
                    TimeProvider.System,
                    NullLogger<ArchiveRecordingComposer>.Instance);
            }

            public StreamingOptions Options { get; }

            public ArchiveOutputStore Store { get; }

            public ServiceCollection Provider { get; }

            public FakeArchiveRepository Archive { get; } = new();

            public FakeEpgRepository Epg { get; } = new();

            public VideoStream Stream { get; set; } = new()
            {
                Id = Guid.Empty,
                Name = "News",
                Status = VideoStreamStatus.Running,
                Type = VideoStreamType.Permanent,
                CategoryId = Guid.NewGuid(),
                CategoryName = "C",
                DelayMinutes = 0,
                ArchiveDays = 7,
                Sources = ["https://example.test/a.ts"],
                Files = []
            };

            public ArchiveRecordingComposer Composer { get; }

            public void Dispose() => _provider.Dispose();

            private sealed class FakeStreams : IVideoStreamRepository
            {
                private readonly Harness _owner;

                public FakeStreams(Harness owner) => _owner = owner;

                public Task<VideoStream?> GetAsync(Guid id, CancellationToken cancellationToken = default)
                    => Task.FromResult<VideoStream?>(_owner.Stream with { Id = id });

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
                public Task<bool> SetArchiveRecorderPidAsync(Guid id, int? pid, CancellationToken cancellationToken = default) => throw new NotSupportedException();
                public Task<IReadOnlyList<VideoStreamArchiveRecorderState>> ReadArchiveRecorderStatesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
                public Task<bool> ClearActiveSourceAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
                public Task<IReadOnlyList<VideoStreamProcessState>> ReadProcessStatesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
                public Task<IReadOnlyList<VideoStreamStatusCountRow>> ReadStatusCountsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            }
        }

        private sealed class FakeEpgRepository : IEpgDataRepository
        {
            public Func<DateTimeOffset, EpgData?> Lookup { get; set; } = _ => null;

            public Task<EpgData?> FindProgrammeAtAsync(Guid sourceId, string channelKey, DateTimeOffset instant, CancellationToken cancellationToken = default)
            {
                var found = Lookup(instant);
                return Task.FromResult(
                    found is not null
                    && found.SourceId == sourceId
                    && found.ChannelId == channelKey
                    && found.StartDate <= instant
                    && found.EndDate > instant
                        ? found
                        : null);
            }

            public Task<IReadOnlyList<EpgRefreshSourceRow>> ListRefreshTargetsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task ReplaceForSourceAsync(Guid sourceId, IReadOnlyList<EpgData> programmes, DateTimeOffset refreshedAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> PruneAsync(Guid sourceId, DateTimeOffset cutoff, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> PruneUnusedAsync(Guid sourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> ClearRawDataAsync(Guid sourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<EpgGuideChannelRow>> ListGuideChannelsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<EpgData>> ListProgrammesAsync(IReadOnlyCollection<EpgGuideMapping> mappings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<EpgPlaylistAccessRow?> GetPlaylistAccessAsync(string playlistId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class FakeArchiveRepository : IArchiveRecordingRepository
        {
            public List<ArchiveRecording> Rows { get; } = [];

            public Task AddAsync(ArchiveRecording recording, CancellationToken cancellationToken = default)
            {
                Rows.Add(recording);
                return Task.CompletedTask;
            }

            public Task<bool> FinalizeAsync(Guid id, DateTimeOffset endedAt, long sizeBytes, CancellationToken cancellationToken = default)
            {
                var index = Rows.FindIndex(row => row.Id == id && row.EndedAt is null);

                if (index < 0)
                {
                    return Task.FromResult(false);
                }

                Rows[index] = Rows[index] with { EndedAt = endedAt, SizeBytes = sizeBytes };
                return Task.FromResult(true);
            }

            public Task<IReadOnlyList<ArchiveRecording>> ListCompletedOverlappingAsync(Guid streamId, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<ArchiveRecording>>(Rows.Where(row => row.StreamId == streamId && row.EndedAt is not null && row.StartedAt < end && row.EndedAt > start).OrderBy(row => row.StartedAt).ThenBy(row => row.Id).ToList());

            public Task<IReadOnlyList<ArchiveRecording>> ListActiveAsync(CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<ArchiveRecording>>(Rows.Where(row => row.EndedAt is null).ToList());

            public Task<IReadOnlyList<ArchiveRecording>> ListAllAsync(CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<ArchiveRecording>>(Rows.ToList());

            public Task<IReadOnlySet<Guid>> ListReferencedIdsAsync(Guid streamId, CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlySet<Guid>>(Rows.Where(row => row.StreamId == streamId).Select(row => row.Id).ToHashSet());

            public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
                => Task.FromResult(Rows.RemoveAll(row => row.Id == id) > 0);

            public Task<int> DeleteForStreamAsync(Guid streamId, bool completedOnly, CancellationToken cancellationToken = default)
            {
                var removed = Rows.RemoveAll(row => row.StreamId == streamId && (!completedOnly || row.EndedAt is not null));
                return Task.FromResult(removed);
            }
        }

        private sealed class FakeUnitOfWork : IUnitOfWork
        {
            public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
            public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default) => work(cancellationToken);
        }
    }
}
