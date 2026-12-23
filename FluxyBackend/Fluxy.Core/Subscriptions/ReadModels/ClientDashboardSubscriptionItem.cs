using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Core.Subscriptions.ReadModels
{
    /// <summary>
    /// One subscription in the client dashboard's expiry preview: the row's identity, its plan
    /// name, its computed state and the services it carries.
    /// </summary>
    public sealed record ClientDashboardSubscriptionItem
    {
        /// <summary>Identifier of the subscription.</summary>
        public required Guid Id { get; init; }

        /// <summary>Name of the attached tariff plan, or null when none is attached.</summary>
        public string? TariffPlanName { get; init; }

        /// <summary>When it lapses, or null for "never expires".</summary>
        public DateTimeOffset? ExpireAt { get; init; }

        /// <summary>Computed state the row is in.</summary>
        public required SubscriptionStatus Status { get; init; }

        /// <summary>How many connections are running right now.</summary>
        public required int ActiveConnectionCount { get; init; }

        /// <summary>Effective connection ceiling, or null for unlimited.</summary>
        public int? MaxConnections { get; init; }

        /// <summary>Services the subscription carries: playlist, mag, enigma2.</summary>
        public required IReadOnlyList<string> Services { get; init; }
    }
}
