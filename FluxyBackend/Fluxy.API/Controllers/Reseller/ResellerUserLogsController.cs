using Fluxy.API.Contracts.Common;
using Fluxy.API.Contracts.ResellerLogs;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Users.Interfaces;
using Fluxy.Core.Users.ReadModels;
using Fluxy.Core.Users.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Reseller
{
    /// <summary>
    /// The caller's own audit history: every attempt to sign in, change an account or sign out
    /// that the reseller behind the presented token performed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One read, and it is a reading of the caller's own events.</b> The collection is the user
    /// log scoped to one account, so <c>GET /reseller/user-logs</c> answers a page of the rows
    /// written about that account and no other account's - not its clients' events, and not
    /// another reseller's. The admin surface reads the same table with <c>userIds</c> as a filter;
    /// here the filter is the subject and there is nothing else to widen.
    /// </para>
    /// <para>
    /// <b>The gate is the role, with no permission requirement.</b> <see cref="AuthenticationExtensions.ResellerPolicy"/>
    /// admits a reseller and nothing else. A permission requirement is deliberately absent: the
    /// base <c>Reseller</c> group holds no permission at all (<c>UserPermissionCatalog</c> assigns
    /// every member to <c>Admin</c>), so a policy stacking a permission on the role would deny
    /// every reseller the history they own - an endpoint that cannot be reached by its only
    /// legitimate caller. The role is the whole grant here.
    /// </para>
    /// <para>
    /// <b>The subject comes from the token and nowhere else.</b> The route takes no identifier and
    /// the query accepts none: <c>userIds</c>, <c>groupIds</c>, <c>ip</c>, <c>country</c> and
    /// <c>isp</c> are not parameters of this action, so a request that sends one is ignored rather
    /// than obeyed. <c>recordTypes</c> is a type filter and stays. The claim is read with
    /// <c>User.UserId()</c>, and a token without a subject is answered as <c>auth_required</c>
    /// rather than as a guess about the account.
    /// </para>
    /// <para>
    /// <b>There is no write route, and that absence is the fence.</b> A row is written by the flow
    /// that performed the action it records, through the single fail-open write path; the
    /// collection therefore declares <c>GET</c> only, and every other method answers
    /// <c>405 method_not_allowed</c> through the shared status-page envelope.
    /// </para>
    /// <para>
    /// <b>Only two columns are sortable, and both are columns of <c>user_logs</c>.</b> The login
    /// name the admin surface resolves is not part of this answer, and an order built on a joined
    /// column would order a page the server had already cut. Sorting is limited to
    /// <c>createdAt</c> and <c>recordType</c> for that reason.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("reseller/user-logs")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerUserLogsController : ApiControllerBase
    {
        private readonly IUserLogService _userLogs;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerUserLogsController"/> class.
        /// </summary>
        /// <param name="userLogs">Service that reads the audit log.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ResellerUserLogsController(
            IUserLogService userLogs,
            IAntiforgery antiforgery,
            ILogger<ResellerUserLogsController> logger)
            : base(antiforgery, logger)
        {
            _userLogs = userLogs;
        }

        /// <summary>
        /// Reports one page of the caller's own audit history, filtered and ordered the way the
        /// query asked.
        /// </summary>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many entries one page holds.</param>
        /// <param name="search">Substring of the description, or null.</param>
        /// <param name="dateFrom">Earliest creation instant to keep, inclusive, or null.</param>
        /// <param name="dateTo">Latest creation instant to keep, inclusive, or null.</param>
        /// <param name="sortBy">Column to order by; <c>createdAt</c> when absent.</param>
        /// <param name="sortOrder">Direction; <c>desc</c> when absent.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 with one page, 400 naming the parameters that were broken, 401 through the shared
        /// result handler for a token with no subject, and the role policy's own 403/401 before
        /// any of that.
        /// </returns>
        /// <remarks>
        /// <para>
        /// <b>Every parameter is parsed as plain text, case-insensitively.</b> Enum binding takes a
        /// member name spelled in full, so <c>sortOrder=desc</c> would be refused while
        /// <c>sortOrder=Descending</c> was accepted. The mapping lives in <see cref="UserLogQuery"/>,
        /// in Core, so every rule about a value that names nothing is testable without a running
        /// host; this action keeps the HTTP half. <c>recordTypes</c> is the one repeated filter
        /// this screen offers and arrives through <see cref="HttpRequest.Query"/> because model
        /// binding cannot bind a repeated query parameter to a list while keeping each element's
        /// own refusal - one bad element has to name the parameter it arrived under.
        /// </para>
        /// <para>
        /// <b><see cref="UserLogQuery.TryParse"/> already enforces the shared page bounds.</b> It
        /// judges <c>page</c>, <c>pageSize</c> and <c>search</c> under the same limits and with the
        /// same sentences every list uses, so this action merges its one map rather than asking
        /// the shared helper a second time for a duplicate answer.
        /// </para>
        /// <para>
        /// <b>Both date bounds are independent and inclusive.</b> A later <c>dateFrom</c> than
        /// <c>dateTo</c> is a valid query describing an empty result: 200 with an empty page and a
        /// total of zero. A bound that is present but not an ISO 8601 instant is refused under its
        /// own parameter.
        /// </para>
        /// <para>
        /// <c>total</c> is counted under the same predicate as the page - the subject included -
        /// so a filtered list's pages sum to its <c>total</c> and every page reports the same one.
        /// </para>
        /// </remarks>
        [HttpGet]
        [ProducesResponseType<ResellerUserLogPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> GetUserLogs(
            [FromQuery] int? page = null,
            [FromQuery] int? pageSize = null,
            [FromQuery] string? search = null,
            [FromQuery] string? dateFrom = null,
            [FromQuery] string? dateTo = null,
            [FromQuery] string? sortBy = "createdAt",
            [FromQuery] string? sortOrder = "desc",
            CancellationToken cancellationToken = default)
        {
            NoStore();

            // The subject is checked before the query is judged: a token without one is not a
            // request with a bad page size, it is a session this application would not have
            // minted, and it is refused as such whatever else the query carried.
            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            // The account, group and network filters are never read from the query: the subject
            // below is the only scope this endpoint has, so the parser is asked to resolve the
            // record-type filter, the date bounds and the order alone.
            var query = UserLogQuery.TryParse(
                page,
                pageSize,
                search,
                userIds: null,
                groupIds: null,
                recordTypes: QueryValues("recordTypes"),
                ip: null,
                country: null,
                isp: null,
                dateFrom,
                dateTo,
                sortBy,
                sortOrder,
                out var errors);

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            var log = await _userLogs.GetPageAsync(
                query!.Page,
                query.PageSize,
                query.Search,
                userIds: [subject],
                groupIds: null,
                query.RecordTypes,
                ip: null,
                countryCode: null,
                isp: null,
                query.DateFrom,
                query.DateTo,
                query.SortBy,
                query.SortOrder,
                cancellationToken);

            return Ok(new ResellerUserLogPageResponse
            {
                Items = log.Items.Select(ToResponse).ToList(),
                Total = log.Total,
                Page = log.Page,
                PageSize = log.PageSize
            });
        }

        /// <summary>
        /// Reads one repeated query parameter as the list of values the caller sent.
        /// </summary>
        /// <returns>The values sent, or null when the parameter was absent.</returns>
        private IReadOnlyList<string>? QueryValues(string name)
        {
            var values = Request.Query[name];

            return values.Count == 0
                ? null
                : values.Where(value => value is not null).Select(value => value!).ToArray();
        }

        private static ResellerUserLogItemResponse ToResponse(UserLogListItem item) => new()
        {
            Id = item.Id.ToString(),
            RecordType = UserLogRecordTypes.WireName(item.RecordType),
            IsSuccess = item.IsSuccess,
            Description = item.Description,
            Ip = item.Ip,
            Isp = item.Isp,
            CountryCode = item.CountryCode,
            CreatedAt = item.CreatedAt
        };
    }
}
