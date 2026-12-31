using System.Collections.Concurrent;
using Fluxy.Core.Persistence.Interfaces;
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
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Streams.Rows;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Supervises generated-family ffmpeg processes: per-stream start/stop/restart, Permanent
    /// source failover, playlist retry/backoff, PID/status persistence, public connection
    /// teardown, startup reconciliation and graceful shutdown.
    /// </summary>
    /// <remarks>
    /// The stored <c>Status</c> is the desired state. An unexpected exit never flips a Running
    /// row to Stopped: the supervisor clears PID/ActiveSource, cancels public clients, records a
    /// generic stream problem and retries according to the stream family. Execution is local to
    /// this installation; server reference fields remain metadata in P3b.
    /// </remarks>
    public sealed class StreamProcessSupervisor : IStreamProcessSupervisor, IHostedService
    {
        private const string PermanentSourceFailed = "Permanent stream source failed.";
        private const string PermanentProcessStopped = "Permanent stream process stopped unexpectedly.";
        private const string PermanentNoSource = "No permanent stream source is available.";

        private readonly IStreamProcessRunner _runner;
        private readonly StreamOutputStore _output;
        private readonly IActiveRelayRegistry _registry;
        private readonly IHlsSessionRegistry _hls;
        private readonly IArchiveRecordingHook _archive;
        private readonly IServiceScopeFactory _scopes;
        private readonly StreamingOptions _options;
        private readonly TimeProvider _time;
        private readonly ILogger<StreamProcessSupervisor> _logger;
        private readonly ConcurrentDictionary<Guid, Gate> _gates = new();
        private readonly ConcurrentDictionary<Guid, Runtime> _runtimes = new();

        /// <summary>
        /// Initializes a new instance of the <see cref="StreamProcessSupervisor"/> class.
        /// </summary>
        public StreamProcessSupervisor(
            IStreamProcessRunner runner,
            StreamOutputStore output,
            IActiveRelayRegistry registry,
            IHlsSessionRegistry hls,
            IArchiveRecordingHook archive,
            IServiceScopeFactory scopes,
            StreamingOptions options,
            TimeProvider time,
            ILogger<StreamProcessSupervisor> logger)
        {
            _runner = runner;
            _output = output;
            _registry = registry;
            _hls = hls;
            _archive = archive;
            _scopes = scopes;
            _options = options;
            _time = time;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<VideoStreamOutcome> StartAsync(
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            using var gate = await EnterGateAsync(streamId, cancellationToken);

            try
            {
                var stream = await ReadStreamAsync(streamId, cancellationToken);

                if (stream is null)
                {
                    return NotFound(streamId);
                }

                if (!IsGenerated(stream.Type))
                {
                    return await SetRowStatusAsync(
                        streamId,
                        VideoStreamStatus.Running,
                        VideoStreamAction.Started,
                        cancellationToken);
                }

                var availability = await _runner.CheckAsync(cancellationToken);

                if (!availability.Available)
                {
                    return ProcessUnavailable(streamId);
                }

                var runtime = _runtimes.GetOrAdd(streamId, _ => new Runtime());

                if (runtime.Current is { } existingLive && !existingLive.Handle.HasExited)
                {
                    // A retained live handle (for example after an unconfirmed teardown/restart)
                    // is reused as the idempotent started answer: never launch a duplicate or
                    // overwrite the persisted PID/Current tracking.
                    return Started(streamId);
                }

                if (runtime.DesiredRunning && runtime.LoopTask is { IsCompleted: false })
                {
                    return Started(streamId);
                }

                var plan = await BuildPlanAsync(stream, cancellationToken);
                var loopCts = new CancellationTokenSource();
                runtime.DesiredRunning = true;
                runtime.LoopCts = loopCts;
                runtime.StreamType = stream.Type;
                runtime.Generation++;

                Attempt? initial = null;
                var initialLaunchFailed = false;

                try
                {
                    if (HasCandidates(plan))
                    {
                        initial = await LaunchAttemptAsync(
                            stream,
                            plan,
                            0,
                            runtime,
                            loopCts.Token);
                        initialLaunchFailed = initial is null;
                    }

                    if (initial is null)
                    {
                        var persisted = await PersistRunningAsync(streamId, null, cancellationToken);

                        if (!persisted)
                        {
                            runtime.DesiredRunning = false;
                            runtime.LoopCts = null;
                            loopCts.Cancel();
                            loopCts.Dispose();
                            return NotFound(streamId);
                        }
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    runtime.DesiredRunning = false;
                    runtime.LoopCts = null;
                    runtime.Current = null;
                    loopCts.Cancel();
                    loopCts.Dispose();
                    throw;
                }

                runtime.Current = initial;
                runtime.LoopTask = Task.Run(
                    () => RunLoopAsync(
                        streamId,
                        stream,
                        plan,
                        initial,
                        initialLaunchFailed,
                        runtime,
                        loopCts),
                    CancellationToken.None);

                return Started(streamId);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            finally
            {
            }
        }

        /// <inheritdoc />
        public async Task<VideoStreamOutcome> StopAsync(
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            using var gate = await EnterGateAsync(streamId, cancellationToken);

            try
            {
                var stream = await ReadStreamAsync(streamId, cancellationToken);

                if (stream is null)
                {
                    return NotFound(streamId);
                }

                if (!IsGenerated(stream.Type))
                {
                    return await SetRowStatusAsync(
                        streamId,
                        VideoStreamStatus.Stopped,
                        VideoStreamAction.Stopped,
                        cancellationToken);
                }

                // Close visibility first: a Stopped row rejects new opens immediately, while the
                // PID is still kept until the process tree is confirmed gone.
                if (!await PersistStatusOnlyAsync(streamId, VideoStreamStatus.Stopped, cancellationToken))
                {
                    return NotFound(streamId);
                }

                _runtimes.TryGetValue(streamId, out var runtime);
                runtime?.DesiredRunning = false;

                if (runtime?.LoopCts is { } loopCts)
                {
                    try
                    {
                        loopCts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }

                if (runtime?.LoopTask is { } loopTask)
                {
                    await WaitTaskQuietlyAsync(loopTask, LoopWaitTimeout);
                }

                // The recorder reads the generated HLS directory, so it must stop/finalize before
                // any generated output is cleaned or the stream process is terminated.
                if (stream.Type is VideoStreamType.Permanent)
                {
                    await InvokeArchiveStoppedAsync(streamId, "stopped");
                }

                await CancelPublicConnectionsAsync(streamId);
                await CancelTimeshiftConnectionsAsync(streamId);

                var confirmed = true;
                var terminated = false;

                if (runtime?.Current is { } attempt)
                {
                    confirmed = await TerminateAttemptAsync(attempt, cancellationToken);
                    terminated = true;
                }

                if (!terminated && stream.ProcessPid is { } persistedPid)
                {
                    confirmed = await TerminatePersistedAsync(streamId, persistedPid, cancellationToken);
                }

                if (confirmed)
                {
                    await PersistStoppedAsync(streamId);
                }
                else
                {
                    await PersistClearActiveSourceAsync(streamId);
                    _logger.LogWarning(
                        "Managed ffmpeg process for stream {StreamId} could not be confirmed stopped; PID kept for reconciliation.",
                        streamId);
                }

                _output.CleanStreamDirectory(streamId);

                if (runtime is not null)
                {
                    runtime.Current = null;
                    runtime.LoopTask = null;
                    runtime.LoopCts?.Dispose();
                    runtime.LoopCts = null;
                    runtime.DesiredRunning = false;
                    runtime.Generation++;
                    _runtimes.TryRemove(streamId, out _);
                }

                return Stopped(streamId);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            finally
            {
            }
        }

        /// <inheritdoc />
        public async Task<VideoStreamOutcome> RestartAsync(
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            using var gate = await EnterGateAsync(streamId, cancellationToken);

            try
            {
                var stream = await ReadStreamAsync(streamId, cancellationToken);

                if (stream is null)
                {
                    return NotFound(streamId);
                }

                if (!IsGenerated(stream.Type))
                {
                    return await SetRowStatusAsync(
                        streamId,
                        VideoStreamStatus.Running,
                        VideoStreamAction.Restarted,
                        cancellationToken);
                }

                var availability = await _runner.CheckAsync(cancellationToken);

                if (!availability.Available)
                {
                    // Availability is checked before anything is touched: a failed restart keeps
                    // the existing process alive and returns 503.
                    return ProcessUnavailable(streamId);
                }

                _runtimes.TryGetValue(streamId, out var runtime);
                runtime ??= new Runtime();
                var terminationConfirmed = true;
                var hadRuntimeToStop = runtime.LoopTask is not null
                    || runtime.Current is not null
                    || stream.ProcessPid is not null;

                if (runtime.LoopCts is { } previousLoop)
                {
                    runtime.DesiredRunning = false;
                    try
                    {
                        previousLoop.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }

                if (runtime.LoopTask is { } previousTask)
                {
                    await WaitTaskQuietlyAsync(previousTask, LoopWaitTimeout);
                }

                // Archive finalize runs before the previous process is terminated or its generated
                // output is cleaned; the recorder reads that HLS package.
                if (stream.Type is VideoStreamType.Permanent)
                {
                    await InvokeArchiveStoppedAsync(streamId, "restart");
                }

                if (runtime.Current is { } previousAttempt2)
                {
                    terminationConfirmed = await TerminateAttemptAsync(previousAttempt2, cancellationToken);
                    await DisposeAttemptAsync(previousAttempt2);
                }
                else if (stream.ProcessPid is { } previousPid)
                {
                    terminationConfirmed = await TerminatePersistedAsync(
                        streamId,
                        previousPid,
                        cancellationToken);
                }

                if (hadRuntimeToStop && !terminationConfirmed)
                {
                    runtime.DesiredRunning = stream.Status is VideoStreamStatus.Running;
                    _logger.LogWarning(
                        "Restart of stream {StreamId} refused because the previous managed process could not be confirmed stopped.",
                        streamId);
                    return ProcessUnavailable(streamId);
                }

                if (hadRuntimeToStop)
                {
                    // Restart cancels only live generated viewers; completed-archive timeshift
                    // viewers are kept while the stream remains Running.
                    await CancelPublicConnectionsAsync(streamId);
                }

                runtime.Current = null;
                runtime.LoopTask = null;
                runtime.LoopCts?.Dispose();
                runtime.LoopCts = null;
                runtime.Generation++;

                var plan = await BuildPlanAsync(stream, cancellationToken);
                runtime = _runtimes.GetOrAdd(streamId, _ => runtime!);
                var loopCts = new CancellationTokenSource();
                runtime.DesiredRunning = true;
                runtime.LoopCts = loopCts;
                runtime.StreamType = stream.Type;
                runtime.Generation++;

                Attempt? initial = null;
                var initialLaunchFailed = false;

                try
                {
                    if (HasCandidates(plan))
                    {
                        initial = await LaunchAttemptAsync(
                            stream,
                            plan,
                            0,
                            runtime,
                            loopCts.Token);
                        initialLaunchFailed = initial is null;
                    }

                    if (initial is null)
                    {
                        if (!await PersistRunningAsync(streamId, null, cancellationToken))
                        {
                            runtime.DesiredRunning = false;
                            runtime.LoopCts = null;
                            loopCts.Cancel();
                            loopCts.Dispose();
                            return NotFound(streamId);
                        }
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    runtime.DesiredRunning = false;
                    runtime.LoopCts = null;
                    runtime.Current = null;
                    loopCts.Cancel();
                    loopCts.Dispose();
                    throw;
                }

                runtime.Current = initial;
                runtime.LoopTask = Task.Run(
                    () => RunLoopAsync(
                        streamId,
                        stream,
                        plan,
                        initial,
                        initialLaunchFailed,
                        runtime,
                        loopCts),
                    CancellationToken.None);

                return Restarted(streamId);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            finally
            {
            }
        }

        /// <inheritdoc />
        public bool HasLiveProcess(Guid streamId)
            => _runtimes.TryGetValue(streamId, out var runtime)
                && runtime.Current is { } attempt
                && !attempt.Handle.HasExited;

        /// <inheritdoc />
        public bool HasRuntime(Guid streamId)
            => _runtimes.TryGetValue(streamId, out var runtime)
                && (runtime.LoopTask is { IsCompleted: false }
                    || runtime.Current is { } attempt && !attempt.Handle.HasExited);

        /// <inheritdoc />
        public async Task<bool> TeardownAsync(
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            using var gate = await EnterGateAsync(streamId, cancellationToken);

            _runtimes.TryGetValue(streamId, out var runtime);

            VideoStream? stream = null;

            try
            {
                stream = await ReadStreamAsync(streamId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Reading stream {StreamId} during teardown failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }

            if (runtime is not null)
            {
                runtime.DesiredRunning = false;

                if (runtime.LoopCts is { } loopCts)
                {
                    try
                    {
                        loopCts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }

                if (runtime.LoopTask is { } loopTask)
                {
                    await WaitTaskQuietlyAsync(loopTask, LoopWaitTimeout);
                }

                var wasPermanent = runtime.StreamType is VideoStreamType.Permanent
                    || stream?.Type is VideoStreamType.Permanent;

                if (wasPermanent)
                {
                    await InvokeArchiveStoppedAsync(streamId, "stopped", cancellationToken);
                }

                var attempt = runtime.Current;
                var confirmed = true;

                if (attempt is not null)
                {
                    confirmed = await TerminateAttemptAsync(attempt, cancellationToken);
                    await DisposeAttemptAsync(attempt);
                }
                else if (stream?.ProcessPid is { } persistedPid)
                {
                    confirmed = await TerminatePersistedAsync(
                        streamId,
                        persistedPid,
                        cancellationToken);
                }

                if (!confirmed)
                {
                    runtime.DesiredRunning = stream is null
                        || stream.Status is VideoStreamStatus.Running;
                    _logger.LogWarning(
                        "Teardown of stream {StreamId} refused because the managed process could not be confirmed stopped; row and tracking kept.",
                        streamId);
                    return false;
                }

                await CancelPublicConnectionsAsync(streamId, cancellationToken);
                await CancelTimeshiftConnectionsAsync(streamId, cancellationToken);
                _output.CleanStreamDirectory(streamId);
                await ClearProcessStateAsync(streamId, cancellationToken);

                runtime.Current = null;
                runtime.LoopTask = null;
                runtime.LoopCts?.Dispose();
                runtime.LoopCts = null;
                runtime.DesiredRunning = false;
                runtime.Generation++;
                _runtimes.TryRemove(streamId, out _);

                return true;
            }

            if (stream?.Type is VideoStreamType.Permanent)
            {
                await InvokeArchiveStoppedAsync(streamId, "stopped", cancellationToken);
            }

            if (stream?.ProcessPid is { } orphanPid)
            {
                if (!await TerminatePersistedAsync(streamId, orphanPid, cancellationToken))
                {
                    _logger.LogWarning(
                        "Teardown of stream {StreamId} refused because persisted PID {Pid} could not be confirmed stopped; row kept.",
                        streamId,
                        orphanPid);
                    return false;
                }
            }

            await CancelPublicConnectionsAsync(streamId, cancellationToken);
            await CancelTimeshiftConnectionsAsync(streamId, cancellationToken);
            _output.CleanStreamDirectory(streamId);

            if (stream is not null)
            {
                await ClearProcessStateAsync(streamId, cancellationToken);
            }

            return true;
        }

        /// <inheritdoc />
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            var availability = await ProbeQuietlyAsync(cancellationToken);

            if (availability is not null && !availability.Available)
            {
                _logger.LogWarning(
                    "FFmpeg {Version} is not available for streaming ({Reason}); generated stream starts and transcodes will be refused until it is configured.",
                    StreamingOptions.FfmpegVersion,
                    availability.Reason);
            }

            IReadOnlyList<VideoStreamProcessState> states;

            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var repository = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
                states = await repository.ReadProcessStatesAsync(cancellationToken);
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    "Startup stream process reconciliation could not read the stream rows ({ErrorType}).",
                    exception.GetType().Name);
                return;
            }

            foreach (var state in states)
            {
                var generated = IsGenerated(state.Type);

                if (state.ProcessPid is { } pid)
                {
                    if (generated)
                    {
                        var marker = _output.StreamDirectory(state.Id);

                        try
                        {
                            var inspection = await _runner.InspectAsync(pid, marker, cancellationToken);

                            switch (inspection.State)
                            {
                                case ManagedProcessState.Verified:
                                    await _runner.TerminateAsync(pid, marker, cancellationToken);
                                    break;

                                case ManagedProcessState.NotVerified:
                                    _logger.LogWarning(
                                        "Persisted PID {Pid} for stream {StreamId} could not be verified as a managed ffmpeg process and was not killed.",
                                        pid,
                                        state.Id);
                                    break;
                            }
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            _logger.LogWarning(
                                "Inspecting persisted PID {Pid} for stream {StreamId} failed ({ErrorType}).",
                                pid,
                                state.Id,
                                exception.GetType().Name);
                        }

                        await ClearProcessStateAsync(state.Id);
                    }
                    else
                    {
                        await ClearProcessPidOnlyAsync(state.Id);
                    }
                }

                if (!generated)
                {
                    continue;
                }

                _output.CleanStreamDirectory(state.Id);

                if (state.Status is not VideoStreamStatus.Running)
                {
                    continue;
                }

                try
                {
                    var outcome = await StartAsync(state.Id, cancellationToken);

                    if (outcome.Action is VideoStreamAction.ProcessUnavailable)
                    {
                        _logger.LogWarning(
                            "Running stream {StreamId} could not be relaunched at startup because FFmpeg is unavailable.",
                            state.Id);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logger.LogError(
                        "Relaunching running stream {StreamId} at startup failed ({ErrorType}).",
                        state.Id,
                        exception.GetType().Name);
                }
            }
        }

        /// <inheritdoc />
        public async Task StopAsync(CancellationToken cancellationToken)
        {
            var snapshot = _runtimes.ToArray();

            foreach (var pair in snapshot)
            {
                var runtime = pair.Value;
                runtime.DesiredRunning = false;

                if (runtime.LoopCts is { } loopCts)
                {
                    try
                    {
                        loopCts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }

            foreach (var pair in snapshot)
            {
                var runtime = pair.Value;

                if (runtime.LoopTask is { } loopTask)
                {
                    await WaitTaskQuietlyAsync(loopTask, LoopWaitTimeout);
                }

                if (runtime.StreamType is VideoStreamType.Permanent)
                {
                    await InvokeArchiveStoppedAsync(pair.Key, "shutdown");
                }

                await CancelPublicConnectionsAsync(pair.Key);

                if (runtime.Current is { } attempt)
                {
                    await TerminateAttemptAsync(attempt, cancellationToken);
                    await DisposeAttemptAsync(attempt);
                }

                runtime.Current = null;
                runtime.LoopTask = null;
                runtime.LoopCts?.Dispose();
                runtime.LoopCts = null;
                runtime.DesiredRunning = false;
                _runtimes.TryRemove(pair.Key, out _);

                try
                {
                    await ClearProcessPidOnlyAsync(pair.Key);
                }
                catch (Exception exception)
                {
                    _logger.LogWarning(
                        "Clearing the persisted PID of stream {StreamId} during shutdown failed ({ErrorType}).",
                        pair.Key,
                        exception.GetType().Name);
                }
            }
        }

        private async Task RunLoopAsync(
            Guid streamId,
            VideoStream stream,
            GeneratedStreamPlan plan,
            Attempt? initial,
            bool initialLaunchFailed,
            Runtime runtime,
            CancellationTokenSource loopCts)
        {
            var token = loopCts.Token;

            try
            {
                if (plan.IsPlaylist)
                {
                    await RunPlaylistLoopAsync(
                        streamId,
                        stream,
                        plan,
                        initial,
                        initialLaunchFailed,
                        runtime,
                        token);
                }
                else
                {
                    await RunPermanentLoopAsync(
                        streamId,
                        stream,
                        plan,
                        initial,
                        initialLaunchFailed,
                        runtime,
                        token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    "The supervision loop for stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
        }

        private async Task RunPermanentLoopAsync(
            Guid streamId,
            VideoStream stream,
            GeneratedStreamPlan plan,
            Attempt? initial,
            bool initialLaunchFailed,
            Runtime runtime,
            CancellationToken token)
        {
            var sources = plan.Sources;
            var attempt = initial;
            var index = initial is not null ? initial.SourceIndex + 1 : 0;
            var backoffLevel = 0;
            var passHadReady = false;

            if (initialLaunchFailed)
            {
                await RecordProblemAsync(streamId, PermanentSourceFailed);
                index = 1;
            }

            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (sources.Count == 0)
                    {
                        await RecordProblemAsync(streamId, PermanentNoSource);
                        await DelayBackoffAsync(_options.AttemptBackoffMilliseconds, backoffLevel, token);
                        backoffLevel = NextLevel(backoffLevel);
                        continue;
                    }

                    if (attempt is null)
                    {
                        if (index >= sources.Count)
                        {
                            index = 0;

                            if (!passHadReady)
                            {
                                await RecordProblemAsync(streamId, PermanentNoSource);
                                await DelayBackoffAsync(
                                    _options.AttemptBackoffMilliseconds,
                                    backoffLevel,
                                    token);
                                backoffLevel = NextLevel(backoffLevel);
                            }
                            else
                            {
                                backoffLevel = 0;
                                await DelayBackoffAsync(
                                    _options.AttemptBackoffMilliseconds,
                                    0,
                                    token);
                            }

                            passHadReady = false;
                            continue;
                        }

                        attempt = await LaunchAttemptAsync(
                            stream,
                            plan,
                            index,
                            runtime,
                            token);

                        if (token.IsCancellationRequested)
                        {
                            if (attempt is not null)
                            {
                                await TerminateAttemptAsync(attempt, CancellationToken.None);
                                await DisposeAttemptAsync(attempt);
                            }

                            break;
                        }

                        if (attempt is null)
                        {
                            await RecordProblemAsync(streamId, PermanentSourceFailed);
                            index++;
                            continue;
                        }
                    }

                    if (!await WaitExitAsync(attempt, token))
                    {
                        break;
                    }

                    var wasReady = attempt.ReachedReady;

                    if (wasReady)
                    {
                        passHadReady = true;
                        backoffLevel = 0;
                    }

                    await HandleUnexpectedExitAsync(
                        stream,
                        attempt,
                        wasReady ? PermanentProcessStopped : PermanentSourceFailed,
                        token);

                    index = attempt.SourceIndex + 1;
                    await DisposeAttemptAsync(attempt);
                    attempt = null;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    _logger.LogError(
                        "The Permanent supervision loop for stream {StreamId} hit an unexpected error ({ErrorType}).",
                        streamId,
                        exception.GetType().Name);

                    await DelayBackoffAsync(
                        _options.AttemptBackoffMilliseconds,
                        backoffLevel,
                        token);
                    backoffLevel = NextLevel(backoffLevel);
                    await DisposeAttemptAsync(attempt);
                    attempt = null;
                }
            }

            await DisposeAttemptAsync(attempt);
        }

        private async Task RunPlaylistLoopAsync(
            Guid streamId,
            VideoStream stream,
            GeneratedStreamPlan plan,
            Attempt? initial,
            bool initialLaunchFailed,
            Runtime runtime,
            CancellationToken token)
        {
            var attempt = initial;
            var backoffLevel = 0;

            if (initialLaunchFailed)
            {
                await RecordProblemAsync(streamId, PlaylistStoppedMessage(stream.Type));
            }

            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (plan.PlaylistEntries.Count == 0)
                    {
                        await RecordProblemAsync(streamId, NoUsableSourceMessage(stream.Type));
                        await DelayBackoffAsync(_options.RestartBackoffMilliseconds, backoffLevel, token);
                        backoffLevel = NextLevel(backoffLevel);
                        continue;
                    }

                    if (attempt is null)
                    {
                        attempt = await LaunchAttemptAsync(
                            stream,
                            plan,
                            0,
                            runtime,
                            token);

                        if (token.IsCancellationRequested)
                        {
                            if (attempt is not null)
                            {
                                await TerminateAttemptAsync(attempt, CancellationToken.None);
                                await DisposeAttemptAsync(attempt);
                            }

                            break;
                        }

                        if (attempt is null)
                        {
                            await RecordProblemAsync(streamId, PlaylistStoppedMessage(stream.Type));
                            await DelayBackoffAsync(_options.RestartBackoffMilliseconds, backoffLevel, token);
                            backoffLevel = NextLevel(backoffLevel);
                            continue;
                        }
                    }

                    if (!await WaitExitAsync(attempt, token))
                    {
                        break;
                    }

                    var wasReady = attempt.ReachedReady;

                    await HandleUnexpectedExitAsync(
                        stream,
                        attempt,
                        PlaylistStoppedMessage(stream.Type),
                        token);
                    await DisposeAttemptAsync(attempt);
                    attempt = null;

                    if (wasReady)
                    {
                        backoffLevel = 0;
                    }

                    await DelayBackoffAsync(_options.RestartBackoffMilliseconds, backoffLevel, token);
                    backoffLevel = NextLevel(backoffLevel);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    _logger.LogError(
                        "The playlist supervision loop for stream {StreamId} hit an unexpected error ({ErrorType}).",
                        streamId,
                        exception.GetType().Name);

                    await DelayBackoffAsync(_options.RestartBackoffMilliseconds, backoffLevel, token);
                    backoffLevel = NextLevel(backoffLevel);
                    await DisposeAttemptAsync(attempt);
                    attempt = null;
                }
            }

            await DisposeAttemptAsync(attempt);
        }

        private async Task<Attempt?> LaunchAttemptAsync(
            VideoStream stream,
            GeneratedStreamPlan plan,
            int sourceIndex,
            Runtime runtime,
            CancellationToken token)
        {
            if (token.IsCancellationRequested)
            {
                return null;
            }

            StreamProcessSpec? spec;

            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var builder = scope.ServiceProvider.GetRequiredService<StreamProcessSpecBuilder>();

                spec = plan.IsPlaylist
                    ? builder.BuildPlaylistSpec(stream, plan)
                    : sourceIndex < plan.Sources.Count
                        ? builder.BuildPermanentAttemptSpec(stream, plan, sourceIndex)
                        : null;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(
                    "Building the process spec for stream {StreamId} failed ({ErrorType}).",
                    stream.Id,
                    exception.GetType().Name);
                return null;
            }

            if (spec is null)
            {
                return null;
            }

            IStreamProcessHandle handle;

            try
            {
                handle = await _runner.StartAsync(spec, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Starting the managed ffmpeg process for stream {StreamId} failed ({ErrorType}).",
                    stream.Id,
                    exception.GetType().Name);
                return null;
            }

            try
            {
                var persisted = await PersistRunningAsync(stream.Id, handle.Pid, token);

                if (!persisted)
                {
                    await TerminateHandleQuietAsync(handle);
                    return null;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                await TerminateHandleQuietAsync(handle);
                return null;
            }
            catch
            {
                await TerminateHandleQuietAsync(handle);
                throw;
            }

            if (token.IsCancellationRequested)
            {
                await TerminateHandleQuietAsync(handle);
                return null;
            }

            var source = plan.IsPlaylist ? null : plan.Sources[sourceIndex];
            var attempt = new Attempt(handle, sourceIndex, source);

            runtime.Current = attempt;
            StartMonitor(attempt, stream.Id, token);

            return attempt;
        }

        private void StartMonitor(Attempt attempt, Guid streamId, CancellationToken loopToken)
        {
            var monitorCts = CancellationTokenSource.CreateLinkedTokenSource(loopToken);
            attempt.MonitorCts = monitorCts;
            attempt.MonitorTask = Task.Run(
                async () =>
                {
                    try
                    {
                        var timeout = TimeSpan.FromSeconds(Math.Max(0, _options.OutputReadyTimeoutSeconds));
                        var ready = await _output.WaitForReadyAsync(streamId, timeout, monitorCts.Token);

                        if (!ready || monitorCts.IsCancellationRequested)
                        {
                            return;
                        }

                        attempt.ReachedReady = true;

                        if (attempt.Source is null)
                        {
                            return;
                        }

                        await using (var scope = _scopes.CreateAsyncScope())
                        {
                            var streaming = scope.ServiceProvider.GetRequiredService<IStreamingRepository>();

                            try
                            {
                                await streaming.SetActiveSourceIfChangedAsync(
                                    RelayTargetKind.Video,
                                    streamId,
                                    attempt.Source,
                                    monitorCts.Token);
                            }
                            catch (OperationCanceledException) when (monitorCts.IsCancellationRequested)
                            {
                                return;
                            }
                            catch (Exception exception)
                            {
                                _logger.LogWarning(
                                    "ActiveSource for the generated stream {StreamId} could not be updated ({ErrorType}).",
                                    streamId,
                                    exception.GetType().Name);
                            }
                        }

                        if (monitorCts.IsCancellationRequested)
                        {
                            return;
                        }

                        try
                        {
                            await _archive.OnStreamStartedAsync(
                                new StreamArchiveContext
                                {
                                    StreamId = streamId,
                                    Pid = attempt.Handle.Pid,
                                    Source = attempt.Source,
                                    OutputDirectory = _output.StreamDirectory(streamId)
                                },
                                monitorCts.Token);
                        }
                        catch (OperationCanceledException) when (monitorCts.IsCancellationRequested)
                        {
                        }
                        catch (Exception exception)
                        {
                            _logger.LogWarning(
                                "The archive recording start hook failed for stream {StreamId} ({ErrorType}).",
                                streamId,
                                exception.GetType().Name);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception exception)
                    {
                        _logger.LogWarning(
                            "The output readiness monitor for stream {StreamId} failed ({ErrorType}).",
                            streamId,
                            exception.GetType().Name);
                    }
                },
                CancellationToken.None);
        }

        private async Task HandleUnexpectedExitAsync(
            VideoStream stream,
            Attempt attempt,
            string message,
            CancellationToken token)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            CancelMonitor(attempt);
            await WaitMonitorAsync(attempt);

            // The stream process is already gone; the recorder still reads the generated HLS
            // package, so it finalizes before the output directory is cleaned.
            if (!token.IsCancellationRequested && stream.Type is VideoStreamType.Permanent)
            {
                await InvokeArchiveStoppedAsync(stream.Id, "process_exit", token);
            }

            await ClearProcessStateAsync(stream.Id, token);
            await CancelPublicConnectionsAsync(stream.Id, token);
            _output.CleanStreamDirectory(stream.Id);

            if (token.IsCancellationRequested)
            {
                return;
            }

            await RecordProblemAsync(stream.Id, message, token);
        }

        private async Task<bool> WaitExitAsync(Attempt attempt, CancellationToken token)
        {
            if (attempt.Handle.ExitTask.IsCompleted)
            {
                try
                {
                    await attempt.Handle.ExitTask;
                }
                catch (Exception exception) when (exception is InvalidOperationException
                    or OperationCanceledException)
                {
                }

                return true;
            }

            if (token.IsCancellationRequested)
            {
                return false;
            }

            var delay = Task.Delay(Timeout.InfiniteTimeSpan, _time, token);
            var completed = await Task.WhenAny(attempt.Handle.ExitTask, delay);

            if (completed != attempt.Handle.ExitTask)
            {
                return false;
            }

            try
            {
                await attempt.Handle.ExitTask;
            }
            catch (Exception exception) when (exception is InvalidOperationException
                or OperationCanceledException)
            {
            }

            return true;
        }

        private async Task DelayBackoffAsync(int baseMilliseconds, int level, CancellationToken token)
        {
            var max = Math.Max(1, _options.MaxBackoffMilliseconds);
            var multiplier = Math.Pow(2, Math.Min(Math.Max(0, level), 10));
            var milliseconds = Math.Min(Math.Max(0, baseMilliseconds) * multiplier, max);

            if (milliseconds <= 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(milliseconds), _time, token);
        }

        private async Task<bool> TerminateAttemptAsync(Attempt attempt, CancellationToken cancellationToken)
        {
            CancelMonitor(attempt);

            try
            {
                var grace = TimeSpan.FromSeconds(Math.Max(0, _options.StopGraceSeconds));
                await attempt.Handle.TerminateAsync(grace, cancellationToken);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Terminating the managed ffmpeg process {Pid} failed ({ErrorType}).",
                    attempt.Handle.Pid,
                    exception.GetType().Name);
            }

            return attempt.Handle.HasExited;
        }

        private async Task<bool> TerminatePersistedAsync(
            Guid streamId,
            int pid,
            CancellationToken cancellationToken)
        {
            var marker = _output.StreamDirectory(streamId);

            try
            {
                await _runner.TerminateAsync(pid, marker, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(
                    "Terminating persisted managed ffmpeg PID {Pid} for stream {StreamId} failed ({ErrorType}).",
                    pid,
                    streamId,
                    exception.GetType().Name);
            }

            try
            {
                var inspection = await _runner.InspectAsync(pid, marker, cancellationToken);
                return inspection.State is ManagedProcessState.Missing;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return false;
            }
        }

        private async Task TerminateHandleQuietAsync(IStreamProcessHandle handle)
        {
            try
            {
                await handle.TerminateAsync(TimeSpan.FromSeconds(Math.Max(0, _options.StopGraceSeconds)));
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Terminating managed ffmpeg process {Pid} failed ({ErrorType}).",
                    handle.Pid,
                    exception.GetType().Name);
            }
        }

        private static void CancelMonitor(Attempt attempt)
        {
            try
            {
                attempt.MonitorCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private static async Task WaitMonitorAsync(Attempt attempt)
        {
            try
            {
                await attempt.MonitorTask;
            }
            catch (Exception exception) when (exception is OperationCanceledException
                or ObjectDisposedException)
            {
            }
        }

        private static async Task DisposeAttemptAsync(Attempt? attempt)
        {
            if (attempt is null)
            {
                return;
            }

            CancelMonitor(attempt);
            await WaitMonitorAsync(attempt);

            try
            {
                attempt.MonitorCts?.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private async Task CancelPublicConnectionsAsync(
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            // Only live generated viewers belong to the generated-stream lifecycle; restart and
            // process-exit keep timeshift viewers of completed archive files.
            _registry.CancelForStream(streamId, ConnectionStreamKind.VideoStream);

            foreach (var connectionId in _hls.RemoveForStream(streamId))
            {
                _registry.Unregister(connectionId);
            }

            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var logs = scope.ServiceProvider.GetRequiredService<IConnectionLogRepository>();
                await logs.EndAllLiveForStreamAsync(
                    ConnectionStreamKind.VideoStream,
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
                    "Ending live public connections for stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
        }

        private async Task CancelTimeshiftConnectionsAsync(
            Guid streamId,
            CancellationToken cancellationToken = default)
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

        private async Task RecordProblemAsync(
            Guid streamId,
            string message,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var problems = scope.ServiceProvider.GetRequiredService<IStreamProblemService>();
                await problems.RecordAsync(
                    new NewStreamProblem { StreamId = streamId, ErrorMessage = message },
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Recording a stream problem for stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
        }

        private async Task InvokeArchiveStoppedAsync(
            Guid streamId,
            string reason,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await _archive.OnStreamStoppedAsync(streamId, reason, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "The archive recording stop hook failed for stream {StreamId} ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
        }

        private async Task<GeneratedStreamPlan> BuildPlanAsync(
            VideoStream stream,
            CancellationToken cancellationToken)
        {
            await using var scope = _scopes.CreateAsyncScope();
            var builder = scope.ServiceProvider.GetRequiredService<StreamProcessSpecBuilder>();
            return await builder.BuildPlanAsync(stream, cancellationToken);
        }

        private async Task<VideoStream?> ReadStreamAsync(Guid streamId, CancellationToken cancellationToken)
        {
            await using var scope = _scopes.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
            return await streams.GetAsync(streamId, cancellationToken);
        }

        private async Task<bool> PersistRunningAsync(Guid streamId, int? pid, CancellationToken cancellationToken)
        {
            await using var scope = _scopes.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var previous = await streams.SetRunningWithProcessAsync(
                streamId,
                pid,
                cancellationToken);

            if (previous is null)
            {
                return false;
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            return true;
        }

        private async Task<bool> PersistStatusOnlyAsync(
            Guid streamId,
            VideoStreamStatus status,
            CancellationToken cancellationToken)
        {
            await using var scope = _scopes.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var previous = await streams.SetStatusAsync(streamId, status, cancellationToken);

            if (previous is null)
            {
                return false;
            }

            if (previous != status)
            {
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            return true;
        }

        private async Task PersistStoppedAsync(Guid streamId)
        {
            await using var scope = _scopes.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var previous = await streams.SetStoppedAsync(streamId, CancellationToken.None);

            if (previous is not null)
            {
                await unitOfWork.SaveChangesAsync(CancellationToken.None);
            }
        }

        private async Task PersistClearActiveSourceAsync(Guid streamId)
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                await streams.ClearActiveSourceAsync(streamId, CancellationToken.None);
                await unitOfWork.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Clearing the active source of stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
        }

        private async Task ClearProcessStateAsync(
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                await streams.SetProcessPidAsync(streamId, null, cancellationToken);
                await streams.ClearActiveSourceAsync(streamId, cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Clearing the persisted process state of stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }
        }

        private async Task ClearProcessPidOnlyAsync(Guid streamId)
        {
            await using var scope = _scopes.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            if (await streams.SetProcessPidAsync(streamId, null, CancellationToken.None))
            {
                await unitOfWork.SaveChangesAsync(CancellationToken.None);
            }
        }

        private async Task<VideoStreamOutcome> SetRowStatusAsync(
            Guid streamId,
            VideoStreamStatus status,
            VideoStreamAction action,
            CancellationToken cancellationToken)
        {
            var persisted = await PersistStatusOnlyAsync(streamId, status, cancellationToken);

            if (!persisted)
            {
                return NotFound(streamId);
            }

            return new VideoStreamOutcome { Action = action, StreamId = streamId };
        }

        private async Task<FfmpegAvailability?> ProbeQuietlyAsync(CancellationToken cancellationToken)
        {
            try
            {
                return await _runner.CheckAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(
                    "The startup ffmpeg probe failed ({ErrorType}).",
                    exception.GetType().Name);
                return null;
            }
        }

        private static async Task WaitTaskQuietlyAsync(Task task, TimeSpan timeout)
        {
            try
            {
                await Task.WhenAny(task, Task.Delay(timeout));
            }
            catch (Exception exception) when (exception is OperationCanceledException)
            {
            }
        }

        private async Task<GateLease> EnterGateAsync(Guid streamId, CancellationToken cancellationToken)
        {
            while (true)
            {
                var gate = _gates.GetOrAdd(streamId, _ => new Gate());
                var removed = false;

                lock (gate.Sync)
                {
                    if (gate.Removed)
                    {
                        removed = true;
                    }
                    else
                    {
                        gate.Users++;
                    }
                }

                if (removed)
                {
                    continue;
                }

                try
                {
                    await gate.Semaphore.WaitAsync(cancellationToken);
                }
                catch
                {
                    ReturnGate(streamId, gate, acquired: false);
                    throw;
                }

                return new GateLease(this, streamId, gate);
            }
        }

        private void ReturnGate(Guid streamId, Gate gate, bool acquired)
        {
            if (acquired)
            {
                gate.Semaphore.Release();
            }

            lock (gate.Sync)
            {
                gate.Users--;

                if (gate.Users == 0)
                {
                    gate.Removed = true;
                    ((ICollection<KeyValuePair<Guid, Gate>>)_gates)
                        .Remove(new KeyValuePair<Guid, Gate>(streamId, gate));
                    gate.Semaphore.Dispose();
                }
            }
        }

        private TimeSpan LoopWaitTimeout
            => TimeSpan.FromSeconds(Math.Max(2, _options.StopGraceSeconds));

        private sealed class Gate
        {
            public object Sync { get; } = new();

            public SemaphoreSlim Semaphore { get; } = new(1, 1);

            public int Users;

            public bool Removed;
        }

        private sealed class GateLease : IDisposable
        {
            private readonly StreamProcessSupervisor _owner;
            private readonly Guid _streamId;
            private readonly Gate _gate;
            private int _disposed;

            public GateLease(StreamProcessSupervisor owner, Guid streamId, Gate gate)
            {
                _owner = owner;
                _streamId = streamId;
                _gate = gate;
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    return;
                }

                _owner.ReturnGate(_streamId, _gate, acquired: true);
            }
        }

        private static bool IsGenerated(VideoStreamType type)
            => type is VideoStreamType.Permanent
                or VideoStreamType.OnlineSeries
                or VideoStreamType.VodPlaylist
                or VideoStreamType.FilePlaylist;

        private static bool HasCandidates(GeneratedStreamPlan plan)
            => plan.IsPlaylist ? plan.PlaylistEntries.Count > 0 : plan.Sources.Count > 0;

        private static int NextLevel(int level) => Math.Min(level + 1, 10);

        private static string NoUsableSourceMessage(VideoStreamType type)
            => $"{type} stream has no usable source.";

        private static string PlaylistStoppedMessage(VideoStreamType type)
            => $"{type} stream process stopped unexpectedly.";

        private static VideoStreamOutcome Started(Guid id)
            => new() { Action = VideoStreamAction.Started, StreamId = id };

        private static VideoStreamOutcome Stopped(Guid id)
            => new() { Action = VideoStreamAction.Stopped, StreamId = id };

        private static VideoStreamOutcome Restarted(Guid id)
            => new() { Action = VideoStreamAction.Restarted, StreamId = id };

        private static VideoStreamOutcome NotFound(Guid id)
            => new() { Action = VideoStreamAction.NotFound, StreamId = id };

        private static VideoStreamOutcome ProcessUnavailable(Guid id)
            => new() { Action = VideoStreamAction.ProcessUnavailable, StreamId = id };

        private sealed class Runtime
        {
            public bool DesiredRunning;
            public CancellationTokenSource? LoopCts;
            public Task? LoopTask;
            public Attempt? Current;
            public int Generation;
            public VideoStreamType? StreamType;
        }

        private sealed class Attempt
        {
            public Attempt(
                IStreamProcessHandle handle,
                int sourceIndex,
                string? source)
            {
                Handle = handle;
                SourceIndex = sourceIndex;
                Source = source;
                MonitorCts = null;
                MonitorTask = Task.CompletedTask;
            }

            public IStreamProcessHandle Handle { get; }

            public int SourceIndex { get; }

            public string? Source { get; }

            public CancellationTokenSource? MonitorCts { get; set; }

            public Task MonitorTask { get; set; }

            public volatile bool ReachedReady;
        }
    }
}
