namespace Fluxy.API.Contracts.ClientSubscriptions
{
    /// <summary>
    /// One row of the caller's subscriptions table: the exact client allowlist only.
    /// </summary>
    /// <remarks>
    /// Owner, issuer, plan identity, cost, duration, trial flag, restreamer, stored output
    /// formats, locks, preferred server, bouquet ids, derived values, play token, credits and
    /// audit timestamps are deliberately absent. The additive effective capability fields
    /// (<see cref="HasPlan"/>, <see cref="SupportsPlaylist"/>, <see cref="SupportsMag"/>,
    /// <see cref="SupportsEnigma2"/> and <see cref="OutputFormats"/>) are what the playlist
    /// download modal needs to offer only the options the server would accept.
    /// </remarks>
    public sealed record ClientSubscriptionItemResponse
    {
        /// <summary>Identifier of the subscription, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Name of the attached tariff plan, or null.</summary>
        public string? TariffPlanName { get; init; }

        /// <summary>When it lapses, or null for "never expires".</summary>
        public DateTimeOffset? ExpireAt { get; init; }

        /// <summary>Computed state: active, trial, blocked or expired.</summary>
        public required string Status { get; init; }

        /// <summary>Effective connection ceiling, or null for unlimited.</summary>
        public int? MaxConnections { get; init; }

        /// <summary>How many connections are running right now.</summary>
        public required int ActiveConnectionCount { get; init; }

        /// <summary>The playlist service's identifier, or null.</summary>
        public string? PlaylistId { get; init; }

        /// <summary>The MAG device's MAC, or null.</summary>
        public string? MagMac { get; init; }

        /// <summary>The Enigma2 device's MAC, or null.</summary>
        public string? Enigma2Mac { get; init; }

        /// <summary>Whether a tariff plan is attached to the subscription.</summary>
        public required bool HasPlan { get; init; }

        /// <summary>Whether the effective plan (or plan-less subscription) allows a playlist.</summary>
        public required bool SupportsPlaylist { get; init; }

        /// <summary>Whether the effective plan allows a MAG device.</summary>
        public required bool SupportsMag { get; init; }

        /// <summary>Whether the effective plan allows an Enigma2 device.</summary>
        public required bool SupportsEnigma2 { get; init; }

        /// <summary>Effective output formats as enum member names: <c>mpegTs</c>, <c>hls</c>.</summary>
        public required IReadOnlyList<string> OutputFormats { get; init; }
    }
}
