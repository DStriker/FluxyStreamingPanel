namespace Fluxy.API.Contracts.ResellerDashboard
{
    /// <summary>
    /// One of the reseller's active subscriptions, as the dashboard's expiry list draws it.
    /// </summary>
    /// <remarks>
    /// <c>status</c> is the computed state in the lower-case spelling the subscription list already
    /// answers (<c>active</c> / <c>trial</c> / <c>blocked</c> / <c>expired</c>).
    /// <c>maxConnections</c> is the effective ceiling - the attached plan's value while one is
    /// attached - and null means unlimited.
    /// </remarks>
    public sealed record ResellerDashboardSubscriptionResponse
    {
        /// <summary>Identifier of the subscription, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Login name of the subscription's owner.</summary>
        public required string OwnerUsername { get; init; }

        /// <summary>When it lapses, or null for "never expires".</summary>
        public required DateTimeOffset? ExpireAt { get; init; }

        /// <summary>The computed state, as the wire name of the member.</summary>
        public required string Status { get; init; }

        /// <summary>How many connections are running under it right now.</summary>
        public required int ActiveConnectionCount { get; init; }

        /// <summary>Effective connection ceiling, or null for unlimited.</summary>
        public required int? MaxConnections { get; init; }
    }
}
