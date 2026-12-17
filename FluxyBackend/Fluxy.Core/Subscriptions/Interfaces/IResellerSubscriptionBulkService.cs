using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Outcomes;

namespace Fluxy.Core.Subscriptions.Interfaces
{
    /// <summary>
    /// Applies one of the six reseller-settable operations to a set of the caller's own
    /// subscriptions, answering for each row and charging each prolong it pays for.
    /// </summary>
    /// <remarks>
    /// Its own contract for the reason <see cref="ISubscriptionBulkService"/> gives: a bulk
    /// request names a set a table assembled on screen and answers with an entry per row. The
    /// difference from the admin bulk service is the allowlist - four of the admin operations
    /// are refused by name before any row is read - and the per-row charge a prolong carries.
    /// </remarks>
    public interface IResellerSubscriptionBulkService
    {
        /// <summary>Runs one operation over the named subscriptions and reports each row.</summary>
        /// <param name="resellerId">Issuer the rows must belong to - the token's subject.</param>
        /// <param name="operation">Which operation, over which rows, and the server it names.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<BulkResellerSubscriptionOutcome> BulkAsync(
            Guid resellerId,
            ResellerBulkSubscriptionOperation operation,
            CancellationToken cancellationToken = default);
    }
}
