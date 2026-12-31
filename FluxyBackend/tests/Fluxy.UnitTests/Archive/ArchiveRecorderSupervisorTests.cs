using System.Text;
using Fluxy.Application.Archive.Services;
using Fluxy.Application.Archive.Utils;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Archive.Repositories;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Interfaces;
using Fluxy.Core.Streams.Models;
using Fluxy.Core.Streams.ReadModels;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Streams.Rows;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Subscriptions.Rows;
using Fluxy.UnitTests.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fluxy.UnitTests.Archive
{
    /// <summary>
    /// Recorder supervisor and hook lifecycle: start only for Running Permanent with ArchiveDays,
    /// idempotence, PID persistence, stop/cleanup, unexpected-exit problem + retry, start failure
    /// retry, config disable cancelling Timeshift clients and enable while running.
    /// </summary>
    public sealed class ArchiveRecorderSupervisorTests : IDisposable
    {
        private readonly string _root;
        private readonly Guid _streamId = Guid.NewGuid();
        private readonly StreamingOptions _options;
        private readonly FakeStreams _streams = new();
        private readonly FakeArchiveRows _archiveRows = new();
        private readonly FakeProblems _problems = new();
        private readonly FakeConnectionLogs _logs = new();
        private readonly FakeRunner _runner = new();
        private readonly ActiveRelayRegistry _registry = new();
        private readonly ArchiveOutputStore _archiveStore;
        private readonly StreamOutputStore _output;
        private readonly ServiceProvider _provider;
        private readonly ArchiveRecorderSupervisor _supervisor;

        public ArchiveRecorderSupervisorTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "fluxy-supervisor-archive-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _options = new StreamingOptions
            {
                OutputRoot = _root,
                ArchiveComposerPollMilliseconds = 10,
                StopGraceSeconds = 1,
                RestartBackoffMilliseconds = 0,
                MaxBackoffMilliseconds = 0
            };
            _archiveStore = new ArchiveOutputStore(_options);
            _output = new StreamOutputStore(_options);

            var services = new ServiceCollection();
            services.AddSingleton(_options);
            services.AddSingleton(_archiveStore);
            services.AddSingleton<TimeProvider>(TimeProvider.System);
            services.AddSingleton<Fluxy.Core.Settings.Interfaces.ISettingsSnapshotProvider>(
                new FakeSettingsSnapshotProvider());
            services.AddScoped<IVideoStreamRepository>(_ => _streams);
            services.AddScoped<IEpgDataRepository>(_ => new FakeEpg());
            services.AddScoped<IArchiveRecordingRepository>(_ => _archiveRows);
            services.AddScoped<IUnitOfWork>(_ => new FakeUnitOfWork());
            services.AddScoped<ArchiveBucketPolicy>();
            services.AddScoped<IStreamProblemService>(_ => _problems);
            services.AddScoped<IConnectionLogRepository>(_ => _logs);
            _provider = services.BuildServiceProvider();

            var scopes = _provider.GetRequiredService<IServiceScopeFactory>();
            var composer = new ArchiveRecordingComposer(
                scopes,
                _archiveStore,
                _options,
                TimeProvider.System,
                NullLogger<ArchiveRecordingComposer>.Instance);
            _supervisor = new ArchiveRecorderSupervisor(
                _runner,
                _output,
                _archiveStore,
                composer,
                _registry,
                scopes,
                _options,
                TimeProvider.System,
                NullLogger<ArchiveRecorderSupervisor>.Instance);
        }

        public void Dispose()
        {
            _supervisor.StopAllAsync(CancellationToken.None).GetAwaiter().GetResult();
            _provider.Dispose();

            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Fact]
        public async Task StartsOnlyForRunningPermanentWithArchiveDaysAndProcessPid()
        {
            foreach (var (type, status, days, pid) in new[]
            {
                (VideoStreamType.Permanent, VideoStreamStatus.Running, 0, (int?)123),
                (VideoStreamType.OnDemand, VideoStreamStatus.Running, 7, 123),
                (VideoStreamType.Permanent, VideoStreamStatus.Stopped, 7, 123),
                (VideoStreamType.Permanent, VideoStreamStatus.Running, 7, (int?)null)
            })
            {
                var id = Guid.NewGuid();
                Seed(id, type, status, days, pid);
                WritePlaylist(id);

                await _supervisor.HandleStreamStartedAsync(
                    Context(id, pid ?? 123),
                    TestContext.Current.CancellationToken);
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
            Assert.Empty(_runner.Started);
            Assert.Empty(_problems.Messages);
        }

        [Fact]
        public async Task StartIsIdempotentPersistsPidReadsLocalHlsAndStopFinalizesIdempotently()
        {
            Seed(_streamId, VideoStreamType.Permanent, VideoStreamStatus.Running, 7, 500);
            WritePlaylist(_streamId);
            await _supervisor.HandleStreamStartedAsync(
                Context(_streamId, 500),
                TestContext.Current.CancellationToken);
            await WaitUntilAsync(() =>
                _runner.Handles.Count > 0
                && _streams.Get(_streamId)?.ArchiveRecorderPid == _runner.Handles[0].Pid);

            await _supervisor.HandleStreamStartedAsync(
                Context(_streamId, 500),
                TestContext.Current.CancellationToken);
            await Task.Delay(40, TestContext.Current.CancellationToken);

            var spec = Assert.Single(_runner.Started);
            Assert.Equal(_output.PlaylistPath(_streamId), spec.Arguments[spec.Arguments.ToList().IndexOf("-i") + 1]);
            Assert.Equal(_archiveStore.IngestDirectory(_streamId), spec.WorkingDirectory);
            Assert.Equal(_archiveStore.IngestDirectory(_streamId), spec.OutputMarker);
            Assert.Equal(_archiveStore.IngestDirectory(_streamId), _archiveStore.IngestDirectory(_streamId));

            var handle = Assert.Single(_runner.Handles);
            await _supervisor.HandleStreamStoppedAsync(
                _streamId,
                "stopped",
                TestContext.Current.CancellationToken);

            Assert.True(handle.Terminated);
            Assert.Null(_streams.Get(_streamId)?.ArchiveRecorderPid);
            Assert.False(Directory.Exists(_archiveStore.IngestDirectory(_streamId)));
            Assert.Empty(_problems.Messages);

            await _supervisor.HandleStreamStoppedAsync(
                _streamId,
                "stopped",
                TestContext.Current.CancellationToken);
            Assert.Single(_runner.Started);
        }

        [Fact]
        public async Task UnexpectedRecorderExitRecordsGenericProblemClearsPidAndRetriesWhileActive()
        {
            Seed(_streamId, VideoStreamType.Permanent, VideoStreamStatus.Running, 7, 500);
            WritePlaylist(_streamId);
            await _supervisor.HandleStreamStartedAsync(
                Context(_streamId, 500),
                TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => _streams.Get(_streamId)?.ArchiveRecorderPid is not null);
            var first = Assert.Single(_runner.Handles);

            first.SignalExit(137);
            await WaitUntilAsync(() =>
                _runner.Started.Count == 2
                && _streams.Get(_streamId)?.ArchiveRecorderPid == _runner.Handles[1].Pid);

            Assert.Contains("Archive recorder stopped unexpectedly.", _problems.Messages);
            Assert.Equal(VideoStreamStatus.Running, _streams.Get(_streamId)!.Status);

            await _supervisor.HandleStreamStoppedAsync(
                _streamId,
                "stopped",
                TestContext.Current.CancellationToken);
            Assert.True(_runner.Handles[1].Terminated);
            Assert.Null(_streams.Get(_streamId)?.ArchiveRecorderPid);
        }

        [Theory]
        [InlineData("missing")]
        [InlineData("mismatch")]
        [InlineData("throw")]
        public async Task UnavailableProbeRecordsGenericStartProblemAndRetriesEachAttempt(string mode)
        {
            _options.RestartBackoffMilliseconds = 20;
            _options.MaxBackoffMilliseconds = 20;
            Seed(_streamId, VideoStreamType.Permanent, VideoStreamStatus.Running, 7, 500);
            WritePlaylist(_streamId);
            _runner.Availability = mode switch
            {
                "missing" => FfmpegAvailability.Missing(),
                "mismatch" => FfmpegAvailability.VersionMismatch("9.0"),
                _ => FfmpegAvailability.Ok("9.1")
            };

            if (mode == "throw")
            {
                _runner.CheckFailure = new InvalidOperationException("probe failed");
            }

            await _supervisor.HandleStreamStartedAsync(
                Context(_streamId, 500),
                TestContext.Current.CancellationToken);

            await WaitUntilAsync(() =>
                _runner.CheckCalls >= 2
                && _problems.Messages.Count(message => message == "Archive recorder failed to start.") >= 2);

            Assert.Empty(_runner.Started);
            Assert.Null(_streams.Get(_streamId)?.ArchiveRecorderPid);

            await _supervisor.HandleStreamStoppedAsync(
                _streamId,
                "stopped",
                TestContext.Current.CancellationToken);
        }

        [Fact]
        public async Task StopWaitsForTerminationAndFlushBeforeClearingPidAndIngest()
        {
            Seed(_streamId, VideoStreamType.Permanent, VideoStreamStatus.Running, 7, 500);
            WritePlaylist(_streamId);
            await _supervisor.HandleStreamStartedAsync(
                Context(_streamId, 500),
                TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => _streams.Get(_streamId)?.ArchiveRecorderPid is not null);
            var handle = Assert.Single(_runner.Handles);
            var events = new List<string>();

            // StopGraceSeconds=1; terminate takes longer than one grace period and the composer
            // still has to flush/finalize after termination. The stop budget covers all three.
            handle.TerminateDelay = TimeSpan.FromSeconds(1.25);
            handle.OnTerminated = () => events.Add("terminated");
            _archiveRows.OnFinalized = _ => events.Add("finalized");
            _streams.OnPidChanged = pid =>
            {
                if (pid is null)
                {
                    events.Add("pid-cleared");
                }
            };

            var ingest = _archiveStore.IngestDirectory(_streamId);
            Directory.CreateDirectory(ingest);
            File.WriteAllBytes(Path.Combine(ingest, "chunk_000000.ts"), Encoding.ASCII.GetBytes("AAAA"));
            File.WriteAllBytes(Path.Combine(ingest, "chunk_000001.ts"), Encoding.ASCII.GetBytes("BBBB"));
            File.WriteAllText(
                Path.Combine(ingest, "segments.csv"),
                "chunk_000000.ts,0,2\nchunk_000001.ts,2,4\n");

            await _supervisor.HandleStreamStoppedAsync(
                _streamId,
                "stopped",
                TestContext.Current.CancellationToken);

            Assert.True(handle.HasExited);
            Assert.Null(_streams.Get(_streamId)?.ArchiveRecorderPid);
            Assert.False(Directory.Exists(ingest));
            var row = Assert.Single(_archiveRows.Rows);
            Assert.NotNull(row.EndedAt);
            Assert.Equal(8, row.SizeBytes);
            Assert.Contains("terminated", events);
            Assert.Contains("finalized", events);
            Assert.Contains("pid-cleared", events);
            Assert.True(events.IndexOf("terminated") < events.IndexOf("finalized"));
            Assert.True(events.IndexOf("finalized") < events.IndexOf("pid-cleared"));
        }

        [Fact]
        public async Task StopTimeoutKeepsPidAndIngestForReconciliation()
        {
            Seed(_streamId, VideoStreamType.Permanent, VideoStreamStatus.Running, 7, 500);
            WritePlaylist(_streamId);
            await _supervisor.HandleStreamStartedAsync(
                Context(_streamId, 500),
                TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => _streams.Get(_streamId)?.ArchiveRecorderPid is not null);
            var handle = Assert.Single(_runner.Handles);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            handle.TerminateGate = gate;
            var ingest = _archiveStore.IngestDirectory(_streamId);
            Directory.CreateDirectory(ingest);
            File.WriteAllText(Path.Combine(ingest, "marker.txt"), "x");

            var started = System.Diagnostics.Stopwatch.StartNew();
            await _supervisor.HandleStreamStoppedAsync(
                _streamId,
                "stopped",
                TestContext.Current.CancellationToken);
            started.Stop();

            // Budget covers grace + fixed kill confirmation (5 s) + flush allowance (7 s here),
            // not an indefinite hang.
            Assert.True(started.Elapsed < TimeSpan.FromSeconds(10));
            Assert.False(handle.HasExited);
            Assert.NotNull(_streams.Get(_streamId)?.ArchiveRecorderPid);
            Assert.True(Directory.Exists(ingest));

            gate.SetResult();
            await WaitUntilAsync(() =>
                handle.HasExited && _streams.Get(_streamId)?.ArchiveRecorderPid is null);
            Assert.False(Directory.Exists(ingest));
        }

        [Fact]
        public async Task StartFailureRecordsProblemAndRetries()
        {
            Seed(_streamId, VideoStreamType.Permanent, VideoStreamStatus.Running, 7, 500);
            WritePlaylist(_streamId);
            var failed = 0;
            _runner.StartFailure = _ => Interlocked.Increment(ref failed) == 1
                ? new InvalidOperationException("failed once")
                : null;

            await _supervisor.HandleStreamStartedAsync(
                Context(_streamId, 500),
                TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => _runner.Started.Count == 1);

            Assert.Contains("Archive recorder failed to start.", _problems.Messages);
            Assert.NotNull(_streams.Get(_streamId)?.ArchiveRecorderPid);
        }

        [Fact]
        public async Task ConfigurationDisableStopsRecorderCancelsTimeshiftAndEndsRows()
        {
            Seed(_streamId, VideoStreamType.Permanent, VideoStreamStatus.Running, 7, 500);
            WritePlaylist(_streamId);
            await _supervisor.HandleStreamStartedAsync(
                Context(_streamId, 500),
                TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => _streams.Get(_streamId)?.ArchiveRecorderPid is not null);
            var handle = Assert.Single(_runner.Handles);
            var connection = Guid.NewGuid();
            Assert.True(_registry.TryRegister(
                connection,
                Guid.NewGuid(),
                _streamId,
                ConnectionStreamKind.Timeshift,
                out var timeshiftToken));

            _streams.Rows[_streamId] = _streams.Rows[_streamId] with { ArchiveDays = 0 };
            await _supervisor.HandleConfigurationChangedAsync(
                _streamId,
                TestContext.Current.CancellationToken);

            Assert.True(handle.Terminated);
            Assert.Null(_streams.Get(_streamId)?.ArchiveRecorderPid);
            Assert.True(timeshiftToken.IsCancellationRequested);
            Assert.Contains((ConnectionStreamKind.Timeshift, _streamId), _logs.EndedStreams);
            Assert.Empty(_problems.Messages);
        }

        [Fact]
        public async Task ConfigurationEnableWhileRunningStartsRecorderWhenHlsExists()
        {
            Seed(_streamId, VideoStreamType.OnDemand, VideoStreamStatus.Running, 0, 500);
            WritePlaylist(_streamId);

            await _supervisor.HandleConfigurationChangedAsync(
                _streamId,
                TestContext.Current.CancellationToken);
            await Task.Delay(40, TestContext.Current.CancellationToken);
            Assert.Empty(_runner.Started);

            _streams.Rows[_streamId] = _streams.Rows[_streamId] with
            {
                Type = VideoStreamType.Permanent,
                ArchiveDays = 7
            };

            await _supervisor.HandleConfigurationChangedAsync(
                _streamId,
                TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => _runner.Started.Count == 1);
        }

        private StreamArchiveContext Context(Guid streamId, int pid) => new()
        {
            StreamId = streamId,
            Pid = pid,
            Source = "https://example.test/source",
            OutputDirectory = _output.StreamDirectory(streamId)
        };

        private void Seed(
            Guid id,
            VideoStreamType type,
            VideoStreamStatus status,
            int archiveDays,
            int? processPid)
        {
            _streams.Rows[id] = new VideoStream
            {
                Id = id,
                Name = "S" + id.ToString("N")[..6],
                Status = status,
                ProcessPid = processPid,
                Type = type,
                CategoryId = Guid.NewGuid(),
                CategoryName = "C",
                DelayMinutes = 0,
                ArchiveDays = archiveDays,
                Sources = ["https://example.test/source"],
                Files = []
            };
        }

        private void WritePlaylist(Guid streamId)
        {
            var hls = _output.HlsDirectory(streamId);
            Directory.CreateDirectory(hls);
            File.WriteAllText(_output.PlaylistPath(streamId), "#EXTM3U\n");
        }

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

        private sealed class FakeRunner : IStreamProcessRunner
        {
            private int _nextPid = 7000;
            private int _checkCalls;

            public List<StreamProcessSpec> Started { get; } = [];

            public List<FakeHandle> Handles { get; } = [];

            public FfmpegAvailability Availability { get; set; } = FfmpegAvailability.Ok("9.1");

            public Exception? CheckFailure { get; set; }

            public int CheckCalls => Volatile.Read(ref _checkCalls);

            public Func<StreamProcessSpec, Exception?>? StartFailure { get; set; }

            public Task<FfmpegAvailability> CheckAsync(CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref _checkCalls);

                if (CheckFailure is { } failure)
                {
                    throw failure;
                }

                return Task.FromResult(Availability);
            }

            public Task<IStreamProcessHandle> StartAsync(StreamProcessSpec spec, CancellationToken cancellationToken = default)
            {
                var failure = StartFailure?.Invoke(spec);

                if (failure is not null)
                {
                    throw failure;
                }

                var handle = new FakeHandle(Interlocked.Increment(ref _nextPid));
                Started.Add(spec);
                Handles.Add(handle);
                return Task.FromResult<IStreamProcessHandle>(handle);
            }

            public Task<ManagedProcessInspection> InspectAsync(int pid, string outputMarker, CancellationToken cancellationToken = default)
                => Task.FromResult(ManagedProcessInspection.Missing(pid));

            public Task TerminateAsync(int pid, string outputMarker, CancellationToken cancellationToken = default)
                => Task.CompletedTask;
        }

        private sealed class FakeHandle : IStreamProcessHandle
        {
            private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public FakeHandle(int pid) => Pid = pid;

            public int Pid { get; }

            public Task<int> ExitTask => _exit.Task;

            public bool HasExited => _exit.Task.IsCompleted;

            public bool Terminated { get; private set; }

            public TimeSpan TerminateDelay { get; set; } = TimeSpan.Zero;

            public TaskCompletionSource? TerminateGate { get; set; }

            public Action? OnTerminated { get; set; }

            public void SignalExit(int code = 1) => _exit.TrySetResult(code);

            public async Task TerminateAsync(TimeSpan grace, CancellationToken cancellationToken = default)
            {
                Terminated = true;

                if (TerminateGate is { } gate)
                {
                    await gate.Task;
                }

                if (TerminateDelay > TimeSpan.Zero)
                {
                    await Task.Delay(TerminateDelay, cancellationToken);
                }

                _exit.TrySetResult(137);
                OnTerminated?.Invoke();
            }
        }

        private sealed class FakeStreams : IVideoStreamRepository
        {
            public Dictionary<Guid, VideoStream> Rows { get; } = [];

            public VideoStream? Get(Guid id) => Rows.TryGetValue(id, out var row) ? row : null;

            public Task<VideoStream?> GetAsync(Guid id, CancellationToken cancellationToken = default)
                => Task.FromResult(Get(id));

            public Task<VideoStream?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken = default)
                => Task.FromResult(Get(id));

            public Action<int?>? OnPidChanged { get; set; }

            public Task<bool> SetArchiveRecorderPidAsync(Guid id, int? pid, CancellationToken cancellationToken = default)
            {
                if (!Rows.TryGetValue(id, out var row))
                {
                    return Task.FromResult(false);
                }

                Rows[id] = row with { ArchiveRecorderPid = pid };
                OnPidChanged?.Invoke(pid);
                return Task.FromResult(true);
            }

            public Task<IReadOnlyList<VideoStreamArchiveRecorderState>> ReadArchiveRecorderStatesAsync(CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<VideoStreamArchiveRecorderState>>(
                    Rows.Values
                        .Where(row => row.ArchiveRecorderPid is not null)
                        .Select(row => new VideoStreamArchiveRecorderState
                        {
                            Id = row.Id,
                            Type = row.Type,
                            ArchiveRecorderPid = row.ArchiveRecorderPid!.Value
                        })
                        .ToList());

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
            public Task<bool> ClearActiveSourceAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<VideoStreamProcessState>> ReadProcessStatesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<VideoStreamStatusCountRow>> ReadStatusCountsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class FakeProblems : IStreamProblemService
        {
            public List<string> Messages { get; } = [];

            public Task RecordAsync(NewStreamProblem problem, CancellationToken cancellationToken = default)
            {
                Messages.Add(problem.ErrorMessage);
                return Task.CompletedTask;
            }

            public Task<StreamProblemPage> GetPageAsync(int page, int pageSize, string? search, Guid? streamId, DateTimeOffset? dateFrom, DateTimeOffset? dateTo, StreamProblemSortField sortBy, StreamProblemSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<long> ClearAllAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class FakeConnectionLogs : IConnectionLogRepository
        {
            public List<(ConnectionStreamKind Kind, Guid StreamId)> EndedStreams { get; } = [];

            public Task<int> EndAllLiveForStreamAsync(ConnectionStreamKind kind, Guid streamId, DateTimeOffset endedAt, CancellationToken cancellationToken = default)
            {
                EndedStreams.Add((kind, streamId));
                return Task.FromResult(1);
            }

            public Task<ConnectionLogPage> GetPageAsync(int page, int pageSize, string? search, ConnectionStreamKind streamKind, bool liveOnly, Guid? subscriptionId, Guid? ownerId, Guid? streamId, Guid? serverId, string? ip, string? countryCode, string? isp, string? userAgent, DateTimeOffset? startedFrom, DateTimeOffset? startedTo, ConnectionLogSortField sortBy, ConnectionLogSortOrder sortOrder, CancellationToken cancellationToken = default, Guid? resellerId = null) => throw new NotSupportedException();
            public Task<int> ClearAllAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> AddRangeAsync(IReadOnlyList<NewConnectionLog> logs, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Guid> AddAsync(NewConnectionLog log, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> CountLiveForSubscriptionAsync(Guid subscriptionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task LockSubscriptionForUpdateAsync(Guid subscriptionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> EndConnectionAsync(Guid connectionId, DateTimeOffset endedAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> EndAllLiveForSubscriptionAsync(Guid subscriptionId, DateTimeOffset endedAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> CountAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<ConnectionLogServerCountRow>> ReadLiveServerCountsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<ResellerConnectionCountRow> CountLiveForResellerAsync(Guid resellerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> CountLiveUsersAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> CountLiveForOwnerAsync(Guid ownerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<ClientRecentConnectionItem>> ReadRecentForOwnerAsync(Guid ownerId, int limit, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class FakeEpg : IEpgDataRepository
        {
            public Task<EpgData?> FindProgrammeAtAsync(Guid sourceId, string channelKey, DateTimeOffset instant, CancellationToken cancellationToken = default)
                => Task.FromResult<EpgData?>(null);
            public Task<IReadOnlyList<EpgRefreshSourceRow>> ListRefreshTargetsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task ReplaceForSourceAsync(Guid sourceId, IReadOnlyList<EpgData> programmes, DateTimeOffset refreshedAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> PruneAsync(Guid sourceId, DateTimeOffset cutoff, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> PruneUnusedAsync(Guid sourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> ClearRawDataAsync(Guid sourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<EpgGuideChannelRow>> ListGuideChannelsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<EpgData>> ListProgrammesAsync(IReadOnlyCollection<EpgGuideMapping> mappings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<EpgPlaylistAccessRow?> GetPlaylistAccessAsync(string playlistId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class FakeArchiveRows : IArchiveRecordingRepository
        {
            public List<ArchiveRecording> Rows { get; } = [];

            public Action<Guid>? OnFinalized { get; set; }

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
                OnFinalized?.Invoke(id);
                return Task.FromResult(true);
            }

            public Task<IReadOnlyList<ArchiveRecording>> ListCompletedOverlappingAsync(Guid streamId, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ArchiveRecording>>([]);
            public Task<IReadOnlyList<ArchiveRecording>> ListActiveAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ArchiveRecording>>(Rows.Where(row => row.EndedAt is null).ToList());
            public Task<IReadOnlyList<ArchiveRecording>> ListAllAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ArchiveRecording>>(Rows.ToList());
            public Task<IReadOnlySet<Guid>> ListReferencedIdsAsync(Guid streamId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlySet<Guid>>(Rows.Where(row => row.StreamId == streamId).Select(row => row.Id).ToHashSet());
            public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(Rows.RemoveAll(row => row.Id == id) > 0);
            public Task<int> DeleteForStreamAsync(Guid streamId, bool completedOnly, CancellationToken cancellationToken = default) => Task.FromResult(Rows.RemoveAll(row => row.StreamId == streamId && (!completedOnly || row.EndedAt is not null)));
        }

        private sealed class FakeUnitOfWork : IUnitOfWork
        {
            public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
            public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default) => work(cancellationToken);
        }
    }
}
