using Fluxy.API.Contracts.Common;
using Fluxy.API.Contracts.ResellerSubscriptions;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Reseller
{
    /// <summary>
    /// The streaming connections made under the caller's own subscriptions, across both media.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The gate is the role, with no permission requirement</b>, the same as every other
    /// <c>reseller/*</c> controller. The admin log reads <c>viewSubscriptions</c>; here the grant is
    /// the role, and the service narrows the read to the caller's own rows.
    /// </para>
    /// <para>
    /// <b>The subject is the token and it is forced into the read.</b> The existing paged read
    /// gains a <c>resellerId</c> predicate translated into <c>subscriptions.reseller_id</c> - the
    /// join the dashboard's count already uses - so the page and its <c>total</c> describe only
    /// connections under this reseller's subscriptions. A <c>resellerId</c> in the query is not a
    /// parameter and is ignored.
    /// </para>
    /// <para>
    /// <b>Read-only by route absence.</b> This controller declares <c>GET</c> only; <c>DELETE</c>
    /// and every other method answer <c>405 method_not_allowed</c> through the shared status-page
    /// envelope. The reseller has no clear and no capture: a row is written by the relaying
    /// process, never by this surface.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("reseller/connection-logs")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerConnectionLogsController : ApiControllerBase
    {
        private readonly IConnectionLogService _logs;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerConnectionLogsController"/> class.
        /// </summary>
        /// <param name="logs">Service that reads the log.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ResellerConnectionLogsController(
            IConnectionLogService logs,
            IAntiforgery antiforgery,
            ILogger<ResellerConnectionLogsController> logger)
            : base(antiforgery, logger)
        {
            _logs = logs;
        }

        /// <summary>
        /// Reports one page of the caller's connections, filtered and ordered the way the query
        /// asked.
        /// </summary>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many connections one page holds.</param>
        /// <param name="search">Substring of the address, user agent or provider, or null.</param>
        /// <param name="kind">Medium to keep - <c>video</c> when absent.</param>
        /// <param name="state">Whether to keep only live sessions - <c>all</c> when absent.</param>
        /// <param name="subscriptionId">Subscription to keep, as a uuid, or null.</param>
        /// <param name="ownerId">Owner of the subscription to keep, as a uuid, or null.</param>
        /// <param name="streamId">Opaque stream identifier to keep, as a uuid, or null.</param>
        /// <param name="serverId">Server identifier to keep, as a uuid, or null.</param>
        /// <param name="ip">Address to keep, compared exactly, or null.</param>
        /// <param name="country">Country to keep, any case, or null.</param>
        /// <param name="isp">Provider to keep, compared exactly, or null.</param>
        /// <param name="userAgent">User agent to keep, compared exactly, or null.</param>
        /// <param name="startedFrom">Earliest start instant to keep, inclusive, or null.</param>
        /// <param name="startedTo">Latest start instant to keep, inclusive, or null.</param>
        /// <param name="sortBy">Column to order by; <c>startedAt</c> when absent.</param>
        /// <param name="sortOrder">Direction; <c>desc</c> when absent.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>200 with one page, or 400 naming the parameters that were broken.</returns>
        [HttpGet]
        [ProducesResponseType<ResellerConnectionLogPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetConnectionLogs(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = ConnectionLogListLimits.DefaultPageSize,
            [FromQuery] string? search = null,
            [FromQuery] string? kind = null,
            [FromQuery] string? state = null,
            [FromQuery] string? subscriptionId = null,
            [FromQuery] string? ownerId = null,
            [FromQuery] string? streamId = null,
            [FromQuery] string? serverId = null,
            [FromQuery] string? ip = null,
            [FromQuery] string? country = null,
            [FromQuery] string? isp = null,
            [FromQuery] string? userAgent = null,
            [FromQuery] string? startedFrom = null,
            [FromQuery] string? startedTo = null,
            [FromQuery] string? sortBy = "startedAt",
            [FromQuery] string? sortOrder = "desc",
            CancellationToken cancellationToken = default)
        {
            NoStore();

            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            ListQueryErrors.Merge(
                errors,
                ListQueryErrors.Common(
                    page,
                    pageSize,
                    search,
                    ConnectionLogListLimits.MaxPageSize,
                    ConnectionLogListLimits.MaxSearchLength));

            var query = ConnectionLogTextParser.ParseQuery(
                kind,
                state,
                subscriptionId,
                ownerId,
                streamId,
                serverId,
                ip,
                country,
                isp,
                userAgent,
                startedFrom,
                startedTo,
                sortBy,
                sortOrder,
                out var queryErrors);

            ListQueryErrors.Merge(errors, queryErrors);

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            var log = await _logs.GetPageAsync(
                page,
                pageSize,
                search,
                query!.StreamKind,
                query.LiveOnly,
                query.SubscriptionId,
                query.OwnerId,
                query.StreamId,
                query.ServerId,
                query.Ip,
                query.CountryCode,
                query.Isp,
                query.UserAgent,
                query.StartedFrom,
                query.StartedTo,
                query.SortBy,
                query.SortOrder,
                cancellationToken,
                resellerId: subject);

            return Ok(new ResellerConnectionLogPageResponse
            {
                Items = log.Items.Select(ToResponse).ToList(),
                Total = log.Total,
                Page = log.Page,
                PageSize = log.PageSize
            });
        }

        /// <summary>Answers <c>405</c> to every method this resource does not own.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        /// <remarks>
        /// The fence is the absence of a handler: there is no clear and no capture on this surface,
        /// so a <c>DELETE</c> or any other method is answered through the shared envelope and no
        /// row is removed.
        /// </remarks>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod(CancellationToken cancellationToken)
        {
            _ = cancellationToken;
            return MethodNotAllowed();
        }

        /// <summary>Answers <c>405</c> to every per-row method this resource does not own.</summary>
        /// <param name="id">Identifier in the path; deliberately never read.</param>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectRowMethod([FromRoute] string id)
        {
            _ = id;
            return MethodNotAllowed();
        }

        private static IActionResult MethodNotAllowed()
            => new ObjectResult(new MessageResponse
            {
                Code = "method_not_allowed",
                Message = "The method is not allowed for this resource."
            })
            { StatusCode = StatusCodes.Status405MethodNotAllowed };

        private static ResellerConnectionLogItemResponse ToResponse(ConnectionLogListItem item) => new()
        {
            Id = item.Id.ToString(),
            SubscriptionId = item.SubscriptionId.ToString(),
            OwnerId = item.OwnerId.ToString(),
            Username = item.Username,
            StreamKind = ConnectionLogTextParser.NameOf(item.StreamKind),
            StreamId = item.StreamId.ToString(),
            StreamTitle = item.StreamTitle,
            ServerId = item.ServerId?.ToString(),
            ServerName = item.ServerName,
            Ip = item.Ip,
            UserAgent = item.UserAgent,
            CountryCode = item.CountryCode,
            Isp = item.Isp,
            StartedAt = item.StartedAt,
            EndedAt = item.EndedAt,
            BroadcastPid = item.BroadcastPid
        };
    }
}
