using Fluxy.Core.PublicAccess.Models;
using Fluxy.Core.PublicAccess.Outcomes;

namespace Fluxy.Core.PublicAccess.Interfaces
{
    /// <summary>
    /// Resolves a public subscription and evaluates its status and access restrictions.
    /// </summary>
    public interface IPublicApiAccessResolver
    {
        /// <summary>
        /// Resolves the endpoint's access credential, composes the subscription status and enforces
        /// the IP allowlist, user-agent allowlist and effective country/ISP locks.
        /// </summary>
        /// <param name="request">The request carrying the access credential and user agent.</param>
        /// <param name="clientAddress">Resolved client address after trusted-proxy handling.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PublicApiAccessOutcome> ResolveAsync(
            PublicApiGuardRequest request,
            string clientAddress,
            CancellationToken cancellationToken = default);
    }
}
