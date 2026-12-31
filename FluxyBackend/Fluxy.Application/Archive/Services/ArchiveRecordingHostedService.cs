using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Archive.Repositories;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streams.Rows;
using Fluxy.Core.Streams.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Archive.Services
{
    /// <summary>
    /// Hosted archive recovery on startup and all-recorder teardown on shutdown, registered
    /// before the P3b stream process supervisor so recovery runs first and shutdown cleanup runs
    /// after the supervisor's shutdown stop hooks.
    /// </summary>
    public sealed class ArchiveRecordingHostedService : IHostedService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ArchiveOutputStore _store;
        private readonly IStreamProcessRunner _runner;
        private readonly ArchiveRecorderSupervisor _supervisor;
        private readonly ArchiveRetentionService _retention;
        private readonly ILogger<ArchiveRecordingHostedService> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="ArchiveRecordingHostedService"/> class.
        /// </summary>
        public ArchiveRecordingHostedService(
            IServiceScopeFactory scopes,
            ArchiveOutputStore store,
            IStreamProcessRunner runner,
            ArchiveRecorderSupervisor supervisor,
            ArchiveRetentionService retention,
            ILogger<ArchiveRecordingHostedService> logger)
        {
            _scopes = scopes;
            _store = store;
            _runner = runner;
            _supervisor = supervisor;
            _retention = retention;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            try
            {
                await RecoverAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    "Archive startup recovery failed ({ErrorType}).",
                    exception.GetType().Name);
            }
        }

        /// <inheritdoc />
        public async Task StopAsync(CancellationToken cancellationToken)
        {
            try
            {
                await _supervisor.StopAllAsync(CancellationToken.None);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Stopping archive recorders during host shutdown failed ({ErrorType}).",
                    exception.GetType().Name);
            }

            _ = cancellationToken;
        }

        private async Task RecoverAsync(CancellationToken cancellationToken)
        {
            await RecoverRecorderPidsAsync(cancellationToken);
            await RecoverActiveRecordingsAsync(cancellationToken);
            _store.CleanAllIngest();
            await _retention.RunSweepAsync(startup: true, cancellationToken);
        }

        private async Task RecoverRecorderPidsAsync(CancellationToken cancellationToken)
        {
            List<VideoStreamArchiveRecorderState> states;

            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
                states = (await streams.ReadArchiveRecorderStatesAsync(cancellationToken)).ToList();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogError(
                    "Archive recovery could not read persisted recorder PIDs ({ErrorType}).",
                    exception.GetType().Name);
                return;
            }

            foreach (var state in states)
            {
                var marker = _store.IngestDirectory(state.Id);
                var clearPid = false;

                try
                {
                    var inspection = await _runner.InspectAsync(
                        state.ArchiveRecorderPid,
                        marker,
                        cancellationToken);

                    switch (inspection.State)
                    {
                        case Core.Streaming.Enums.ManagedProcessState.Verified:
                            try
                            {
                                await _runner.TerminateAsync(
                                    state.ArchiveRecorderPid,
                                    marker,
                                    cancellationToken);
                            }
                            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                            {
                                throw;
                            }
                            catch (Exception exception)
                            {
                                // Termination is unconfirmed: keep the persisted PID so the next
                                // startup reconciliation retries the verified process.
                                _logger.LogWarning(
                                    "Terminating persisted archive recorder PID {Pid} for stream {StreamId} failed ({ErrorType}); PID kept for reconciliation.",
                                    state.ArchiveRecorderPid,
                                    state.Id,
                                    exception.GetType().Name);
                                break;
                            }

                            var afterTerminate = await _runner.InspectAsync(
                                state.ArchiveRecorderPid,
                                marker,
                                cancellationToken);

                            if (afterTerminate.State is Core.Streaming.Enums.ManagedProcessState.Missing)
                            {
                                clearPid = true;
                            }
                            else
                            {
                                _logger.LogWarning(
                                    "Persisted archive recorder PID {Pid} for stream {StreamId} could not be confirmed terminated ({State}); PID kept for reconciliation.",
                                    state.ArchiveRecorderPid,
                                    state.Id,
                                    afterTerminate.State);
                            }

                            break;

                        case Core.Streaming.Enums.ManagedProcessState.Missing:
                            clearPid = true;
                            break;

                        case Core.Streaming.Enums.ManagedProcessState.NotVerified:
                            _logger.LogWarning(
                                "Persisted archive recorder PID {Pid} for stream {StreamId} could not be verified and was not killed.",
                                state.ArchiveRecorderPid,
                                state.Id);
                            clearPid = true;
                            break;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _logger.LogWarning(
                        "Inspecting persisted archive recorder PID {Pid} for stream {StreamId} failed ({ErrorType}).",
                        state.ArchiveRecorderPid,
                        state.Id,
                        exception.GetType().Name);
                    clearPid = false;
                }

                if (!clearPid)
                {
                    continue;
                }

                try
                {
                    await using var clearScope = _scopes.CreateAsyncScope();
                    var streams = clearScope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
                    var unitOfWork = clearScope.ServiceProvider.GetRequiredService<Core.Persistence.Interfaces.IUnitOfWork>();

                    if (await streams.SetArchiveRecorderPidAsync(state.Id, null, cancellationToken))
                    {
                        await unitOfWork.SaveChangesAsync(cancellationToken);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logger.LogWarning(
                        "Clearing persisted archive recorder PID for stream {StreamId} failed ({ErrorType}).",
                        state.Id,
                        exception.GetType().Name);
                }
            }
        }

        private async Task RecoverActiveRecordingsAsync(CancellationToken cancellationToken)
        {
            List<ArchiveRecording> active;

            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var archive = scope.ServiceProvider.GetRequiredService<IArchiveRecordingRepository>();
                active = (await archive.ListActiveAsync(cancellationToken)).ToList();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogError(
                    "Archive recovery could not read active recording rows ({ErrorType}).",
                    exception.GetType().Name);
                return;
            }

            foreach (var row in active)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (!_store.TryLoadValidRecording(
                        row.StreamId,
                        row.Id,
                        out var paths,
                        out var manifest,
                        out var totalBytes)
                        || paths is null
                        || manifest is null
                        || !_store.TruncateRecording(row.StreamId, row.Id, totalBytes))
                    {
                        await DeleteCorruptAsync(row, cancellationToken);
                        continue;
                    }

                    var endedAt = manifest.Chunks[^1].End;

                    await using var scope = _scopes.CreateAsyncScope();
                    var archive = scope.ServiceProvider.GetRequiredService<IArchiveRecordingRepository>();
                    var unitOfWork = scope.ServiceProvider.GetRequiredService<Core.Persistence.Interfaces.IUnitOfWork>();

                    if (await archive.FinalizeAsync(row.Id, endedAt, totalBytes, cancellationToken))
                    {
                        await unitOfWork.SaveChangesAsync(cancellationToken);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _logger.LogWarning(
                        "Recovering active archive recording {RecordingId} of stream {StreamId} failed ({ErrorType}).",
                        row.Id,
                        row.StreamId,
                        exception.GetType().Name);
                }
            }
        }

        private async Task DeleteCorruptAsync(ArchiveRecording row, CancellationToken cancellationToken)
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var archive = scope.ServiceProvider.GetRequiredService<IArchiveRecordingRepository>();
                await archive.DeleteAsync(row.Id, cancellationToken);
                _store.DeleteRecordingFiles(row.StreamId, row.Id);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(
                    "Deleting corrupt active archive recording {RecordingId} of stream {StreamId} failed ({ErrorType}).",
                    row.Id,
                    row.StreamId,
                    exception.GetType().Name);
            }
        }
    }
}
