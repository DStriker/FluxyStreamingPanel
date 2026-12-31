using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streaming.Models;

namespace Fluxy.Core.Streaming.Interfaces
{
    /// <summary>
    /// Opens and completes the live connection log rows the relay writes.
    /// </summary>
    public interface IRelayConnectionService
    {
        /// <summary>
        /// Atomically checks the subscription's effective ceiling, inserts the live connection row
        /// and registers the in-process relay token before the transaction commits.
        /// </summary>
        /// <param name="request">Connection row facts and the already-derived effective ceiling.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<RelayConnectionAttempt> TryOpenAsync(
            RelayConnectionRequest request,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Unregisters the relay and stamps the connection row ended idempotently, using an
        /// independent cleanup token so a client abort still closes the row.
        /// </summary>
        /// <param name="connectionId">Connection row identifier.</param>
        /// <param name="cancellationToken">Token to cancel the caller's wait; cleanup ignores it.</param>
        Task CompleteAsync(
            Guid connectionId,
            CancellationToken cancellationToken = default);
    }
}
