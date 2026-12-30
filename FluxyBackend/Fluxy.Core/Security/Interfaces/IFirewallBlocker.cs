namespace Fluxy.Core.Security.Interfaces
{
    /// <summary>
    /// Applies and reads the Fluxy-managed host firewall IP blocks.
    /// </summary>
    /// <remarks>
    /// Only the Fluxy-managed scope is ever read or modified: the dedicated Linux
    /// <c>FLUXY_PUBLIC_BAN</c> chains and the Windows rules named with the
    /// <c>Fluxy Public Ban (</c> prefix. There is no production no-op implementation; tests
    /// replace this contract with an in-memory recording fake.
    /// </remarks>
    public interface IFirewallBlocker
    {
        /// <summary>
        /// Ensures the platform's Fluxy-managed scope exists before listing or diffing rules:
        /// Linux creates the <c>FLUXY_PUBLIC_BAN</c> chain and its <c>INPUT</c> jump for both
        /// families; Windows is a no-op because every managed rule is self-contained.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task EnsureManagedScopeAsync(CancellationToken cancellationToken = default);

        /// <summary>Adds an idempotent inbound block for one IP address.</summary>
        /// <param name="address">Valid IPv4 or IPv6 literal.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task AddAsync(string address, CancellationToken cancellationToken = default);

        /// <summary>Removes the managed inbound block for one IP address when it exists.</summary>
        /// <param name="address">Valid IPv4 or IPv6 literal.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task RemoveAsync(string address, CancellationToken cancellationToken = default);

        /// <summary>Lists the addresses currently blocked by Fluxy-managed host rules.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<string>> ListManagedAsync(CancellationToken cancellationToken = default);
    }
}
