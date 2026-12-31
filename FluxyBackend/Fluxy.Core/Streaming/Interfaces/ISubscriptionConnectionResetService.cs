using Fluxy.Core.Streaming.Models;

using Fluxy.Core.Streaming.Outcomes;

namespace Fluxy.Core.Streaming.Interfaces
{
    /// <summary>
    /// Resets every active connection of one subscription, narrowing by ownership when the caller
    /// is a reseller or a client.
    /// </summary>
    public interface ISubscriptionConnectionResetService
    {
        /// <summary>
        /// Checks existence and ownership, locks the subscription row, cancels every in-process
        /// relay registration and stamps <c>ended_at</c> on all live rows of the subscription.
        /// </summary>
        /// <param name="subscriptionId">Subscription whose connections are reset.</param>
        /// <param name="resellerId">Reseller subject that must own the row, or null for admin.</param>
        /// <param name="ownerId">Client subject that must own the row, or null for admin/reseller.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<ConnectionResetOutcome> ResetAsync(
            Guid subscriptionId,
            Guid? resellerId = null,
            Guid? ownerId = null,
            CancellationToken cancellationToken = default);
    }
}
