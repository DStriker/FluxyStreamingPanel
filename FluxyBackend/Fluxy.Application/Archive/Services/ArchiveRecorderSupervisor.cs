using System.Collections.Concurrent;
using Fluxy.Application.Archive.Services;
using Fluxy.Application.Archive.Utils;
using Fluxy.Application.Streaming.Services;
using Fluxy.Application.Streaming.Utils;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Interfaces;
using Fluxy.Core.Streams.Models;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Archive.Services
{
    /// <summary>
    /// Supervises the local archive recorder children: one background loop per stream, per-stream
    /// activation gates, PID persistence, recorder failure backoff/retry and stop/finalize.
    /// </summary>
    /// <remarks>
    /// The recorder reads the stream's local generated HLS playlist, so it is started after P3b
    /// readiness and stopped before the stream output is cleaned. It is independent of the stream
    /// process: a recorder failure finalizes the last committed recording, records one generic
    /// stream problem and retries with backoff while the archive run is still desired; it never
    /// stops or fails the live stream. Logs carry stream id, PID, exit code and error type only.
    /// </remarks>
    public sealed class ArchiveRecorderSupervisor
    {
        private const string RecorderStoppedMessage = "Archive recorder stopped unexpectedly.";
        private const string RecorderStartFailedMessage = "Archive recorder failed to start.";

        private readonly IStreamProcessRunner _runner;
        private readonly StreamOutputStore _output;
        private readonly ArchiveOutputStore _archiveStore;
        private readonly ArchiveRecordingComposer _composer;
        private readonly IActiveRelayRegistry _registry;
        private readonly IServiceScopeFactory _scopes;
        private readonly StreamingOptions _options;
        private readonly TimeProvider _time;
        private readonly ILogger<ArchiveRecorderSupervisor> _logger;
        private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _gates = new();
        private readonly ConcurrentDictionary<Guid, RunState> _runs = new();

        /// <summary>
        /// Initializes a new instance of the <see cref="ArchiveRecorderSupervisor"/> class.
        /// </summary>
        public ArchiveRecorderSupervisor(
            IStreamProcessRunner runner,
            StreamOutputStore output,
            ArchiveOutputStore archiveStore,
            ArchiveRecordingComposer composer,
            IActiveRelayRegistry registry,
            IServiceScopeFactory scopes,
            StreamingOptions options,
            TimeProvider time,
            ILogger<ArchiveRecorderSupervisor> logger)
        {
            _runner = runner;
            _output = output;
            _archiveStore = archiveStore;
            _composer = composer;
            _registry = registry;
            _scopes = scopes;
            _options = options;
            _time = time;
            _logger = logger;
        }

        /// <summary>Streams whose recorder loop is currently active.</summary>
        public IReadOnlyCollection<Guid> ActiveStreamIds
            => _runs
                .Where(pair => !pair.Value.LoopTask.IsCompleted)
                .Select(pair => pair.Key)
                .ToList();

        /// <summary>
        /// Starts recording for one stream after P3b output readiness: only a Permanent Running
        /// row with <c>ArchiveDays &gt; 0</c> and a live process is accepted; idempotent.
        /// </summary>
        /// <param name="context">Stream, process and output directory facts.</param>
        /// <param name="cancellationToken">Token to cancel the hook.</param>
        public async Task HandleStreamStartedAsync(
            StreamArchiveContext context,
            CancellationToken cancellationToken = default)
        {
            Guid streamId = context.StreamId;

            await using var gate = await EnterGateAsync(streamId, cancellationToken);

            try
            {
                var stream = await ReadStreamAsync(streamId, cancellationToken);

                if (stream is null
                    || stream.Type is not VideoStreamType.Permanent
                    || stream.Status is not VideoStreamStatus.Running
                    || stream.ArchiveDays <= 0
                    || stream.ProcessPid is null)
                {
                    return;
                }

                if (_runs.TryGetValue(streamId, out var existing) && !existing.LoopTask.IsCompleted)
                {
                    return;
                }

                var outputDirectory = string.IsNullOrWhiteSpace(context.OutputDirectory)
                    ? _output.StreamDirectory(streamId)
                    : context.OutputDirectory;
                var playlistPath = Path.Combine(outputDirectory, "hls", "index.m3u8");

                StartLoop(streamId, playlistPath);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Starting the archive recorder for stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
        }

        /// <summary>
        /// Stops and finalizes the recorder for one stream. Idempotent; records no stream problem.
        /// </summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="reason">Fixed P3b stop/exit reason.</param>
        /// <param name="cancellationToken">Token to cancel waiting for the stop.</param>
        public async Task HandleStreamStoppedAsync(
            Guid streamId,
            string reason,
            CancellationToken cancellationToken = default)
        {
            await using var gate = await EnterGateAsync(streamId, cancellationToken);

            try
            {
                await StopRunAsync(streamId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Stopping the archive recorder for stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
        }

        /// <summary>
        /// Handles a successful stream update that changed the Permanent type or archive length:
        /// disabling or leaving Permanent stops/finalizes the recorder, cancels Timeshift clients
        /// and ends their live rows; enabling while a Permanent Running process exists starts
        /// recording (waiting for HLS readiness).
        /// </summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="cancellationToken">Token to cancel the hook.</param>
        public async Task HandleConfigurationChangedAsync(
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            await using var gate = await EnterGateAsync(streamId, cancellationToken);

            try
            {
                var stream = await ReadStreamAsync(streamId, cancellationToken);
                var disabled = stream is null
                    || stream.Type is not VideoStreamType.Permanent
                    || stream.ArchiveDays <= 0;

                if (disabled)
                {
                    await StopRunAsync(streamId, cancellationToken);
                    await CancelTimeshiftAsync(streamId, cancellationToken);
                    return;
                }

                if (_runs.TryGetValue(streamId, out var existing) && !existing.LoopTask.IsCompleted)
                {
                    return;
                }

                if (stream!.Status is VideoStreamStatus.Running && stream.ProcessPid is not null)
                {
                    var playlistPath = Path.Combine(
                        _output.StreamDirectory(streamId),
                        "hls",
                        "index.m3u8");
                    StartLoop(streamId, playlistPath);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Applying the archive configuration change for stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
        }

        /// <summary>
        /// Stops every remaining recorder run (host shutdown): terminates trees, flushes/finalizes
        /// active recordings, clears PIDs best effort and cleans ingest directories.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public async Task StopAllAsync(CancellationToken cancellationToken = default)
        {
            foreach (var streamId in _runs.Keys.ToList())
            {
                try
                {
                    await HandleStreamStoppedAsync(streamId, "shutdown", cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _logger.LogWarning(
                        "Stopping the archive recorder for stream {StreamId} during shutdown failed ({ErrorType}).",
                        streamId,
                        exception.GetType().Name);
                }
            }

            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var states = await streams.ReadArchiveRecorderStatesAsync(cancellationToken);

                foreach (var state in states)
                {
                    await streams.SetArchiveRecorderPidAsync(state.Id, null, cancellationToken);
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(
                    "Clearing persisted archive recorder PIDs during shutdown failed ({ErrorType}).",
                    exception.GetType().Name);
            }
        }

        private void StartLoop(Guid streamId, string playlistPath)
        {
            if (_runs.TryGetValue(streamId, out var previous) && previous.LoopTask.IsCompleted)
            {
                _runs.TryRemove(new KeyValuePair<Guid, RunState>(streamId, previous));
            }

            var cts = new CancellationTokenSource();
            var run = new RunState(streamId, playlistPath, cts);

            if (!_runs.TryAdd(streamId, run))
            {
                cts.Dispose();
                return;
            }

            run.LoopTask = Task.Run(() => RunLoopAsync(run), CancellationToken.None);
        }

        private async Task RunLoopAsync(RunState run)
        {
            var token = run.LoopCts.Token;
            var streamId = run.StreamId;
            var playlistPath = run.PlaylistPath;
            var backoffLevel = 0;

            try
            {
                while (!token.IsCancellationRequested)
                {
                    if (!File.Exists(playlistPath))
                    {
                        try
                        {
                            await Task.Delay(
                                TimeSpan.FromMilliseconds(Math.Max(50, _options.ArchiveComposerPollMilliseconds)),
                                token);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }

                        continue;
                    }

                    var ingestDirectory = _archiveStore.PrepareIngestDirectory(streamId);
                    DateTimeOffset recorderStartedAt;
                    IStreamProcessHandle? handle = null;
                    CancellationTokenSource? flushCts = null;
                    Task<ArchiveComposerResult>? composerTask = null;
                    var pid = 0;

                    try
                    {
                        // The pinned FFmpeg 9.1 executable is probed on every recorder attempt,
                        // exactly like the stream process itself; unavailable/wrong-version or a
                        // probe exception is a recorder failure with generic problem + backoff.
                        FfmpegAvailability availability;

                        try
                        {
                            availability = await _runner.CheckAsync(token);
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        {
                            break;
                        }
                        catch (Exception exception)
                        {
                            _logger.LogWarning(
                                "Probing ffmpeg for the archive recorder of stream {StreamId} failed ({ErrorType}).",
                                streamId,
                                exception.GetType().Name);
                            await RecordProblemAsync(streamId, RecorderStartFailedMessage);
                            await BackoffAsync(backoffLevel, token);
                            backoffLevel = NextLevel(backoffLevel);
                            continue;
                        }

                        if (!availability.Available)
                        {
                            _logger.LogWarning(
                                "FFmpeg {Version} is not available for the archive recorder of stream {StreamId} ({Reason}).",
                                StreamingOptions.FfmpegVersion,
                                streamId,
                                availability.Reason);
                            await RecordProblemAsync(streamId, RecorderStartFailedMessage);
                            await BackoffAsync(backoffLevel, token);
                            backoffLevel = NextLevel(backoffLevel);
                            continue;
                        }

                        IReadOnlyList<string> arguments;

                        try
                        {
                            arguments = FfmpegArgumentBuilder.BuildArchiveRecorder(
                                playlistPath,
                                ingestDirectory,
                                _options);
                        }
                        catch (Exception exception) when (exception is ArgumentException)
                        {
                            _logger.LogWarning(
                                "Building the archive recorder arguments for stream {StreamId} failed ({ErrorType}).",
                                streamId,
                                exception.GetType().Name);
                            await RecordProblemAsync(streamId, RecorderStartFailedMessage);
                            await BackoffAsync(backoffLevel, token);
                            backoffLevel = NextLevel(backoffLevel);
                            continue;
                        }

                        var spec = new StreamProcessSpec
                        {
                            Arguments = arguments,
                            WorkingDirectory = ingestDirectory,
                            OutputMarker = ingestDirectory
                        };

                        recorderStartedAt = _time.GetUtcNow();

                        try
                        {
                            handle = await _runner.StartAsync(spec, token);
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        {
                            break;
                        }
                        catch (Exception exception)
                        {
                            _logger.LogWarning(
                                "Starting the archive recorder for stream {StreamId} failed ({ErrorType}).",
                                streamId,
                                exception.GetType().Name);
                            await RecordProblemAsync(streamId, RecorderStartFailedMessage);
                            await BackoffAsync(backoffLevel, token);
                            backoffLevel = NextLevel(backoffLevel);
                            continue;
                        }

                        pid = handle.Pid;
                        run.Pid = pid;

                        if (!await PersistRecorderPidAsync(streamId, pid))
                        {
                            _logger.LogWarning(
                                "Persisting the archive recorder PID {Pid} for stream {StreamId} failed; the recorder was stopped.",
                                pid,
                                streamId);
                            await TerminateQuietAsync(handle, ingestDirectory);
                            await RecordProblemAsync(streamId, RecorderStartFailedMessage);
                            await BackoffAsync(backoffLevel, token);
                            backoffLevel = NextLevel(backoffLevel);
                            continue;
                        }

                        backoffLevel = 0;
                        flushCts = new CancellationTokenSource();
                        var composerContext = new ArchiveComposerContext
                        {
                            StreamId = streamId,
                            IngestDirectory = ingestDirectory,
                            RecorderStartedAtUtc = recorderStartedAt
                        };

                        composerTask = Task.Run(
                            () => _composer.RunAsync(composerContext, flushCts.Token),
                            CancellationToken.None);

                        var exitTask = handle.ExitTask;
                        var cancelTask = Task.Delay(Timeout.InfiniteTimeSpan, _time, token);
                        var first = await Task.WhenAny(exitTask, composerTask, cancelTask);

                        if (first == cancelTask)
                        {
                            await StopRecorderAndFlushAsync(handle, ingestDirectory, flushCts, composerTask);
                            await ClearRecorderPidAsync(streamId);
                            _archiveStore.CleanIngestDirectory(streamId);
                            break;
                        }

                        if (first == composerTask)
                        {
                            var composerResult = await ObserveComposerAsync(composerTask);
                            await StopRecorderAndFlushAsync(handle, ingestDirectory, flushCts, composerTask);
                            await ClearRecorderPidAsync(streamId);
                            _archiveStore.CleanIngestDirectory(streamId);

                            if (token.IsCancellationRequested)
                            {
                                break;
                            }

                            if (composerResult.Failed)
                            {
                                _logger.LogWarning(
                                    "The archive composer for stream {StreamId} failed while the recorder was running.",
                                    streamId);
                            }

                            await RecordProblemAsync(streamId, RecorderStoppedMessage);
                            await BackoffAsync(backoffLevel, token);
                            backoffLevel = NextLevel(backoffLevel);
                            continue;
                        }

                        var exitCode = await ObserveExitAsync(exitTask);
                        _logger.LogWarning(
                            "The archive recorder PID {Pid} for stream {StreamId} exited unexpectedly with code {ExitCode}.",
                            pid,
                            streamId,
                            exitCode);

                        flushCts.Cancel();
                        await ObserveComposerAsync(composerTask);
                        await ClearRecorderPidAsync(streamId);
                        _archiveStore.CleanIngestDirectory(streamId);

                        if (token.IsCancellationRequested)
                        {
                            break;
                        }

                        await RecordProblemAsync(streamId, RecorderStoppedMessage);
                        await BackoffAsync(backoffLevel, token);
                        backoffLevel = NextLevel(backoffLevel);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        if (handle is not null)
                        {
                            await StopRecorderAndFlushAsync(handle, ingestDirectory, flushCts, composerTask);
                        }

                        await ClearRecorderPidAsync(streamId);
                        _archiveStore.CleanIngestDirectory(streamId);
                        break;
                    }
                    catch (Exception exception)
                    {
                        _logger.LogWarning(
                            "An archive recorder attempt for stream {StreamId} failed ({ErrorType}).",
                            streamId,
                            exception.GetType().Name);
                        if (handle is not null)
                        {
                            await StopRecorderAndFlushAsync(handle, ingestDirectory, flushCts, composerTask);
                        }

                        await ClearRecorderPidAsync(streamId);
                        _archiveStore.CleanIngestDirectory(streamId);

                        if (token.IsCancellationRequested)
                        {
                            break;
                        }

                        await RecordProblemAsync(streamId, RecorderStoppedMessage);
                        await BackoffAsync(backoffLevel, token);
                        backoffLevel = NextLevel(backoffLevel);
                    }
                    finally
                    {
                        flushCts?.Dispose();
                        run.Pid = null;
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    "The archive recorder loop for stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
            finally
            {
                run.Pid = null;
                _runs.TryRemove(new KeyValuePair<Guid, RunState>(streamId, run));
                run.LoopCts.Dispose();
            }
        }

        private async Task StopRunAsync(Guid streamId, CancellationToken cancellationToken)
        {
            if (_runs.TryGetValue(streamId, out var run) && !run.LoopTask.IsCompleted)
            {
                try
                {
                    run.LoopCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                if (!await WaitForCompletionAsync(run.LoopTask, StopWaitBudget))
                {
                    // The recorder loop still owns the child/composer state. Clearing the PID
                    // or ingest directory here would let the still-running loop race cleanup or
                    // lose chunks; leave both for startup reconciliation instead.
                    _logger.LogWarning(
                        "Stopping the archive recorder for stream {StreamId} timed out after {BudgetSeconds} s; PID and ingest state kept for reconciliation.",
                        streamId,
                        StopWaitBudget.TotalSeconds);
                    return;
                }
            }

            // Reached only when no loop is running or the loop finished its own termination,
            // recorder-tree kill, composer flush and finalization path.
            await ClearRecorderPidAsync(streamId);
            _archiveStore.CleanIngestDirectory(streamId);
            _ = cancellationToken;
        }

        private async Task StopRecorderAndFlushAsync(
            IStreamProcessHandle handle,
            string ingestDirectory,
            CancellationTokenSource? flushCts,
            Task<ArchiveComposerResult>? composerTask)
        {
            await TerminateQuietAsync(handle, ingestDirectory);

            if (flushCts is not null && !flushCts.IsCancellationRequested)
            {
                try
                {
                    flushCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            if (composerTask is not null)
            {
                await ObserveComposerAsync(composerTask);
            }
        }

        private async Task TerminateQuietAsync(IStreamProcessHandle handle, string ingestDirectory)
        {
            try
            {
                var grace = TimeSpan.FromSeconds(Math.Max(0, _options.StopGraceSeconds));
                await handle.TerminateAsync(grace, CancellationToken.None);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Terminating archive recorder PID {Pid} failed ({ErrorType}).",
                    handle.Pid,
                    exception.GetType().Name);
            }

            if (!handle.HasExited)
            {
                try
                {
                    await _runner.TerminateAsync(handle.Pid, ingestDirectory, CancellationToken.None);
                }
                catch (Exception exception)
                {
                    _logger.LogWarning(
                        "Terminating persisted archive recorder PID {Pid} failed ({ErrorType}).",
                        handle.Pid,
                        exception.GetType().Name);
                }
            }
        }

        private async Task<ArchiveComposerResult> ObserveComposerAsync(Task<ArchiveComposerResult>? task)
        {
            if (task is null)
            {
                return ArchiveComposerResult.Success();
            }

            try
            {
                return await task;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(
                    "The archive composer task failed ({ErrorType}).",
                    exception.GetType().Name);
                return ArchiveComposerResult.Failure();
            }
            catch (OperationCanceledException)
            {
                return ArchiveComposerResult.Failure();
            }
        }

        private static async Task<int> ObserveExitAsync(Task<int> exitTask)
        {
            try
            {
                return await exitTask;
            }
            catch (Exception exception) when (exception is InvalidOperationException
                or OperationCanceledException)
            {
                return -1;
            }
        }

        private async Task CancelTimeshiftAsync(Guid streamId, CancellationToken cancellationToken)
        {
            _registry.CancelForStream(streamId, ConnectionStreamKind.Timeshift);

            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var logs = scope.ServiceProvider.GetRequiredService<IConnectionLogRepository>();
                await logs.EndAllLiveForStreamAsync(
                    ConnectionStreamKind.Timeshift,
                    streamId,
                    _time.GetUtcNow(),
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Ending live timeshift connections for stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
        }

        private async Task<VideoStream?> ReadStreamAsync(Guid streamId, CancellationToken cancellationToken)
        {
            await using var scope = _scopes.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
            return await streams.GetAsync(streamId, cancellationToken);
        }

        private async Task<bool> PersistRecorderPidAsync(Guid streamId, int pid)
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

                if (!await streams.SetArchiveRecorderPidAsync(streamId, pid, CancellationToken.None))
                {
                    return false;
                }

                await unitOfWork.SaveChangesAsync(CancellationToken.None);
                return true;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Persisting archive recorder PID {Pid} for stream {StreamId} failed ({ErrorType}).",
                    pid,
                    streamId,
                    exception.GetType().Name);
                return false;
            }
        }

        private async Task ClearRecorderPidAsync(Guid streamId)
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

                if (await streams.SetArchiveRecorderPidAsync(streamId, null, CancellationToken.None))
                {
                    await unitOfWork.SaveChangesAsync(CancellationToken.None);
                }
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Clearing archive recorder PID for stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
        }

        private async Task RecordProblemAsync(Guid streamId, string message)
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var problems = scope.ServiceProvider.GetRequiredService<IStreamProblemService>();
                await problems.RecordAsync(
                    new NewStreamProblem { StreamId = streamId, ErrorMessage = message },
                    CancellationToken.None);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Recording an archive stream problem for stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
        }

        private async Task BackoffAsync(int level, CancellationToken token)
        {
            var max = Math.Max(1, _options.MaxBackoffMilliseconds);
            var multiplier = Math.Pow(2, Math.Min(Math.Max(0, level), 10));
            var milliseconds = Math.Min(Math.Max(0, _options.RestartBackoffMilliseconds) * multiplier, max);

            if (milliseconds <= 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(milliseconds), _time, token);
        }

        private static int NextLevel(int level) => Math.Min(level + 1, 10);

        /// <summary>
        /// Stop-hook budget: the configured recorder termination grace, a fixed kill-confirmation
        /// allowance (matching the local runner's post-kill wait), and a composer flush/finalize
        /// allowance, so the outer wait covers the recorder loop's own cleanup phase. A genuine
        /// timeout leaves PID/ingest state for startup reconciliation.
        /// </summary>
        private TimeSpan StopWaitBudget
            => TimeSpan.FromSeconds(Math.Max(0, _options.StopGraceSeconds))
                + TimeSpan.FromSeconds(5)
                + TimeSpan.FromSeconds(Math.Max(1, _options.StopGraceSeconds));

        private static async Task<bool> WaitForCompletionAsync(Task? task, TimeSpan timeout)
        {
            if (task is null || task.IsCompleted)
            {
                return true;
            }

            try
            {
                var completed = await Task.WhenAny(task, Task.Delay(timeout));
                return completed == task;
            }
            catch (Exception exception) when (exception is OperationCanceledException)
            {
                return task.IsCompleted;
            }
        }

        private async Task<GateLease> EnterGateAsync(Guid streamId, CancellationToken cancellationToken)
        {
            var gate = _gates.GetOrAdd(streamId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(cancellationToken);
            return new GateLease(gate);
        }

        private sealed class GateLease : IAsyncDisposable
        {
            private readonly SemaphoreSlim _gate;

            public GateLease(SemaphoreSlim gate) => _gate = gate;

            public ValueTask DisposeAsync()
            {
                _gate.Release();
                return ValueTask.CompletedTask;
            }
        }

        private sealed class RunState
        {
            public RunState(Guid streamId, string playlistPath, CancellationTokenSource loopCts)
            {
                StreamId = streamId;
                PlaylistPath = playlistPath;
                LoopCts = loopCts;
                LoopTask = Task.CompletedTask;
            }

            public Guid StreamId { get; }

            public string PlaylistPath { get; }

            public CancellationTokenSource LoopCts { get; }

            public Task LoopTask { get; set; }

            public int? Pid { get; set; }
        }
    }
}
