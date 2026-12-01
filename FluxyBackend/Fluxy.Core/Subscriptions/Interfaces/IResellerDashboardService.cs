using Fluxy.Core.Subscriptions.ReadModels;

namespace Fluxy.Core.Subscriptions.Interfaces
{
    /// <summary>
    /// Builds the reseller dashboard: the balance, the live and issued figures, and the two short
    /// lists beneath them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A service rather than a method on <c>ISubscriptionService</c>: the answer is about the
    /// reseller's account as a whole - its balance, its log and its subscriptions together - and
    /// no single-resource service owns that question.
    /// </para>
    /// <para>
    /// The interface says nothing about HTTP, codes or cookies: which outcome becomes a 200 is the
    /// transport layer's business.
    /// </para>
    /// </remarks>
    public interface IResellerDashboardService
    {
        /// <summary>
        /// Reads the dashboard of one reseller, or null when the account is missing or not active.
        /// </summary>
        /// <param name="resellerId">Identifier of the reseller's account.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// The snapshot, or <c>null</c> when the account does not exist or is not in the registered
        /// state. The transport answers that null as <c>account_not_active</c>.
        /// </returns>
        Task<ResellerDashboardSnapshot?> GetAsync(
            Guid resellerId,
            CancellationToken cancellationToken = default);
    }
}
