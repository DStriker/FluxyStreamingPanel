namespace Fluxy.Core.Subscriptions.ReadModels
{
    /// <summary>
    /// The client dashboard snapshot: the caller's totals, the nearest expiry among usable
    /// subscriptions and the two short preview lists beneath them.
    /// </summary>
    public sealed record ClientDashboardSnapshot
    {
        /// <summary>When the snapshot was assembled.</summary>
        public required DateTimeOffset GeneratedAt { get; init; }

        /// <summary>How many of the caller's subscriptions are usable (active or trial).</summary>
        public required int UsableSubscriptions { get; init; }

        /// <summary>How many connections are running right now across both media.</summary>
        public required int ActiveConnections { get; init; }

        /// <summary>How many subscriptions the caller holds in total.</summary>
        public required int TotalSubscriptions { get; init; }

        /// <summary>Nearest expiry among usable subscriptions, or null when none has one.</summary>
        public DateTimeOffset? NearestExpiryAt { get; init; }

        /// <summary>The usable subscriptions that expire soonest, capped at the preview limit.</summary>
        public required IReadOnlyList<ClientDashboardSubscriptionItem> Subscriptions { get; init; }

        /// <summary>The newest connections the caller made, across both media.</summary>
        public required IReadOnlyList<ClientRecentConnectionItem> RecentConnections { get; init; }
    }
}
