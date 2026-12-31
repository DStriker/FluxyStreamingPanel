using System.Text;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streaming.Utils;
using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Serves ffmpeg-generated stream packages through the public <c>/live</c> route: live TS
    /// assembled from HLS segments, HLS entry session redirect, sessionized playlist reloads and
    /// immutable HLS segment fetches.
    /// </summary>
    /// <remarks>
    /// TS and the initial HLS playlist entry open one active connection row before waiting for
    /// output; playlist reloads and segment fetches only touch the existing session. Every
    /// generated response is no-store, Range is ignored, and a visible Running target without
    /// ready output ends its opened row and answers neutral <c>stream_unavailable</c>.
    /// </remarks>
    public sealed class GeneratedStreamService : IGeneratedStreamService
    {
        private const string MpegTsContentType = "video/mp2t";
        private const string HlsContentType = "application/vnd.apple.mpegurl";

        private readonly IRelayConnectionService _connections;
        private readonly IActiveRelayRegistry _registry;
        private readonly IHlsSessionRegistry _hls;
        private readonly StreamOutputStore _output;
        private readonly IStreamProcessSupervisor _processes;
        private readonly StreamingOptions _options;

        /// <summary>
        /// Initializes a new instance of the <see cref="GeneratedStreamService"/> class.
        /// </summary>
        public GeneratedStreamService(
            IRelayConnectionService connections,
            IActiveRelayRegistry registry,
            IHlsSessionRegistry hls,
            StreamOutputStore output,
            IStreamProcessSupervisor processes,
            StreamingOptions options)
        {
            _connections = connections;
            _registry = registry;
            _hls = hls;
            _output = output;
            _processes = processes;
            _options = options;
        }

        /// <inheritdoc />
        public async Task<RelayOutcome> OpenAsync(
            RelayRequest request,
            RelayTarget target,
            int? maxConnections,
            RelayStreamType streamType,
            CancellationToken cancellationToken = default)
        {
            if (streamType is RelayStreamType.Hls && !string.IsNullOrWhiteSpace(request.Session))
            {
                return await OpenPlaylistAsync(request, target, cancellationToken);
            }

            var attempt = await _connections.TryOpenAsync(
                new RelayConnectionRequest
                {
                    SubscriptionId = request.SubscriptionId,
                    StreamKind = ConnectionStreamKind.VideoStream,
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
                if (streamType is RelayStreamType.Hls)
                {
                    return await OpenHlsEntryAsync(
                        request,
                        target,
                        connectionId,
                        cancellationToken,
                        () => transferred = true);
                }

                return await OpenTsAsync(
                    request,
                    target,
                    connectionId,
                    cancellationToken,
                    () => transferred = true);
            }
            finally
            {
                if (!transferred)
                {
                    await _connections.CompleteAsync(connectionId);
                }
            }
        }

        /// <inheritdoc />
        public async Task<RelaySession?> OpenSegmentAsync(
            RelayRequest request,
            string segment,
            CancellationToken cancellationToken = default)
        {
            if (request.TargetKind is not RelayTargetKind.Video)
            {
                return null;
            }

            if (!Guid.TryParse(request.TargetId, out var streamId)
                || streamId == Guid.Empty
                || !Guid.TryParse(request.Session, out var sessionId))
            {
                return null;
            }

            if (!_hls.TryValidateAndTouch(
                sessionId,
                request.SubscriptionId,
                streamId,
                out _))
            {
                return null;
            }

            if (!_output.TryResolveSegment(streamId, segment, out var path))
            {
                return null;
            }

            FileStream stream;

            try
            {
                stream = StreamOutputStore.OpenSegmentRead(path);
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
                return null;
            }

            var length = stream.Length;

            return new RelaySession(
                stream,
                cancellationToken,
                () => DisposeFileAsync(stream),
                statusCode: 200,
                contentType: MpegTsContentType,
                contentLength: length,
                contentRange: null,
                acceptRanges: false);
        }

        private async Task<RelayOutcome> OpenTsAsync(
            RelayRequest request,
            RelayTarget target,
            Guid connectionId,
            CancellationToken cancellationToken,
            Action markTransferred)
        {
            _ = request;
            var abortToken = _registry.LinkedToken(connectionId, cancellationToken);

            if (abortToken.IsCancellationRequested)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            var ready = await WaitForReadyAsync(target.Id, abortToken);

            if (!ready || abortToken.IsCancellationRequested)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            var body = new LiveTsSegmentBody(
                target.Id,
                _output,
                abortToken,
                () => _processes.HasLiveProcess(target.Id));

            var session = new RelaySession(
                body,
                abortToken,
                () => DisposeTsAsync(body, connectionId),
                statusCode: 200,
                contentType: MpegTsContentType,
                contentLength: null,
                contentRange: null,
                acceptRanges: false);

            markTransferred();
            return RelayOutcome.Stream(session);
        }

        private async Task<RelayOutcome> OpenHlsEntryAsync(
            RelayRequest request,
            RelayTarget target,
            Guid connectionId,
            CancellationToken cancellationToken,
            Action markTransferred)
        {
            var registryToken = _registry.LinkedToken(connectionId, CancellationToken.None);

            if (registryToken.IsCancellationRequested)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                registryToken,
                cancellationToken);
            var ready = await WaitForReadyAsync(target.Id, linked.Token);

            if (cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (!ready || registryToken.IsCancellationRequested)
            {
                return RelayOutcome.NotFound(RelayFailureReasons.StreamUnavailable);
            }

            _hls.Register(
                connectionId,
                request.SubscriptionId,
                target.Id,
                RelayAccessQuery.Sanitize(request.AccessQuery),
                registryToken);

            markTransferred();
            return RelayOutcome.SessionRedirect(connectionId);
        }

        private async Task<RelayOutcome> OpenPlaylistAsync(
            RelayRequest request,
            RelayTarget target,
            CancellationToken cancellationToken)
        {
            if (!Guid.TryParse(request.Session, out var sessionId))
            {
                return RelayOutcome.SilentNotFound();
            }

            if (!_hls.TryValidateAndTouch(
                sessionId,
                request.SubscriptionId,
                target.Id,
                out var accessQuery))
            {
                return RelayOutcome.SilentNotFound();
            }

            var playlist = await _output.ReadPlaylistAsync(target.Id, cancellationToken);

            if (playlist is null)
            {
                return RelayOutcome.SilentNotFound();
            }

            var rewritten = _output.RewritePlaylist(playlist, sessionId, accessQuery);
            var bytes = Encoding.UTF8.GetBytes(rewritten);
            var body = new MemoryStream(bytes, writable: false);

            return RelayOutcome.Stream(new RelaySession(
                body,
                cancellationToken,
                () => DisposeMemoryAsync(body),
                statusCode: 200,
                contentType: HlsContentType,
                contentLength: bytes.Length,
                contentRange: null,
                acceptRanges: false));
        }

        private async Task<bool> WaitForReadyAsync(Guid streamId, CancellationToken token)
        {
            try
            {
                return await _output.WaitForReadyAsync(
                    streamId,
                    TimeSpan.FromSeconds(Math.Max(0, _options.OutputReadyTimeoutSeconds)),
                    token);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        private async ValueTask DisposeTsAsync(LiveTsSegmentBody body, Guid connectionId)
        {
            await body.DisposeAsync();
            await _connections.CompleteAsync(connectionId);
        }

        private static async ValueTask DisposeFileAsync(FileStream stream)
        {
            await stream.DisposeAsync();
        }

        private static ValueTask DisposeMemoryAsync(MemoryStream stream)
        {
            stream.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
