using Fluxy.API.Contracts.ClientSubscriptions;
using Fluxy.API.Contracts.Common;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Client
{
    /// <summary>
    /// The streaming connections made under the caller's own subscriptions, for the requested
    /// medium.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The subject is forced into the read.</b> The existing owner filter is passed the
    /// token's subject server-side, so the page and its <c>total</c> describe only connections
    /// under subscriptions whose <c>user_id</c> is the caller - never a reseller scope.
    /// <c>ownerId</c>, <c>userId</c>, <c>resellerId</c>, <c>streamId</c> and <c>serverId</c> are
    /// not parameters and are ignored.
    /// </para>
    /// <para>
    /// <b>A foreign or missing subscription id is an empty page, not a 404.</b> The owner
    /// predicate and the subscription predicate are applied together, so an id belonging to
    /// somebody else matches nothing and answers <c>total: 0</c>.
    /// </para>
    /// <para>
    /// <b>No clear and no capture.</b> Only the collection GET is declared; every other method
    /// on the collection and every method - GET included - on a per-connection path answers
    /// <c>405 method_not_allowed</c> from fences that read nothing.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("client/connection-logs")]
    [Authorize(Policy = AuthenticationExtensions.ClientPolicy)]
    [Produces("application/json")]
    public sealed class ClientConnectionLogsController : ApiControllerBase
    {
        private readonly IConnectionLogService _logs;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientConnectionLogsController"/> class.
        /// </summary>
        /// <param name="logs">Service that reads the connection log.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ClientConnectionLogsController(
            IConnectionLogService logs,
            IAntiforgery antiforgery,
            ILogger<ClientConnectionLogsController> logger)
            : base(antiforgery, logger)
        {
            _logs = logs;
        }

        /// <summary>Reports one page of the caller's own connections.</summary>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many connections one page holds.</param>
        /// <param name="search">Substring of the address, user agent or provider, or null.</param>
        /// <param name="kind">Medium to keep - <c>video</c> when absent.</param>
        /// <param name="state">Whether to keep only live sessions - <c>all</c> when absent.</param>
        /// <param name="subscriptionId">Subscription to keep, as a uuid, or null.</param>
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
        [ProducesResponseType<ClientConnectionLogPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetConnectionLogs(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = ConnectionLogListLimits.DefaultPageSize,
            [FromQuery] string? search = null,
            [FromQuery] string? kind = null,
            [FromQuery] string? state = null,
            [FromQuery] string? subscriptionId = null,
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

            // The owner, stream and server parameters are server-side only here: pass null for
            // them so nothing in the query string can widen or redirect the read, then force the
            // subject as the owner below.
            var query = ConnectionLogTextParser.ParseQuery(
                kind,
                state,
                subscriptionId,
                ownerId: null,
                streamId: null,
                serverId: null,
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
                subject,
                streamId: null,
                serverId: null,
                query.Ip,
                query.CountryCode,
                query.Isp,
                query.UserAgent,
                query.StartedFrom,
                query.StartedTo,
                query.SortBy,
                query.SortOrder,
                cancellationToken,
                resellerId: null);

            return Ok(new ClientConnectionLogPageResponse
            {
                Items = log.Items.Select(ToItemResponse).ToList(),
                Total = log.Total,
                Page = log.Page,
                PageSize = log.PageSize
            });
        }

        /// <summary>Answers <c>405</c> to every collection method the resource does not own.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on a per-connection path, GET included.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectRowMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the kill path; there is no kill route.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id}/kill")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectKillMethod() => ApiResults.MethodNotAllowed();

        private static ClientConnectionLogItemResponse ToItemResponse(ConnectionLogListItem item) => new()
        {
            Id = item.Id.ToString(),
            SubscriptionId = item.SubscriptionId.ToString(),
            StreamKind = ConnectionLogTextParser.NameOf(item.StreamKind),
            StreamTitle = item.StreamTitle,
            ServerName = item.ServerName,
            Ip = item.Ip,
            UserAgent = item.UserAgent,
            CountryCode = item.CountryCode,
            Isp = item.Isp,
            StartedAt = item.StartedAt,
            EndedAt = item.EndedAt
        };
    }
}
