namespace Fluxy.Core.PlayerApi.ReadModels
{
    /// <summary>
    /// The subscription section of the Player API base info: identity, computed state and the
    /// effective values the attached plan (or the row itself) decides.
    /// </summary>
    public sealed record PlayerApiSubscriptionInfo
    {
        /// <summary>The playlist identifier the request named.</summary>
        public required string PlaylistId { get; init; }

        /// <summary>Attached tariff plan name, or null when no plan is attached.</summary>
        public string? TariffPlan { get; init; }

        /// <summary>Computed state: <c>active</c>, <c>trial</c>, <c>expired</c> or <c>blocked</c>.</summary>
        public required string Status { get; init; }

        /// <summary>When the subscription lapses, or null for "never expires".</summary>
        public DateTimeOffset? ExpirationDate { get; init; }

        /// <summary>Effective trial flag.</summary>
        public required bool IsTrial { get; init; }

        /// <summary>Effective connection ceiling, or null for unlimited.</summary>
        public int? MaxConnections { get; init; }

        /// <summary>Live connections: rows with <c>ended_at IS NULL</c> for the subscription.</summary>
        public required int ActiveConnections { get; init; }

        /// <summary>Effective output formats in the fixed order <c>ts</c>, <c>hls</c>.</summary>
        public required IReadOnlyList<string> AllowedOutputFormats { get; init; }
    }
}
