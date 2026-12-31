using System.Buffers;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Middleware;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Outcomes;
using Fluxy.Core.Requests.Commands;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Requests.Interfaces;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streaming.Utils;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Streaming
{
    /// <summary>
    /// The public stream endpoints: <c>/live</c>, <c>/audio</c>, <c>/vod</c> and <c>/series</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Anonymous, GET-only, behind the shared guard.</b> Every action carries
    /// <see cref="PublicApiEndpointAttribute"/> with access kind
    /// <see cref="PublicApiAccessKind.PlaylistIdOrMac"/> and the neutral code
    /// <c>stream_not_found</c>. The guard runs before the action and answers every access,
    /// status, flag, blacklist, user-agent and throttle refusal with the same neutral 404 and
    /// <c>Cache-Control: no-store</c>.
    /// </para>
    /// <para>
    /// <b>Every endpoint-level refusal is the same neutral 404 too.</b> Unknown, invisible,
    /// inactive or malformed targets, forbidden stream types, deferred P3b kinds, the connection
    /// ceiling and source exhaustion all record one best-effort failure row using the guard's
    /// resolved client address and the route access value (never the <c>play_token</c>) and then
    /// answer the neutral envelope. Redirects answer 302, unsatisfiable ranges 416 and streams
    /// copy raw bytes until the source ends or the client aborts; every response is no-store and
    /// no upstream header other than a validated content type/length/range reaches the client.
    /// </para>
    /// </remarks>
    [ApiController]
    public sealed class StreamRelayController : ControllerBase
    {
        /// <summary>The refusal code every inadmissible stream request answers with.</summary>
        public const string NotFoundCode = "stream_not_found";

        /// <summary>The refusal sentence every inadmissible stream request answers with.</summary>
        public const string NotFoundMessage = "There is no playable stream for this request.";

        private readonly IStreamRelayService _relay;
        private readonly IGeneratedStreamService _generated;
        private readonly IApiRequestFailureRecorder _recorder;
        private readonly ILogger<StreamRelayController> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="StreamRelayController"/> class.
        /// </summary>
        /// <param name="relay">Service that resolves and opens the stream.</param>
        /// <param name="generated">Service that serves generated segments.</param>
        /// <param name="recorder">Best-effort failure journal recorder.</param>
        /// <param name="logger">Logger mid-stream failures are reported to.</param>
        public StreamRelayController(
            IStreamRelayService relay,
            IGeneratedStreamService generated,
            IApiRequestFailureRecorder recorder,
            ILogger<StreamRelayController> logger)
        {
            _relay = relay;
            _generated = generated;
            _recorder = recorder;
            _logger = logger;
        }

        /// <summary>Serves a live video stream's on-demand relay or redirect.</summary>
        [HttpGet("live/{access}/{streamId}/{streamType?}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistIdOrMac, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetLive(
            [FromRoute] string access,
            [FromRoute] string streamId,
            [FromRoute] string? streamType,
            CancellationToken cancellationToken)
            => HandleAsync(
                access,
                RelayTargetKind.Video,
                streamId,
                streamType,
                rawRange: null,
                cancellationToken);

        /// <summary>Serves a live audio stream's on-demand relay or redirect.</summary>
        [HttpGet("audio/{access}/{streamId}/{streamType?}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistIdOrMac, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetAudio(
            [FromRoute] string access,
            [FromRoute] string streamId,
            [FromRoute] string? streamType,
            CancellationToken cancellationToken)
            => HandleAsync(
                access,
                RelayTargetKind.Audio,
                streamId,
                streamType,
                rawRange: null,
                cancellationToken);

        /// <summary>Serves one on-demand video's relay (with Range) or redirect.</summary>
        [HttpGet("vod/{access}/{vodId}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistIdOrMac, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetVod(
            [FromRoute] string access,
            [FromRoute] string vodId,
            CancellationToken cancellationToken)
            => HandleAsync(
                access,
                RelayTargetKind.Vod,
                vodId,
                streamType: null,
                Request.Headers.Range.ToString(),
                cancellationToken);

        /// <summary>Serves one series episode's relay (with Range) or redirect.</summary>
        [HttpGet("series/{access}/{episodeId}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistIdOrMac, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetEpisode(
            [FromRoute] string access,
            [FromRoute] string episodeId,
            CancellationToken cancellationToken)
            => HandleAsync(
                access,
                RelayTargetKind.Episode,
                episodeId,
                streamType: null,
                Request.Headers.Range.ToString(),
                cancellationToken);

        /// <summary>Serves one generated HLS segment file for a validated session.</summary>
        /// <param name="access">Route access value (playlist id or MAC).</param>
        /// <param name="streamId">Generated video stream identifier.</param>
        /// <param name="segment">Safe <c>seg_NNNNNN.ts</c> name.</param>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        [HttpGet("live/{access}/{streamId}/hls/{segment}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistIdOrMac, NotFoundCode, NotFoundMessage)]
        public async Task<IActionResult> GetHlsSegment(
            [FromRoute] string access,
            [FromRoute] string streamId,
            [FromRoute] string segment,
            CancellationToken cancellationToken)
        {
            var decision = PublicApiGuardItems.DecisionOf(HttpContext);
            var (address, subscriptionId) = ResolveGuardContext(decision);

            if (subscriptionId is not { } resolved)
            {
                Response.Headers.CacheControl = "no-store";
                return ApiResults.NotFound(NotFoundCode, NotFoundMessage);
            }

            RelaySession? session;

            try
            {
                session = await _generated.OpenSegmentAsync(
                    new RelayRequest
                    {
                        SubscriptionId = resolved,
                        TargetKind = RelayTargetKind.Video,
                        TargetId = streamId ?? string.Empty,
                        StreamType = "hls",
                        Session = Request.Query["session"].FirstOrDefault(),
                        AccessQuery = Request.QueryString.Value,
                        ClientAddress = address,
                        UserAgent = Request.Headers["User-Agent"].FirstOrDefault()
                    },
                    segment ?? string.Empty,
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new EmptyResult();
            }

            if (session is null)
            {
                // Per-segment misses stay a neutral no-store 404 without failure-row amplification.
                Response.Headers.CacheControl = "no-store";
                return ApiResults.NotFound(NotFoundCode, NotFoundMessage);
            }

            return await RelaySessionAsync(session, cancellationToken);
        }

        private async Task<IActionResult> HandleAsync(
            string access,
            RelayTargetKind targetKind,
            string targetId,
            string? streamType,
            string? rawRange,
            CancellationToken cancellationToken)
        {
            var decision = PublicApiGuardItems.DecisionOf(HttpContext);
            var (address, subscriptionId) = ResolveGuardContext(decision);

            if (subscriptionId is not { } resolved)
            {
                // The guard always resolves a subscription for this access kind; a missing item
                // means the action was somehow reached outside the guard, so answer the neutral
                // refusal without inventing an identity.
                Response.Headers.CacheControl = "no-store";
                return ApiResults.NotFound(NotFoundCode, NotFoundMessage);
            }

            RelayOutcome outcome;

            try
            {
                outcome = await _relay.OpenAsync(
                    new RelayRequest
                    {
                        SubscriptionId = resolved,
                        TargetKind = targetKind,
                        TargetId = targetId ?? string.Empty,
                        StreamType = streamType,
                        RawRangeHeader = string.IsNullOrWhiteSpace(rawRange) ? null : rawRange,
                        ClientAddress = address,
                        UserAgent = Request.Headers["User-Agent"].FirstOrDefault(),
                        Session = Request.Query["session"].FirstOrDefault(),
                        AccessQuery = Request.QueryString.Value
                    },
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new EmptyResult();
            }

            switch (outcome.Kind)
            {
                case RelayOutcomeKind.NotFound:
                    if (outcome.FailureReason is { } reason)
                    {
                        await RecordFailureAsync(
                            address,
                            access,
                            reason,
                            cancellationToken);
                    }

                    Response.Headers.CacheControl = "no-store";
                    return ApiResults.NotFound(NotFoundCode, NotFoundMessage);

                case RelayOutcomeKind.Redirect:
                    Response.Headers.CacheControl = "no-store";
                    Response.Headers.Location = outcome.Location;
                    Response.StatusCode = StatusCodes.Status302Found;
                    return new EmptyResult();

                case RelayOutcomeKind.SessionRedirect:
                    Response.Headers.CacheControl = "no-store";
                    Response.Headers.Location = BuildSessionLocation(outcome.SessionConnectionId!.Value);
                    Response.StatusCode = StatusCodes.Status302Found;
                    return new EmptyResult();

                case RelayOutcomeKind.RangeNotSatisfiable:
                    Response.Headers.CacheControl = "no-store";
                    Response.Headers.ContentRange = outcome.ContentRange;
                    Response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
                    return new EmptyResult();

                case RelayOutcomeKind.Stream:
                    return await RelaySessionAsync(outcome.Session!, cancellationToken);

                default:
                    Response.Headers.CacheControl = "no-store";
                    return ApiResults.NotFound(NotFoundCode, NotFoundMessage);
            }
        }

        private (string Address, Guid? SubscriptionId) ResolveGuardContext(PublicApiGuardDecision? decision)
        {
            var address = decision?.ClientAddress;

            if (string.IsNullOrWhiteSpace(address))
            {
                address = HttpContext.Connection.RemoteIpAddress?.ToString();
            }

            if (string.IsNullOrWhiteSpace(address))
            {
                address = "unknown";
            }

            return (address, decision?.SubscriptionId);
        }

        private string BuildSessionLocation(Guid connectionId)
        {
            var path = Request.Path.Value ?? string.Empty;
            var query = Request.QueryString.Value ?? string.Empty;
            var pairs = query
                .TrimStart('?')
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Where(pair =>
                {
                    var index = pair.IndexOf('=');
                    var key = index < 0 ? pair : pair[..index];

                    return !string.Equals(
                        Uri.UnescapeDataString(key),
                        "session",
                        StringComparison.OrdinalIgnoreCase);
                })
                .ToList();

            if (pairs.Count == 0)
            {
                return $"{path}?session={connectionId:D}";
            }

            return $"{path}?{string.Join("&", pairs)}&session={connectionId:D}";
        }

        private async Task<IActionResult> RelaySessionAsync(
            RelaySession session,
            CancellationToken requestToken)
        {
            Response.Headers.CacheControl = "no-store";
            Response.StatusCode = session.StatusCode;

            if (!string.IsNullOrEmpty(session.ContentType))
            {
                Response.ContentType = session.ContentType;
            }

            if (session.ContentLength is { } length)
            {
                Response.ContentLength = length;
            }

            if (!string.IsNullOrEmpty(session.ContentRange))
            {
                Response.Headers.ContentRange = session.ContentRange;
            }

            if (session.AcceptRanges)
            {
                Response.Headers.AcceptRanges = "bytes";
            }

            try
            {
                await CopyAsync(session, requestToken);
            }
            catch (OperationCanceledException) when (
                session.AbortToken.IsCancellationRequested
                || requestToken.IsCancellationRequested)
            {
                // Client disconnect or reset-all cancelled the relay; the finally disposes the
                // session, which ends the connection row through the independent cleanup path.
            }
            catch (Exception exception)
            {
                // Mid-stream upstream failure after headers started: no failover and no second
                // status. The structured log carries the error type only, never a source URL.
                _logger.LogWarning(
                    "A relay stream ended mid-response after headers were sent ({ErrorType}).",
                    exception.GetType().Name);
            }
            finally
            {
                await session.DisposeAsync();
            }

            return new EmptyResult();
        }

        private async Task CopyAsync(RelaySession session, CancellationToken requestToken)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(RelayLimits.CopyBufferSize);

            try
            {
                var remaining = session.ContentLength;

                while (remaining is null or > 0)
                {
                    var wanted = remaining is { } left
                        ? (int)Math.Min(left, buffer.Length)
                        : buffer.Length;
                    var read = await session.Body.ReadAsync(
                        buffer.AsMemory(0, wanted),
                        session.AbortToken);

                    if (read == 0)
                    {
                        break;
                    }

                    await Response.Body.WriteAsync(
                        buffer.AsMemory(0, read),
                        session.AbortToken);

                    if (remaining is { } current)
                    {
                        remaining = current - read;
                    }
                }

                _ = requestToken;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private async Task RecordFailureAsync(
            string address,
            string? access,
            ApiRequestFailureReason reason,
            CancellationToken cancellationToken)
        {
            await _recorder.RecordAsync(
                new RecordApiRequestFailure
                {
                    Ip = address,
                    SubscriptionData = access,
                    Reason = reason,
                    Description = RelayLimits.FailureDescription
                },
                cancellationToken);
        }
    }
}
