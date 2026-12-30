namespace Fluxy.Core.PublicAccess.Interfaces
{
    /// <summary>
    /// Reconciles the host firewall's Fluxy-managed IP blocks with the active IP blacklist rows.
    /// </summary>
    public interface IPublicApiFirewallService
    {
        /// <summary>
        /// Drops expired automatic blacklist entries, reads the active IP entries, compares them
        /// with the managed host rules and adds missing/removes stale rules. A firewall failure is
        /// logged and metered without rolling back database state.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task ReconcileAsync(CancellationToken cancellationToken = default);
    }
}
