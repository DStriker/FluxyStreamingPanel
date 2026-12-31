using Fluxy.Application.Archive.Services;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Archive.Repositories;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streams.Models;
using Fluxy.Core.Streams.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Archive.Services
{
    /// <summary>
    /// Per-stream archive retention and orphan sweep: applies each stream's own
    /// <c>ArchiveDays</c> cutoff, purges disabled/non-permanent/missing streams, keeps active
    /// rows, removes unreferenced files after the grace window and cleans stale ingest dirs.
    /// </summary>
    /// <remarks>
    /// Every delete removes the index row first and the media/manifest files best effort, so a
    /// deleted row never points at a served path. One stream's failure is logged (id and error
    /// type only) and the sweep continues. No global three-day rule exists.
    /// </remarks>
    public sealed class ArchiveRetentionService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ArchiveOutputStore _store;
        private readonly ArchiveRecorderSupervisor _supervisor;
        private readonly StreamingOptions _options;
        private readonly TimeProvider _time;
        private readonly ILogger<ArchiveRetentionService> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="ArchiveRetentionService"/> class.
        /// </summary>
        public ArchiveRetentionService(
            IServiceScopeFactory scopes,
            ArchiveOutputStore store,
            ArchiveRecorderSupervisor supervisor,
            StreamingOptions options,
            TimeProvider time,
            ILogger<ArchiveRetentionService> logger)
        {
            _scopes = scopes;
            _store = store;
            _supervisor = supervisor;
            _options = options;
            _time = time;
            _logger = logger;
        }

        /// <summary>
        /// Runs one retention, orphan and stale-ingest sweep.
        /// </summary>
        /// <param name="startup">True during host startup recovery (unreferenced files are removed immediately).</param>
        /// <param name="cancellationToken">Token to cancel the sweep.</param>
        public async Task RunSweepAsync(bool startup, CancellationToken cancellationToken = default)
        {
            var now = _time.GetUtcNow();
            var grace = TimeSpan.FromMinutes(Math.Max(0, _options.ArchiveOrphanGraceMinutes));

            List<ArchiveRecording> allRows;
            HashSet<Guid> recorderStateStreams = [];

            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var archive = scope.ServiceProvider.GetRequiredService<IArchiveRecordingRepository>();
                var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();

                allRows = (await archive.ListAllAsync(cancellationToken)).ToList();
                var states = await streams.ReadArchiveRecorderStatesAsync(cancellationToken);
                recorderStateStreams = states.Select(state => state.Id).ToHashSet();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "The archive retention sweep could not read the archive index ({ErrorType}).",
                    exception.GetType().Name);
                return;
            }

            var rowsByStream = allRows
                .GroupBy(row => row.StreamId)
                .ToDictionary(group => group.Key, group => group.ToList());
            var directories = _store.ListStreamRecordingDirectories();
            var streamIds = rowsByStream.Keys
                .Concat(directories.Select(entry => entry.StreamId))
                .Distinct()
                .ToList();

            var deletedRows = 0;
            var orphanFiles = 0;
            var failedStreams = 0;

            foreach (var streamId in streamIds)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var (rowsDeleted, orphansDeleted) = await SweepStreamAsync(
                        streamId,
                        rowsByStream.TryGetValue(streamId, out var streamRows) ? streamRows : [],
                        now,
                        grace,
                        startup,
                        cancellationToken);

                    deletedRows += rowsDeleted;
                    orphanFiles += orphansDeleted;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    failedStreams++;
                    _logger.LogWarning(
                        "Archive retention for stream {StreamId} failed ({ErrorType}).",
                        streamId,
                        exception.GetType().Name);
                }
            }

            try
            {
                var keep = new HashSet<Guid>(_supervisor.ActiveStreamIds);
                keep.UnionWith(recorderStateStreams);
                _store.CleanStaleIngest(keep);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Cleaning stale archive ingest directories failed ({ErrorType}).",
                    exception.GetType().Name);
            }

            _logger.LogInformation(
                "Archive retention sweep removed {RowsDeleted} rows and {OrphanFiles} orphan files across {StreamCount} streams ({FailedStreams} failed).",
                deletedRows,
                orphanFiles,
                streamIds.Count,
                failedStreams);
        }

        private async Task<(int RowsDeleted, int OrphansDeleted)> SweepStreamAsync(
            Guid streamId,
            IReadOnlyList<ArchiveRecording> rows,
            DateTimeOffset now,
            TimeSpan grace,
            bool startup,
            CancellationToken cancellationToken)
        {
            await using var scope = _scopes.CreateAsyncScope();
            var archive = scope.ServiceProvider.GetRequiredService<IArchiveRecordingRepository>();
            var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();

            VideoStream? stream;

            try
            {
                stream = await streams.GetAsync(streamId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // A transient read failure must never be mistaken for "the stream is missing"
                // (which would purge an existing stream's completed archive). Skip this stream,
                // delete nothing, and let the next sweep retry it.
                _logger.LogWarning(
                    "Reading stream {StreamId} during archive retention failed ({ErrorType}); the stream is skipped.",
                    streamId,
                    exception.GetType().Name);
                return (0, 0);
            }

            var purgeAll = stream is null
                || stream.Type is not Core.Streams.Enums.VideoStreamType.Permanent
                || stream.ArchiveDays <= 0;
            DateTimeOffset cutoff = DateTimeOffset.MinValue;

            if (!purgeAll)
            {
                try
                {
                    cutoff = now - TimeSpan.FromDays(stream!.ArchiveDays);
                }
                catch (Exception exception) when (exception is ArgumentOutOfRangeException
                    or OverflowException)
                {
                    cutoff = DateTimeOffset.MinValue;
                }
            }

            var remaining = rows.Select(row => row.Id).ToHashSet();
            var deleted = 0;

            foreach (var row in rows)
            {
                if (row.EndedAt is not { } endedAt)
                {
                    // An active/in-progress recording is never selected for deletion.
                    continue;
                }

                if (!purgeAll && endedAt >= cutoff)
                {
                    continue;
                }

                try
                {
                    if (await archive.DeleteAsync(row.Id, cancellationToken))
                    {
                        _store.DeleteRecordingFiles(streamId, row.Id);
                        remaining.Remove(row.Id);
                        deleted++;
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logger.LogWarning(
                        "Deleting archive recording {RecordingId} of stream {StreamId} failed ({ErrorType}).",
                        row.Id,
                        streamId,
                        exception.GetType().Name);
                }
            }

            var orphans = 0;
            var directory = _store.RecordingDirectory(streamId);

            try
            {
                if (Directory.Exists(directory))
                {
                    foreach (var file in Directory.EnumerateFiles(directory))
                    {
                        var name = Path.GetFileName(file);

                        if (!ArchiveOutputStore.TryParseRecordingFileName(
                            name,
                            out var recordingId,
                            out _,
                            out var isTemp))
                        {
                            continue;
                        }

                        // A referenced media/manifest file is never removed; a referenced temp
                        // manifest left by an interrupted atomic write is stale noise and may be
                        // removed once past the grace window (or immediately at startup).
                        if (!isTemp && remaining.Contains(recordingId))
                        {
                            continue;
                        }

                        if (!startup)
                        {
                            DateTimeOffset writtenAt;

                            try
                            {
                                writtenAt = new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero);
                            }
                            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                            {
                                continue;
                            }

                            if (now - writtenAt < grace)
                            {
                                continue;
                            }
                        }

                        try
                        {
                            File.Delete(file);
                            orphans++;
                        }
                        catch (Exception exception) when (exception is IOException
                            or UnauthorizedAccessException
                            or NotSupportedException)
                        {
                            _logger.LogWarning(
                                "Deleting an orphan archive file of stream {StreamId} failed ({ErrorType}).",
                                streamId,
                                exception.GetType().Name);
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
                _logger.LogWarning(
                    "Scanning the archive directory of stream {StreamId} failed ({ErrorType}).",
                    streamId,
                    exception.GetType().Name);
            }

            return (deleted, orphans);
        }
    }
}
