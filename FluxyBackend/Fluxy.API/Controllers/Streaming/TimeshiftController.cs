using System.Buffers;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Middleware;
using Fluxy.Core.Archive.Interfaces;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Archive.Utils;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Outcomes;
using Fluxy.Core.Requests.Commands;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Requests.Interfaces;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streaming.Utils;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Streaming
{
    /// <summary>
    /// The public timeshift archive endpoint:
    /// <c>GET /timeshift/{access}/{streamId}/{durationMinutes}/{startDate}</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Anonymous, GET-only, behind the shared guard.</b> The action carries
    /// <see cref="PublicApiEndpointAttribute"/> with access kind
    /// <see cref="PublicApiAccessKind.PlaylistIdOrMac"/> and the neutral code
    /// <c>timeshift_not_found</c>. The guard answers every access, status, flag, blacklist,
    /// user-agent and throttle refusal with the endpoint's neutral 404 and no-store.
    /// </para>
    /// <para>
    /// <b>Every endpoint refusal is the same neutral 404 and no-store.</b> Malformed parameters,
    /// missing MPEG-TS capability, future/uncovered windows, gaps and unreadable manifests all
    /// record one best-effort failure row using the guard's resolved address and the route
    /// <c>access</c> value (never a play token) and answer the neutral envelope. A valid
    /// unsatisfiable single Range answers 416 with <c>Content-Range: bytes */total</c>, no body,
    /// no failure row and no connection row. Valid answers stream server-side Range bytes as
    /// <c>video/mp2t</c>, never 302 and never with <c>Content-Disposition</c>.
    /// </para>
    /// </remarks>
    [ApiController]
    public sealed class TimeshiftController : ControllerBase
    {
        /// <summary>The refusal code every inadmissible timeshift request answers with.</summary>
        public const string NotFoundCode = "timeshift_not_found";

        /// <summary>The refusal sentence every inadmissible timeshift request answers with.</summary>
        public const string NotFoundMessage = "There is no playable archive for this request.";

        private readonly ITimeshiftService _timeshift;
        private readonly IApiRequestFailureRecorder _recorder;
        private readonly ILogger<TimeshiftController> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="TimeshiftController"/> class.
        /// </summary>
        /// <param name="timeshift">Service that validates and opens the archive response.</param>
        /// <param name="recorder">Best-effort failure journal recorder.</param>
        /// <param name="logger">Logger mid-stream failures are reported to.</param>
        public TimeshiftController(
            ITimeshiftService timeshift,
            IApiRequestFailureRecorder recorder,
            ILogger<TimeshiftController> logger)
        {
            _timeshift = timeshift;
            _recorder = recorder;
            _logger = logger;
        }

        /// <summary>Serves a covered archive window of one permanent stream.</summary>
        /// <param name="access">Route access value (playlist id or MAC).</param>
        /// <param name="streamId">Video stream identifier.</param>
        /// <param name="durationMinutes">Strict decimal duration in minutes, 1..10080.</param>
        /// <param name="startDate">Strict offset-aware ISO-8601 window start.</param>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        [HttpGet("timeshift/{access}/{streamId}/{durationMinutes}/{startDate}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistIdOrMac, NotFoundCode, NotFoundMessage)]
        public async Task<IActionResult> GetTimeshift(
            [FromRoute] string access,
            [FromRoute] string streamId,
            [FromRoute] string durationMinutes,
            [FromRoute] string startDate,
            CancellationToken cancellationToken)
        {
            var decision = PublicApiGuardItems.DecisionOf(HttpContext);
            var (address, subscriptionId) = ResolveGuardContext(decision);

            if (subscriptionId is not { } resolved)
            {
                Response.Headers.CacheControl = "no-store";
                return ApiResults.NotFound(NotFoundCode, NotFoundMessage);
            }

            var rawRange = Request.Headers.Range.ToString();
            RelayOutcome outcome;

            try
            {
                outcome = await _timeshift.OpenAsync(
                    new TimeshiftRequest
                    {
                        SubscriptionId = resolved,
                        TargetId = streamId ?? string.Empty,
                        DurationMinutes = durationMinutes ?? string.Empty,
                        StartDate = startDate ?? string.Empty,
                        RawRangeHeader = string.IsNullOrWhiteSpace(rawRange) ? null : rawRange,
                        ClientAddress = address,
                        UserAgent = Request.Headers["User-Agent"].FirstOrDefault()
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
                        await RecordFailureAsync(address, access, reason, cancellationToken);
                    }

                    Response.Headers.CacheControl = "no-store";
                    return ApiResults.NotFound(NotFoundCode, NotFoundMessage);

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
                // Client disconnect or reset-all cancelled the response; disposal ends the row.
            }
            catch (Exception exception)
            {
                // Mid-stream archive file failure after headers started: no second status and no
                // path leak. The structured log carries the error type only.
                _logger.LogWarning(
                    "An archive response ended mid-response after headers were sent ({ErrorType}).",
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
                    Description = TimeshiftLimits.FailureDescription
                },
                cancellationToken);
        }
    }
}
