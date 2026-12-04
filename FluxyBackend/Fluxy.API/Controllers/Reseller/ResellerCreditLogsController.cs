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
    /// The caller's own credit history: the ledger lines that moved the balance of the reseller
    /// behind the presented token.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One read, and it is a reading of the caller's own list.</b> The collection is the credit
    /// ledger scoped to one account, so <c>GET /reseller/credit-logs</c> answers a page of that
    /// account's rows and no other account's. The admin surface reads the same table with
    /// <c>resellerId</c> as a filter; here the filter is the subject and there is nothing else to
    /// narrow.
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
    /// the query accepts none: <c>resellerId</c> is not a parameter of this action, so a request
    /// that sends one is ignored rather than obeyed. The claim is read with <c>User.UserId()</c>,
    /// and a token without a subject is answered as <c>auth_required</c> rather than as a guess
    /// about the account.
    /// </para>
    /// <para>
    /// <b>There is no write route, and that absence is the fence.</b> The ledger is written by the
    /// admin account flows, in the same save as the balance they describe; a reseller spending
    /// credit has no write path in this pass. The collection therefore declares <c>GET</c> only,
    /// and every other method answers <c>405 method_not_allowed</c> through the shared status-page
    /// envelope.
    /// </para>
    /// <para>
    /// <b>Only two columns are sortable, and both are columns of <c>credit_logs</c>.</b> The
    /// reseller's username is not part of this answer, and an order built on a joined column
    /// would order a page the server had already cut. Sorting is limited to <c>createdAt</c> and
    /// <c>amount</c> for that reason.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("reseller/credit-logs")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerCreditLogsController : ApiControllerBase
    {
        private readonly ICreditLogService _creditLogs;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerCreditLogsController"/> class.
        /// </summary>
        /// <param name="creditLogs">Service that reads the ledger.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ResellerCreditLogsController(
            ICreditLogService creditLogs,
            IAntiforgery antiforgery,
            ILogger<ResellerCreditLogsController> logger)
            : base(antiforgery, logger)
        {
            _creditLogs = creditLogs;
        }

        /// <summary>
        /// Reports one page of the caller's own credit history, filtered and ordered the way the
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
        /// <c>sortOrder=Descending</c> was accepted. The mapping lives in <see cref="CreditLogQuery"/>,
        /// in Core, so every rule about a value that names nothing is testable without a running
        /// host; this action keeps the HTTP half - the shared page bounds, the status code and the
        /// error body.
        /// </para>
        /// <para>
        /// <b>The two date bounds are independent and inclusive.</b> <c>dateFrom</c> keeps rows
        /// written at or after the instant, <c>dateTo</c> keeps rows written at or before it, and
        /// either may be absent. Both are inclusive because the picker names whole days. A blank
        /// value is "no bound" and an unparseable one is refused under its own parameter - never
        /// read as "no bound", which would widen the list silently.
        /// </para>
        /// <para>
        /// <c>total</c> is counted under the same predicate as the page - the subject included -
        /// so a filtered list's pages sum to its <c>total</c> and every page reports the same one.
        /// </para>
        /// </remarks>
        [HttpGet]
        [ProducesResponseType<ResellerCreditLogPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> GetCreditLogs(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = CreditLogListLimits.DefaultPageSize,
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

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            ListQueryErrors.Merge(
                errors,
                ListQueryErrors.Common(
                    page,
                    pageSize,
                    search,
                    CreditLogListLimits.MaxPageSize,
                    CreditLogListLimits.MaxSearchLength));

            // The reseller id is never read from the query: the subject below is the only scope
            // this endpoint has, so the parser is asked to resolve the date bounds and the order
            // alone.
            var query = CreditLogQuery.TryParse(
                null,
                dateFrom,
                dateTo,
                sortBy,
                sortOrder,
                out var queryErrors);

            ListQueryErrors.Merge(errors, queryErrors);

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            var log = await _creditLogs.GetPageAsync(
                page,
                pageSize,
                search,
                resellerId: subject,
                query!.DateFrom,
                query.DateTo,
                query.SortBy,
                query.SortOrder,
                cancellationToken);

            return Ok(new ResellerCreditLogPageResponse
            {
                Items = log.Items.Select(ToResponse).ToList(),
                Total = log.Total,
                Page = log.Page,
                PageSize = log.PageSize
            });
        }

        private static ResellerCreditLogItemResponse ToResponse(CreditLogListItem item) => new()
        {
            Id = item.Id.ToString(),
            Amount = item.Amount,
            Description = item.Description,
            CreatedAt = item.CreatedAt
        };
    }
}
