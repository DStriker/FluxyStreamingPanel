namespace Fluxy.API.Contracts.ClientDashboard
{
    /// <summary>
    /// One subscription in the client dashboard's expiry preview.
    /// </summary>
    /// <remarks>
    /// The exact allowlist is identity, plan name, expiry, state, active connections, ceiling
    /// and the services the row carries. Owner, issuer, locks, trial flag, cost, bouquet ids
    /// and every identifier beyond the subscription's own id are absent.
    /// </remarks>
    public sealed record ClientDashboardSubscriptionResponse
    {
        /// <summary>Identifier of the subscription, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Name of the attached tariff plan, or null.</summary>
        public string? TariffPlanName { get; init; }

        /// <summary>When it lapses, or null for "never expires".</summary>
        public DateTimeOffset? ExpireAt { get; init; }

        /// <summary>Computed state: <c>active</c> or <c>trial</c>.</summary>
        public required string Status { get; init; }

        /// <summary>How many connections are running right now.</summary>
        public required int ActiveConnectionCount { get; init; }

        /// <summary>Effective connection ceiling, or null for unlimited.</summary>
        public int? MaxConnections { get; init; }

        /// <summary>Only the services present on the row: playlist, mag, enigma2.</summary>
        public required IReadOnlyList<string> Services { get; init; }
    }
}
