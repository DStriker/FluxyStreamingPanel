using Fluxy.API.Contracts.ClientDashboard;
using Fluxy.API.Contracts.Common;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.ReadModels;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Client
{
    /// <summary>
    /// The client dashboard: the caller's own usable and total subscription figures, live
    /// connections, nearest expiry and the two short preview lists.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The gate is the client role alone, with no permission requirement.</b> The base
    /// <c>Client</c> group holds no permissions, so the role is the whole grant, exactly as on
    /// the reseller surfaces.
    /// </para>
    /// <para>
    /// <b>The subject comes from the token and nowhere else.</b> The route takes no identifier
    /// and the service narrows every figure to the caller's own subscriptions and connections.
    /// There is no server-side cache; the answer is assembled per request and marked no-store.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("client/dashboard")]
    [Authorize(Policy = AuthenticationExtensions.ClientPolicy)]
    [Produces("application/json")]
    public sealed class ClientDashboardController : ApiControllerBase
    {
        private readonly IClientDashboardService _service;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientDashboardController"/> class.
        /// </summary>
        /// <param name="service">Service that builds the snapshot.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ClientDashboardController(
            IClientDashboardService service,
            IAntiforgery antiforgery,
            ILogger<ClientDashboardController> logger)
            : base(antiforgery, logger)
        {
            _service = service;
        }

        /// <summary>Reads the dashboard of the client behind the presented token.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>200 with the snapshot, or 401 for a token with no subject.</returns>
        [HttpGet]
        [ProducesResponseType<ClientDashboardResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetDashboard(CancellationToken cancellationToken)
        {
            NoStore();

            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            var snapshot = await _service.GetAsync(subject, cancellationToken);

            return Ok(ToResponse(snapshot));
        }

        /// <summary>Answers <c>405</c> to every method this resource does not own.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod() => ApiResults.MethodNotAllowed();

        private static ClientDashboardResponse ToResponse(ClientDashboardSnapshot snapshot) => new()
        {
            GeneratedAt = snapshot.GeneratedAt,
            UsableSubscriptions = snapshot.UsableSubscriptions,
            ActiveConnections = snapshot.ActiveConnections,
            TotalSubscriptions = snapshot.TotalSubscriptions,
            NearestExpiryAt = snapshot.NearestExpiryAt,
            Subscriptions = snapshot.Subscriptions.Select(ToResponse).ToList(),
            RecentConnections = snapshot.RecentConnections.Select(ToResponse).ToList()
        };

        private static ClientDashboardSubscriptionResponse ToResponse(
            ClientDashboardSubscriptionItem item) => new()
        {
            Id = item.Id.ToString(),
            TariffPlanName = item.TariffPlanName,
            ExpireAt = item.ExpireAt,
            Status = SubscriptionTextParser.NameOf(item.Status),
            ActiveConnectionCount = item.ActiveConnectionCount,
            MaxConnections = item.MaxConnections,
            Services = item.Services.ToList()
        };

        private static ClientRecentConnectionResponse ToResponse(
            ClientRecentConnectionItem item) => new()
        {
            Id = item.Id.ToString(),
            SubscriptionId = item.SubscriptionId.ToString(),
            StreamKind = ConnectionLogTextParser.NameOf(item.StreamKind),
            StreamTitle = item.StreamTitle,
            StartedAt = item.StartedAt,
            EndedAt = item.EndedAt
        };
    }
}
