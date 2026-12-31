using System.Globalization;
using System.Text;
using Fluxy.Application.Archive.Utils;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Archive.Repositories;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streams.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Archive.Services
{
    /// <summary>
    /// Polls the recorder's segment CSV and commits only complete ingest chunks into real archive
    /// media files under the archive root, splitting by EPG programme or hourly fallback and
    /// maintaining an active index row plus sidecar manifest per file.
    /// </summary>
    /// <remarks>
    /// The highest-numbered CSV entry is excluded while the recorder is alive; on flush all
    /// complete entries are committed and the active recording is finalized at its last chunk.
    /// An invalid sequence or I/O failure truncates any uncommitted tail back to the last
    /// manifest byte total, finalizes the last good chunk and reports a failed run so the
    /// supervisor records a problem and retries with backoff; the live stream is untouched.
    /// </remarks>
    public sealed class ArchiveRecordingComposer
    {
        private static readonly string[] CsvLineSeparators = ["\r\n", "\n", "\r"];

        private readonly IServiceScopeFactory _scopes;
        private readonly ArchiveOutputStore _store;
        private readonly StreamingOptions _options;
        private readonly TimeProvider _time;
        private readonly ILogger<ArchiveRecordingComposer> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="ArchiveRecordingComposer"/> class.
        /// </summary>
        public ArchiveRecordingComposer(
            IServiceScopeFactory scopes,
            ArchiveOutputStore store,
            StreamingOptions options,
            TimeProvider time,
            ILogger<ArchiveRecordingComposer> logger)
        {
            _scopes = scopes;
            _store = store;
            _options = options;
            _time = time;
            _logger = logger;
        }

        /// <summary>
        /// Runs the composer for one recorder run until <paramref name="flushToken"/> is
        /// cancelled, then drains complete chunks and finalizes the active recording.
        /// </summary>
        /// <param name="context">Server-derived run facts.</param>
        /// <param name="flushToken">Cancelled once the recorder has exited or been terminated.</param>
        public async Task<ArchiveComposerResult> RunAsync(
            ArchiveComposerContext context,
            CancellationToken flushToken)
        {
            var state = new RunState();
            var poll = TimeSpan.FromMilliseconds(Math.Max(10, _options.ArchiveComposerPollMilliseconds));

            while (true)
            {
                if (!await CommitAvailableAsync(context, state, includeActive: false).ConfigureAwait(false))
                {
                    await FinalizeAfterFailureAsync(context, state).ConfigureAwait(false);
                    return ArchiveComposerResult.Failure();
                }

                if (flushToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    // Polling a file written by the recorder is wall-clock I/O progress, not a
                    // business clock wait; the poll interval is the configured real cadence.
                    await Task.Delay(poll, flushToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (flushToken.IsCancellationRequested)
                {
                    break;
                }
            }

            if (!await CommitAvailableAsync(context, state, includeActive: true).ConfigureAwait(false))
            {
                await FinalizeAfterFailureAsync(context, state).ConfigureAwait(false);
                return ArchiveComposerResult.Failure();
            }

            return await FinalizeActiveAsync(context, state).ConfigureAwait(false)
                ? ArchiveComposerResult.Success()
                : ArchiveComposerResult.Failure();
        }

        private async Task<bool> CommitAvailableAsync(
            ArchiveComposerContext context,
            RunState state,
            bool includeActive)
        {
            var entries = await ReadEntriesAsync(context.IngestDirectory).ConfigureAwait(false);

            if (entries is null)
            {
                return false;
            }

            if (entries.Count == 0)
            {
                return true;
            }

            var pending = entries
                .Where(entry => !state.Consumed.Contains(entry.FileName))
                .ToList();

            if (!includeActive && pending.Count > 0)
            {
                // The highest-numbered CSV entry is still being written by the recorder.
                pending.RemoveAt(pending.Count - 1);
            }

            foreach (var entry in pending)
            {
                if (!_store.TryResolveChunkPath(context.IngestDirectory, entry.FileName, out var path))
                {
                    continue;
                }

                try
                {
                    var info = new FileInfo(path);

                    if (!info.Exists || info.Length <= 0)
                    {
                        // Preserve order: wait for this chunk (or discard an incomplete tail on
                        // flush) rather than committing a later entry ahead of it.
                        if (includeActive)
                        {
                            break;
                        }

                        return true;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    return false;
                }

                var relativeStart = TimeSpan.FromSeconds(entry.RelativeStart);
                var relativeEnd = TimeSpan.FromSeconds(entry.RelativeEnd);
                var chunkStart = context.RecorderStartedAtUtc + relativeStart;
                var chunkEnd = context.RecorderStartedAtUtc + relativeEnd;

                if (chunkEnd <= chunkStart)
                {
                    return false;
                }

                if (state.LastChunkEnd is { } lastEnd && chunkStart < lastEnd)
                {
                    return false;
                }

                byte[] bytes;

                try
                {
                    bytes = await File.ReadAllBytesAsync(path, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    return false;
                }

                if (bytes.Length == 0)
                {
                    if (includeActive)
                    {
                        break;
                    }

                    return true;
                }

                if (!await CommitChunkAsync(context, state, entry.FileName, bytes, chunkStart, chunkEnd)
                        .ConfigureAwait(false))
                {
                    return false;
                }
            }

            return true;
        }

        private async Task<bool> CommitChunkAsync(
            ArchiveComposerContext context,
            RunState state,
            string fileName,
            byte[] bytes,
            DateTimeOffset chunkStart,
            DateTimeOffset chunkEnd)
        {
            await using var scope = _scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var streams = services.GetRequiredService<IVideoStreamRepository>();
            var archive = services.GetRequiredService<IArchiveRecordingRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();
            var policy = services.GetRequiredService<ArchiveBucketPolicy>();

            try
            {
                var stream = await streams.GetAsync(context.StreamId, CancellationToken.None);

                if (stream is null)
                {
                    return false;
                }

                var bucket = await policy.ResolveAsync(
                    stream.EpgSourceId,
                    stream.EpgChannelKey,
                    chunkStart,
                    CancellationToken.None);

                if (state.Active is { } current)
                {
                    var bucketChanged = !string.Equals(current.Bucket.Key, bucket.Key, StringComparison.Ordinal);
                    var capReached = policy.IsCapReached(current.StartedAt, chunkStart);

                    if (bucketChanged || capReached)
                    {
                        if (!await FinalizeActiveInScopeAsync(archive, unitOfWork, state).ConfigureAwait(false))
                        {
                            return false;
                        }
                    }
                }

                if (state.Active is null)
                {
                    var recordingId = Guid.NewGuid();

                    var row = new ArchiveRecording
                    {
                        Id = recordingId,
                        StreamId = context.StreamId,
                        StartedAt = chunkStart,
                        EndedAt = null,
                        SizeBytes = 0,
                        Kind = bucket.Kind,
                        ProgrammeEpgDataId = bucket.ProgrammeEpgDataId,
                        ProgrammeTitle = bucket.ProgrammeTitle,
                        ProgrammeStart = bucket.ProgrammeStart,
                        ProgrammeEnd = bucket.ProgrammeEnd,
                        EpgSourceId = bucket.EpgSourceId,
                        EpgChannelKey = bucket.EpgChannelKey
                    };

                    await archive.AddAsync(row, CancellationToken.None).ConfigureAwait(false);
                    await unitOfWork.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);

                    state.Active = new ActiveRecording
                    {
                        Id = recordingId,
                        Bucket = bucket,
                        StartedAt = chunkStart
                    };
                }

                var active = state.Active!;
                var previousTotal = active.TotalBytes;
                long newTotal;

                try
                {
                    checked
                    {
                        newTotal = previousTotal + bytes.LongLength;
                    }
                }
                catch (OverflowException)
                {
                    return false;
                }

                if (!await AppendAsync(context.StreamId, active.Id, previousTotal, bytes).ConfigureAwait(false))
                {
                    return false;
                }

                var chunk = new ArchiveChunk
                {
                    Start = chunkStart,
                    End = chunkEnd,
                    ByteOffset = previousTotal,
                    ByteLength = bytes.LongLength
                };

                active.Chunks.Add(chunk);
                active.TotalBytes = newTotal;
                var previousLastEnd = state.LastChunkEnd;
                state.LastChunkEnd = chunkEnd;

                var manifest = new ArchiveManifest
                {
                    Version = 1,
                    RecordingId = active.Id,
                    StreamId = context.StreamId,
                    Chunks = active.Chunks.ToArray()
                };

                if (!await _store.WriteManifestAsync(context.StreamId, active.Id, manifest).ConfigureAwait(false))
                {
                    active.Chunks.RemoveAt(active.Chunks.Count - 1);
                    active.TotalBytes = previousTotal;
                    state.LastChunkEnd = previousLastEnd;
                    ArchiveOutputStore.TruncateMediaFile(_store.RecordingPath(context.StreamId, active.Id), previousTotal);
                    return false;
                }

                state.Consumed.Add(fileName);
                ArchiveOutputStore.TryDeleteFile(
                    _store.TryResolveChunkPath(context.IngestDirectory, fileName, out var chunkPath)
                        ? chunkPath
                        : null);

                return true;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(
                    "Committing an archive chunk for stream {StreamId} failed ({ErrorType}).",
                    context.StreamId,
                    exception.GetType().Name);
                return false;
            }
        }

        private async Task<bool> AppendAsync(
            Guid streamId,
            Guid recordingId,
            long offset,
            byte[] bytes)
        {
            var path = _store.RecordingPath(streamId, recordingId);

            try
            {
                var directory = Path.GetDirectoryName(path);

                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                await using var stream = new FileStream(
                    path,
                    FileMode.OpenOrCreate,
                    FileAccess.Write,
                    FileShare.Read,
                    81920,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);

                if (stream.Length != offset)
                {
                    stream.SetLength(offset);
                }

                stream.Seek(offset, SeekOrigin.Begin);
                await stream.WriteAsync(bytes).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
                stream.Flush(true);
                return true;
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
                ArchiveOutputStore.TruncateMediaFile(path, offset);
                _logger.LogWarning(
                    "Appending archive media for recording {RecordingId} failed ({ErrorType}).",
                    recordingId,
                    exception.GetType().Name);
                return false;
            }
        }

        private async Task<bool> FinalizeActiveAsync(ArchiveComposerContext context, RunState state)
        {
            if (state.Active is null)
            {
                return true;
            }

            if (state.Active.Chunks.Count == 0)
            {
                var id = state.Active.Id;
                state.Active = null;

                try
                {
                    await using var scope = _scopes.CreateAsyncScope();
                    var archive = scope.ServiceProvider.GetRequiredService<IArchiveRecordingRepository>();
                    await archive.DeleteAsync(id, CancellationToken.None).ConfigureAwait(false);
                    _store.DeleteRecordingFiles(context.StreamId, id);
                    return true;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logger.LogWarning(
                        "Discarding an empty archive recording {RecordingId} failed ({ErrorType}).",
                        id,
                        exception.GetType().Name);
                    return false;
                }
            }

            await using var finalScope = _scopes.CreateAsyncScope();
            var repository = finalScope.ServiceProvider.GetRequiredService<IArchiveRecordingRepository>();
            var unitOfWork = finalScope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            return await FinalizeActiveInScopeAsync(repository, unitOfWork, state).ConfigureAwait(false);
        }

        private async Task<bool> FinalizeActiveInScopeAsync(
            IArchiveRecordingRepository repository,
            IUnitOfWork unitOfWork,
            RunState state)
        {
            if (state.Active is not { } active)
            {
                return true;
            }

            if (active.Chunks.Count == 0)
            {
                return true;
            }

            try
            {
                var finalized = await repository.FinalizeAsync(
                    active.Id,
                    state.LastChunkEnd ?? active.Chunks[^1].End,
                    active.TotalBytes,
                    CancellationToken.None).ConfigureAwait(false);

                if (!finalized)
                {
                    return false;
                }

                await unitOfWork.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
                state.Active = null;
                return true;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(
                    "Finalizing archive recording {RecordingId} failed ({ErrorType}).",
                    active.Id,
                    exception.GetType().Name);
                return false;
            }
        }

        private async Task FinalizeAfterFailureAsync(ArchiveComposerContext context, RunState state)
        {
            if (state.Active is null)
            {
                return;
            }

            if (state.Active.Chunks.Count > 0)
            {
                ArchiveOutputStore.TruncateMediaFile(
                    _store.RecordingPath(context.StreamId, state.Active.Id),
                    state.Active.TotalBytes);
            }

            _ = await FinalizeActiveAsync(context, state).ConfigureAwait(false);
        }

        private async Task<List<CsvEntry>?> ReadEntriesAsync(string ingestDirectory)
        {
            var csvPath = ArchiveOutputStore.SegmentsCsvPath(ingestDirectory);
            string text;

            try
            {
                if (!File.Exists(csvPath))
                {
                    if (Directory.Exists(csvPath))
                    {
                        // A directory squatting on the CSV path is unreadable input, not the
                        // expected "recorder has not written the list yet" state.
                        throw new IOException("The archive segment CSV path is not a file.");
                    }

                    return [];
                }

                await using var stream = new FileStream(
                    csvPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    4096,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                using var reader = new StreamReader(stream, Encoding.UTF8);

                text = await reader.ReadToEndAsync().ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
                // An existing CSV that cannot be read is an I/O failure, not "no entries yet":
                // failing the run finalizes the last good chunk and the supervisor retries.
                _logger.LogWarning(
                    "Reading the archive segment CSV failed ({ErrorType}).",
                    exception.GetType().Name);
                return null;
            }

            var entries = new List<CsvEntry>();

            foreach (var raw in text.Split(CsvLineSeparators, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.Trim();

                if (line.Length == 0)
                {
                    continue;
                }

                var parts = line.Split(',');

                if (parts.Length < 3)
                {
                    _logger.LogWarning(
                        "Skipping a malformed archive segment CSV line.");
                    continue;
                }

                var fileName = parts[0].Trim().Trim('"');

                if (!_store.TryResolveChunkPath(ingestDirectory, fileName, out _))
                {
                    continue;
                }

                if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var start)
                    || double.IsNaN(start)
                    || double.IsInfinity(start)
                    || !double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var end)
                    || double.IsNaN(end)
                    || double.IsInfinity(end))
                {
                    continue;
                }

                if (end <= start || start < 0)
                {
                    return null;
                }

                var number = int.Parse(
                    fileName.AsSpan(6, fileName.Length - 9),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture);

                entries.Add(new CsvEntry(fileName, number, start, end));
            }

            entries.Sort((left, right) => left.Number.CompareTo(right.Number));

            for (var index = 1; index < entries.Count; index++)
            {
                if (entries[index].RelativeStart < entries[index - 1].RelativeEnd)
                {
                    return null;
                }
            }

            return entries;
        }

        private sealed class RunState
        {
            public HashSet<string> Consumed { get; } = new(StringComparer.Ordinal);

            public DateTimeOffset? LastChunkEnd { get; set; }

            public ActiveRecording? Active { get; set; }
        }

        private sealed class ActiveRecording
        {
            public required Guid Id { get; init; }

            public required ArchiveBucket Bucket { get; init; }

            public required DateTimeOffset StartedAt { get; init; }

            public List<ArchiveChunk> Chunks { get; } = [];

            public long TotalBytes { get; set; }
        }

        private sealed record CsvEntry(string FileName, int Number, double RelativeStart, double RelativeEnd);
    }
}
