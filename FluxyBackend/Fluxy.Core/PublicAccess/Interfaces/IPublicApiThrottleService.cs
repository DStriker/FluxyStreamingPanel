using Fluxy.Core.PublicAccess.Enums;

namespace Fluxy.Core.PublicAccess.Interfaces
{
    /// <summary>
    /// Applies the settings-driven flood limit and whitelist to one public-API request.
    /// </summary>
    public interface IPublicApiThrottleService
    {
        /// <summary>
        /// Observes the request against the sliding sixty-second window for the client address.
        /// </summary>
        /// <param name="clientAddress">Resolved client address.</param>
        /// <param name="openWindow">
        /// True only for an invalid/incomplete request, which starts a suspicious window.
        /// </param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<PublicApiThrottleAction> ObserveAsync(
            string clientAddress,
            bool openWindow,
            CancellationToken cancellationToken = default);
    }
}
