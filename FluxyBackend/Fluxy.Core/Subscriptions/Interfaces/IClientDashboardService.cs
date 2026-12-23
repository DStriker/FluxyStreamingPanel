using Fluxy.Core.Subscriptions.ReadModels;

namespace Fluxy.Core.Subscriptions.Interfaces
{
    /// <summary>
    /// Reads the snapshot the client dashboard draws.
    /// </summary>
    /// <remarks>
    /// The subject is always the caller's own account and the route takes no identifier; the
    /// service narrows every figure to the caller's subscriptions and connections.
    /// </remarks>
    public interface IClientDashboardService
    {
        /// <summary>
        /// Builds the dashboard snapshot for one account.
        /// </summary>
        /// <param name="subject">Account whose subscriptions and connections are read.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>The assembled snapshot.</returns>
        Task<ClientDashboardSnapshot> GetAsync(
            Guid subject,
            CancellationToken cancellationToken = default);
    }
}
