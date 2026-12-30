using Fluxy.Core.PublicAccess.Models;
using Fluxy.Core.PublicAccess.Outcomes;

namespace Fluxy.Core.PublicAccess.Interfaces
{
    /// <summary>
    /// Evaluates the shared public-API guard for one request in its fixed order.
    /// </summary>
    public interface IPublicApiGuard
    {
        /// <summary>
        /// Evaluates the request through blacklist, user-agent, subscription access and throttle
        /// stages, records the refusal when refused, and returns the decision.
        /// </summary>
        /// <param name="request">Facts the middleware assembled for the request.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PublicApiGuardDecision> EvaluateAsync(
            PublicApiGuardRequest request,
            CancellationToken cancellationToken = default);
    }
}
