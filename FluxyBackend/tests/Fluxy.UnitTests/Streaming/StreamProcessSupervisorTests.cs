using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Persistence.Exceptions;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.Models;
using Fluxy.Core.Series.Repositories;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streaming.Repositories;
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
using Fluxy.Core.Transcoding.Models;
using Fluxy.Core.Transcoding.ReadModels;
using Fluxy.Core.Transcoding.Repositories;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Models;
using Fluxy.Core.Vod.ReadModels;
using Fluxy.Core.Vod.Repositories;

namespace Fluxy.UnitTests.Streaming
{
    public sealed class StreamProcessSupervisorTests : IDisposable
    {
        private readonly string _root;
        private readonly StreamingOptions _options;
        private readonly StreamOutputStore _output;
        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        private readonly FakeVideoStreams _streams = new();
        private readonly FakeRunner _runner = new();
        private readonly FakeArchiveHook _archive = new();
        private readonly FakeProblems _problems = new();
        private readonly FakeConnectionLogs _logs = new();
        private readonly FakeStreamingRepository _streaming = new();
        private readonly ActiveRelayRegistry _registry = new();
        private readonly StreamProcessSupervisor _supervisor;
        private readonly ServiceProvider _provider;

        public StreamProcessSupervisorTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "fluxy-supervisor-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _options = new StreamingOptions
            {
                OutputRoot = Path.Combine(_root, "out"),
                AttemptBackoffMilliseconds = 2000,
                RestartBackoffMilliseconds = 5000,
                MaxBackoffMilliseconds = 30000,
                StopGraceSeconds = 1,
                OutputReadyTimeoutSeconds = 5
            };
            _output = new StreamOutputStore(_options);
            _streaming.Streams = _streams;

            var services = new ServiceCollection();
            services.AddSingleton(_options);
            services.AddSingleton(_output);
            services.AddSingleton<TimeProvider>(_time);
            services.AddSingleton<IHostEnvironment>(new FakeEnvironment(_root));
            services.AddScoped<IVideoStreamRepository>(_ => _streams);
            services.AddScoped<IVodRepository>(_ => new FakeVods());
            services.AddScoped<IEpisodeRepository>(_ => new FakeEpisodes());
            services.AddScoped<ISeriesRepository>(_ => new FakeSeries());
            services.AddScoped<ITranscodingProfileRepository>(_ => new FakeProfiles());
            services.AddScoped<IStreamingRepository>(_ => _streaming);
            services.AddScoped<IConnectionLogRepository>(_ => _logs);
            services.AddScoped<IStreamProblemService>(_ => _problems);
            services.AddScoped<IUnitOfWork>(_ => new FakeUnitOfWork());
            services.AddScoped<StreamProcessSpecBuilder>();
            _provider = services.BuildServiceProvider();

            _supervisor = new StreamProcessSupervisor(
                _runner,
                _output,
                _registry,
                new HlsSessionRegistry(_time),
                _archive,
                _provider.GetRequiredService<IServiceScopeFactory>(),
                _options,
                _time,
                NullLogger<StreamProcessSupervisor>.Instance);
        }

        public void Dispose()
        {
            _supervisor.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
            _provider.Dispose();

            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Fact]
        public async Task StartPersistsPidWaitsForReadyForActiveSourceAndArchiveHookThenIdempotentStop()
        {
            var streamId = SeedStream(VideoStreamType.Permanent, ["https://cdn.example/one.ts"]);
            _runner.WritePackage = false;

            var started = await _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            Assert.Equal(VideoStreamAction.Started, started.Action);
            var handle = Assert.Single(_runner.Handles);
            Assert.Equal(handle.Pid, _streams.Get(streamId)!.ProcessPid);
            Assert.Equal(VideoStreamStatus.Running, _streams.Get(streamId)!.Status);

            var again = await _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            Assert.Equal(VideoStreamAction.Started, again.Action);
            Assert.Single(_runner.Handles);
            Assert.Single(_runner.Started);

            await Task.Delay(100, TestContext.Current.CancellationToken);
            Assert.Null(_streams.Get(streamId)!.ActiveSource);
            Assert.Empty(_archive.Started);

            WritePackage(streamId);
            await WaitUntilAsync(() =>
                _streams.Get(streamId)!.ActiveSource == "https://cdn.example/one.ts"
                && _archive.Started.Count == 1);
            var hook = Assert.Single(_archive.Started);
            Assert.Equal(streamId, hook.StreamId);
            Assert.Equal("https://cdn.example/one.ts", hook.Source);
            Assert.Equal(handle.Pid, hook.Pid);

            var stopped = await _supervisor.StopAsync(streamId, TestContext.Current.CancellationToken);
            Assert.Equal(VideoStreamAction.Stopped, stopped.Action);
            Assert.True(handle.Terminated);
            var row = _streams.Get(streamId)!;
            Assert.Equal(VideoStreamStatus.Stopped, row.Status);
            Assert.Null(row.ProcessPid);
            Assert.Null(row.ActiveSource);
            Assert.Contains(streamId, _logs.EndedStreams);
            Assert.Empty(_problems.Messages);
            Assert.Contains(_archive.Stopped, call => call.StreamId == streamId && call.Reason == "stopped");
        }

        [Fact]
        public async Task PermanentFailoverClearsStateRecordsProblemsFollowsOrderAndBacksOffAfterReadyExit()
        {
            var streamId = SeedStream(
                VideoStreamType.Permanent,
                ["https://cdn.example/one.ts", "https://cdn.example/two.ts"]);

            await _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            var first = _runner.Handles[0];
            await WaitUntilAsync(() => _streams.Get(streamId)!.ActiveSource == "https://cdn.example/one.ts");

            first.SignalExit(1);
            await WaitUntilAsync(() =>
                _runner.Started.Count == 2
                && _runner.Handles.Count == 2
                && _streams.Get(streamId)!.ProcessPid == _runner.Handles[1].Pid);
            var second = _runner.Handles[1];
            Assert.Contains("https://cdn.example/two.ts", _runner.Started[1].Arguments);
            Assert.Equal(second.Pid, _streams.Get(streamId)!.ProcessPid);
            Assert.Contains("Permanent stream process stopped unexpectedly.", _problems.Messages);
            await WaitUntilAsync(() => _streams.Get(streamId)!.ActiveSource == "https://cdn.example/two.ts");

            second.SignalExit(1);
            await WaitUntilAsync(() =>
                _streams.Get(streamId)!.ProcessPid is null
                && _problems.Messages.Count(message =>
                    message == "Permanent stream process stopped unexpectedly.") >= 2);
            Assert.Contains("Permanent stream process stopped unexpectedly.", _problems.Messages);
            Assert.Equal(2, _runner.Started.Count);

            await Task.Delay(50, TestContext.Current.CancellationToken);
            _time.Advance(TimeSpan.FromMilliseconds(2100));
            await WaitUntilAsync(() => _runner.Started.Count == 3);
            Assert.Contains("https://cdn.example/one.ts", _runner.Started[2].Arguments);
        }

        [Fact]
        public async Task PlaylistNoUsableSourceRecordsProblemWithBackoffAndNeverStartsProcess()
        {
            var streamId = SeedStream(
                VideoStreamType.FilePlaylist,
                [],
                files: ["definitely-missing.mp4"]);

            var outcome = await _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            Assert.Equal(VideoStreamAction.Started, outcome.Action);
            await WaitUntilAsync(() => _problems.Messages.Contains("FilePlaylist stream has no usable source."));

            var row = _streams.Get(streamId)!;
            Assert.Equal(VideoStreamStatus.Running, row.Status);
            Assert.Null(row.ProcessPid);
            Assert.Null(row.ActiveSource);
            Assert.Empty(_runner.Started);
            Assert.Equal(1, _problems.Messages.Count(problem => problem == "FilePlaylist stream has no usable source."));

            await Task.Delay(50, TestContext.Current.CancellationToken);
            _time.Advance(TimeSpan.FromMilliseconds(5100));
            await WaitUntilAsync(() =>
                _problems.Messages.Count(problem => problem == "FilePlaylist stream has no usable source.") == 2);
            Assert.Empty(_runner.Started);
        }

        [Fact]
        public async Task UnexpectedExitAfterAdminStopRecordsNoProblemAndDoesNotRestart()
        {
            var streamId = SeedStream(VideoStreamType.Permanent, ["https://cdn.example/one.ts"]);
            await _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            var handle = Assert.Single(_runner.Handles);

            await _supervisor.StopAsync(streamId, TestContext.Current.CancellationToken);
            handle.SignalExit(137);
            await Task.Delay(150, TestContext.Current.CancellationToken);

            Assert.Empty(_problems.Messages);
            Assert.Single(_runner.Started);
            Assert.Null(_streams.Get(streamId)!.ProcessPid);
            Assert.Equal(VideoStreamStatus.Stopped, _streams.Get(streamId)!.Status);
        }

        [Fact]
        public async Task StopDuringStartWaitsForTheGateThenTearsDownTheLaunchedProcess()
        {
            var streamId = SeedStream(VideoStreamType.Permanent, ["https://cdn.example/one.ts"]);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _runner.StartGate = release;

            var startTask = _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => _runner.Starting != 0);
            var stopTask = _supervisor.StopAsync(streamId, TestContext.Current.CancellationToken);
            Assert.False(stopTask.IsCompleted);

            release.SetResult();
            var started = await startTask;
            var stopped = await stopTask;

            Assert.Equal(VideoStreamAction.Started, started.Action);
            Assert.Equal(VideoStreamAction.Stopped, stopped.Action);
            Assert.True(Assert.Single(_runner.Handles).Terminated);
            Assert.Null(_streams.Get(streamId)!.ProcessPid);
            Assert.Equal(VideoStreamStatus.Stopped, _streams.Get(streamId)!.Status);
            Assert.Empty(_problems.Messages);
        }

        [Fact]
        public async Task RestartChecksAvailabilityAndRefusesWhenPreviousTerminationIsUnconfirmed()
        {
            var streamId = SeedStream(VideoStreamType.Permanent, ["https://cdn.example/one.ts"]);
            await _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            var first = Assert.Single(_runner.Handles);

            _runner.Availability = FfmpegAvailability.Missing();
            var unavailable = await _supervisor.RestartAsync(streamId, TestContext.Current.CancellationToken);
            Assert.Equal(VideoStreamAction.ProcessUnavailable, unavailable.Action);
            Assert.False(first.Terminated);
            Assert.Single(_runner.Started);

            _runner.Availability = FfmpegAvailability.Ok("9.1");
            first.CompletesOnTerminate = false;
            var refused = await _supervisor.RestartAsync(streamId, TestContext.Current.CancellationToken);
            Assert.Equal(VideoStreamAction.ProcessUnavailable, refused.Action);
            Assert.Empty(_logs.EndedStreams);
            Assert.True(first.TerminateRequested);
            Assert.Single(_runner.Started);
            Assert.Equal(first.Pid, _streams.Get(streamId)!.ProcessPid);

            var startAfterRefusal = await _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            Assert.Equal(VideoStreamAction.Started, startAfterRefusal.Action);
            Assert.Single(_runner.Started);
            Assert.Equal(first.Pid, _streams.Get(streamId)!.ProcessPid);

            first.CompletesOnTerminate = true;
            await _supervisor.StopAsync(streamId, TestContext.Current.CancellationToken);
            Assert.Null(_streams.Get(streamId)!.ProcessPid);
        }

        [Fact]
        public async Task RestartDuringRunningLoopReplacesTheProcessAndPid()
        {
            var streamId = SeedStream(VideoStreamType.Permanent, ["https://cdn.example/one.ts"]);
            await _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            var first = Assert.Single(_runner.Handles);

            var restarted = await _supervisor.RestartAsync(streamId, TestContext.Current.CancellationToken);
            Assert.Equal(VideoStreamAction.Restarted, restarted.Action);
            Assert.True(first.Terminated);
            Assert.Equal(2, _runner.Started.Count);
            var second = _runner.Handles[1];
            Assert.Equal(second.Pid, _streams.Get(streamId)!.ProcessPid);
            Assert.Equal(VideoStreamStatus.Running, _streams.Get(streamId)!.Status);
        }

        [Fact]
        public async Task TeardownUnconfirmedPreservesRowPidTrackingConnectionsAndOutput()
        {
            var streamId = SeedStream(VideoStreamType.Permanent, ["https://cdn.example/one.ts"]);
            await _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            var handle = Assert.Single(_runner.Handles);
            await WaitUntilAsync(() => _streams.Get(streamId)!.ActiveSource is not null);
            handle.CompletesOnTerminate = false;
            var pid = _streams.Get(streamId)!.ProcessPid;

            var confirmed = await _supervisor.TeardownAsync(streamId, TestContext.Current.CancellationToken);

            Assert.False(confirmed);
            var row = _streams.Get(streamId)!;
            Assert.Equal(pid, row.ProcessPid);
            Assert.Equal(VideoStreamStatus.Running, row.Status);
            Assert.NotNull(row.ActiveSource);
            Assert.Empty(_logs.EndedStreams);
            Assert.True(_supervisor.HasRuntime(streamId));
            Assert.Single(_runner.Started);
            Assert.True(File.Exists(_output.PlaylistPath(streamId)));

            var startedAgain = await _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            Assert.Equal(VideoStreamAction.Started, startedAgain.Action);
            Assert.Single(_runner.Started);
            Assert.Single(_runner.Handles);
            Assert.Equal(pid, _streams.Get(streamId)!.ProcessPid);
            Assert.True(_supervisor.HasLiveProcess(streamId));
            Assert.True(_supervisor.HasRuntime(streamId));

            handle.CompletesOnTerminate = true;
            handle.SignalExit(137);
            await _supervisor.StopAsync(streamId, TestContext.Current.CancellationToken);
        }

        [Fact]
        public async Task ReconciliationKillsOnlyVerifiedRelaunchesRunningAndClearsNonGeneratedPids()
        {
            var runningVerified = SeedStream(
                VideoStreamType.Permanent,
                ["https://cdn.example/v.ts"],
                status: VideoStreamStatus.Running,
                pid: 101);
            var runningUnverified = SeedStream(
                VideoStreamType.Permanent,
                ["https://cdn.example/u.ts"],
                status: VideoStreamStatus.Running,
                pid: 102);
            var stoppedDead = SeedStream(VideoStreamType.Permanent, ["https://cdn.example/d.ts"], status: VideoStreamStatus.Stopped, pid: 103);
            var nonGenerated = SeedStream(VideoStreamType.OnDemand, ["https://cdn.example/od.ts"], status: VideoStreamStatus.Stopped, pid: 104);
            _runner.Inspections[101] = ManagedProcessInspection.Verified(101);
            _runner.Inspections[102] = ManagedProcessInspection.NotVerified(102);

            await _supervisor.StartAsync(TestContext.Current.CancellationToken);

            Assert.Contains(_runner.TerminatedVerified, item => item.Pid == 101);
            Assert.DoesNotContain(_runner.TerminateCalls, item => item.Pid == 102);
            Assert.DoesNotContain(_runner.TerminateCalls, item => item.Pid == 103);
            Assert.DoesNotContain(_runner.Inspected, item => item.Pid == 104);
            Assert.Null(_streams.Get(nonGenerated)!.ProcessPid);
            Assert.Null(_streams.Get(stoppedDead)!.ProcessPid);
            Assert.Equal(VideoStreamStatus.Stopped, _streams.Get(stoppedDead)!.Status);

            await WaitUntilAsync(() =>
                _streams.Get(runningVerified)!.ProcessPid is { } v && v != 101
                && _streams.Get(runningUnverified)!.ProcessPid is { } u && u != 102);
            Assert.Equal(2, _runner.Started.Count);
            Assert.DoesNotContain(_runner.Started, spec =>
                spec.WorkingDirectory.Contains(stoppedDead.ToString("N"), StringComparison.Ordinal));
        }

        [Fact]
        public async Task StopRunsArchiveHookBeforeProcessTerminationAndOutputCleanup()
        {
            var streamId = SeedStream(VideoStreamType.Permanent, ["https://cdn.example/one.ts"]);
            await _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            var handle = Assert.Single(_runner.Handles);
            await WaitUntilAsync(() => _archive.Started.Count == 1);

            var hookSawLiveProcess = false;
            var hookSawPlaylist = false;
            _archive.OnStopped = (id, reason) =>
            {
                if (id == streamId && reason == "stopped")
                {
                    hookSawLiveProcess = !handle.TerminateRequested;
                    hookSawPlaylist = File.Exists(_output.PlaylistPath(streamId));
                }
            };

            await _supervisor.StopAsync(streamId, TestContext.Current.CancellationToken);

            Assert.True(hookSawLiveProcess);
            Assert.True(hookSawPlaylist);
            Assert.False(File.Exists(_output.PlaylistPath(streamId)));
            Assert.Contains((streamId, "stopped"), _archive.Stopped);
        }

        [Fact]
        public async Task RestartAndProcessExitCancelOnlyVideoConnectionsAndKeepTimeshiftViewers()
        {
            var streamId = SeedStream(VideoStreamType.Permanent, ["https://cdn.example/one.ts"]);
            await _supervisor.StartAsync(streamId, TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => _archive.Started.Count == 1);
            var first = _runner.Handles[0];

            Assert.True(_registry.TryRegister(Guid.NewGuid(), Guid.NewGuid(), streamId, ConnectionStreamKind.VideoStream, out var videoToken));
            Assert.True(_registry.TryRegister(Guid.NewGuid(), Guid.NewGuid(), streamId, ConnectionStreamKind.Timeshift, out var timeshiftToken));
            var hookSawLiveProcess = false;
            _archive.OnStopped = (id, reason) =>
            {
                if (id == streamId && reason == "restart")
                {
                    hookSawLiveProcess = !first.TerminateRequested;
                }
            };

            await _supervisor.RestartAsync(streamId, TestContext.Current.CancellationToken);

            Assert.True(hookSawLiveProcess);
            Assert.True(videoToken.IsCancellationRequested);
            Assert.False(timeshiftToken.IsCancellationRequested);
            Assert.Contains((ConnectionStreamKind.VideoStream, streamId), _logs.EndedCalls);
            Assert.DoesNotContain((ConnectionStreamKind.Timeshift, streamId), _logs.EndedCalls);

            await WaitUntilAsync(() => _runner.Handles.Count == 2 && _archive.Started.Count == 2);
            var second = _runner.Handles[1];
            Assert.True(_registry.TryRegister(Guid.NewGuid(), Guid.NewGuid(), streamId, ConnectionStreamKind.VideoStream, out var exitVideoToken));
            var exitPlaylistExisted = false;
            _archive.OnStopped = (id, reason) =>
            {
                if (id == streamId && reason == "process_exit")
                {
                    exitPlaylistExisted = File.Exists(_output.PlaylistPath(streamId));
                }
            };

            second.SignalExit(137);
            await WaitUntilAsync(() =>
                _archive.Stopped.Any(call => call.StreamId == streamId && call.Reason == "process_exit")
                && exitVideoToken.IsCancellationRequested);

            Assert.True(exitPlaylistExisted);
            Assert.True(exitVideoToken.IsCancellationRequested);
            Assert.False(timeshiftToken.IsCancellationRequested);

            await _supervisor.StopAsync(streamId, TestContext.Current.CancellationToken);
            Assert.True(timeshiftToken.IsCancellationRequested);
            Assert.Contains((ConnectionStreamKind.Timeshift, streamId), _logs.EndedCalls);
        }

        [Fact]
        public async Task StopAndTeardownCancelTimeshiftEntriesWhileArchiveHookRunsFirst()
        {
            var stopId = SeedStream(VideoStreamType.Permanent, ["https://cdn.example/stop.ts"]);
            await _supervisor.StartAsync(stopId, TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => _archive.Started.Any(call => call.StreamId == stopId));
            Assert.True(_registry.TryRegister(Guid.NewGuid(), Guid.NewGuid(), stopId, ConnectionStreamKind.Timeshift, out var stopTimeshift));

            await _supervisor.StopAsync(stopId, TestContext.Current.CancellationToken);

            Assert.True(stopTimeshift.IsCancellationRequested);
            Assert.Contains((ConnectionStreamKind.Timeshift, stopId), _logs.EndedCalls);

            var teardownId = SeedStream(VideoStreamType.Permanent, ["https://cdn.example/teardown.ts"]);
            await _supervisor.StartAsync(teardownId, TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => _archive.Started.Any(call => call.StreamId == teardownId));
            Assert.True(_registry.TryRegister(Guid.NewGuid(), Guid.NewGuid(), teardownId, ConnectionStreamKind.VideoStream, out var teardownVideo));
            Assert.True(_registry.TryRegister(Guid.NewGuid(), Guid.NewGuid(), teardownId, ConnectionStreamKind.Timeshift, out var teardownTimeshift));
            var stopped = false;
            _archive.OnStopped = (id, reason) =>
            {
                if (id == teardownId && reason == "stopped")
                {
                    stopped = true;
                }
            };

            Assert.True(await _supervisor.TeardownAsync(teardownId, TestContext.Current.CancellationToken));

            Assert.True(stopped);
            Assert.True(teardownVideo.IsCancellationRequested);
            Assert.True(teardownTimeshift.IsCancellationRequested);
            Assert.Contains((ConnectionStreamKind.Timeshift, teardownId), _logs.EndedCalls);
        }

        private Guid SeedStream(
            VideoStreamType type,
            IReadOnlyList<string> sources,
            IReadOnlyList<string>? files = null,
            VideoStreamStatus status = VideoStreamStatus.Stopped,
            int? pid = null)
        {
            var id = Guid.NewGuid();
            _streams.Rows[id] = new VideoStream
            {
                Id = id,
                Name = "S" + id.ToString("N")[..6],
                Status = status,
                ProcessPid = pid,
                Type = type,
                CategoryId = Guid.NewGuid(),
                CategoryName = "C",
                DelayMinutes = 0,
                ArchiveDays = 0,
                Sources = sources,
                Files = files ?? [],
                VodItems = []
            };
            return id;
        }

        private void WritePackage(Guid streamId)
        {
            var hls = _output.HlsDirectory(streamId);
            Directory.CreateDirectory(hls);
            File.WriteAllBytes(Path.Combine(hls, "seg_000001.ts"), [1, 2, 3]);
            File.WriteAllText(
                _output.PlaylistPath(streamId),
                "#EXTM3U\n#EXTINF:4.0,\nseg_000001.ts\n");
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            for (var i = 0; i < 200; i++)
            {
                if (condition())
                {
                    return;
                }

                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            Assert.Fail("Condition was not reached.");
        }

        private sealed class FakeEnvironment : IHostEnvironment
        {
            public FakeEnvironment(string root) => ContentRootPath = root;

            public string EnvironmentName { get; set; } = "Testing";

            public string ApplicationName { get; set; } = "Fluxy.Tests";

            public string ContentRootPath { get; set; }

            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }

        private sealed class FakeRunner : IStreamProcessRunner
        {
            private int _nextPid = 1000;

            public FfmpegAvailability Availability { get; set; } = FfmpegAvailability.Ok("9.1");

            public bool WritePackage { get; set; } = true;

            public TaskCompletionSource? StartGate { get; set; }

            public int Starting;

            public Action<StreamProcessSpec, FakeHandle>? OnStart { get; set; }

            public List<StreamProcessSpec> Started { get; } = [];

            public List<FakeHandle> Handles { get; } = [];

            public List<(int Pid, string Marker)> Inspected { get; } = [];

            public List<(int Pid, string Marker)> TerminateCalls { get; } = [];

            public List<(int Pid, string Marker)> TerminatedVerified { get; } = [];

            public Dictionary<int, ManagedProcessInspection> Inspections { get; } = [];

            public Task<FfmpegAvailability> CheckAsync(CancellationToken cancellationToken = default)
                => Task.FromResult(Availability);

            public async Task<IStreamProcessHandle> StartAsync(
                StreamProcessSpec spec,
                CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref Starting);
                var pid = Interlocked.Increment(ref _nextPid);
                var handle = new FakeHandle(pid);
                Started.Add(spec);
                Handles.Add(handle);

                if (StartGate is { } gate)
                {
                    await gate.Task;
                }

                if (WritePackage && Directory.Exists(spec.WorkingDirectory))
                {
                    var hls = Path.Combine(spec.WorkingDirectory, "hls");
                    Directory.CreateDirectory(hls);
                    File.WriteAllBytes(Path.Combine(hls, "seg_000001.ts"), [1, 2, 3]);
                    File.WriteAllText(
                        Path.Combine(hls, "index.m3u8"),
                        "#EXTM3U\n#EXTINF:4.0,\nseg_000001.ts\n");
                }

                OnStart?.Invoke(spec, handle);
                return handle;
            }

            public Task<ManagedProcessInspection> InspectAsync(
                int pid,
                string outputMarker,
                CancellationToken cancellationToken = default)
            {
                Inspected.Add((pid, outputMarker));

                if (Inspections.TryGetValue(pid, out var configured))
                {
                    return Task.FromResult(configured);
                }

                return Task.FromResult(
                    Handles.Any(handle => handle.Pid == pid && !handle.HasExited)
                        ? ManagedProcessInspection.Verified(pid)
                        : ManagedProcessInspection.Missing(pid));
            }

            public Task TerminateAsync(
                int pid,
                string outputMarker,
                CancellationToken cancellationToken = default)
            {
                TerminateCalls.Add((pid, outputMarker));

                var inspection = Inspections.TryGetValue(pid, out var configured)
                    ? configured
                    : Handles.Any(handle => handle.Pid == pid && !handle.HasExited)
                        ? ManagedProcessInspection.Verified(pid)
                        : ManagedProcessInspection.Missing(pid);

                if (inspection.State is ManagedProcessState.Verified)
                {
                    TerminatedVerified.Add((pid, outputMarker));
                    Inspections[pid] = ManagedProcessInspection.Missing(pid);
                    var handle = Handles.FirstOrDefault(candidate => candidate.Pid == pid);

                    if (handle is not null)
                    {
                        handle.TerminateAsync(TimeSpan.Zero, cancellationToken).GetAwaiter().GetResult();
                    }
                }

                return Task.CompletedTask;
            }
        }

        private sealed class FakeHandle : IStreamProcessHandle
        {
            private readonly TaskCompletionSource<int> _exit =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public FakeHandle(int pid) => Pid = pid;

            public int Pid { get; }

            public Task<int> ExitTask => _exit.Task;

            public bool HasExited => _exit.Task.IsCompleted;

            public bool Terminated { get; private set; }

            public bool TerminateRequested { get; private set; }

            public bool CompletesOnTerminate { get; set; } = true;

            public void SignalExit(int code = 1) => _exit.TrySetResult(code);

            public Task TerminateAsync(TimeSpan grace, CancellationToken cancellationToken = default)
            {
                TerminateRequested = true;
                Terminated = true;

                if (CompletesOnTerminate)
                {
                    _exit.TrySetResult(137);
                }

                return Task.CompletedTask;
            }
        }

        private sealed class FakeArchiveHook : IArchiveRecordingHook
        {
            public List<StreamArchiveContext> Started { get; } = [];

            public List<(Guid StreamId, string Reason)> Stopped { get; } = [];

            public List<Guid> ConfigurationChanged { get; } = [];

            public Action<Guid, string>? OnStopped { get; set; }

            public Task OnStreamStartedAsync(
                StreamArchiveContext context,
                CancellationToken cancellationToken = default)
            {
                Started.Add(context);
                return Task.CompletedTask;
            }

            public Task OnStreamStoppedAsync(
                Guid streamId,
                string reason,
                CancellationToken cancellationToken = default)
            {
                OnStopped?.Invoke(streamId, reason);
                Stopped.Add((streamId, reason));
                return Task.CompletedTask;
            }

            public Task OnStreamConfigurationChangedAsync(
                Guid streamId,
                CancellationToken cancellationToken = default)
            {
                ConfigurationChanged.Add(streamId);
                return Task.CompletedTask;
            }
        }

        private sealed class FakeProblems : IStreamProblemService
        {
            public List<string> Messages { get; } = [];

            public Task RecordAsync(NewStreamProblem problem, CancellationToken cancellationToken = default)
            {
                Messages.Add(problem.ErrorMessage);
                return Task.CompletedTask;
            }

            public Task<StreamProblemPage> GetPageAsync(int page, int pageSize, string? search, Guid? streamId, DateTimeOffset? dateFrom, DateTimeOffset? dateTo, StreamProblemSortField sortBy, StreamProblemSortOrder sortOrder, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<long> ClearAllAsync(CancellationToken cancellationToken = default)
                => throw new NotSupportedException();
        }

        private sealed class FakeUnitOfWork : IUnitOfWork
        {
            public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

            public Task<UniqueViolationException?> TrySaveAsync(CancellationToken cancellationToken = default)
                => Task.FromResult<UniqueViolationException?>(null);

            public Task<UniqueViolationException?> TrySaveAsync(IReadOnlyCollection<string> constraintNames, CancellationToken cancellationToken = default)
                => Task.FromResult<UniqueViolationException?>(null);

            public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
                => operation(cancellationToken);
        }

        private sealed class FakeVideoStreams : IVideoStreamRepository
        {
            public Dictionary<Guid, VideoStream> Rows { get; } = [];

            public VideoStream? Get(Guid id) => Rows.TryGetValue(id, out var row) ? row : null;

            public Task<VideoStream?> GetAsync(Guid id, CancellationToken cancellationToken = default)
                => Task.FromResult(Get(id));

            public Task<VideoStream?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken = default)
                => Task.FromResult(Get(id));

            public Task<VideoStreamStatus?> SetStatusAsync(Guid id, VideoStreamStatus status, CancellationToken cancellationToken = default)
            {
                if (!Rows.TryGetValue(id, out var row))
                {
                    return Task.FromResult<VideoStreamStatus?>(null);
                }

                var previous = row.Status;
                Rows[id] = row with { Status = status };
                return Task.FromResult<VideoStreamStatus?>(previous);
            }

            public Task<VideoStreamStatus?> SetRunningWithProcessAsync(Guid id, int? pid, CancellationToken cancellationToken = default)
            {
                if (!Rows.TryGetValue(id, out var row))
                {
                    return Task.FromResult<VideoStreamStatus?>(null);
                }

                var previous = row.Status;
                Rows[id] = row with { Status = VideoStreamStatus.Running, ProcessPid = pid, ActiveSource = null };
                return Task.FromResult<VideoStreamStatus?>(previous);
            }

            public Task<VideoStreamStatus?> SetStoppedAsync(Guid id, CancellationToken cancellationToken = default)
            {
                if (!Rows.TryGetValue(id, out var row))
                {
                    return Task.FromResult<VideoStreamStatus?>(null);
                }

                var previous = row.Status;
                Rows[id] = row with { Status = VideoStreamStatus.Stopped, ProcessPid = null, ActiveSource = null };
                return Task.FromResult<VideoStreamStatus?>(previous);
            }

            public Task<bool> SetProcessPidAsync(Guid id, int? pid, CancellationToken cancellationToken = default)
            {
                if (!Rows.TryGetValue(id, out var row))
                {
                    return Task.FromResult(false);
                }

                Rows[id] = row with { ProcessPid = pid };
                return Task.FromResult(true);
            }

            public Task<bool> SetArchiveRecorderPidAsync(Guid id, int? pid, CancellationToken cancellationToken = default)
            {
                if (!Rows.TryGetValue(id, out var row))
                {
                    return Task.FromResult(false);
                }

                Rows[id] = row with { ArchiveRecorderPid = pid };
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

            public Task<bool> ClearActiveSourceAsync(Guid id, CancellationToken cancellationToken = default)
            {
                if (!Rows.TryGetValue(id, out var row))
                {
                    return Task.FromResult(false);
                }

                Rows[id] = row with { ActiveSource = null };
                return Task.FromResult(true);
            }

            public Task<IReadOnlyList<VideoStreamProcessState>> ReadProcessStatesAsync(CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<VideoStreamProcessState>>(
                    Rows.Values
                        .Where(row => row.ProcessPid is not null
                            || row.Type is VideoStreamType.Permanent
                                or VideoStreamType.OnlineSeries
                                or VideoStreamType.VodPlaylist
                                or VideoStreamType.FilePlaylist)
                        .Select(row => new VideoStreamProcessState
                        {
                            Id = row.Id,
                            Type = row.Type,
                            Status = row.Status,
                            ProcessPid = row.ProcessPid,
                            ActiveSource = row.ActiveSource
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
            public Task<IReadOnlyList<VideoStreamStatusCountRow>> ReadStatusCountsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class FakeStreamingRepository : IStreamingRepository
        {
            public FakeVideoStreams? Streams { get; set; }

            public Task<RelayTarget?> FindVisibleTargetAsync(RelayTargetKind kind, Guid id, IReadOnlyCollection<Guid> bouquetIds, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<Fluxy.Core.Archive.Models.ArchiveStreamTarget?> FindArchiveTargetAsync(Guid id, IReadOnlyCollection<Guid> bouquetIds, CancellationToken cancellationToken = default)
                => Task.FromResult<Fluxy.Core.Archive.Models.ArchiveStreamTarget?>(null);

            public Task<bool> SetActiveSourceIfChangedAsync(RelayTargetKind kind, Guid streamId, string activeSource, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (Streams?.Rows.TryGetValue(streamId, out var row) == true
                    && !string.Equals(row.ActiveSource, activeSource, StringComparison.Ordinal))
                {
                    Streams.Rows[streamId] = row with { ActiveSource = activeSource };
                    return Task.FromResult(true);
                }

                return Task.FromResult(false);
            }
        }

        private sealed class FakeConnectionLogs : IConnectionLogRepository
        {
            public List<Guid> EndedStreams { get; } = [];

            public List<(ConnectionStreamKind Kind, Guid StreamId)> EndedCalls { get; } = [];

            public Task<int> EndAllLiveForStreamAsync(ConnectionStreamKind kind, Guid streamId, DateTimeOffset endedAt, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                EndedStreams.Add(streamId);
                EndedCalls.Add((kind, streamId));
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

        private sealed class FakeVods : IVodRepository
        {
            public Task<VodItem?> GetAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult<VodItem?>(null);
            public Task<VodPage> GetPageAsync(int page, int pageSize, string? search, Guid? categoryId, VodStatus? status, VodType? type, Fluxy.Core.Vod.Enums.VodSortField sortBy, Fluxy.Core.Vod.Enums.VodSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<VodItem?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> CategoryIsUsableAsync(Guid categoryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlySet<Guid>> GetExistingIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> IsNameTakenAsync(string name, Guid categoryId, Guid? exceptVod, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<Fluxy.Core.Vod.Rows.VodImportRow>> GetImportRowsAsync(Guid categoryId, IReadOnlyCollection<string> names, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Guid> AddAsync(Core.Vod.Commands.VodItemWrite item, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<Guid>> AddRangeAsync(IReadOnlyList<Core.Vod.Commands.VodItemWrite> items, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> UpdateAsync(Guid id, Core.Vod.Commands.VodItemWrite item, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<VodStatus?> SetStatusAsync(Guid id, VodStatus status, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> SwitchPlaybackIfUnchangedAsync(Guid id, string expectedSource, Guid? expectedProfileId, string newSource, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class FakeEpisodes : IEpisodeRepository
        {
            public Task<IReadOnlyList<Episode>> GetActiveForSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Episode>>([]);
            public Task<Core.Series.ReadModels.EpisodePage> GetPageAsync(Guid seriesId, int page, int pageSize, string? search, int? seasonNumber, EpisodeStatus? status, EpisodeType? type, EpisodeSortField sortBy, EpisodeSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Core.Series.ReadModels.ResellerEpisodePage> GetResellerPageAsync(Guid seriesId, int page, int pageSize, string? search, int? seasonNumber, EpisodeStatus? status, EpisodeType? type, EpisodeSortField sortBy, EpisodeSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Core.Series.ReadModels.ClientEpisodePage> GetClientPageAsync(Guid seriesId, int page, int pageSize, string? search, EpisodeSortField sortBy, EpisodeSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Episode?> GetAsync(Guid seriesId, Guid episodeId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Episode?> FindForUpdateAsync(Guid seriesId, Guid episodeId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> SeasonExistsAsync(Guid seriesId, int seasonNumber, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> IsNumberTakenAsync(Guid seriesId, int seasonNumber, int episodeNumber, Guid? exceptEpisode, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Guid> AddAsync(Core.Series.Commands.EpisodeWrite episode, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task AddRangeAsync(IReadOnlyList<Core.Series.Commands.EpisodeWrite> episodes, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> UpdateAsync(Guid seriesId, Guid episodeId, Core.Series.Commands.EpisodeWrite episode, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> RemoveAsync(Guid seriesId, Guid episodeId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> SwitchPlaybackIfUnchangedAsync(Guid seriesId, Guid episodeId, string expectedSource, Guid? expectedProfileId, string newSource, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class FakeSeries : ISeriesRepository
        {
            public Task<Core.Series.ReadModels.SeriesDetail?> GetAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult<Core.Series.ReadModels.SeriesDetail?>(null);
            public Task<Core.Series.ReadModels.SeriesPage> GetPageAsync(int page, int pageSize, string? search, Guid? categoryId, SeriesStatus? status, SeriesSortField sortBy, SeriesSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Core.Series.ReadModels.ClientSeriesItem?> GetActiveAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<SeriesItem?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> CategoryIsUsableAsync(Guid categoryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> IsNameTakenAsync(string name, Guid categoryId, Guid? exceptSeries, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Guid> AddAsync(Core.Series.Commands.SeriesWrite series, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> UpdateAsync(Guid id, Core.Series.Commands.SeriesWrite series, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class FakeProfiles : ITranscodingProfileRepository
        {
            public Task<TranscodingProfile?> GetAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult<TranscodingProfile?>(null);
            public Task<TranscodingProfilePage> GetPageAsync(int page, int pageSize, string? search, Fluxy.Core.Transcoding.Enums.TranscodingProfileSortField sortBy, Fluxy.Core.Transcoding.Enums.TranscodingProfileSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<TranscodingProfileOption>> GetOptionsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> IsNameTakenAsync(string name, Guid? exceptProfile, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> CountReferencesAsync(Guid profileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Guid> AddAsync(Core.Transcoding.Commands.TranscodingProfileWrite profile, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> UpdateAsync(Guid id, Core.Transcoding.Commands.TranscodingProfileWrite profile, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }
    }
}
