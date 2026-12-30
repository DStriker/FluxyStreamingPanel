namespace Fluxy.Core.PublicAccess.Interfaces
{
    /// <summary>
    /// Ensures the automatic twenty-four-hour IP ban for a client address.
    /// </summary>
    public interface IPublicApiBanService
    {
        /// <summary>
        /// Creates or refreshes the temporary IP ban row for the address, then reconciles the host
        /// firewall. An active manual or automatic entry is preserved; an expired automatic entry
        /// is refreshed to now plus twenty-four hours.
        /// </summary>
        /// <param name="clientAddress">Resolved client address to ban.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task EnsureBanAsync(
            string clientAddress,
            CancellationToken cancellationToken = default);
    }
}
