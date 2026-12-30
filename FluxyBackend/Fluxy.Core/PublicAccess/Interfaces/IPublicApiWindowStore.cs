using Fluxy.Core.PublicAccess.Outcomes;

namespace Fluxy.Core.PublicAccess.Interfaces
{
    /// <summary>
    /// The persistence mechanism of the public-API sliding throttle window.
    /// </summary>
    public interface IPublicApiWindowStore
    {
        /// <summary>
        /// Atomically purges entries older than sixty seconds, conditionally counts this request
        /// and reports whether the limit was exceeded (clearing the window when it was).
        /// </summary>
        /// <param name="clientAddress">Resolved client address the window is keyed by.</param>
        /// <param name="openWindow">Whether this request may open a new suspicious window.</param>
        /// <param name="limit">Non-zero requests per-minute limit.</param>
        /// <param name="now">Current instant from the injected clock.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PublicApiWindowResult> ObserveAsync(
            string clientAddress,
            bool openWindow,
            int limit,
            DateTimeOffset now,
            CancellationToken cancellationToken = default);
    }
}
