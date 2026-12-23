namespace Fluxy.API.Contracts.ClientDashboard
{
    /// <summary>
    /// The client dashboard: the caller's usable and total subscription figures, the live
    /// connection count, the nearest expiry and the two short preview lists.
    /// </summary>
    /// <remarks>
    /// Every list is always an array, never null, and no credits, owner, issuer, lock or
    /// identifier outside the caller's own rows travels here.
    /// </remarks>
    public sealed record ClientDashboardResponse
    {
        /// <summary>When the server assembled the snapshot.</summary>
        public required DateTimeOffset GeneratedAt { get; init; }

        /// <summary>How many of the caller's subscriptions are usable (active or trial).</summary>
        public required int UsableSubscriptions { get; init; }

        /// <summary>How many connections are running right now across both media.</summary>
        public required int ActiveConnections { get; init; }

        /// <summary>How many subscriptions the caller holds in total.</summary>
        public required int TotalSubscriptions { get; init; }

        /// <summary>Nearest expiry among usable subscriptions, or null when none has one.</summary>
        public DateTimeOffset? NearestExpiryAt { get; init; }

        /// <summary>The usable subscriptions that expire soonest, capped at eight.</summary>
        public required IReadOnlyList<ClientDashboardSubscriptionResponse> Subscriptions { get; init; }

        /// <summary>The caller's newest connections, across both media, capped at five.</summary>
        public required IReadOnlyList<ClientRecentConnectionResponse> RecentConnections { get; init; }
    }
}
