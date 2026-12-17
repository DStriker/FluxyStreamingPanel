namespace Fluxy.API.Contracts.ResellerSubscriptions
{
    /// <summary>
    /// The plan-derived values the reseller edit form draws, as text rather than disabled inputs.
    /// </summary>
    public sealed record ResellerSubscriptionDerivedResponse
    {
        /// <summary>Connection ceiling the plan allows, or null for unlimited.</summary>
        public required int? MaxConnections { get; init; }

        /// <summary>Whether the plan allows restreaming.</summary>
        public required bool IsRestreamer { get; init; }

        /// <summary>The formats the plan delivers, as enum member names.</summary>
        public required IReadOnlyList<string> OutputFormats { get; init; }

        /// <summary>Whether the plan's MAG identifiers are checked strictly.</summary>
        public required bool IsStbLock { get; init; }

        /// <summary>Whether the plan pins the subscription to one country.</summary>
        public required bool IsCountryLock { get; init; }

        /// <summary>Whether the plan is a trial.</summary>
        public required bool IsTrial { get; init; }

        /// <summary>Whether the plan delivers a playlist.</summary>
        public required bool SupportsPlaylist { get; init; }

        /// <summary>Whether the plan delivers to a MAG device.</summary>
        public required bool SupportsMag { get; init; }

        /// <summary>Whether the plan delivers to an Enigma2 device.</summary>
        public required bool SupportsEnigma2 { get; init; }

        /// <summary>The bouquets the plan delivers, as text.</summary>
        public required IReadOnlyList<string> BouquetIds { get; init; }
    }

    /// <summary>One reseller-owned subscription in full, for the edit form and the detail read.</summary>
    /// <remarks>
    /// The same shape the admin detail answers, with the issuer's name omitted because the row is
    /// always the caller's: the form draws the owner and the plan as read-only text, so it needs
    /// both together with the plan-derived values beside them.
    /// </remarks>
    public sealed record ResellerSubscriptionDetailResponse
    {
        /// <summary>Identifier of the subscription, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Identifier of the owner, as text.</summary>
        public required string UserId { get; init; }

        /// <summary>Login name of the owner.</summary>
        public required string Username { get; init; }

        /// <summary>The playlist service's identifier, or null.</summary>
        public string? PlaylistId { get; init; }

        /// <summary>When it lapses, or null for "never expires".</summary>
        public DateTimeOffset? ExpireAt { get; init; }

        /// <summary>Identifier of the tariff plan, as text, or null.</summary>
        public string? TariffPlanId { get; init; }

        /// <summary>Name of the tariff plan, or null.</summary>
        public string? TariffPlanName { get; init; }

        /// <summary>Identifier of the preferred server, as text, or null.</summary>
        public string? PreferredServerId { get; init; }

        /// <summary>Name of the preferred server, or null.</summary>
        public string? PreferredServerName { get; init; }

        /// <summary>The computed state, as the name of the enum member.</summary>
        public required string Status { get; init; }

        /// <summary>Stored connection ceiling, or null for unlimited.</summary>
        public int? MaxConnections { get; init; }

        /// <summary>Stored restreaming flag.</summary>
        public required bool IsRestreamer { get; init; }

        /// <summary>Stored addresses. Empty means no restriction.</summary>
        public required IReadOnlyList<string> IpWhitelist { get; init; }

        /// <summary>Stored user agents. Empty means no restriction.</summary>
        public required IReadOnlyList<string> UserAgentWhitelist { get; init; }

        /// <summary>Stored provider lock flag.</summary>
        public required bool IsIspLock { get; init; }

        /// <summary>Stored country lock flag.</summary>
        public required bool IsCountryLock { get; init; }

        /// <summary>Stored trial flag.</summary>
        public required bool IsTrial { get; init; }

        /// <summary>Stored formats, as enum member names.</summary>
        public required IReadOnlyList<string> OutputFormats { get; init; }

        /// <summary>Stored MAG MAC, or null.</summary>
        public string? MagMac { get; init; }

        /// <summary>Stored STB lock flag.</summary>
        public required bool IsStbLock { get; init; }

        /// <summary>Stored Enigma2 MAC, or null.</summary>
        public string? Enigma2Mac { get; init; }

        /// <summary>The subscription's own bouquets, as text.</summary>
        public required IReadOnlyList<string> BouquetIds { get; init; }

        /// <summary>When the subscription was issued.</summary>
        public required DateTimeOffset CreatedAt { get; init; }

        /// <summary>The plan-derived values while a plan is attached, or null.</summary>
        public ResellerSubscriptionDerivedResponse? Derived { get; init; }
    }
}
