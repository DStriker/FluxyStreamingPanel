using Fluxy.Core.Portal.Models;
using Fluxy.Core.Portal.Outcomes;

namespace Fluxy.Core.Portal.Interfaces
{
    /// <summary>
    /// Handles one Stalker portal request end to end: token state, policy, STB lock and the action
    /// response.
    /// </summary>
    public interface IPortalService
    {
        /// <summary>Handles one assembled portal request.</summary>
        /// <param name="request">Request facts assembled by the endpoint.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PortalResponse> HandleAsync(
            PortalRequest request,
            CancellationToken cancellationToken = default);
    }
}
