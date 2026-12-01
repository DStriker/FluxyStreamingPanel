using Fluxy.API.Contracts.Common;
using Fluxy.API.Contracts.ResellerDashboard;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Users.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Reseller
{
    /// <summary>
    /// The reseller dashboard: the account's balance, its live and issued figures, and the two
    /// short lists beneath them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One read, and it is a reading rather than a resource.</b> The body composes four
    /// aggregates - the connection log, the subscriptions, the account row and the user log - so
    /// there is no row to address and no collection to page; <c>GET /reseller/dashboard</c> names
    /// the screen's own reading and is the REST shape for "tell me everything this page shows",
    /// the same shape <c>GET /admin/dashboard</c> already answers.
    /// </para>
    /// <para>
    /// <b>The gate is the role, with no permission requirement.</b> <see cref="AuthenticationExtensions.ResellerPolicy"/>
    /// admits a reseller and nothing else. A permission requirement is deliberately absent: the
    /// base <c>Reseller</c> group holds no permission at all (<c>UserPermissionCatalog</c> assigns
    /// every member to <see cref="Fluxy.Core.Users.Enums.UserRole.Admin"/>), so a policy stacking
    /// a permission on the role would deny every reseller the screen they own - an endpoint that
    /// cannot be reached by its only legitimate caller. The role is the whole grant here, and the
    /// service narrows the read to the caller's own subscriptions.
    /// </para>
    /// <para>
    /// <b>The subject comes from the token and nowhere else.</b> The route takes no identifier:
    /// the dashboard is always "my dashboard", and an endpoint that accepted a reseller id would
    /// be an oracle for another reseller's balance, connections and subscription list. The claim
    /// is read with <c>User.UserId()</c>, and a token without a subject is answered as
    /// <c>auth_required</c> rather than as a guess about the account.
    /// </para>
    /// <para>
    /// <b>There is no server-side cache.</b> The admin dashboard's redis snapshot lives under one
    /// global key (<c>fluxy:dashboard:v1</c>); that key cannot carry a per-reseller reading
    /// without either a key per account - an unbounded key space with no expiry budget - or one
    /// shared value that would hand one reseller another's numbers. The four reads behind this
    /// answer are indexed lookups on one account, so the snapshot is assembled per request and the
    /// answer carries <c>Cache-Control: no-store</c> like every other private read.
    /// </para>
    /// <para>
    /// <b><c>/reseller/...</c> is a new top-level prefix, chosen on purpose.</b> The dashboard is
    /// not part of the account's own profile surface under <c>/auth</c>: it is a reseller area of
    /// its own, and putting it beside <c>admin/dashboard</c> keeps one rule for "a controller
    /// lives in the area its route starts with". A frontend reaches it through the same dev proxy
    /// it already uses; the prefix is a route decision, not a new service.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("reseller/dashboard")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerDashboardController : ApiControllerBase
    {
        /// <summary>Sentence a missing or inactive account is refused with.</summary>
        private const string AccountNotActiveMessage = "This account is not active.";

        private readonly IResellerDashboardService _service;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerDashboardController"/> class.
        /// </summary>
        /// <param name="service">Service that builds the snapshot.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ResellerDashboardController(
            IResellerDashboardService service,
            IAntiforgery antiforgery,
            ILogger<ResellerDashboardController> logger)
            : base(antiforgery, logger)
        {
            _service = service;
        }

        /// <summary>
        /// Reads the dashboard of the reseller behind the presented token.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 with the snapshot, 401 through the shared result handler for a token with no
        /// subject, 403 for an account that is missing or no longer active, and the role
        /// policy's own 403/401 before any of that.
        /// </returns>
        [HttpGet]
        [ProducesResponseType<ResellerDashboardResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> GetDashboard(CancellationToken cancellationToken)
        {
            NoStore();

            if (User.UserId() is not { } resellerId)
            {
                return ApiResults.Anonymous();
            }

            var snapshot = await _service.GetAsync(resellerId, cancellationToken);

            if (snapshot is null)
            {
                return ApiResults.AccountNotActive(AccountNotActiveMessage);
            }

            return Ok(ToResponse(snapshot));
        }

        private static ResellerDashboardResponse ToResponse(ResellerDashboardSnapshot snapshot) => new()
        {
            GeneratedAt = snapshot.GeneratedAt,
            Credits = snapshot.Credits,
            ActiveConnections = snapshot.ActiveConnections,
            UsersWithActiveConnections = snapshot.UsersWithActiveConnections,
            ActiveSubscriptions = snapshot.ActiveSubscriptions,
            Activity = snapshot.Activity.Select(ToResponse).ToList(),
            Subscriptions = snapshot.Subscriptions.Select(ToResponse).ToList()
        };

        private static ResellerDashboardActivityResponse ToResponse(
            ResellerDashboardActivityItem item) => new()
        {
            Id = item.Id.ToString(),
            RecordType = UserLogRecordTypes.WireName(item.RecordType),
            IsSuccess = item.IsSuccess,
            Description = item.Description,
            CreatedAt = item.CreatedAt
        };

        private static ResellerDashboardSubscriptionResponse ToResponse(
            ResellerDashboardSubscriptionItem item) => new()
        {
            Id = item.Id.ToString(),
            OwnerUsername = item.OwnerUsername,
            ExpireAt = item.ExpireAt,
            Status = SubscriptionTextParser.NameOf(item.Status),
            ActiveConnectionCount = item.ActiveConnectionCount,
            MaxConnections = item.MaxConnections
        };
    }
}
