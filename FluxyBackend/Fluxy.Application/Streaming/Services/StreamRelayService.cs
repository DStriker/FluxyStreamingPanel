using System.Net;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streaming.Repositories;
using Fluxy.Core.Streaming.Utils;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Interfaces;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// The public stream orchestration: subscription context, effective-bouquet visibility,
    /// stream-type and P3a/P3b gates, redirect fast-path, atomic connection slot, source failover,
    /// active-source update, VOD/series Range streaming and failure mapping.
    /// </summary>
    /// <remarks>
    /// No ffmpeg, transcoding, HLS packaging or restream settings run here for raw targets:
    /// source bytes are relayed unchanged. Video Permanent/OnlineSeries/VodPlaylist/FilePlaylist
    /// are resolved as <see cref="RelayDeliveryMode.Generated"/> and delegated to
    /// <see cref="IGeneratedStreamService"/> after the stream-type gate.
    /// </remarks>
    public sealed class StreamRelayService : IStreamRelayService
    {
        private readonly ISubscriptionRepository _subscriptions;
        private readonly IStreamingRepository _streaming;
        private readonly IRelayConnectionService _connections;
        private readonly IActiveRelayRegistry _registry;
        private readonly StreamRelaySources _sources;
        private readonly IStreamProblemService _problems;
        private readonly IGeneratedStreamService _generated;
        private readonly ILogger<StreamRelayService> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="StreamRelayService"/> class.
        /// </summary>
        public StreamRelayService(
            ISubscriptionRepository subscriptions,
            IStreamingRepository streaming,
            IRelayConnectionService connections,
            IActiveRelayRegistry registry,
            StreamRelaySources sources,
            IStreamProblemService problems,
            IGeneratedStreamService generated,
            ILogger<StreamRelayService> logger)
        {
            _subscriptions = subscriptions;
            _streaming = streaming;
            _connections = connections;
            _registry = registry;
            _sources = sources;
            _problems = problems;
            _generated = generated;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<RelayOutcome> OpenAsync(
            RelayRequest request,
            CancellationToken cancellationToken = default)
        {
            var detail = await _subscriptions.GetAsync(request.SubscriptionId, cancellationToken);

            if (detail is null)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.UnknownTarget);
            }

            if (!Guid.TryParse(request.TargetId, out var targetId) || targetId == Guid.Empty)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.UnknownTarget);
            }

            var bouquetIds = detail.Derived?.BouquetIds ?? detail.BouquetIds;
            var target = await _streaming.FindVisibleTargetAsync(
                request.TargetKind,
                targetId,
                bouquetIds,
                cancellationToken);

            if (target is null)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.UnknownTarget);
            }

            var formats = detail.Derived?.OutputFormats ?? detail.OutputFormats;
            RelayStreamType requested = default;

            if (request.TargetKind is RelayTargetKind.Video or RelayTargetKind.Audio)
            {
                if (!RelayStreamTypes.TryParse(request.StreamType, out requested))
                {
                    return RelayOutcome.NotFound(RelayFailureReasons.AuthFailed);
                }

                if (!RelayStreamTypes.Allows(formats, requested))
                {
                    return RelayOutcome.NotFound(RelayFailureReasons.AuthFailed);
                }

                if (target.Mode is RelayDeliveryMode.Redirect)
                {
                    // Validate the redirect destination before the effective-type capability
                    // check: a missing/relative source is a source failure (stream_unavailable),
                    // never disguised as a plan capability refusal merely because its fallback
                    // effective type happens to be TS.
                    var first = target.Sources.Count > 0 ? target.Sources[0] : null;

                    if (!StreamRelaySources.IsAbsoluteHttp(first, out var destination))
                    {
                        return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
                    }

                    var originalType = RelayStreamTypes.RedirectEffectiveType(target.Sources);

                    if (!RelayStreamTypes.Allows(formats, originalType))
                    {
                        return RelayOutcome.NotFound(RelayFailureReasons.AuthFailed);
                    }

                    return RelayOutcome.Redirect(destination.AbsoluteUri);
                }

                if (target.Mode is RelayDeliveryMode.Relay)
                {
                    // D22: OnDemand is TS only; an allowed hls request falls back to ts, and raw
                    // bytes are relayed unchanged.
                    if (!RelayStreamTypes.Allows(formats, RelayStreamType.MpegTs))
                    {
                        return RelayOutcome.NotFound(RelayFailureReasons.AuthFailed);
                    }
                }
            }

            var maxConnections = detail.Derived is not null
                ? detail.Derived.MaxConnections
                : detail.MaxConnections;

            if (target.Mode is RelayDeliveryMode.Deferred)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.AuthFailed);
            }

            if (target.Mode is RelayDeliveryMode.Generated)
            {
                return await _generated.OpenAsync(
                    request,
                    target,
                    maxConnections,
                    requested,
                    cancellationToken);
            }

            if (target.Mode is RelayDeliveryMode.Redirect)
            {
                var first = target.Sources.Count > 0 ? target.Sources[0] : null;

                return StreamRelaySources.IsAbsoluteHttp(first, out var destination)
                    ? RelayOutcome.Redirect(destination.AbsoluteUri)
                    : RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            var attempt = await _connections.TryOpenAsync(
                new RelayConnectionRequest
                {
                    SubscriptionId = request.SubscriptionId,
                    StreamKind = StreamKindOf(target.Kind),
                    StreamId = target.Id,
                    Ip = request.ClientAddress,
                    UserAgent = request.UserAgent,
                    MaxConnections = maxConnections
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
                var outcome = request.TargetKind is RelayTargetKind.Video or RelayTargetKind.Audio
                    ? await RelayLiveAsync(request, target, connectionId, cancellationToken)
                    : await RelayRangeAsync(request, target, connectionId, cancellationToken);

                transferred = outcome.Kind is RelayOutcomeKind.Stream;

                return outcome;
            }
            finally
            {
                if (!transferred)
                {
                    await _connections.CompleteAsync(connectionId);
                }
            }
        }

        private async Task<RelayOutcome> RelayLiveAsync(
            RelayRequest request,
            RelayTarget target,
            Guid connectionId,
            CancellationToken requestToken)
        {
            var abortToken = _registry.LinkedToken(connectionId, requestToken);
            HttpResponseMessage? selected = null;
            string? selectedSource = null;

            if (abortToken.IsCancellationRequested)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            foreach (var source in target.Sources)
            {
                if (!StreamRelaySources.IsAbsoluteHttp(source, out _))
                {
                    continue;
                }

                HttpResponseMessage? response;

                try
                {
                    (response, _) = await _sources.TryOpenAsync(source, null, abortToken);
                }
                catch (OperationCanceledException) when (abortToken.IsCancellationRequested)
                {
                    // Reset-all cancelled the connection while response headers were pending. The
                    // connection row is completed by OpenAsync's finally; answer through the normal
                    // neutral refusal path instead of letting a reset-token OCE escape as a 500.
                    return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
                }

                if (response is not null && response.StatusCode == HttpStatusCode.OK)
                {
                    selected = response;
                    selectedSource = source;
                    break;
                }

                response?.Dispose();
            }

            if (selected is null)
            {
                if (abortToken.IsCancellationRequested)
                {
                    return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
                }

                await RecordExhaustionAsync(target, requestToken);

                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            if (!string.Equals(target.ActiveSource, selectedSource, StringComparison.Ordinal))
            {
                try
                {
                    await _streaming.SetActiveSourceIfChangedAsync(
                        target.Kind,
                        target.Id,
                        selectedSource!,
                        CancellationToken.None);
                }
                catch (Exception exception)
                {
                    // Best effort: a metadata write failure is logged and never aborts the stream.
                    _logger.LogWarning(
                        "ActiveSource for {Kind} stream {StreamId} could not be updated ({ErrorType}).",
                        target.Kind,
                        target.Id,
                        exception.GetType().Name);
                }
            }

            var body = selected.Content.ReadAsStream();
            var contentType = StreamRelaySources.NormalizeContentType(
                selected.Content.Headers.ContentType?.ToString());

            var session = new RelaySession(
                body,
                abortToken,
                () => DisposeResponseAsync(selected, connectionId),
                statusCode: 200,
                contentType: contentType);

            return RelayOutcome.Stream(session);
        }

        private async Task RecordExhaustionAsync(RelayTarget target, CancellationToken cancellationToken)
        {
            if (target.Kind is RelayTargetKind.Video)
            {
                try
                {
                    await _problems.RecordAsync(
                        new NewStreamProblem
                        {
                            StreamId = target.Id,
                            ErrorMessage = "No on-demand source answered."
                        },
                        cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    // The refusal still proceeds when the journal write failed.
                    _logger.LogWarning(
                        "The stream problem row for video stream {StreamId} could not be recorded ({ErrorType}).",
                        target.Id,
                        exception.GetType().Name);
                }
            }
            else
            {
                // Audio has no stream-problem journal by design; the structured warning is the record.
                _logger.LogWarning(
                    "Audio stream {StreamId} had no working on-demand source.",
                    target.Id);
            }
        }

        private async Task<RelayOutcome> RelayRangeAsync(
            RelayRequest request,
            RelayTarget target,
            Guid connectionId,
            CancellationToken requestToken)
        {
            var abortToken = _registry.LinkedToken(connectionId, requestToken);

            if (abortToken.IsCancellationRequested)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            var source = target.Sources.Count > 0 ? target.Sources[0]?.Trim() : null;

            if (string.IsNullOrWhiteSpace(source))
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            ByteRange.TryParse(request.RawRangeHeader, out var parsedRange);

            if (StreamRelaySources.IsAbsoluteHttp(source, out _))
            {
                return await RelayHttpRangeAsync(target, source, parsedRange, connectionId, abortToken);
            }

            if (_sources.TryResolveLocalFile(source, out var path, out var length))
            {
                return await RelayLocalFileAsync(
                    path,
                    length,
                    parsedRange,
                    connectionId,
                    abortToken);
            }

            return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
        }

        private async Task<RelayOutcome> RelayLocalFileAsync(
            string path,
            long totalLength,
            ByteRange? range,
            Guid connectionId,
            CancellationToken abortToken)
        {
            if (abortToken.IsCancellationRequested)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            var contentType = RelayContentTypes.TryGetContentType(path, out var known)
                ? known
                : RelayLimits.DefaultContentType;
            var statusCode = 200;
            var acceptRanges = true;
            long? contentLength = totalLength;
            string? contentRange = null;
            var start = 0L;

            if (range is not null)
            {
                var resolved = range.Resolve(totalLength);

                if (resolved.Status is ByteRangeStatus.Unsatisfiable)
                {
                    return RelayOutcome.RangeNotSatisfiable(resolved.ContentRange);
                }

                statusCode = 206;
                start = resolved.Start;
                contentLength = resolved.Length;
                contentRange = resolved.ContentRange;
            }

            FileStream stream;

            try
            {
                stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    RelayLimits.CopyBufferSize,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);

                if (start > 0)
                {
                    stream.Seek(start, SeekOrigin.Begin);
                }
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            if (abortToken.IsCancellationRequested)
            {
                await stream.DisposeAsync();
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            var session = new RelaySession(
                stream,
                abortToken,
                () => DisposeFileAsync(stream, connectionId),
                statusCode,
                contentType,
                contentLength,
                contentRange,
                acceptRanges);

            return RelayOutcome.Stream(session);
        }

        private async Task<RelayOutcome> RelayHttpRangeAsync(
            RelayTarget target,
            string source,
            ByteRange? range,
            Guid connectionId,
            CancellationToken abortToken)
        {
            HttpResponseMessage? response;

            try
            {
                (response, _) = await _sources.TryOpenAsync(
                    source,
                    range?.ToHeaderValue(),
                    abortToken);
            }
            catch (OperationCanceledException) when (abortToken.IsCancellationRequested)
            {
                // Reset-all cancelled the connection while headers were pending; no response was
                // obtained, and OpenAsync's finally ends the row through the normal cleanup path.
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            if (response is null)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            try
            {
                var status = (int)response.StatusCode;

                if (status == 206)
                {
                    var header = response.Content.Headers.ContentRange?.ToString();

                    if (!ContentRangeHeader.TryParsePartial(header, out var start, out var end, out var total))
                    {
                        response.Dispose();
                        return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
                    }

                    var expectedLength = end - start + 1;

                    if (response.Content.Headers.ContentLength is { } supplied
                        && supplied != expectedLength)
                    {
                        response.Dispose();
                        return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
                    }

                    var body = response.Content.ReadAsStream();
                    var contentType = StreamRelaySources.NormalizeContentType(
                        response.Content.Headers.ContentType?.ToString());

                    var session = new RelaySession(
                        body,
                        abortToken,
                        () => DisposeResponseAsync(response, connectionId),
                        statusCode: 206,
                        contentType: contentType,
                        contentLength: expectedLength,
                        contentRange: ContentRangeHeader.FormatPartial(start, end, total),
                        acceptRanges: true);

                    return RelayOutcome.Stream(session);
                }

                if (status == 200)
                {
                    long? length = response.Content.Headers.ContentLength;

                    if (length is < 0)
                    {
                        response.Dispose();
                        return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
                    }

                    var body = response.Content.ReadAsStream();
                    var contentType = StreamRelaySources.NormalizeContentType(
                        response.Content.Headers.ContentType?.ToString());

                    var session = new RelaySession(
                        body,
                        abortToken,
                        () => DisposeResponseAsync(response, connectionId),
                        statusCode: 200,
                        contentType: contentType,
                        contentLength: length,
                        contentRange: null,
                        acceptRanges: true);

                    return RelayOutcome.Stream(session);
                }

                if (status == 416)
                {
                    var header = response.Content.Headers.ContentRange?.ToString();
                    response.Dispose();

                    if (!ContentRangeHeader.TryParseUnsatisfied(header, out var total))
                    {
                        return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
                    }

                    return RelayOutcome.RangeNotSatisfiable(
                        ContentRangeHeader.FormatUnsatisfied(total));
                }

                response.Dispose();
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }
            catch (OperationCanceledException) when (abortToken.IsCancellationRequested)
            {
                response.Dispose();
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }
            catch (Exception exception)
            {
                response.Dispose();
                _logger.LogWarning(
                    "A VOD/series source failed before bytes were delivered for {Kind} {TargetId} ({ErrorType}).",
                    target.Kind,
                    target.Id,
                    exception.GetType().Name);

                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }
        }

        private async ValueTask DisposeResponseAsync(
            HttpResponseMessage response,
            Guid connectionId)
        {
            try
            {
                response.Dispose();
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Releasing a relay upstream response failed for connection {ConnectionId} ({ErrorType}).",
                    connectionId,
                    exception.GetType().Name);
            }

            await _connections.CompleteAsync(connectionId);
        }

        private async ValueTask DisposeFileAsync(FileStream stream, Guid connectionId)
        {
            try
            {
                await stream.DisposeAsync();
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Releasing a relay file stream failed for connection {ConnectionId} ({ErrorType}).",
                    connectionId,
                    exception.GetType().Name);
            }

            await _connections.CompleteAsync(connectionId);
        }

        private static ConnectionStreamKind StreamKindOf(RelayTargetKind kind) => kind switch
        {
            RelayTargetKind.Video => ConnectionStreamKind.VideoStream,
            RelayTargetKind.Audio => ConnectionStreamKind.AudioStream,
            RelayTargetKind.Vod => ConnectionStreamKind.Vod,
            RelayTargetKind.Episode => ConnectionStreamKind.Series,
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "Unknown relay target kind.")
        };
    }
}
