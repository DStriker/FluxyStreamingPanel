namespace Fluxy.API.Contracts.ClientSubscriptions
{
    /// <summary>
    /// One of the caller's own subscriptions, as the client detail screen reads it.
    /// </summary>
    /// <remarks>
    /// The exact client allowlist is identity, plan name, expiry, state, the three service
    /// identifiers, the two whitelists, the preferred server id/name, the stored provider lock
    /// and the server-authoritative identifier-editing capability. No country/STB lock, plan
    /// identity, cost, bouquet or audit timestamp travels here.
    /// </remarks>
    public sealed record ClientSubscriptionDetailResponse
    {
        /// <summary>Identifier of the subscription, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Name of the attached tariff plan, or null.</summary>
        public string? TariffPlanName { get; init; }

        /// <summary>When it lapses, or null for "never expires".</summary>
        public DateTimeOffset? ExpireAt { get; init; }

        /// <summary>Computed state: active, trial, blocked or expired.</summary>
        public required string Status { get; init; }

        /// <summary>The playlist service's identifier, or null.</summary>
        public string? PlaylistId { get; init; }

        /// <summary>The MAG device's MAC, or null.</summary>
        public string? MagMac { get; init; }

        /// <summary>The Enigma2 device's MAC, or null.</summary>
        public string? Enigma2Mac { get; init; }

        /// <summary>Stored addresses, exact or CIDR. Empty means no restriction.</summary>
        public required IReadOnlyList<string> IpWhitelist { get; init; }

        /// <summary>Stored user agents. Empty means no restriction.</summary>
        public required IReadOnlyList<string> UserAgentWhitelist { get; init; }

        /// <summary>Identifier of the preferred server, or null for "any server".</summary>
        public string? PreferredServerId { get; init; }

        /// <summary>Name of the preferred server, or null when no server is named.</summary>
        public string? PreferredServerName { get; init; }

        /// <summary>Stored provider-lock flag; a stored setting, not a claim of enforcement.</summary>
        public required bool IsIspLock { get; init; }

        /// <summary>Which service identifiers the client may replace, and why not when it may not.</summary>
        public required ClientIdentifierEditingResponse IdentifierEditing { get; init; }
    }
}
