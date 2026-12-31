using Fluxy.Application.Archive.Services;
using Fluxy.Application.Archive.Utils;
using Fluxy.Core.Archive.Interfaces;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Archive.Repositories;
using Fluxy.Core.Archive.Utils;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streaming.Repositories;
using Fluxy.Core.Streaming.Utils;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Archive.Services
{
    /// <summary>
    /// Public timeshift archive reading: strict parameter parsing, visibility and capability
    /// gates, contiguous completed coverage, manifest/chunk validation, outward chunk snapping,
    /// Range mapping and the single timeshift connection row.
    /// </summary>
    /// <remarks>
    /// Every validation happens before any connection row is opened, so refused windows and 416
    /// answers create no active or ended row. The window is snapped outward to whole committed
    /// chunks and bytes are concatenated across chunk/recording boundaries; no chunk is cut.
    /// </remarks>
    public sealed class TimeshiftService : ITimeshiftService
    {
        private readonly ISubscriptionRepository _subscriptions;
        private readonly IStreamingRepository _streaming;
        private readonly IArchiveRecordingRepository _archive;
        private readonly IRelayConnectionService _connections;
        private readonly IActiveRelayRegistry _registry;
        private readonly ArchiveOutputStore _store;
        private readonly TimeProvider _time;
        private readonly ILogger<TimeshiftService> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="TimeshiftService"/> class.
        /// </summary>
        public TimeshiftService(
            ISubscriptionRepository subscriptions,
            IStreamingRepository streaming,
            IArchiveRecordingRepository archive,
            IRelayConnectionService connections,
            IActiveRelayRegistry registry,
            ArchiveOutputStore store,
            TimeProvider time,
            ILogger<TimeshiftService> logger)
        {
            _subscriptions = subscriptions;
            _streaming = streaming;
            _archive = archive;
            _connections = connections;
            _registry = registry;
            _store = store;
            _time = time;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<RelayOutcome> OpenAsync(
            TimeshiftRequest request,
            CancellationToken cancellationToken = default)
        {
            var detail = await _subscriptions.GetAsync(request.SubscriptionId, cancellationToken);

            if (detail is null)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.UnknownTarget);
            }

            if (!Guid.TryParse(request.TargetId, out var streamId) || streamId == Guid.Empty)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.UnknownTarget);
            }

            var bouquetIds = detail.Derived?.BouquetIds ?? detail.BouquetIds;
            var target = await _streaming.FindArchiveTargetAsync(streamId, bouquetIds, cancellationToken);

            if (target is null)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.UnknownTarget);
            }

            var formats = detail.Derived?.OutputFormats ?? detail.OutputFormats;

            if (!RelayStreamTypes.Allows(formats, RelayStreamType.MpegTs))
            {
                return RelayOutcome.NotFound(RelayFailureReasons.AuthFailed);
            }

            if (!TimeshiftLimits.TryParseDurationMinutes(request.DurationMinutes, out var minutes))
            {
                return RelayOutcome.NotFound(RelayFailureReasons.AuthFailed);
            }

            if (!TimeshiftDateParser.TryParse(request.StartDate, out var startUtc))
            {
                return RelayOutcome.NotFound(RelayFailureReasons.AuthFailed);
            }

            DateTimeOffset endUtc;

            try
            {
                endUtc = startUtc.AddMinutes(minutes);
            }
            catch (ArgumentOutOfRangeException)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            var now = _time.GetUtcNow();

            if (startUtc >= endUtc || endUtc > now)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            var rows = await _archive.ListCompletedOverlappingAsync(
                streamId,
                startUtc,
                endUtc,
                cancellationToken);

            if (!CoversWindow(rows, startUtc, endUtc))
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            var recordings = new List<ValidatedRecording>(rows.Count);

            foreach (var row in rows)
            {
                if (!_store.TryLoadValidRecording(
                    streamId,
                    row.Id,
                    out var paths,
                    out var manifest,
                    out _)
                    || paths is null
                    || manifest is null)
                {
                    _logger.LogWarning(
                        "Archive recording {RecordingId} of stream {StreamId} is missing or corrupt and cannot be served.",
                        row.Id,
                        streamId);
                    return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
                }

                recordings.Add(new ValidatedRecording(paths.MediaPath, manifest.Chunks));
            }

            var selected = new List<SelectedChunk>();

            foreach (var recording in recordings)
            {
                foreach (var chunk in recording.Chunks)
                {
                    if (chunk.Start < endUtc && chunk.End > startUtc)
                    {
                        selected.Add(new SelectedChunk(recording.MediaPath, chunk));
                    }
                }
            }

            if (!SelectionCoversWindow(selected, startUtc, endUtc))
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            long total = 0;
            var slices = new List<ArchiveByteSlice>(selected.Count);

            try
            {
                foreach (var item in selected)
                {
                    total = checked(total + item.Chunk.ByteLength);
                    slices.Add(new ArchiveByteSlice
                    {
                        FilePath = item.MediaPath,
                        ByteOffset = item.Chunk.ByteOffset,
                        ByteLength = item.Chunk.ByteLength
                    });
                }
            }
            catch (OverflowException)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            ByteRange.TryParse(request.RawRangeHeader, out var range);
            var statusCode = 200;
            var rangeStart = 0L;
            var contentLength = total;
            string? contentRange = null;

            if (range is not null)
            {
                var resolved = range.Resolve(total);

                if (resolved.Status is ByteRangeStatus.Unsatisfiable)
                {
                    return RelayOutcome.RangeNotSatisfiable(resolved.ContentRange);
                }

                statusCode = 206;
                rangeStart = resolved.Start;
                contentLength = resolved.Length;
                contentRange = resolved.ContentRange;
            }

            var maxConnections = detail.Derived is not null
                ? detail.Derived.MaxConnections
                : detail.MaxConnections;

            var attempt = await _connections.TryOpenAsync(
                new RelayConnectionRequest
                {
                    SubscriptionId = request.SubscriptionId,
                    StreamKind = ConnectionStreamKind.Timeshift,
                    StreamId = target.Id,
                    Ip = request.ClientAddress,
                    UserAgent = request.UserAgent,
                    MaxConnections = maxConnections,
                    BroadcastPid = target.ProcessPid
                },
                cancellationToken);

            if (!attempt.Opened)
            {
                return RelayOutcome.NotFound(
                    attempt.FailureReason ?? RelayFailureReasons.TooManyConnections);
            }

            var connectionId = attempt.ConnectionId!.Value;
            var transferred = false;

            try
            {
                var abortToken = _registry.LinkedToken(connectionId, cancellationToken);

                if (abortToken.IsCancellationRequested)
                {
                    return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
                }

                TimeshiftArchiveBody body;

                try
                {
                    body = new TimeshiftArchiveBody(slices, rangeStart, contentLength);
                }
                catch (Exception exception) when (exception is ArgumentException
                    or ArgumentOutOfRangeException
                    or OverflowException)
                {
                    _logger.LogWarning(
                        "Building the archive response body for stream {StreamId} failed ({ErrorType}).",
                        streamId,
                        exception.GetType().Name);
                    return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
                }

                var session = new RelaySession(
                    body,
                    abortToken,
                    () => DisposeSessionAsync(body, connectionId),
                    statusCode,
                    TimeshiftLimits.ContentType,
                    contentLength,
                    contentRange,
                    acceptRanges: true);

                transferred = true;
                return RelayOutcome.Stream(session);
            }
            finally
            {
                if (!transferred)
                {
                    await _connections.CompleteAsync(connectionId);
                }
            }
        }

        private static bool CoversWindow(
            IReadOnlyList<ArchiveRecording> rows,
            DateTimeOffset startUtc,
            DateTimeOffset endUtc)
        {
            if (rows.Count == 0 || rows[0].StartedAt > startUtc)
            {
                return false;
            }

            var cursor = rows[0].EndedAt ?? DateTimeOffset.MinValue;

            for (var index = 1; index < rows.Count; index++)
            {
                var row = rows[index];

                if (row.StartedAt > cursor)
                {
                    return false;
                }

                var ended = row.EndedAt ?? DateTimeOffset.MinValue;

                if (ended > cursor)
                {
                    cursor = ended;
                }
            }

            return cursor >= endUtc;
        }

        private static bool SelectionCoversWindow(
            IReadOnlyList<SelectedChunk> selected,
            DateTimeOffset startUtc,
            DateTimeOffset endUtc)
        {
            if (selected.Count == 0
                || selected[0].Chunk.Start > startUtc
                || selected[^1].Chunk.End < endUtc)
            {
                return false;
            }

            for (var index = 1; index < selected.Count; index++)
            {
                if (selected[index].Chunk.Start > selected[index - 1].Chunk.End)
                {
                    return false;
                }
            }

            return true;
        }

        private async ValueTask DisposeSessionAsync(TimeshiftArchiveBody body, Guid connectionId)
        {
            try
            {
                await body.DisposeAsync();
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Releasing an archive response body failed for connection {ConnectionId} ({ErrorType}).",
                    connectionId,
                    exception.GetType().Name);
            }
            finally
            {
                await _connections.CompleteAsync(connectionId);
            }
        }

        private sealed record ValidatedRecording(string MediaPath, IReadOnlyList<ArchiveChunk> Chunks);

        private sealed record SelectedChunk(string MediaPath, ArchiveChunk Chunk);
    }
}
